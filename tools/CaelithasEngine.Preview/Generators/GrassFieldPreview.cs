using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Preview.Generators;

/// <summary>
/// A Grass Field Recipe file: the Scatter it reads, as tree and rock densities, and any of the field's own fields that
/// differ from <see cref="GrassFieldRecipe"/>'s defaults.
/// </summary>
internal sealed record GrassFieldFile(
    double Trees = 0.15,
    double Bushes = 0.05,
    double Rocks = 0.075,
    float? LightFull = null,
    float? MoistureScale = null,
    float? DriftCover = null,
    float? DriftScale = null);

/// <summary>
/// <see cref="GrassFieldGenerator"/>: one Node's Grass Field seen from above, 77 m across at 0.6 m a pixel on a small hilly body, among
/// trees 4 m apart, bushes and rocks. Soil shows through as the density falls, the grass is tinted by its kinds (meadow
/// green, wet blue-green, dry straw, woodland dark green) and lightened by its height, and flowers are drawn in their
/// kinds' colours: yellow, white and violet. Each Seed picks the Scatter, the field's noise and the Node.
/// </summary>
internal sealed class GrassFieldPreview : PreviewGenerator<GrassFieldFile>
{
    private static readonly GrassFieldGenerator Generator = new();
    private static readonly ScatterGenerator Scatters = new();

    // The Scatter tests' body: level 12, 77 m Nodes, hills of a few metres per Node.
    private static readonly Lazy<TerrainSurface> Body = new(() => new TerrainGenerator().Generate(
        new TerrainRecipe { Seed = Seed.From(5), Radius = 200_000, BaseHeight = 400, ContinentWavelength = 200_000, DetailWavelength = 3_000, DetailHeight = 200, DetailOctaves = 8 },
        new GenContext(new GenScratch(0))));

    private static readonly Rgba Soil = new(96, 76, 54);
    private static readonly Rgba[] Kinds = [new(84, 128, 46), new(50, 112, 78), new(158, 152, 74), new(52, 84, 38)];
    private static readonly Rgba[] Flowers = [new(240, 206, 52), new(242, 242, 236), new(168, 104, 204), new(226, 80, 60)];

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """one Node's Grass Field from above, among trees, bushes and rocks: {"trees": 0.15, "bushes": 0.05, "rocks": 0.075, "driftCover": 0.2, ...}""";

    private static readonly JsonTypeInfo<GrassFieldFile> File = new GrassFieldFileJson(PreviewJson.RecipeOptions()).GrassFieldFile;

    protected override JsonTypeInfo<GrassFieldFile> FileType => File;

    protected override PreviewRecipe Prepare(GrassFieldFile file) =>
        file.Trees is >= 0 and <= 1 && file.Bushes is >= 0 and <= 1 && file.Rocks is >= 0 and <= 1
            ? new Recipe(file)
            : throw new RecipeException($"Tree, bush and rock densities are from 0 to 1, not {file.Trees}, {file.Bushes} and {file.Rocks}.");

