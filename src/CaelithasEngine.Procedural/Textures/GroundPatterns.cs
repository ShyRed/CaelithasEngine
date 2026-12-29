using System.Buffers;
using System.Buffers.Binary;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>The input of <see cref="GroundPatternGenerator"/>.</summary>
/// <param name="Seed">Picks every noise and where each crown stands.</param>
/// <param name="Size">Texels along each side, a power of two from 64 to 4096.</param>
/// <param name="Metres">How much ground one tile covers, from 24 to 1,000 metres. What is on it keeps its size in metres.</param>
/// <param name="Crown">The width of a large tree's crown, in metres. The bushes between them are a third as wide.</param>
public readonly record struct GroundPatternRecipe(Seed Seed, int Size = 512, double Metres = 96, double Crown = 6) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Size);
        writer.Write(Metres);
        writer.Write(Crown);
    }
}

/// <summary>One tiling texture with what makes ground lively from some way off: where plants grow, how rock is weathered, its cracks, and crowns.</summary>
/// <remarks>
/// A terrain reads it on the ground of Surface Classes that ask for it, in place of noise worked out in each pixel. BC7 unorm, a value from 0 to 1 in each channel:
/// red is growth, evenly spread, so that ground with a share of plants has them where red is under that share, and where it thins out single bushes are left; green
/// is brightness, half of it as it is on average; blue is 1 in a crack; alpha is how high the crowns stand.
/// </remarks>
/// <param name="Metres">How much ground a tile covers.</param>
/// <param name="Texture">The texture with its mips.</param>
[VisualOutput]
public sealed record GroundPatterns(double Metres, CompressedTexture Texture)
{
    /// <summary>Stores these in the Asset Cache, for <see cref="GenerationScheduler.Add{TRecipe, TOutput}"/>.</summary>
    public static IOutputCodec<GroundPatterns> Codec { get; } = new GroundPatternsCodec();
}

/// <summary>Makes <see cref="GroundPatterns"/>: a background job of a second or two.</summary>
/// <example>
/// <code>
/// var patterns = scheduler.Add(new GroundPatternGenerator(), sink, GroundPatterns.Codec);
/// patterns.Request(new GroundPatternRecipe(Seed.From(42)), priority: 1, out var request);
/// </code>
/// </example>
[Deterministic]
public sealed class GroundPatternGenerator : Generator<GroundPatternRecipe, GroundPatterns>
{
    // How much weaker noise of half the width is: the fine frays the wide.
    private const float Frayed = 0.68f;

    /// <inheritdoc/>
    public override string Id => "ground-patterns";

    /// <inheritdoc/>
    public override int Version => 1_000 + Texenc.ExpectedVersion;

