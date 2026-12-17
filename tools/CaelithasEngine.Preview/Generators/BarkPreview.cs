using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bark;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A bark tile's Recipe file: one of the sample's species, the tile's size and, optionally, another age.</summary>
/// <param name="Species">broadleaf, birch, birch-base, conifer or furrowed.</param>
/// <param name="Size">Texels along a side, a power of two from 16 to 4096.</param>
/// <param name="Age">The bark's age, 0 a young limb to 1 an old trunk; null keeps the species' own.</param>
internal sealed record BarkFile(string Species = "broadleaf", int Size = 512, double? Age = null);

/// <summary>
/// <see cref="BarkGenerator"/>: a 2 × 2 picture of the albedo, half a trunk lit by a low sun, the height and the normal.
/// The trunk is as wide as the tile is around, two thirds of the tile tall, so its plates read at their true shape, and
/// stands as on a tree: the maps' rows run up it (the tree mesher's v), so the last row is at its top.
/// Its metrics are the measured statistics beside the species' targets (<c>target.*</c>).
/// </summary>
internal sealed class BarkPreview : PreviewGenerator<BarkFile>
{
    private static readonly BarkGenerator Generator = new();
    private static readonly JsonTypeInfo<BarkFile> File = new BarkFileJson(PreviewJson.RecipeOptions()).BarkFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """bark maps as albedo, lit trunk, height and normal: {"species": "broadleaf|birch|birch-base|conifer|furrowed", "size": 512, "age": null}""";

    protected override JsonTypeInfo<BarkFile> FileType => File;

    protected override PreviewRecipe Prepare(BarkFile file)
    {
        if (file.Species is not ("broadleaf" or "birch" or "birch-base" or "conifer" or "furrowed"))
        {
            throw new RecipeException($"'{file.Species}' is not a bark species: use broadleaf, birch, birch-base, conifer or furrowed.");
        }

        if (file.Size is < 16 or > 4096 || (file.Size & (file.Size - 1)) != 0)
        {
            throw new RecipeException($"A bark tile's size is a power of two from 16 to 4096, not {file.Size}.");
        }

        return file.Age is null or (>= 0 and <= 1)
            ? new Recipe(file)
            : throw new RecipeException($"A bark's age is from 0 to 1, not {file.Age}.");
    }

