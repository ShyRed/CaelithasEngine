using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The noise of hills and gullies: eight sizes at one place at once, and stripes that run down a slope.</summary>
/// <remarks>Arithmetic only and never fused, so every machine gets the same bits. Places are in metres from the body's middle.</remarks>
[Deterministic]
internal static class HillNoise
{
    /// <summary>The sizes <see cref="Eight"/> gives, in metres.</summary>
    public const double Size0 = 2_600, Size1 = 1_100, Size2 = 700, Size3 = 310, Size4 = 118, Size5 = 57, Size6 = 27, Size7 = 13;

    // Gradients are of unit length at most, so values are made a little louder.
    private const float Loud = 1.15f;

    // Stripes lie in cells a little wider than they are.
    private const double CellWidths = 1.15;

    private static readonly Vector512<double> PerSize = Vector512.Create(1 / Size0, 1 / Size1, 1 / Size2, 1 / Size3, 1 / Size4, 1 / Size5, 1 / Size6, 1 / Size7);
    private static readonly Vector256<uint> Own = Vector256.Create(0x1234567u, 0x7654321u, 0x3C6EF372u, 0xDAA66D2Bu, 0x78DDE6E4u, 0x1715609Du, 0xB54CDA56u, 0x5384540Fu);
    private static readonly Vector256<float> IsX = Vector256.Create(0f, 1, 0, 1, 0, 1, 0, 1);
    private static readonly Vector256<float> IsY = Vector256.Create(0f, 0, 1, 1, 0, 0, 1, 1);
    private static readonly Vector256<float> IsZ = Vector256.Create(0f, 0, 0, 0, 1, 1, 1, 1);
    private static readonly Vector256<uint> NextX = Vector256.Create(0u, 1, 0, 1, 0, 1, 0, 1);
    private static readonly Vector256<uint> NextY = Vector256.Create(0u, 0, 1, 1, 0, 0, 1, 1);
    private static readonly Vector256<uint> NextZ = Vector256.Create(0u, 0, 0, 0, 1, 1, 1, 1);

    /// <summary>Gradient noise of eight sizes at one place.</summary>
    /// <param name="place">Metres from the body's middle.</param>
    /// <param name="key">The body's own.</param>
    /// <param name="slopes">How the first two rise, per metre.</param>
    [HotPath]
    public static Vector256<float> Eight(double3 place, uint key, out (double3 First, double3 Second) slopes) => EightOf(place, PerSize, Size0, Size1, key, out slopes);

    /// <summary>The same in eight other sizes.</summary>
    /// <param name="place">Metres from the body's middle.</param>
    /// <param name="perSize">One over each size.</param>
    /// <param name="size0">The first size.</param>
    /// <param name="size1">The second.</param>
    /// <param name="key">The body's own.</param>
    /// <param name="slopes">How the first two rise, per metre.</param>
    [HotPath]
    public static Vector256<float> EightOf(double3 place, Vector512<double> perSize, double size0, double size1, uint key, out (double3 First, double3 Second) slopes)
    {
        var (x, y, z) = (perSize * place.X, perSize * place.Y, perSize * place.Z);
        var (fx, fy, fz) = (Vector512.Floor(x), Vector512.Floor(y), Vector512.Floor(z));
        var (dx, dy, dz) = (SpaceBending.Single(x - fx), SpaceBending.Single(y - fy), SpaceBending.Single(z - fz));
        var (cx, cy, cz) = (Cell(fx), Cell(fy), Cell(fz));
        var own = Own ^ Vector256.Create(key);
        var (kx0, kx1) = ((cx * 0x9E3779B1u) ^ own, ((cx + Vector256<uint>.One) * 0x9E3779B1u) ^ own);
        var (ky0, ky1) = (cy * 0x85EBCA77u, (cy + Vector256<uint>.One) * 0x85EBCA77u);
        var (kz0, kz1) = (cz * 0xC2B2AE3Du, (cz + Vector256<uint>.One) * 0xC2B2AE3Du);
        var one = Vector256<float>.One;
        var (u, v, w) = (Fade(dx), Fade(dy), Fade(dz));
        var (du, dv, dw) = (FadeSlope(dx), FadeSlope(dy), FadeSlope(dz));
        var (sum, gx, gy, gz) = (Vector256<float>.Zero, Vector256<float>.Zero, Vector256<float>.Zero, Vector256<float>.Zero);
        for (var corner = 0; corner < 8; corner++)
        {
            var (isX, isY, isZ) = ((corner & 1) != 0, (corner & 2) != 0, (corner & 4) != 0);
            var (ox, oy, oz) = (isX ? dx - one : dx, isY ? dy - one : dy, isZ ? dz - one : dz);
            var (wx, wy, wz) = (isX ? u : one - u, isY ? v : one - v, isZ ? w : one - w);
            var (ex, ey, ez) = (isX ? du : -du, isY ? dv : -dv, isZ ? dw : -dw);
            var hash = Mix((isX ? kx1 : kx0) ^ (isY ? ky1 : ky0) ^ (isZ ? kz1 : kz0));
            var (ax, ay, az) = (Axis(hash), Axis(hash >>> 10), Axis(hash >>> 20));
            var value = (ax * ox) + (ay * oy) + (az * oz);
            var weight = wx * wy * wz;
            sum += weight * value;
            gx += (weight * ax) + (ex * wy * wz * value);
            gy += (weight * ay) + (wx * ey * wz * value);
            gz += (weight * az) + (wx * wy * ez * value);
        }

        slopes = (new double3(gx[0], gy[0], gz[0]) * (Loud / size0), new double3(gx[1], gy[1], gz[1]) * (Loud / size1));
        return sum * Loud;
    }

