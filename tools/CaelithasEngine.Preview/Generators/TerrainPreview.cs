using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Preview.Generators;

/// <summary>
/// A terrain Recipe file: any field of <see cref="TerrainRecipe"/> left out keeps its default. <c>Width</c> is the
/// map's width in pixels, an even number from 16 to 4096; its height is half that. <c>Dry</c> takes the sea away; what
/// the liquid is made of shows in no map, so it has no field.
/// </summary>
internal sealed record TerrainFile(
    int Width = 256,
    double? Radius = null,
    double? BaseHeight = null,
    double? ContinentWavelength = null,
    int? ContinentOctaves = null,
    double? ContinentHeight = null,
    double? DetailWavelength = null,
    int? DetailOctaves = null,
    double? DetailHeight = null,
    double? SeaLevel = null,
    bool Dry = false);

/// <summary>
/// <see cref="TerrainGenerator"/>: the whole body's heights as an equirectangular map, sea in blues, land from green
/// to white, each scaled by the Surface's <see cref="TerrainSurface.Relief"/> from the sea, or from the lowest ground of
/// a dry body.
/// </summary>
internal sealed class TerrainPreview : PreviewGenerator<TerrainFile>
{
    private static readonly TerrainGenerator Generator = new();

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    // Ground heights are Gameplay Output: their picture must match exactly.
    public override bool ExactPictures => true;

    public override string Summary => """terrain heights as an equirectangular map: {"width": 256, "radius": 6371000, "continentHeight": 3000, ...} (any number of a TerrainRecipe, and "dry": true for no sea)""";

    private static readonly JsonTypeInfo<TerrainFile> File = new TerrainFileJson(PreviewJson.RecipeOptions()).TerrainFile;

    protected override JsonTypeInfo<TerrainFile> FileType => File;

    protected override PreviewRecipe Prepare(TerrainFile file) =>
        file.Width is >= 16 and <= 4096 && file.Width % 2 == 0
            ? new Recipe(file)
            : throw new RecipeException($"A terrain map's width is an even number from 16 to 4096, not {file.Width}.");

    private sealed class Recipe(TerrainFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var surface = Generator.Generate(For(seed), new GenContext(scratch));
            var width = file.Width;
            var height = width / 2;
            var image = new RgbaImage(width, height);
            var shore = file.Dry ? surface.Relief.Min : surface.Recipe.SeaLevel;
            var below = Math.Max(1e-9, shore - surface.Relief.Min);
            var above = Math.Max(1e-9, surface.Relief.Max - shore);
            var land = 0;
            for (var y = 0; y < height; y++)
            {
                var latitude = (Math.PI / 2) - (Math.PI * (y + 0.5) / height);
                var cosLatitude = DetMath.Cos(latitude);
                var sinLatitude = DetMath.Sin(latitude);
                for (var x = 0; x < width; x++)
                {
                    var longitude = (2 * Math.PI * (x + 0.5) / width) - Math.PI;
                    var direction = new double3(cosLatitude * DetMath.Cos(longitude), sinLatitude, cosLatitude * DetMath.Sin(longitude));
                    var metres = surface.Sample(direction).Height;
                    var wet = surface.SampleLiquid(direction).DepthAt(metres) > 0;
                    if (!wet)
                    {
                        land++;
                    }

                    image.Set(x, y, wet ? Sea((shore - metres) / below) : Land((metres - shore) / above));
                }
            }

            return new PreviewOutput
            {
                Image = image,
                Hash = ContentHash.Of(image),
                Metrics = [new("landPercent", Math.Round(land * 100.0 / (width * height), 2))],
            };
        }

        private TerrainRecipe For(ulong seed)
        {
            var recipe = new TerrainRecipe { Seed = Seed.From(seed) };
            return recipe with
            {
                Radius = file.Radius ?? recipe.Radius,
                BaseHeight = file.BaseHeight ?? recipe.BaseHeight,
                ContinentWavelength = file.ContinentWavelength ?? recipe.ContinentWavelength,
                ContinentOctaves = file.ContinentOctaves ?? recipe.ContinentOctaves,
                ContinentHeight = file.ContinentHeight ?? recipe.ContinentHeight,
                DetailWavelength = file.DetailWavelength ?? recipe.DetailWavelength,
                DetailOctaves = file.DetailOctaves ?? recipe.DetailOctaves,
                DetailHeight = file.DetailHeight ?? recipe.DetailHeight,
                SeaLevel = file.SeaLevel ?? recipe.SeaLevel,
                Liquid = file.Dry ? null : recipe.Liquid,
            };
        }

        private static Rgba Sea(double depth) => Ramp(Math.Min(1, depth * 3), new Rgba(70, 130, 190), new Rgba(10, 30, 80));

        private static Rgba Land(double height) => height < 0.15
            ? Ramp(height / 0.15, new Rgba(70, 130, 60), new Rgba(150, 140, 80))
            : Ramp(Math.Min(1, (height - 0.15) / 0.2), new Rgba(150, 140, 80), new Rgba(245, 245, 245));

        private static Rgba Ramp(double t, Rgba from, Rgba to)
        {
            var k = (int)Math.Round(t * 256);
            return new Rgba(
                (byte)(from.R + (((to.R - from.R) * k) >> 8)),
                (byte)(from.G + (((to.G - from.G) * k) >> 8)),
                (byte)(from.B + (((to.B - from.B) * k) >> 8)));
        }
    }
}

// The adapter's own source-generated context, with the shared Recipe-file options: a new Generator adds nothing to PreviewJson.
[JsonSerializable(typeof(TerrainFile))]
internal sealed partial class TerrainFileJson : JsonSerializerContext
{
}
