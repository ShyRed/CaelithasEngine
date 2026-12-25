using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Preview.Generators;

/// <summary>
/// A body Recipe file: any field of <see cref="BodyRecipe"/> and <see cref="Tectonics"/> left out keeps its default.
/// <c>Layer</c> is what the map shows, <c>Width</c> its width in pixels, an even number from 16 to 4096, and <c>Size</c> the
/// cells along a cube face's edge, 64 for the shape and 256 for the coarse map.
/// </summary>
internal sealed record BodyFile(
    string Layer = "height",
    int Width = 512,
    int Size = 256,
    double? Radius = null,
    double? OceanShare = null,
    bool NoPlates = false,
    int? Plates = null,
    double? PlateSpread = null,
    double? Strength = null,
    double? Drift = null,
    double? Scatter = null,
    double? ShelfWidth = null,
    double? CoastRaggedness = null);

/// <summary>
/// The Bake of a body: one of its layers as a map in Mollweide's projection, on which equal areas are equal. <c>height</c> in
/// the colours of an atlas with shaded hills, <c>plate</c> each plate in a colour of its own, lighter on land, with white
/// borders, and <c>uplift</c> what the belts raised, on a grey map.
/// </summary>
internal sealed class BodyPreview : PreviewGenerator<BodyFile>
{
    private static readonly JsonTypeInfo<BodyFile> File = new BodyFileJson(PreviewJson.RecipeOptions()).BodyFile;

    // Metres, and the colour there: an atlas's.
    private static readonly (float Height, Rgba Colour)[] Atlas =
    [
        (-9_000, new(8, 18, 60)), (-6_000, new(16, 40, 96)), (-4_500, new(26, 66, 130)), (-3_000, new(44, 98, 160)), (-1_500, new(74, 136, 188)),
        (-250, new(120, 180, 214)), (-0.01f, new(170, 214, 230)), (0, new(96, 150, 84)), (250, new(130, 170, 96)), (600, new(186, 190, 120)),
        (1_200, new(196, 164, 104)), (2_200, new(160, 116, 78)), (3_500, new(150, 120, 108)), (5_000, new(240, 240, 244)), (9_000, new(255, 255, 255)),
    ];

    private static readonly (float Height, Rgba Colour)[] Raised =
        [(0, new(150, 150, 150)), (300, new(214, 176, 120)), (1_500, new(196, 96, 60)), (4_000, new(120, 24, 40)), (9_000, new(60, 0, 40))];

    public override string Id => "body";

    // Any stage's Version moves it.
    public override int Version { get; } = BodyBakes.DefaultStages().Sum(stage => stage.Version);

    // The Bake is Gameplay Output: its picture must match exactly.
    public override bool ExactPictures => true;

    public override string Summary => """a generated body's map: {"layer": "height" | "plate" | "uplift", "width": 512, "size": 64 | 256, "oceanShare": 0.7, "plates": 24, "drift": 0.8, ...} (any number of a BodyRecipe and its Tectonics, and "noPlates": true for noise alone)""";

    protected override JsonTypeInfo<BodyFile> FileType => File;

    protected override PreviewRecipe Prepare(BodyFile file)
    {
        if (file.Width is < 16 or > 4096 || file.Width % 2 != 0)
        {
            throw new RecipeException($"A body map's width is an even number from 16 to 4096, not {file.Width}.");
        }

        if (file.Size is not (64 or 256))
        {
            throw new RecipeException($"A body map has 64 or 256 cells along a cube face's edge, not {file.Size}.");
        }

        if (file.Layer is not (HeightStage.Layer or HeightStage.Uplift or PlateStage.Layer))
        {
            throw new RecipeException($"A body map shows the layer 'height', 'plate' or 'uplift', not '{file.Layer}'.");
        }

        var recipe = new Recipe(file);
        try
        {
            recipe.For(0).Check(nameof(file));
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new RecipeException(exception.Message, exception);
        }

        return recipe;
    }

    private sealed class Recipe(BodyFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed)
        {
            var writer = new RecipeWriter(stackalloc byte[256]);
            try
            {
                foreach (var stage in BodyBakes.DefaultStages())
                {
                    writer.Write(stage.Id);
                    writer.Write(stage.Version);
                }

                writer.Write(file.Size);
                For(seed).Write(ref writer);
                return writer.Hash();
            }
            finally
            {
                writer.Dispose();
            }
        }

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var map = BodyBakes.BakeNow(For(seed), file.Size, scratch);
            var image = Draw(map);
            var height = map.Layer<float>(HeightStage.Layer).Values;
            var (land, all, low, high) = (0L, 0L, float.MaxValue, float.MinValue);
            for (var cell = 0; cell < height.Length; cell++)
            {
                var area = map.Grid.Area(cell);
                all += area;
                land += height[cell] >= 0 ? area : 0;
                (low, high) = (Math.Min(low, height[cell]), Math.Max(high, height[cell]));
            }

