using System.Buffers.Binary;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Rendering.Views;

// An Impostor's two atlases as BC7 levels, level 0 first: sRGB albedo with coverage, and the normal with depth.
internal sealed record ImpostorAtlasLevels(int Side, byte[][] Albedo, byte[][] NormalDepth);

// The bake's CPU half (docs/design/impostors.md): from the resolved atlas the GPU wrote, the dilation, the mips with
// coverage kept, and the BC7 encoding; and the Asset Cache entry that keeps the result. A pure function of its input
// bytes: the same atlas finishes to the same bytes on any machine, so a bake is as deterministic as the GPU's raster.
// It runs on a worker thread, once per species and cache.
internal static class ImpostorAtlas
{
    // Bump whenever the finished bytes or the GPU half's output change: the cache key carries it.
    public const int Version = 3;

    // The coverage a pixel must reach to draw (impostor.slang's threshold).
    public const float Threshold = 0.5f;

    private const uint Magic = 0x41494543; // "CEIA"
    private static readonly float[] SrgbToLinear = BuildSrgbTable();

    // The resolved atlas (RGBA8 rows: sRGB albedo with linear coverage; normal and depth as unorm) to RGBA8 levels, level
    // 0 first. Empty texels take the nearest covered texel of their own frame (jump flooding), so filtering and mips never
    // pull in black; their coverage stays 0. Each level's coverage is scaled so the share of texels that pass the
    // threshold is level 0's (Castaño 2010). options: where its loops over rows run, the thread pool when null; the bytes
    // never depend on it.
    public static (byte[][] Albedo, byte[][] NormalDepth) FinishRgba(byte[] albedo, byte[] normalDepth, int side, int cell, int views, ParallelOptions? options = null)
    {
        options ??= new ParallelOptions();
        var texels = side * side;
        var colour = new float[texels * 4];
        var normal = new float[texels * 4];
        Parallel.For(0, side, options, y =>
        {
            for (var x = 0; x < side; x++)
            {
                var i = ((y * side) + x) * 4;
                colour[i] = SrgbToLinear[albedo[i]];
                colour[i + 1] = SrgbToLinear[albedo[i + 1]];
                colour[i + 2] = SrgbToLinear[albedo[i + 2]];
                colour[i + 3] = albedo[i + 3] / 255f;
                normal[i] = (normalDepth[i] / 127.5f) - 1;
                normal[i + 1] = (normalDepth[i + 1] / 127.5f) - 1;
                normal[i + 2] = (normalDepth[i + 2] / 127.5f) - 1;
                normal[i + 3] = normalDepth[i + 3] / 255f;
            }
        });

        Dilate(colour, normal, side, cell, views, options);
        var target = Passing(colour, 1f);
        var albedoLevels = new List<byte[]>();
        var normalLevels = new List<byte[]>();
        var size = side;
        while (true)
        {
            var scale = size == side ? 1f : CoverageScale(colour, target, texels);
            albedoLevels.Add(EncodeAlbedo(colour, size, scale, options));
            normalLevels.Add(EncodeNormal(normal, size, options));
            if (size == 1)
            {
                break;
            }

            (colour, normal) = Halve(colour, normal, size, options);
            size /= 2;
        }

        return ([.. albedoLevels], [.. normalLevels]);
    }

    // The RGBA8 levels as BC7, sRGB albedo and unorm normal and depth.
    public static ImpostorAtlasLevels Encode(int side, byte[][] albedo, byte[][] normalDepth, ParallelOptions? options = null)
    {
        options ??= new ParallelOptions();
        var a = new byte[albedo.Length][];
        var n = new byte[normalDepth.Length][];
        for (var level = 0; level < albedo.Length; level++)
        {
            var size = Math.Max(1, side >> level);
            a[level] = BlockEncoder.Encode(Ktx2Format.Bc7Srgb, size, size, albedo[level], options);
            n[level] = BlockEncoder.Encode(Ktx2Format.Bc7Unorm, size, size, normalDepth[level], options);
        }

        return new ImpostorAtlasLevels(side, a, n);
    }