    /// <summary>The tile's four pictures, each at its size.</summary>
    public static RgbaImage Picture(BarkBundle bark)
    {
        ArgumentNullException.ThrowIfNull(bark);
        var size = bark.Size;
        var image = new RgbaImage(size * 2, size * 2);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var t = (y * size) + x;
                image.Set(x, y, new Rgba(Srgb.FromLinear(bark.Albedo[t * 3]), Srgb.FromLinear(bark.Albedo[(t * 3) + 1]), Srgb.FromLinear(bark.Albedo[(t * 3) + 2])));
                image.Set(size + x, y, Lit(bark, x, y));
                var h = Unit(bark.Height[t]);
                image.Set(x, size + y, new Rgba(h, h, h));
                var nx = bark.Normal[t * 2];
                var ny = bark.Normal[(t * 2) + 1];
                var nz = MathF.Sqrt(Math.Max(0f, 1f - (nx * nx) - (ny * ny)));
                image.Set(size + x, size + y, new Rgba(Unit((nx * 0.5f) + 0.5f), Unit((ny * 0.5f) + 0.5f), Unit((nz * 0.5f) + 0.5f)));
            }
        }

        return image;
    }

    /// <summary>The tile's measured statistics and the species' targets.</summary>
    public static IReadOnlyList<Metric> Metrics(BarkBundle bark, in BarkRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(bark);
        var s = bark.Statistics;
        var targets = recipe.Targets;
        var mean = s.MeanAlbedo;
        var luma = (0.2126 * Srgb.FromLinear((float)mean.X)) + (0.7152 * Srgb.FromLinear((float)mean.Y)) + (0.0722 * Srgb.FromLinear((float)mean.Z));
        return
        [
            new("furrow-spacing-cm", Math.Round(s.FurrowSpacing * 100, 2)),
            new("plate-length-cm", Math.Round(s.PlateLength * 100, 2)),
            new("furrow-depth-mm", Math.Round(s.FurrowDepth * 1000, 2)),
            new("furrow-share", Math.Round(s.FurrowShare, 3)),
            new("lenticels", s.Lenticels),
            new("lenticel-length-mm", Math.Round(s.LenticelLength * 1000, 2)),
            new("luma", Math.Round(luma, 1)),
            new("relief-mm", Math.Round(bark.DepthMetres * 1000, 2)),
            new("target.furrow-spacing-cm.min", targets.FurrowSpacingCm.Min),
            new("target.furrow-spacing-cm.max", targets.FurrowSpacingCm.Max),
            new("target.plate-length-cm.min", targets.PlateLengthCm.Min),
            new("target.plate-length-cm.max", targets.PlateLengthCm.Max),
            new("target.furrow-depth-mm.min", targets.FurrowDepthMm.Min),
            new("target.furrow-depth-mm.max", targets.FurrowDepthMm.Max),
            new("target.lenticel-length-mm.min", targets.LenticelLengthMm.Min),
            new("target.lenticel-length-mm.max", targets.LenticelLengthMm.Max),
            new("target.luma.min", targets.Luma.Min),
            new("target.luma.max", targets.Luma.Max),
        ];
    }

    /// <summary>The species' Recipe by its file name, at a Seed.</summary>
    public static BarkRecipe Species(string species, Seed seed) => species switch
    {
        "birch" => BarkSpecies.Birch(seed),
        "birch-base" => BarkSpecies.BirchBase(seed),
        "conifer" => BarkSpecies.Conifer(seed),
        "furrowed" => BarkSpecies.Furrowed(seed),
        _ => BarkSpecies.Broadleaf(seed),
    };

    // Half a trunk seen side-on, wrapped by one tile around its visible half: column x looks at angle asin(s) round the
    // trunk, lit by a sun from the upper left, in front. Lambert shading of the tile's normal on the cylinder.
    private static Rgba Lit(BarkBundle bark, int x, int y)
    {
        var size = bark.Size;
        var s = (((x + 0.5) / size) * 2) - 1;
        var angle = DetMath.Asin(s);
        var u = (angle / Math.PI) + 0.5;
        var v = (y + 0.5) / size * 2 / Math.PI;
        var tx = Math.Clamp((int)(u * size), 0, size - 1);
        var ty = size - 1 - Math.Clamp((int)(v * size), 0, size - 1);
        var t = (ty * size) + tx;
        var nx = bark.Normal[t * 2];
        var ny = bark.Normal[(t * 2) + 1];
        var nz = Math.Sqrt(Math.Max(0, 1 - (nx * nx) - (ny * ny)));
        var c = Math.Sqrt(Math.Max(0, 1 - (s * s)));

        // Around the trunk (c, 0, −s), up (0, 1, 0), out of it (s, 0, c), in view space; the map's +Y points down it.
        var wx = (nx * c) + (nz * s);
        var wy = -(double)ny;
        var wz = (-nx * s) + (nz * c);
        const double lx = -0.48, ly = 0.42, lz = 0.77;
        var lit = Math.Max(0, (wx * lx) + (wy * ly) + (wz * lz));
        // Ambient falls off into the furrows: half at 8 mm below the plates' tops.
        var below = (1 - bark.Height[t]) * bark.DepthMetres;
        var light = (0.3 / (1 + (below / 0.008))) + (1.4 * lit);
        return new Rgba(
            Srgb.FromLinear((float)Math.Min(1, bark.Albedo[t * 3] * light)),
            Srgb.FromLinear((float)Math.Min(1, bark.Albedo[(t * 3) + 1] * light)),
            Srgb.FromLinear((float)Math.Min(1, bark.Albedo[(t * 3) + 2] * light)));
    }

    private static byte Unit(float value) => (byte)((Math.Clamp(value, 0f, 1f) * 255f) + 0.5f);

    private sealed class Recipe(BarkFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var recipe = For(seed);
            var bark = Generator.Generate(recipe, new GenContext(scratch));
            using var hash = new ContentHash();
            hash.Add(bark.Size);
            foreach (var map in (float[][])[bark.Albedo, bark.Normal, bark.Height, bark.Roughness, bark.Moss, bark.Lichen])
            {
                hash.Add<float>(map);
            }

            return new PreviewOutput { Image = Picture(bark), Hash = hash.Finish(), Metrics = Metrics(bark, recipe) };
        }

        private BarkRecipe For(ulong seed)
        {
            var recipe = Species(file.Species, Seed.From(seed)) with { Size = file.Size };
            return file.Age is { } age ? recipe with { Age = age } : recipe;
        }
    }
}

// The adapter's own source-generated context, with the shared Recipe-file options.
[JsonSerializable(typeof(BarkFile))]
internal sealed partial class BarkFileJson : JsonSerializerContext
{
}