    /// <summary>Stripes along a slope: 1 on their ridges, −1 in their gullies, and their phase changes from cell to cell, so they fork.</summary>
    /// <param name="place">Metres from the body's middle.</param>
    /// <param name="across">The unit direction across the slope.</param>
    /// <param name="width">From one gully to the next, in metres.</param>
    /// <param name="kind">Another one gives other stripes.</param>
    /// <param name="key">The body's own.</param>
    /// <param name="rise">How they rise, per metre.</param>
    [HotPath]
    public static double Stripes(double3 place, double3 across, double width, uint kind, uint key, out double3 rise) =>
        Stripes(place, across, width, kind, key, isEven: false, out rise);

    /// <summary>The same, but for <paramref name="isEven"/> they don't change where the slope turns right round, so they go on over a crest.</summary>
    [HotPath]
    public static double Stripes(double3 place, double3 across, double width, uint kind, uint key, bool isEven, out double3 rise)
    {
        var p = place * (1 / (width * CellWidths));
        var (fx, fy, fz) = (Math.Floor(p.X), Math.Floor(p.Y), Math.Floor(p.Z));
        var (ux, uy, uz) = ((float)(p.X - fx), (float)(p.Y - fy), (float)(p.Z - fz));
        var one = Vector256<float>.One;
        var (sx, sy, sz) = (IsX + IsX - one, IsY + IsY - one, IsZ + IsZ - one);
        var (wx, wy, wz) = (one - IsX + (sx * Fade(ux)), one - IsY + (sy * Fade(uy)), one - IsZ + (sz * Fade(uz)));
        var hash = ((Vector256.Create((uint)(int)fx) + NextX) * 0x9E3779B1u)
            ^ ((Vector256.Create((uint)(int)fy) + NextY) * 0x85EBCA77u)
            ^ ((Vector256.Create((uint)(int)fz) + NextZ) * 0xC2B2AE3Du)
            ^ Vector256.Create((kind * 0x27D4EB2Fu) ^ key);
        hash = Mix(hash);

        // Each corner's own wave, by how far across the slope one stands from it. In turns.
        var (dx, dy, dz) = (Vector256.Create(ux) - IsX, Vector256.Create(uy) - IsY, Vector256.Create(uz) - IsZ);
        if (isEven)
        {
            // From a place of its own near by, where it has a ridge: so it is the same from both sides.
            var half = Vector256.Create(0.5f);
            (dx, dy, dz) = (dx - (half * Axis(hash)), dy - (half * Axis(hash >>> 10)), dz - (half * Axis(hash >>> 20)));
        }

        var turns = ((dx * (float)across.X) + (dy * (float)across.Y) + (dz * (float)across.Z)) * (float)CellWidths;
        if (!isEven)
        {
            turns += ((hash >>> 9) | Vector256.Create(0x3F800000u)).AsSingle() - one;
        }

        turns -= Vector256.Floor(turns + Vector256.Create(0.5f));
        var part = Vector256.Abs(turns);
        var quarter = Vector256.Create(0.25f);
        var cosine = Wave(quarter - part);
        var sine = Vector256.CopySign(Wave(quarter - Vector256.Abs(part - quarter)), turns);

        var weight = wx * wy * wz;
        var (px, py, pz) = (sx * FadeSlope(ux) * wy * wz, sy * FadeSlope(uy) * wx * wz, sz * FadeSlope(uz) * wx * wy);
        var all = Sums(weight * cosine, weight * sine, px * cosine, py * cosine, pz * cosine, px * sine, py * sine, pz * sine);
        double c = all[0], s = all[1];
        var scale = 1.08 / Math.Sqrt((c * c) + (s * s) + 0.16);

        // How it rises: along the stripes' own way, and by the blend from corner to corner.
        var perCell = 1 / (width * CellWidths);
        var perTurn = 2 * Math.PI / width;
        var ofCosine = (new double3(all[2], all[3], all[4]) * perCell) - (across * (perTurn * s));
        var ofSine = (new double3(all[5], all[6], all[7]) * perCell) + (across * (perTurn * c));
        rise = (ofCosine * scale) - (((ofCosine * c) + (ofSine * s)) * (scale * scale * scale * c / (1.08 * 1.08)));
        return c * scale;
    }

