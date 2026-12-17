using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Bark;

/// <summary>
/// A scalar field over one bark tile, repeating across its edges: fBm drawn on a grid, read back bilinearly. Coarse
/// fields are drawn at a grid of their own and read at any size, so the pattern is the same at every map size.
/// </summary>
[Deterministic]
internal sealed class BarkField
{
    private readonly float[] _values;

    private BarkField(int size, float[] values)
    {
        Size = size;
        _values = values;
    }

    /// <summary>Texels along each side of the field's own grid.</summary>
    public int Size { get; }

    /// <summary>The field's values, row by row from the top, 0 to 1.</summary>
    public ReadOnlySpan<float> Values => _values;

    /// <summary>
    /// fBm over the tile on a grid of <paramref name="size"/>²: the first octave has <paramref name="across"/> lattice
    /// cells across the tile and <paramref name="down"/> down it, each octave twice the last; values 0 to 1, 0.5 the mean.
    /// <paramref name="ridged"/> sums <c>1 − |noise|</c> per octave instead, for creases along the noise's zeros. Octaves
    /// finer than the grid can hold (over half its texels in cells) are left out, so a small grid shows less detail of
    /// the same pattern instead of aliasing it.
    /// </summary>
    public static BarkField Noise(Seed seed, int size, int across, int down, int octaves, bool ridged = false)
    {
        var values = new float[size * size];
        var sum = 0.0;
        for (var k = 0; k < octaves; k++)
        {
            if (k > 0 && (((long)Math.Max(across, down) << k) > size / 2))
            {
                break;
            }

            var octave = seed.At((ulong)k);
            var key = NoiseKey.From(octave);
            var cellsAcross = (uint)across << k;
            var cellsDown = (uint)down << k;
            var period = new uint3(cellsAcross, cellsDown, 1);
            var offset = new double3(octave.At(1).ToUnitDouble(), octave.At(2).ToUnitDouble(), octave.At(3).ToUnitDouble());
            var amplitude = 1.0 / (1L << k);
            sum += amplitude;
            for (var y = 0; y < size; y++)
            {
                var py = ((y + 0.5) / size * cellsDown) + offset.Y;
                for (var x = 0; x < size; x++)
                {
                    var n = GradientNoise.Sample(key, new double3(((x + 0.5) / size * cellsAcross) + offset.X, py, offset.Z), period, out _);
                    ref var value = ref values[(y * size) + x];
                    value = (float)(value + (amplitude * (ridged ? 1 - Math.Abs(n) : n)));
                }
            }
        }

        for (var i = 0; i < values.Length; i++)
        {
            var v = ridged ? values[i] / sum : 0.5 + (0.5 * values[i] / sum);
            values[i] = (float)Math.Clamp(v, 0, 1);
        }

        return new BarkField(size, values);
    }