    // The Asset Cache entry: a header, then each atlas's levels, each with its length.
    public static byte[] Write(ImpostorAtlasLevels atlas)
    {
        var bytes = 16L;
        foreach (var level in atlas.Albedo.Concat(atlas.NormalDepth))
        {
            bytes += 4 + level.Length;
        }

        var output = new byte[bytes];
        var span = output.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, Magic);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], Version);
        BinaryPrimitives.WriteInt32LittleEndian(span[8..], atlas.Side);
        BinaryPrimitives.WriteInt32LittleEndian(span[12..], atlas.Albedo.Length);
        var at = 16;
        foreach (var level in atlas.Albedo.Concat(atlas.NormalDepth))
        {
            BinaryPrimitives.WriteInt32LittleEndian(span[at..], level.Length);
            level.CopyTo(span[(at + 4)..]);
            at += 4 + level.Length;
        }

        return output;
    }

    // Reads an entry back; false for one that is cut short or does not hold an atlas of this side, so it is baked again.
    public static bool TryRead(ReadOnlySpan<byte> entry, int side, out ImpostorAtlasLevels atlas)
    {
        atlas = null!;
        var levels = System.Numerics.BitOperations.Log2((uint)side) + 1;
        if (entry.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian(entry) != Magic
            || BinaryPrimitives.ReadInt32LittleEndian(entry[4..]) != Version || BinaryPrimitives.ReadInt32LittleEndian(entry[8..]) != side
            || BinaryPrimitives.ReadInt32LittleEndian(entry[12..]) != levels)
        {
            return false;
        }

        var albedo = new byte[levels][];
        var normal = new byte[levels][];
        var at = 16;
        for (var i = 0; i < levels * 2; i++)
        {
            var size = Math.Max(1, side >> (i % levels));
            var expected = ((size + 3) / 4) * ((size + 3) / 4) * 16;
            if (entry.Length - at < 4 + expected || BinaryPrimitives.ReadInt32LittleEndian(entry[at..]) != expected)
            {
                return false;
            }

            var level = entry.Slice(at + 4, expected).ToArray();
            if (i < levels)
            {
                albedo[i] = level;
            }
            else
            {
                normal[i - levels] = level;
            }

            at += 4 + expected;
        }

        atlas = new ImpostorAtlasLevels(side, albedo, normal);
        return at == entry.Length;
    }

    // Jump flooding (Rong and Tan 2006): each texel ends up naming the nearest covered texel of its own frame, found in
    // passes of halving step, plus one more of step 1. Texels of the border, outside every frame, take any. A frame
    // that covers nothing takes the mean of every covered texel. A seed is its texel's place packed as y << 16 | x, which
    // orders seeds as their rows do.
    private static void Dilate(float[] colour, float[] normal, int side, int cell, int views, ParallelOptions options)
    {
        var texels = side * side;
        var seeds = new int[texels];
        var next = new int[texels];
        Parallel.For(0, side, options, y =>
        {
            for (var x = 0; x < side; x++)
            {
                var i = (y * side) + x;
                seeds[i] = colour[(i * 4) + 3] > 0 ? (y << 16) | x : -1;
            }
        });

        // The frame column or row each texel column or row belongs to, -1 in the border.
        var frames = new int[side];
        for (var i = 0; i < side; i++)
        {
            frames[i] = i / cell < views ? i / cell : -1;
        }

        for (var step = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)side) / 2; step >= 1; step /= 2)
        {
            Flood(seeds, next, frames, side, step, options);
            (seeds, next) = (next, seeds);
        }

        Flood(seeds, next, frames, side, 1, options);
        seeds = next;

        // The mean of every covered texel, for frames that cover nothing.
        double r = 0, g = 0, b = 0, nx2 = 0, ny2 = 0, nz2 = 0, d = 0;
        var covered = 0;
        for (var i = 0; i < texels; i++)
        {
            if (colour[(i * 4) + 3] > 0)
            {
                r += colour[i * 4];
                g += colour[(i * 4) + 1];
                b += colour[(i * 4) + 2];
                nx2 += normal[i * 4];
                ny2 += normal[(i * 4) + 1];
                nz2 += normal[(i * 4) + 2];
                d += normal[(i * 4) + 3];
                covered++;
            }
        }

        var mean = covered == 0 ? 0 : 1.0 / covered;
        var meanNormal = Normalise((float)(nx2 * mean), (float)(ny2 * mean) + 1e-6f, (float)(nz2 * mean));
        Parallel.For(0, side, options, y =>
        {
            for (var x = 0; x < side; x++)
            {
                var i = (y * side) + x;
                if (colour[(i * 4) + 3] > 0)
                {
                    continue;
                }

                var seed = seeds[i];
                if (seed >= 0)
                {
                    seed = ((seed >> 16) * side) + (seed & 0xFFFF);
                    colour.AsSpan(seed * 4, 3).CopyTo(colour.AsSpan(i * 4, 3));
                    normal.AsSpan(seed * 4, 4).CopyTo(normal.AsSpan(i * 4, 4));
                }
                else
                {
                    colour[i * 4] = (float)(r * mean);
                    colour[(i * 4) + 1] = (float)(g * mean);
                    colour[(i * 4) + 2] = (float)(b * mean);
                    (normal[i * 4], normal[(i * 4) + 1], normal[(i * 4) + 2]) = meanNormal;
                    normal[(i * 4) + 3] = covered == 0 ? 0.5f : (float)(d * mean);
                }
            }
        });
    }

    // One pass of the jump flooding: each texel takes the nearest of its own seed and those of the eight texels a step
    // away, the first in row order when two are as near. Only a covered texel holds itself as its seed, and nothing is
    // nearer. A texel inside a frame only ever holds a seed of that frame, so of a neighbour in another frame nothing is
    // read; one in the border may hold a seed of any frame, and is asked for it.
    private static void Flood(int[] seeds, int[] next, int[] frames, int side, int step, ParallelOptions options) =>
        Parallel.For(0, side, options, y =>
        {
            var row = frames[y];
            for (var x = 0; x < side; x++)
            {
                var i = (y * side) + x;
                var best = seeds[i];
                if (best == ((y << 16) | x))
                {
                    next[i] = best;
                    continue;
                }

                var column = frames[x];
                var framed = row >= 0 && column >= 0;
                var bestDistance = best < 0 ? int.MaxValue : Distance2(best, x, y);
                for (var ny = y - step; ny <= y + step; ny += step)
                {
                    if ((uint)ny >= (uint)side)
                    {
                        continue;
                    }

                    for (var nx = x - step; nx <= x + step; nx += step)
                    {
                        if ((uint)nx >= (uint)side)
                        {
                            continue;
                        }

                        var border = frames[ny] < 0 || frames[nx] < 0;
                        if (framed && !border && (frames[ny] != row || frames[nx] != column))
                        {
                            continue;
                        }

                        var seed = seeds[(ny * side) + nx];
                        if (seed < 0 || (framed && border && (frames[seed >> 16] != row || frames[seed & 0xFFFF] != column)))
                        {
                            continue;
                        }

                        var distance = Distance2(seed, x, y);
                        if (distance < bestDistance || (distance == bestDistance && seed < best))
                        {
                            best = seed;
                            bestDistance = distance;
                        }
                    }
                }

                next[i] = best;
            }
        });

    // At most 2 x 8191 squared, as an atlas has at most 8192 texels a side.
    private static int Distance2(int seed, int x, int y)
    {
        var dx = (seed & 0xFFFF) - x;
        var dy = (seed >> 16) - y;
        return (dx * dx) + (dy * dy);
    }

    // The next level: the mean of each 2 x 2, the normal renormalised.
    private static (float[] Colour, float[] Normal) Halve(float[] colour, float[] normal, int size, ParallelOptions options)
    {
        var half = size / 2;
        var c = new float[half * half * 4];
        var n = new float[half * half * 4];
        Parallel.For(0, half, options, y =>
        {
            for (var x = 0; x < half; x++)
            {
                var o = ((y * half) + x) * 4;
                for (var k = 0; k < 4; k++)
                {
                    var i00 = ((((y * 2) * size) + (x * 2)) * 4) + k;
                    var i01 = i00 + 4;
                    var i10 = i00 + (size * 4);
                    var i11 = i10 + 4;
                    c[o + k] = (colour[i00] + colour[i01] + colour[i10] + colour[i11]) * 0.25f;
                    n[o + k] = (normal[i00] + normal[i01] + normal[i10] + normal[i11]) * 0.25f;
                }

                (n[o], n[o + 1], n[o + 2]) = Normalise(n[o], n[o + 1] + 1e-6f, n[o + 2]);
            }
        });
        return (c, n);
    }

    // The share of texels whose scaled coverage passes the threshold, as a count.
    private static long Passing(float[] colour, float scale)
    {
        long count = 0;
        for (var i = 3; i < colour.Length; i += 4)
        {
            if (colour[i] * scale >= Threshold)
            {
                count++;
            }
        }

        return count;
    }

    // Castaño's scale: bisection for the factor that lets the same share of a level's texels pass as of level 0's,
    // compared in whole counts.
    private static float CoverageScale(float[] colour, long passing, long texels)
    {
        long levelTexels = colour.Length / 4;
        var lo = 0.25f;
        var hi = 8f;
        for (var iteration = 0; iteration < 24; iteration++)
        {
            var mid = (lo + hi) * 0.5f;
            if (Passing(colour, mid) * texels < passing * levelTexels)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return (lo + hi) * 0.5f;
    }

    private static byte[] EncodeAlbedo(float[] colour, int size, float scale, ParallelOptions options)
    {
        var output = new byte[colour.Length];
        Parallel.For(0, size, options, y =>
        {
            for (var i = y * size * 4; i < (y + 1) * size * 4; i += 4)
            {
                output[i] = ToByte(LinearToSrgb(colour[i]));
                output[i + 1] = ToByte(LinearToSrgb(colour[i + 1]));
                output[i + 2] = ToByte(LinearToSrgb(colour[i + 2]));
                output[i + 3] = ToByte(colour[i + 3] * scale);
            }
        });

        return output;
    }

    private static byte[] EncodeNormal(float[] normal, int size, ParallelOptions options)
    {
        var output = new byte[normal.Length];
        Parallel.For(0, size, options, y =>
        {
            for (var i = y * size * 4; i < (y + 1) * size * 4; i += 4)
            {
                output[i] = ToByte((normal[i] * 0.5f) + 0.5f);
                output[i + 1] = ToByte((normal[i + 1] * 0.5f) + 0.5f);
                output[i + 2] = ToByte((normal[i + 2] * 0.5f) + 0.5f);
                output[i + 3] = ToByte(normal[i + 3]);
            }
        });

        return output;
    }

    private static (float X, float Y, float Z) Normalise(float x, float y, float z)
    {
        var length = MathF.Sqrt((x * x) + (y * y) + (z * z));
        return length > 0 ? (x / length, y / length, z / length) : (0, 1, 0);
    }

    private static byte ToByte(float v) => (byte)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);

    private static float LinearToSrgb(float c) => c <= 0.0031308f ? c * 12.92f : (1.055f * MathF.Pow(c, 1 / 2.4f)) - 0.055f;

    private static float[] BuildSrgbTable()
    {
        var table = new float[256];
        for (var i = 0; i < 256; i++)
        {
            var c = i / 255f;
            table[i] = c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        return table;
    }
}