    /// <summary>The sine of so many turns, −1/4 to 1/4, to five digits.</summary>
    public static Vector256<float> Wave(Vector256<float> turns)
    {
        var square = turns * turns;
        return turns * (Vector256.Create(6.2831853f) + (square * (Vector256.Create(-41.341702f) + (square * (Vector256.Create(81.60223f) + (square * (Vector256.Create(-76.5759f) + (square * Vector256.Create(39.71f)))))))));
    }

    /// <summary>The sums of eight vectors' lanes: by pairs, then fours, then all, whatever the machine.</summary>
    [HotPath]
    public static Vector256<float> Sums(
        Vector256<float> a, Vector256<float> b, Vector256<float> c, Vector256<float> d, Vector256<float> e, Vector256<float> f, Vector256<float> g, Vector256<float> h)
    {
        if (Avx.IsSupported)
        {
            var x = Avx.HorizontalAdd(Avx.HorizontalAdd(a, b), Avx.HorizontalAdd(c, d));
            var y = Avx.HorizontalAdd(Avx.HorizontalAdd(e, f), Avx.HorizontalAdd(g, h));
            return Avx.Permute2x128(x, y, 0x20) + Avx.Permute2x128(x, y, 0x31);
        }

        return Vector256.Create(Sum(a), Sum(b), Sum(c), Sum(d), Sum(e), Sum(f), Sum(g), Sum(h));
    }

    /// <summary>The sum of a vector's lanes, in the same order as <see cref="Sums"/>.</summary>
    public static float Sum(Vector256<float> v) => ((v[0] + v[1]) + (v[2] + v[3])) + ((v[4] + v[5]) + (v[6] + v[7]));

    /// <summary>Smoothly from 0 to 1 while <paramref name="t"/> does.</summary>
    public static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - (2 * t));
    }

    private static Vector256<uint> Cell(Vector512<double> floor)
    {
        var whole = Vector512.ConvertToInt64(floor).AsUInt64();
        return Vector256.Narrow(whole.GetLower(), whole.GetUpper());
    }

    private static Vector256<uint> Mix(Vector256<uint> hash)
    {
        hash ^= hash >>> 15;
        hash *= 0x2C1B3C6Du;
        hash ^= hash >>> 12;
        hash *= 0x297A2D39u;
        return hash ^ (hash >>> 15);
    }

    // From −1 to 1, by the lowest ten bits.
    private static Vector256<float> Axis(Vector256<uint> hash) =>
        (Vector256.ConvertToSingle((hash & Vector256.Create(1023u)).AsInt32()) * Vector256.Create(1 / 511.5f)) - Vector256<float>.One;

    private static Vector256<float> Fade(Vector256<float> t) => t * t * t * ((t * ((t * 6f) - Vector256.Create(15f))) + Vector256.Create(10f));

    private static Vector256<float> FadeSlope(Vector256<float> t)
    {
        var v = t * (Vector256<float>.One - t);
        return v * v * 30f;
    }

    private static float Fade(float t) => t * t * t * ((t * ((6 * t) - 15)) + 10);

    private static float FadeSlope(float t)
    {
        var v = t * (1 - t);
        return 30 * v * v;
    }
}
