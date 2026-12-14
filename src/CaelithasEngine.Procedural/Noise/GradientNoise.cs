using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Noise;

/// <summary>Which noise field a <see cref="GradientNoise"/> sample reads: three words mixed into every lattice cell's
/// hash.</summary>
/// <param name="X">Mixed into the cell's <c>x</c>.</param>
/// <param name="Y">Mixed into the cell's <c>y</c>.</param>
/// <param name="Z">Mixed into the cell's <c>z</c>.</param>
[Deterministic]
public readonly record struct NoiseKey(uint X, uint Y, uint Z)
{
    /// <summary>The key of a Seed: its 64 bits and 32 more from its first child.</summary>
    public static NoiseKey From(Seed seed) => new((uint)seed.Value, (uint)(seed.Value >> 32), (uint)seed.At(0).Value);
}

/// <summary>
/// Deterministic 3D gradient noise with its analytic gradient: Perlin's improved noise (12 edge gradients, quintic fade),
/// counter-based, in exact arithmetic.
/// </summary>
/// <remarks>
/// <para>
/// A sample is a pure function of a <see cref="NoiseKey"/> and a point: each corner of the point's unit lattice cell
/// picks one of 12 edge gradients by a hash of its integer coordinates, the corners' ramps are blended by the quintic
/// fade <c>6t⁵ − 15t⁴ + 10t³</c>, and the gradient comes from the same corner values (Quilez). The hash is Jarzynski and
/// Olano's <c>pcg3d</c> (MIT, restated) on the cell's coordinates XOR the key: 32-bit unsigned multiplies, adds, shifts
/// and XORs only, so a GPU twin picks the same gradient for every cell. The value is zero at lattice points and the
/// field is C², as the fade's first and second derivatives vanish at cell faces.
/// </para>
/// <para>
/// The bounds are the field's suprema over every gradient choice, found by searching the cell
/// (<c>docs/design/terrain.md</c>) and rounded up: 1.0364 for the value, 3.75 for a directional derivative and 14.47
/// for a second directional derivative. A hash never does worse than the worst gradient choice, so they hold for
/// every key. Only <c>+ − × ÷</c> and floor are used (ADR 0006); cell coordinates wrap at 2^32.
/// </para>
/// </remarks>
[Deterministic]
public static class GradientNoise
{
    /// <summary>No sample is larger in magnitude.</summary>
    public const double MaxValue = 1.04;

    /// <summary>No directional derivative, per unit of the noise's input, is larger in magnitude.</summary>
    public const double MaxSlope = 3.76;

    /// <summary>No second directional derivative, per unit of the noise's input squared, is larger in magnitude.</summary>
    public const double MaxCurvature = 14.6;

    /// <summary>The noise at a point.</summary>
    public static double Sample(in NoiseKey key, double3 point)
    {
        var cx = Math.Floor(point.X);
        var cy = Math.Floor(point.Y);
        var cz = Math.Floor(point.Z);
        var dx = point.X - cx;
        var dy = point.Y - cy;
        var dz = point.Z - cz;
        var x0 = Lcg(Cell(cx) ^ key.X);
        var x1 = Lcg((Cell(cx) + 1) ^ key.X);
        var y0 = Lcg(Cell(cy) ^ key.Y);
        var y1 = Lcg((Cell(cy) + 1) ^ key.Y);
        var z0 = Lcg(Cell(cz) ^ key.Z);
        var z1 = Lcg((Cell(cz) + 1) ^ key.Z);

        var a000 = Ramp(x0, y0, z0, dx, dy, dz);
        var a100 = Ramp(x1, y0, z0, dx - 1, dy, dz);
        var a010 = Ramp(x0, y1, z0, dx, dy - 1, dz);
        var a110 = Ramp(x1, y1, z0, dx - 1, dy - 1, dz);
        var a001 = Ramp(x0, y0, z1, dx, dy, dz - 1);
        var a101 = Ramp(x1, y0, z1, dx - 1, dy, dz - 1);
        var a011 = Ramp(x0, y1, z1, dx, dy - 1, dz - 1);
        var a111 = Ramp(x1, y1, z1, dx - 1, dy - 1, dz - 1);

        var u = Fade(dx);
        var v = Fade(dy);
        var w = Fade(dz);
        return Blend(a000, a100, a010, a110, a001, a101, a011, a111, u, v, w);
    }

    /// <summary>The noise at a point, and its gradient there.</summary>
    public static double Sample(in NoiseKey key, double3 point, out double3 gradient)
    {
        var cx = Math.Floor(point.X);
        var cy = Math.Floor(point.Y);
        var cz = Math.Floor(point.Z);
        return Sample(
            Lcg(Cell(cx) ^ key.X), Lcg((Cell(cx) + 1) ^ key.X),
            Lcg(Cell(cy) ^ key.Y), Lcg((Cell(cy) + 1) ^ key.Y),
            Lcg(Cell(cz) ^ key.Z), Lcg((Cell(cz) + 1) ^ key.Z),
            point.X - cx, point.Y - cy, point.Z - cz, out gradient);
    }