            return new PreviewOutput
            {
                Image = image,
                Hash = ContentHash.Of(image),
                Metrics = [new("landPercent", Math.Round(land * 100.0 / all, 2)), new("highest", Math.Round(high)), new("lowest", Math.Round(low))],
            };
        }

        public BodyRecipe For(ulong seed)
        {
            var recipe = new BodyRecipe { Seed = Seed.From(seed) };
            var tectonics = recipe.Tectonics;
            return recipe with
            {
                Radius = file.Radius ?? recipe.Radius,
                OceanShare = file.OceanShare,
                Tectonics = tectonics with
                {
                    Style = file.NoPlates ? TectonicStyle.None : TectonicStyle.Plates,
                    Plates = file.Plates,
                    PlateSpread = file.PlateSpread ?? tectonics.PlateSpread,
                    Strength = file.Strength ?? tectonics.Strength,
                    Drift = file.Drift,
                    Scatter = file.Scatter,
                    ShelfWidth = file.ShelfWidth ?? tectonics.ShelfWidth,
                    CoastRaggedness = file.CoastRaggedness ?? tectonics.CoastRaggedness,
                },
            };
        }

        private RgbaImage Draw(BodyMap map)
        {
            var (width, lines) = (file.Width, file.Width / 2);
            var image = new RgbaImage(width, lines);
            image.Fill(0, 0, width, lines, new Rgba(18, 20, 24));
            var ground = new BodyField(map, HeightStage.Layer);
            var uplift = map.Layer<float>(HeightStage.Uplift);
            var plates = map.Layer<byte>(PlateStage.Layer);
            for (var y = 0; y < lines; y++)
            {
                var up = 1 - (2 * (y + 0.5) / lines);
                var turn = DetMath.Asin(up);
                var sinLatitude = Math.Clamp(((2 * turn) + DetMath.Sin(2 * turn)) / Math.PI, -1, 1);
                var cosLatitude = Math.Sqrt(1 - (sinLatitude * sinLatitude));
                for (var x = 0; x < width; x++)
                {
                    var right = (2 * (x + 0.5) / width) - 1;
                    if ((right * right) + (up * up) >= 1)
                    {
                        continue;
                    }

                    var longitude = Math.PI * right / Math.Sqrt(1 - (up * up));
                    var (sin, cos) = (DetMath.Sin(longitude), DetMath.Cos(longitude));
                    var place = new double3(cosLatitude * cos, cosLatitude * sin, sinLatitude);
                    var metres = ground.Sample(place, out var slope);

                    // Lit from the north-west. The sea's floor is steeper than land, so it is shaded less.
                    var east = (slope.Y * cos) - (slope.X * sin);
                    var north = (slope.Z * cosLatitude) - (sinLatitude * ((slope.X * cos) + (slope.Y * sin)));
                    var light = Math.Clamp(1 + ((east - north) * (metres < 0 ? 1.4e-6 : 3.4e-6)), 0.55, 1.35);
                    var cell = map.Grid.CellAt(place);
                    image.Set(x, y, file.Layer switch
                    {
                        HeightStage.Layer => Lit(Ramp(Atlas, metres), light),
                        HeightStage.Uplift => Lit(Ramp(Raised, uplift[cell]), metres < 0 ? 0.6 * light : light),
                        _ => IsBorder(map.Grid, plates, cell) ? new Rgba(255, 255, 255) : Lit(OfPlate(plates[cell]), metres < 0 ? 0.55 * light : light),
                    });
                }
            }

            return image;
        }

        private static bool IsBorder(BodyGrid grid, BodyLayer<byte> plates, int cell)
        {
            for (var slot = 0; slot < 4; slot++)
            {
                if (plates[grid.Neighbour(cell, slot)] != plates[cell])
                {
                    return true;
                }
            }

            return false;
        }

        // Neighbouring numbers get far apart colours.
        private static Rgba OfPlate(int plate)
        {
            var hue = plate * 0.381966 % 1;
            return new Rgba(Channel(hue), Channel(hue + (1 / 3.0)), Channel(hue + (2 / 3.0)));

            static byte Channel(double t) => (byte)(150 + (80 * DetMath.Cos(2 * Math.PI * t)));
        }

        private static Rgba Ramp((float Height, Rgba Colour)[] stops, double metres)
        {
            for (var k = 1; k < stops.Length; k++)
            {
                if (metres < stops[k].Height)
                {
                    var (from, to) = (stops[k - 1], stops[k]);
                    var t = Math.Clamp((metres - from.Height) / (to.Height - from.Height), 0, 1);
                    return new Rgba(Mix(from.Colour.R, to.Colour.R, t), Mix(from.Colour.G, to.Colour.G, t), Mix(from.Colour.B, to.Colour.B, t));
                }
            }

            return stops[^1].Colour;

            static byte Mix(byte a, byte b, double t) => (byte)(a + ((b - a) * t));
        }

        private static Rgba Lit(Rgba colour, double light) =>
            new((byte)Math.Min(255, colour.R * light), (byte)Math.Min(255, colour.G * light), (byte)Math.Min(255, colour.B * light));
    }
}

// The adapter's own source-generated context, with the shared Recipe-file options: a new Generator adds nothing to PreviewJson.
[JsonSerializable(typeof(BodyFile))]
internal sealed partial class BodyFileJson : JsonSerializerContext
{
}
