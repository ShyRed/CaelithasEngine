using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A baked Leaf Cluster atlas's Recipe file: one of the sample's species and the atlas's size.</summary>
/// <param name="Species">broadleaf, birch or conifer.</param>
/// <param name="Size">Texels along a side, a power of two from 64 to 2048.</param>
internal sealed record TwigFile(string Species = "broadleaf", int Size = 256);

/// <summary>
/// <see cref="TwigGenerator"/>: a 2 × 2 picture of the atlas's front over grey, the same lit from the upper left with its
/// occlusion (overlap shading), the light through it (its transmittance, brightened four times, over black) and its
/// normal. Its metrics are the measured statistics beside the species' targets (<c>target.*</c>), and each one-twig
/// cell's coverage by its 4 × 4 blocks, bottom row first, which the tree mesher's Leaf Cluster footprint assumes.
/// </summary>
internal sealed class TwigPreview : PreviewGenerator<TwigFile>
{
    private static readonly TwigGenerator Generator = new();
    private static readonly JsonTypeInfo<TwigFile> File = new TwigFileJson(PreviewJson.RecipeOptions()).TwigFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """baked Leaf Cluster atlas as front, lit with occlusion, light through and normal: {"species": "broadleaf|birch|conifer", "size": 256}""";

    protected override JsonTypeInfo<TwigFile> FileType => File;

    protected override PreviewRecipe Prepare(TwigFile file)
    {
        if (file.Species is not ("broadleaf" or "birch" or "conifer"))
        {
            throw new RecipeException($"'{file.Species}' is not a twig species: use broadleaf, birch or conifer.");
        }

        if (file.Size is < 64 or > 2048 || (file.Size & (file.Size - 1)) != 0)
        {
            throw new RecipeException($"A twig atlas's size is a power of two from 64 to 2048, not {file.Size}.");
        }

        return new Recipe(file);
    }