    /// <summary>
    /// Periodic noise at a point, and its gradient there: the lattice repeats every <paramref name="period"/> cells
    /// along each axis, so a tile of that many cells continues across its opposite edges.
    /// </summary>
    /// <param name="key">Which field.</param>
    /// <param name="point">Where, in lattice cells, within ±2^31.</param>
    /// <param name="period">Cells per repeat along x, y and z, each at least 1. Cells are wrapped before hashing.</param>
    /// <param name="gradient">The gradient at the point.</param>
    public static double Sample(in NoiseKey key, double3 point, uint3 period, out double3 gradient)
    {
        var cx = Math.Floor(point.X);
        var cy = Math.Floor(point.Y);
        var cz = Math.Floor(point.Z);
        var wx = NoiseHash.Wrap((int)cx, period.X);
        var wy = NoiseHash.Wrap((int)cy, period.Y);
        var wz = NoiseHash.Wrap((int)cz, period.Z);
        return Sample(
            Lcg(wx ^ key.X), Lcg(NoiseHash.Next(wx, period.X) ^ key.X),
            Lcg(wy ^ key.Y), Lcg(NoiseHash.Next(wy, period.Y) ^ key.Y),
            Lcg(wz ^ key.Z), Lcg(NoiseHash.Next(wz, period.Z) ^ key.Z),
            point.X - cx, point.Y - cy, point.Z - cz, out gradient);
    }

    // The cell's six hashed axis words, its corners' ramps and their blend.
    private static double Sample(uint x0, uint x1, uint y0, uint y1, uint z0, uint z1, double dx, double dy, double dz, out double3 gradient)
    {
        var a000 = Ramp(x0, y0, z0, dx, dy, dz, out var g000);
        var a100 = Ramp(x1, y0, z0, dx - 1, dy, dz, out var g100);
        var a010 = Ramp(x0, y1, z0, dx, dy - 1, dz, out var g010);
        var a110 = Ramp(x1, y1, z0, dx - 1, dy - 1, dz, out var g110);
        var a001 = Ramp(x0, y0, z1, dx, dy, dz - 1, out var g001);
        var a101 = Ramp(x1, y0, z1, dx - 1, dy, dz - 1, out var g101);
        var a011 = Ramp(x0, y1, z1, dx, dy - 1, dz - 1, out var g011);
        var a111 = Ramp(x1, y1, z1, dx - 1, dy - 1, dz - 1, out var g111);

        var u = Fade(dx);
        var v = Fade(dy);
        var w = Fade(dz);

        // The value is the same blend as without a gradient, to the bit. Written out, it is
        // k0 + k1·u + k2·v + k3·w + k4·uv + k5·vw + k6·wu + k7·uvw, and its derivatives use those k.
        var value = Blend(a000, a100, a010, a110, a001, a101, a011, a111, u, v, w);
        var k1 = a100 - a000;
        var k2 = a010 - a000;
        var k3 = a001 - a000;
        var k4 = a000 - a100 - a010 + a110;
        var k5 = a000 - a010 - a001 + a011;
        var k6 = a000 - a100 - a001 + a101;
        var k7 = -a000 + a100 + a010 - a110 + a001 - a101 - a011 + a111;

        // Each ramp's own gradient, blended alike, plus each fade's slope times the blend's change along its axis.
        gradient = new double3(
            Blend(g000.X, g100.X, g010.X, g110.X, g001.X, g101.X, g011.X, g111.X, u, v, w)
                + (FadeSlope(dx) * (k1 + (k4 * v) + (k6 * w) + (k7 * v * w))),
            Blend(g000.Y, g100.Y, g010.Y, g110.Y, g001.Y, g101.Y, g011.Y, g111.Y, u, v, w)
                + (FadeSlope(dy) * (k2 + (k4 * u) + (k5 * w) + (k7 * u * w))),
            Blend(g000.Z, g100.Z, g010.Z, g110.Z, g001.Z, g101.Z, g011.Z, g111.Z, u, v, w)
                + (FadeSlope(dz) * (k3 + (k5 * v) + (k6 * u) + (k7 * u * v))));
        return value;
    }

    /// <summary>A cell coordinate, wrapped to 32 bits.</summary>
    private static uint Cell(double floor) => (uint)(long)floor;

    /// <summary><c>pcg3d</c>'s first step, one axis at a time, so a cell's two corners per axis share it.</summary>
    private static uint Lcg(uint value) => (value * NoiseConstants.PcgMultiplier) + NoiseConstants.PcgIncrement;

    /// <summary>The rest of <c>pcg3d</c>: the gradient slot from the top four bits of its first output.</summary>
    private static int Slot(uint x, uint y, uint z)
    {
        x += y * z;
        y += z * x;
        z += x * y;
        x ^= x >> NoiseConstants.PcgShift;
        y ^= y >> NoiseConstants.PcgShift;
        z ^= z >> NoiseConstants.PcgShift;
        x += y * z;
        return (int)(x >> NoiseConstants.GradientSlotShift) * 3;
    }

    private static double Ramp(uint x, uint y, uint z, double dx, double dy, double dz)
    {
        var slot = Slot(x, y, z);
        var g = NoiseConstants.Gradients;
        return (g[slot] * dx) + (g[slot + 1] * dy) + (g[slot + 2] * dz);
    }

    private static double Ramp(uint x, uint y, uint z, double dx, double dy, double dz, out double3 gradient)
    {
        var slot = Slot(x, y, z);
        var g = NoiseConstants.Gradients;
        gradient = new double3(g[slot], g[slot + 1], g[slot + 2]);
        return (gradient.X * dx) + (gradient.Y * dy) + (gradient.Z * dz);
    }

    private static double Blend(double a000, double a100, double a010, double a110, double a001, double a101, double a011, double a111, double u, double v, double w)
    {
        var x00 = a000 + (u * (a100 - a000));
        var x10 = a010 + (u * (a110 - a010));
        var x01 = a001 + (u * (a101 - a001));
        var x11 = a011 + (u * (a111 - a011));
        var y0 = x00 + (v * (x10 - x00));
        var y1 = x01 + (v * (x11 - x01));
        return y0 + (w * (y1 - y0));
    }

    private static double Fade(double t) => t * t * t * ((t * ((t * 6) - 15)) + 10);

    private static double FadeSlope(double t)
    {
        var s = t * (t - 1);
        return 30 * s * s;
    }
}