    private sealed class Recipe(GrassFieldFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(Field(seed)) ^ Scatters.Key(Forest(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var context = new GenContext(scratch);
            GrassFieldRecipe recipe;
            SurfaceGrass grass;
            try
            {
                recipe = Field(seed);
                grass = Generator.Generate(recipe, context);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new RecipeException(exception.Message, exception);
            }

            var plain = Scatters.Generate(Forest(seed), context);
            var scatter = plain.WithMargin(grass.MarginFor(plain));
            var ground = new ScatterGround();
            var level = scatter.Level;
            ground.Build(Body.Value, new NodeId(2, level, (1 << (level - 1)) - 1_000 + (int)(seed % 512 * 5), (1 << (level - 2)) + (int)(seed % 512 * 3)));
            var placed = new ScatterChunk(scatter);
            scatter.Place(ground, placed);
            var field = new GrassField();
            grass.Build(ground, placed, field);

            // Every texel counts in the metrics; the picture averages 2 × 2 texels, 0.6 m a pixel, and the sheet
            // doubles it back, which keeps the sheet's PNG small.
            const int Size = GrassField.Side - 1;
            const int Half = Size / 2;
            var image = new RgbaImage(Half, Half);
            double cover = 0, flowers = 0;
            var drifts = 0;
            for (var j = 0; j < Size; j++)
            {
                for (var i = 0; i < Size; i++)
                {
                    var texel = field[i, j];
                    cover += texel.Density;
                    flowers += texel.Flowers;
                    drifts += texel.Flowers > 0.5f * recipe.DriftFlowers ? 1 : 0;
                }
            }

            for (var y = 0; y < Half; y++)
            {
                for (var x = 0; x < Half; x++)
                {
                    int r = 0, g = 0, b = 0;
                    for (var k = 0; k < 4; k++)
                    {
                        var c = Colour(field[(2 * x) + (k & 1), (2 * y) + (k >> 1)]);
                        r += c.R;
                        g += c.G;
                        b += c.B;
                    }

                    image.Set(x, Half - 1 - y, new Rgba((byte)((r + 2) / 4), (byte)((g + 2) / 4), (byte)((b + 2) / 4)));
                }
            }

            var texels = (double)(Size * Size);
            return new PreviewOutput
            {
                Image = image,
                Hash = ContentHash.Of(image),
                Metrics =
                [
                    new("coverPercent", Math.Round(cover * 100 / texels, 2)),
                    new("flowerPercent", Math.Round(flowers * 100 / texels, 2)),
                    new("driftPercent", Math.Round(drifts * 100 / texels, 2)),
                ],
            };
        }

        private GrassFieldRecipe Field(ulong seed)
        {
            var recipe = new GrassFieldRecipe
            {
                Seed = Seed.From(seed),
                Layers = [new(Footprint: 0.3f, Fade: 0.5f, Crown: 3.5f, Opacity: 0.65f), new(0.2f, 0.3f, 1, 0.5f), new(0.6f, 0.4f, 0, 0)],
            };
            return recipe with
            {
                LightFull = file.LightFull ?? recipe.LightFull,
                MoistureScale = file.MoistureScale ?? recipe.MoistureScale,
                DriftCover = file.DriftCover ?? recipe.DriftCover,
                DriftScale = file.DriftScale ?? recipe.DriftScale,
            };
        }

        private ScatterRecipe Forest(ulong seed) => new(Seed.From(seed), Body.Value.Radius,
        [
            new ScatterLayer("trees", 4) { Density = file.Trees, MaxSlope = 35, MinAltitude = 0, MinScale = 0.8f, MaxScale = 1.2f },
            new ScatterLayer("bushes", 1.5) { Density = file.Bushes, Clearance = 1, MaxSlope = 40 },
            new ScatterLayer("rocks", 3) { Density = file.Rocks, Clearance = 1.5, MinScale = 0.5f, MaxScale = 2 },
        ]);

        private static Rgba Colour(GrassFieldTexel texel)
        {
            double r = 0, g = 0, b = 0;
            for (var k = 0; k < GrassFieldTexel.Kinds; k++)
            {
                var w = texel.Weight(k);
                r += Kinds[k].R * w;
                g += Kinds[k].G * w;
                b += Kinds[k].B * w;
            }

            var lift = 0.8 + (0.4 * Math.Min(1, texel.Height / 0.8));
            var d = texel.Density;
            r = Soil.R + (((r * lift) - Soil.R) * d);
            g = Soil.G + (((g * lift) - Soil.G) * d);
            b = Soil.B + (((b * lift) - Soil.B) * d);
            var bloom = Flowers[texel.FlowerKind % Flowers.Length];
            // Flowers stand out of the grass, so a drift's heart (40 % of Clumps) shows as two thirds of its colour.
            var f = Math.Min(1, 1.6 * texel.Flowers);
            return new Rgba(Byte(r + ((bloom.R - r) * f)), Byte(g + ((bloom.G - g) * f)), Byte(b + ((bloom.B - b) * f)));
        }

        private static byte Byte(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
    }
}

// The adapter's own source-generated context, with the shared Recipe-file options: a new Generator adds nothing to PreviewJson.
[JsonSerializable(typeof(GrassFieldFile))]
internal sealed partial class GrassFieldFileJson : JsonSerializerContext
{
}