    /// <summary>The atlas's four pictures, each at its size.</summary>
    public static RgbaImage Picture(TwigBundle twigs)
    {
        ArgumentNullException.ThrowIfNull(twigs);
        var size = twigs.Size;
        var image = new RgbaImage(size * 2, size * 2);

        // A light from the upper left and the front, for the lit picture.
        var (lx, ly, lz) = (-0.4f, 0.5f, 0.768f);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var t = (y * size) + x;
                var alpha = twigs.Albedo[(t * 4) + 3];
                var (r, g, b) = (twigs.Albedo[t * 4], twigs.Albedo[(t * 4) + 1], twigs.Albedo[(t * 4) + 2]);
                var nx = twigs.Normal[t * 2];
                var ny = twigs.Normal[(t * 2) + 1];
                var nz = MathF.Sqrt(Math.Max(0f, 1f - (nx * nx) - (ny * ny)));
                var light = twigs.Occlusion[t] * ((0.25f) + (1.6f * Math.Max(0f, (nx * lx) + (ny * ly) + (nz * lz))));
                image.Set(x, y, Over(r, g, b, alpha, 128));
                image.Set(size + x, y, Over(r * light, g * light, b * light, alpha, 128));
                image.Set(x, size + y, Over(4 * twigs.Transmittance[t * 3], 4 * twigs.Transmittance[(t * 3) + 1], 4 * twigs.Transmittance[(t * 3) + 2], alpha, 0));
                image.Set(size + x, size + y, new Rgba(Unit((nx * 0.5f) + 0.5f), Unit((ny * 0.5f) + 0.5f), Unit((nz * 0.5f) + 0.5f)));
            }
        }

        return image;
    }

    /// <summary>The twigs' measured statistics, the species' targets, and the one-twig cells' coverage by block.</summary>
    public static IReadOnlyList<Metric> Metrics(TwigBundle twigs, in TwigRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(twigs);
        double leaves = 0, dropped = 0, coverage = 0, layers = 0, scale = 1;
        for (var cell = 0; cell < 3; cell++)
        {
            var twig = twigs.Twigs[cell];
            leaves += twig.Leaves;
            dropped += twig.Dropped;
            coverage += twig.Coverage;
            layers += twig.Layers;
            scale = Math.Min(scale, twig.Scale);
        }

        var dense = twigs.Twigs[3];
        var targets = recipe.Targets;
        var metrics = new List<Metric>
        {
            new("leaves", Math.Round(leaves / 3, 1)),
            new("dropped", Math.Round(dropped / 3, 1)),
            new("coverage", Math.Round(coverage / 3, 3)),
            new("dense-coverage", Math.Round(dense.Coverage, 3)),
            new("layers", Math.Round(layers / 3, 2)),
            new("dense-layers", Math.Round(dense.Layers, 2)),
            new("least-scale", Math.Round(scale, 3)),
            new("target.leaves.min", targets.Leaves.Min),
            new("target.leaves.max", targets.Leaves.Max),
            new("target.coverage.min", targets.Coverage.Min),
            new("target.coverage.max", targets.Coverage.Max),
            new("target.dense-coverage.min", targets.DenseCoverage.Min),
            new("target.dense-coverage.max", targets.DenseCoverage.Max),
        };

        // Each one-twig cell's 4 × 4 blocks, bottom row first, in twentieths as the tree mesher's footprint is.
        var (size, cellPx) = (twigs.Size, twigs.Size / 2);
        var block = cellPx / 4;
        for (var by = 0; by < 4; by++)
        {
            for (var bx = 0; bx < 4; bx++)
            {
                var sum = 0.0;
                for (var cell = 0; cell < 3; cell++)
                {
                    var (ox, oy) = ((cell % 2) * cellPx, (cell / 2) * cellPx);
                    for (var y = 0; y < block; y++)
                    {
                        for (var x = 0; x < block; x++)
                        {
                            var row = oy + ((3 - by) * block) + y;
                            sum += twigs.Albedo[((((row * size) + ox + (bx * block) + x)) * 4) + 3] >= 0.5f ? 1 : 0;
                        }
                    }
                }

                metrics.Add(new($"footprint.{by}{bx}", Math.Round(20 * sum / (3.0 * block * block), 1)));
            }
        }

        return metrics;
    }

    private static Rgba Over(float r, float g, float b, float alpha, byte under)
    {
        var a = Unit(alpha);
        return new Rgba(Blend(Srgb.FromLinear(Math.Clamp(r, 0f, 1f)), under, a), Blend(Srgb.FromLinear(Math.Clamp(g, 0f, 1f)), under, a), Blend(Srgb.FromLinear(Math.Clamp(b, 0f, 1f)), under, a));
    }

    private static byte Unit(float value) => (byte)((Math.Clamp(value, 0f, 1f) * 255f) + 0.5f);

    private static byte Blend(byte colour, byte under, byte alpha) => (byte)(((colour * alpha) + (under * (255 - alpha)) + 127) / 255);

    private sealed class Recipe(TwigFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var recipe = For(seed);
            var twigs = Generator.Generate(recipe, new GenContext(scratch));
            using var hash = new ContentHash();
            hash.Add(twigs.Size);
            foreach (var map in (float[][])[twigs.Albedo, twigs.Normal, twigs.Height, twigs.Occlusion, twigs.Roughness, twigs.Thickness, twigs.Transmittance])
            {
                hash.Add<float>(map);
            }

            return new PreviewOutput { Image = Picture(twigs), Hash = hash.Finish(), Metrics = Metrics(twigs, recipe) };
        }

        private TwigRecipe For(ulong seed)
        {
            var species = file.Species switch
            {
                "birch" => TwigSpecies.Birch(Seed.From(seed)),
                "conifer" => TwigSpecies.Conifer(Seed.From(seed)),
                _ => TwigSpecies.Broadleaf(Seed.From(seed)),
            };
            return species with { Size = file.Size };
        }
    }
}

// The adapter's own source-generated context, with the shared Recipe-file options.
[JsonSerializable(typeof(TwigFile))]
internal sealed partial class TwigFileJson : JsonSerializerContext
{
}