    /// <summary>
    /// Lichen colonies on a grid of <paramref name="size"/>²: at most one a cell of a jittered grid of
    /// <paramref name="cells"/> × <paramref name="cells"/>, most small and a few large (0.22 to 0.9 cells across), each
    /// outline pushed into lobes by a displacement field and frayed by a finer one, so neighbours merge into blotches.
    /// A value is 0.5 plus half of one minus the distance to the nearest colony's centre over its radius, at least 0:
    /// 1 at a centre, 0.5 on an edge, falling outside. <c>Kind</c> is that colony's own value, 0 to 1, for its tint and
    /// density, carried out past its edge so a soft edge keeps its colour.
    /// </summary>
    public static (BarkField Cover, BarkField Kind) Colonies(Seed seed, int size, int cells)
    {
        var values = new float[size * size];
        var kinds = new float[size * size];
        var lobeX = Noise(seed.At(0), size, 2 * cells, 2 * cells, 2);
        var lobeY = Noise(seed.At(1), size, 2 * cells, 2 * cells, 2);
        var fray = Noise(seed.At(2), size, 8 * cells, 8 * cells, 2);
        var x0 = new double[cells * cells];
        var y0 = new double[cells * cells];
        var radius = new double[cells * cells];
        var kind = new double[cells * cells];
        for (var c = 0; c < cells * cells; c++)
        {
            var s = seed.At((ulong)c + 3);
            x0[c] = ((c % cells) + s.At(0).ToUnitDouble()) / cells;
            y0[c] = ((c / cells) + s.At(1).ToUnitDouble()) / cells;
            var q = s.At(2).ToUnitDouble();
            radius[c] = s.At(3).ToUnitDouble() < 0.55 ? (0.22 + (0.68 * q * q * q)) * 0.5 / cells : 0;
            kind[c] = s.At(4).ToUnitDouble();
        }

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var t = (y * size) + x;

                // Lobes: the point is displaced by up to about a fifth of a cell before measuring.
                var u = ((x + 0.5) / size) + ((lobeX.Values[t] - 0.5) * 0.6 / cells);
                var v = ((y + 0.5) / size) + ((lobeY.Values[t] - 0.5) * 0.6 / cells);
                var cx = (int)Math.Floor(u * cells);
                var cy = (int)Math.Floor(v * cells);
                var frayed = 1 + (0.6 * (fray.Values[t] - 0.5));
                var best = double.NegativeInfinity;
                var which = 0.5;
                for (var j = -2; j <= 2; j++)
                {
                    for (var i = -2; i <= 2; i++)
                    {
                        var c = (Wrap(cy + j, cells) * cells) + Wrap(cx + i, cells);
                        if (radius[c] <= 0)
                        {
                            continue;
                        }

                        // The colony's centre in this cell's copy of the tile, so colonies wrap across the edges.
                        var dx = u - (x0[c] + Math.Floor((double)(cx + i) / cells));
                        var dy = v - (y0[c] + Math.Floor((double)(cy + j) / cells));
                        var d = Math.Sqrt((dx * dx) + (dy * dy)) / (radius[c] * frayed);
                        if (1 - d > best)
                        {
                            best = 1 - d;
                            which = kind[c];
                        }
                    }
                }

                values[t] = (float)(0.5 + (0.5 * Math.Max(best, -1)));
                kinds[t] = (float)which;
            }
        }

        return (new BarkField(size, values), new BarkField(size, kinds));
    }

    /// <summary>The value at tile coordinates (<paramref name="u"/>, <paramref name="v"/>), 0 to 1 across and down, wrapped.</summary>
    public float At(double u, double v)
    {
        var size = Size;
        var fx = (u * size) - 0.5;
        var fy = (v * size) - 0.5;
        var x0 = Math.Floor(fx);
        var y0 = Math.Floor(fy);
        var tx = fx - x0;
        var ty = fy - y0;
        var ix = Wrap((int)x0, size);
        var iy = Wrap((int)y0, size);
        var ix1 = ix + 1 == size ? 0 : ix + 1;
        var iy1 = iy + 1 == size ? 0 : iy + 1;
        var a = _values[(iy * size) + ix] + ((_values[(iy * size) + ix1] - _values[(iy * size) + ix]) * tx);
        var b = _values[(iy1 * size) + ix] + ((_values[(iy1 * size) + ix1] - _values[(iy1 * size) + ix]) * tx);
        return (float)(a + ((b - a) * ty));
    }

    /// <summary>The value below which <paramref name="share"/> of <paramref name="values"/> lie, to within 1/1024 of their range 0 to 1.</summary>
    public static float Quantile(ReadOnlySpan<float> values, double share)
    {
        const int bins = 1024;
        Span<int> counts = stackalloc int[bins];
        counts.Clear();
        foreach (var value in values)
        {
            counts[Math.Clamp((int)(value * bins), 0, bins - 1)]++;
        }

        var target = share * values.Length;
        var seen = 0.0;
        for (var b = 0; b < bins; b++)
        {
            if (seen + counts[b] >= target)
            {
                var within = counts[b] == 0 ? 0 : (target - seen) / counts[b];
                return (float)((b + within) / bins);
            }

            seen += counts[b];
        }

        return 1;
    }

    /// <summary>0 below <paramref name="edge0"/>, 1 above <paramref name="edge1"/>, a smooth Hermite step between.</summary>
    public static double Smooth(double edge0, double edge1, double x)
    {
        if (edge1 <= edge0)
        {
            return x < edge0 ? 0 : 1;
        }

        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - (2 * t));
    }

    /// <summary><paramref name="i"/> wrapped into 0 to <paramref name="n"/> − 1.</summary>
    public static int Wrap(int i, int n)
    {
        var r = i % n;
        return r < 0 ? r + n : r;
    }
}