    /// <inheritdoc/>
    public override GroundPatterns Generate(in GroundPatternRecipe recipe, in GenContext context)
    {
        if (!(recipe.Size is >= 64 and <= 4096 && int.IsPow2(recipe.Size)))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Size, "Ground patterns are a power of two from 64 to 4096 texels along each side.");
        }

        if (!(recipe.Metres is >= 24 and <= 1_000))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Metres, "A tile of ground patterns covers 24 to 1,000 metres.");
        }

        if (!(recipe.Crown is >= 1 && recipe.Crown <= recipe.Metres / 4))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Crown, "A crown is from 1 metre to a quarter of the tile wide.");
        }

        var texels = recipe.Size * recipe.Size;
        var crowns = CrownsOf(recipe);
        context.ThrowIfCancelled();

        // Between blocks, large ones and small ones in them, as rock breaks along joints. None runs far, as a noise opens and closes them.
        var cracks = Cracks(recipe, "cracks", 12, 0.4f);
        context.ThrowIfCancelled();
        var small = Cracks(recipe, "small-cracks", 4, 0.22f);
        context.ThrowIfCancelled();
        for (var t = 0; t < texels; t++)
        {
            cracks[t] = Math.Max(cracks[t], 0.6f * small[t]);
        }

        // Growth is lowest where plants stand first: in patches, in cracks, and on each crown, so that what is left of a patch that thins out is whole bushes.
        var growth = Standard(Waves(recipe, "growth", 48, 1.5, Frayed));
        var tall = Standard((float[])crowns.Clone());
        for (var t = 0; t < texels; t++)
        {
            growth[t] -= (0.55f * tall[t]) + (0.5f * Math.Min(1, 2 * cracks[t]));
        }

        SpreadEvenly(growth);
        context.ThrowIfCancelled();
        var streaks = Standard(Waves(recipe, "streaks", 40, 0.6, 0.76f));
        var texture = new float[texels * 4];
        for (var t = 0; t < texels; t++)
        {
            var streak = 0.8f * streaks[t];
            texture[t * 4] = growth[t];
            texture[(t * 4) + 1] = 0.5f + (0.5f * streak / MathF.Sqrt(1 + (streak * streak)));
            texture[(t * 4) + 2] = cracks[t];
            texture[(t * 4) + 3] = crowns[t];
        }

        return new GroundPatterns(
            recipe.Metres, MaterialTextureGenerator.Encode(TextureKind.Data, Ktx2Format.Bc7Unorm, new MipLevel(recipe.Size, recipe.Size, texture), null, context));
    }

    // Noise with waves from some metres down to others, each half as long as the one before and so much weaker.
    private static float[] Waves(in GroundPatternRecipe recipe, string name, double from, double to, float weaker)
    {
        var sum = new float[recipe.Size * recipe.Size];
        var (seed, share) = (recipe.Seed.Derive(name), 1f);
        for (var wave = from; wave >= to * 0.99; wave /= 2, share *= weaker)
        {
            var cells = (uint)Math.Max(1, Math.Round(recipe.Metres / wave));
            var key = NoiseKey.From(seed.At((ulong)cells));
            var scale = cells / (float)recipe.Size;
            for (var t = 0; t < sum.Length; t++)
            {
                var point = new float3(((t % recipe.Size) + 0.5f) * scale, ((t / recipe.Size) + 0.5f) * scale, 0.5f);
                sum[t] += share * FloatNoise.Gradient(key, point, new uint3(cells, cells, 1), out _);
            }
        }

        return sum;
    }

    // 1 on the borders of blocks so many metres wide, down to 0 so many beside them. A border lies half way between the middles of two blocks.
    private static float[] Cracks(in GroundPatternRecipe recipe, string name, double block, float width)
    {
        var size = recipe.Size;
        var cells = (int)Math.Max(4, Math.Round(recipe.Metres / block));
        var seed = recipe.Seed.Derive(name);
        var middles = new double2[cells * cells];
        for (var k = 0; k < middles.Length; k++)
        {
            middles[k] = new double2(seed.At((ulong)k).At(0).ToUnitDouble(), seed.At((ulong)k).At(1).ToUnitDouble());
        }

        var metres = recipe.Metres / cells;
        var open = Standard(Waves(recipe, name + "-open", 20, 5, Frayed));
        var bent = Standard(Waves(recipe, name + "-bent", 6, 1.5, Frayed));
        for (var t = 0; t < open.Length; t++)
        {
            var bend = 0.05 * bent[t];
            var (x, y) = ((((t % size) + 0.5) * cells / size) + bend, (((t / size) + 0.5) * cells / size) - bend);
            var beside = BorderAt(middles, cells, x, y) * metres;
            open[t] = (float)Math.Clamp(1 - (beside / width), 0, 1) * Math.Clamp((open[t] - 0.1f) * 1.5f, 0, 1);
        }

        return open;
    }

    // How far a point is from the nearest border between two blocks, in cells.
    private static double BorderAt(double2[] middles, int cells, double x, double y)
    {
        var (column, row) = ((int)Math.Floor(x), (int)Math.Floor(y));
        var (own, least) = (default(double2), double.MaxValue);
        for (var k = 0; k < 9; k++)
        {
            var to = To((k % 3) - 1, (k / 3) - 1);
            var distance = (to.X * to.X) + (to.Y * to.Y);
            (own, least) = distance < least ? (to, distance) : (own, least);
        }

        var border = double.MaxValue;
        for (var k = 0; k < 25; k++)
        {
            var to = To((k % 5) - 2, (k / 5) - 2);
            var (apartX, apartY) = (to.X - own.X, to.Y - own.Y);
            var apart = Math.Sqrt((apartX * apartX) + (apartY * apartY));
            if (apart > 1e-9)
            {
                border = Math.Min(border, (((own.X + to.X) * apartX) + ((own.Y + to.Y) * apartY)) / (2 * apart));
            }
        }

        return border;

        double2 To(int across, int up)
        {
            var middle = middles[((((row + up) % cells) + cells) % cells * cells) + (((column + across) % cells) + cells) % cells];
            return new double2(column + across + middle.X - x, row + up + middle.Y - y);
        }
    }

    // Domes, large ones and bushes between them, over the tile's edges and back in on the other side.
    private static float[] CrownsOf(in GroundPatternRecipe recipe)
    {
        var (tall, low) = (new float[recipe.Size * recipe.Size], new float[recipe.Size * recipe.Size]);
        var area = recipe.Metres / recipe.Crown * (recipe.Metres / recipe.Crown);
        Stand(tall, recipe, recipe.Seed.Derive("trees"), (int)(area * 2.7), recipe.Crown * 0.33, recipe.Crown * 0.7);
        Stand(low, recipe, recipe.Seed.Derive("bushes"), (int)(area * 16.4), recipe.Crown * 0.12, recipe.Crown * 0.27);
        for (var t = 0; t < tall.Length; t++)
        {
            tall[t] = (0.62f * tall[t]) + (0.38f * low[t]);
        }

        return tall;

        static void Stand(float[] heights, in GroundPatternRecipe recipe, Seed seed, int count, double least, double most)
        {
            var (size, scale) = (recipe.Size, recipe.Size / recipe.Metres);
            for (var k = 0; k < count; k++)
            {
                var one = seed.At((ulong)k);
                var (x, y) = (one.At(0).ToUnitDouble() * size, one.At(1).ToUnitDouble() * size);
                var (radius, height) = ((least + (one.At(2).ToUnitDouble() * (most - least))) * scale, 0.75 + (one.At(3).ToUnitDouble() * 0.25));
                for (var j = (int)Math.Floor(y - radius); j <= y + radius; j++)
                {
                    for (var i = (int)Math.Floor(x - radius); i <= x + radius; i++)
                    {
                        var (dx, dy) = ((i + 0.5 - x) / radius, (j + 0.5 - y) / radius);
                        var under = 1 - (dx * dx) - (dy * dy);
                        if (under > 0)
                        {
                            ref var there = ref heights[((j & (size - 1)) * size) + (i & (size - 1))];
                            there = Math.Max(there, (float)(height * Math.Sqrt(under)));
                        }
                    }
                }
            }
        }
    }

    // Around 0, and one on average away from it.
    private static float[] Standard(float[] values)
    {
        var (sum, squares) = (0.0, 0.0);
        foreach (var value in values)
        {
            (sum, squares) = (sum + value, squares + ((double)value * value));
        }

        var mean = sum / values.Length;
        var spread = Math.Sqrt(Math.Max(1e-12, (squares / values.Length) - (mean * mean)));
        for (var t = 0; t < values.Length; t++)
        {
            values[t] = (float)((values[t] - mean) / spread);
        }

        return values;
    }

    // As many texels at each value from 0 to 1 as at any other, in the same order.
    private static void SpreadEvenly(float[] values)
    {
        const int Steps = 1 << 14;
        var (least, most) = (float.MaxValue, float.MinValue);
        foreach (var value in values)
        {
            (least, most) = (Math.Min(least, value), Math.Max(most, value));
        }

        var counts = new int[Steps + 1];
        var scale = (Steps - 1) / Math.Max(1e-6f, most - least);
        foreach (var value in values)
        {
            counts[(int)((value - least) * scale) + 1]++;
        }

        for (var step = 1; step <= Steps; step++)
        {
            counts[step] += counts[step - 1];
        }

        for (var t = 0; t < values.Length; t++)
        {
            values[t] = counts[(int)((values[t] - least) * scale)] / (float)values.Length;
        }
    }
}

/// <summary><see cref="GroundPatterns"/> as bytes.</summary>
internal sealed class GroundPatternsCodec : IOutputCodec<GroundPatterns>
{
    public void Write(GroundPatterns output, IBufferWriter<byte> writer)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(writer.GetSpan(8), output.Metres);
        writer.Advance(8);
        MaterialTexturesCodec.WriteTexture(writer, output.Texture);
    }

    public GroundPatterns Read(ReadOnlySpan<byte> bytes)
    {
        var metres = BinaryPrimitives.ReadDoubleLittleEndian(bytes);
        bytes = bytes[8..];
        return new GroundPatterns(metres, MaterialTexturesCodec.ReadTexture(ref bytes));
    }
}
