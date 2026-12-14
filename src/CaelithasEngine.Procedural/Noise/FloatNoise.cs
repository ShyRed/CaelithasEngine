using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Noise;

/// <summary>One octave of fBm as a shader takes it, in float.</summary>
/// <param name="Key">The octave's field.</param>
/// <param name="Offset">Added after scaling by <paramref name="Frequency"/>, in the octave's cells.</param>
/// <param name="Frequency">The octave's lattice cells per unit of input.</param>
/// <param name="Amplitude">What a noise value of 1 gives.</param>
/// <param name="Period">The octave's repeat in its cells along every axis, or 0 for none.</param>
public readonly record struct NoiseOctave(NoiseKey Key, float3 Offset, float Frequency, float Amplitude, uint Period);

/// <summary>
/// The <b>float twin</b>: each noise function of the GPU's <c>engine/shaders/noise.slang</c>, in C# <c>float</c>, in the
/// shader's order of operations, so the two can be compared bit for bit.
/// </summary>
/// <remarks>
/// <para>
/// The content reference stays the <c>double</c> path (<see cref="GradientNoise"/>, <see cref="Fbm"/>,
/// <see cref="DomainWarp"/>, <see cref="WorleyNoise"/>); this one exists to check the GPU. Every expression is written
/// with its parentheses as the shader writes it, using only <c>+ − ×</c>, comparisons and floor: no division, square
/// root, min, max, lerp or dot, whose GPU results are not correctly rounded. C# never fuses a multiply and an add, and
/// the shader is compiled so the GPU may not either (<c>NoContraction</c> on every float operation), so both round
/// the same numbers the same way.
/// </para>
/// <para>
/// Two things can still differ: a GPU without <c>DenormPreserve</c> may flush denormals to zero where C# keeps them,
/// results and inputs alike (a denormal negative coordinate then floors to cell 0, not −1), and may not keep the sign
/// of a zero. The parity probe treats +0 and −0 as equal, and differences under 2^-124, which only flushing explains,
/// as matching; it keeps denormals out of its input points. Points must lie within ±2^23 for the cell's local coordinates to be exact.
/// </para>
/// </remarks>
[Deterministic]
public static class FloatNoise
{
    /// <summary>Gradient noise at a point, and its gradient there: <see cref="GradientNoise.Sample(in NoiseKey, double3, out double3)"/> in float.</summary>
    public static float Gradient(in NoiseKey key, float3 point, out float3 gradient)
    {
        var cx = MathF.Floor(point.X);
        var cy = MathF.Floor(point.Y);
        var cz = MathF.Floor(point.Z);
        var ix = (uint)(int)cx;
        var iy = (uint)(int)cy;
        var iz = (uint)(int)cz;
        return Gradient(
            Lcg(ix ^ key.X), Lcg((ix + 1) ^ key.X),
            Lcg(iy ^ key.Y), Lcg((iy + 1) ^ key.Y),
            Lcg(iz ^ key.Z), Lcg((iz + 1) ^ key.Z),
            point.X - cx, point.Y - cy, point.Z - cz, out gradient);
    }

    /// <summary>Periodic gradient noise: <see cref="GradientNoise.Sample(in NoiseKey, double3, uint3, out double3)"/> in float.</summary>
    public static float Gradient(in NoiseKey key, float3 point, uint3 period, out float3 gradient)
    {
        var cx = MathF.Floor(point.X);
        var cy = MathF.Floor(point.Y);
        var cz = MathF.Floor(point.Z);
        var wx = NoiseHash.Wrap((int)cx, period.X);
        var wy = NoiseHash.Wrap((int)cy, period.Y);
        var wz = NoiseHash.Wrap((int)cz, period.Z);
        return Gradient(
            Lcg(wx ^ key.X), Lcg(NoiseHash.Next(wx, period.X) ^ key.X),
            Lcg(wy ^ key.Y), Lcg(NoiseHash.Next(wy, period.Y) ^ key.Y),
            Lcg(wz ^ key.Z), Lcg(NoiseHash.Next(wz, period.Z) ^ key.Z),
            point.X - cx, point.Y - cy, point.Z - cz, out gradient);
    }

    /// <summary>fBm over <paramref name="octaves"/>: <see cref="Fbm.Sample(double3, out double3)"/> in float.</summary>
    public static float Fbm(ReadOnlySpan<NoiseOctave> octaves, float3 point, out float3 gradient)
    {
        var sum = 0f;
        gradient = default;
        foreach (ref readonly var octave in octaves)
        {
            var n = Octave(octave, point, out var g);
            sum += octave.Amplitude * n;
            var scale = octave.Amplitude * octave.Frequency;
            gradient = new float3(gradient.X + (g.X * scale), gradient.Y + (g.Y * scale), gradient.Z + (g.Z * scale));
        }

        return sum;
    }

    /// <summary>Ridged fBm over <paramref name="octaves"/>: <see cref="Noise.Fbm.Ridged(double3, out double3)"/> in float.</summary>
    public static float Ridged(ReadOnlySpan<NoiseOctave> octaves, float3 point, out float3 gradient)
    {
        var sum = 0f;
        gradient = default;
        foreach (ref readonly var octave in octaves)
        {
            var n = Octave(octave, point, out var g);
            var negative = n < 0;
            sum += octave.Amplitude * (1 - (negative ? -n : n));
            var scale = (negative ? -1f : 1f) * (octave.Amplitude * octave.Frequency);
            gradient = new float3(gradient.X - (g.X * scale), gradient.Y - (g.Y * scale), gradient.Z - (g.Z * scale));
        }

        return sum;
    }

    /// <summary>Domain-warped gradient noise: <see cref="DomainWarp.Sample"/> in float.</summary>
    public static float Warp(in NoiseKey warpX, in NoiseKey warpY, in NoiseKey warpZ, in NoiseKey target, float strength, float3 point, out float3 gradient)
    {
        var s = strength;
        var nx = Gradient(warpX, point, out var gx);
        var ny = Gradient(warpY, point, out var gy);
        var nz = Gradient(warpZ, point, out var gz);
        var warped = new float3(point.X + (s * nx), point.Y + (s * ny), point.Z + (s * nz));
        var value = Gradient(target, warped, out var g);
        gradient = new float3(
            g.X + (s * ((g.X * gx.X) + (g.Y * gy.X) + (g.Z * gz.X))),
            g.Y + (s * ((g.X * gx.Y) + (g.Y * gy.Y) + (g.Z * gz.Y))),
            g.Z + (s * ((g.X * gx.Z) + (g.Y * gy.Z) + (g.Z * gz.Z))));
        return value;
    }

    /// <summary>Worley noise's squared F1 and F2: <see cref="WorleyNoise.Sample(in NoiseKey, double3)"/> in float.</summary>
    public static float2 Worley(in NoiseKey key, float3 point) => Scan(key, point, default, periodic: false);

    /// <summary>Periodic Worley noise: <see cref="WorleyNoise.Sample(in NoiseKey, double3, uint3)"/> in float.</summary>
    public static float2 Worley(in NoiseKey key, float3 point, uint3 period) => Scan(key, point, period, periodic: true);

    private static float Octave(in NoiseOctave octave, float3 point, out float3 gradient)
    {
        var at = new float3(
            (point.X * octave.Frequency) + octave.Offset.X,
            (point.Y * octave.Frequency) + octave.Offset.Y,
            (point.Z * octave.Frequency) + octave.Offset.Z);
        return octave.Period == 0
            ? Gradient(octave.Key, at, out gradient)
            : Gradient(octave.Key, at, new uint3(octave.Period, octave.Period, octave.Period), out gradient);
    }

    private static float Gradient(uint x0, uint x1, uint y0, uint y1, uint z0, uint z1, float dx, float dy, float dz, out float3 gradient)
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
        var value = Blend(a000, a100, a010, a110, a001, a101, a011, a111, u, v, w);
        var k1 = a100 - a000;
        var k2 = a010 - a000;
        var k3 = a001 - a000;
        var k4 = a000 - a100 - a010 + a110;
        var k5 = a000 - a010 - a001 + a011;
        var k6 = a000 - a100 - a001 + a101;
        var k7 = -a000 + a100 + a010 - a110 + a001 - a101 - a011 + a111;
        gradient = new float3(
            Blend(g000.X, g100.X, g010.X, g110.X, g001.X, g101.X, g011.X, g111.X, u, v, w)
                + (FadeSlope(dx) * (k1 + (k4 * v) + (k6 * w) + (k7 * v * w))),
            Blend(g000.Y, g100.Y, g010.Y, g110.Y, g001.Y, g101.Y, g011.Y, g111.Y, u, v, w)
                + (FadeSlope(dy) * (k2 + (k4 * u) + (k5 * w) + (k7 * u * w))),
            Blend(g000.Z, g100.Z, g010.Z, g110.Z, g001.Z, g101.Z, g011.Z, g111.Z, u, v, w)
                + (FadeSlope(dz) * (k3 + (k5 * v) + (k6 * u) + (k7 * u * v))));
        return value;
    }

    private static uint Lcg(uint value) => (value * NoiseConstants.PcgMultiplier) + NoiseConstants.PcgIncrement;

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

    private static float Ramp(uint x, uint y, uint z, float dx, float dy, float dz, out float3 gradient)
    {
        var slot = Slot(x, y, z);
        var g = NoiseConstants.Gradients;
        gradient = new float3(g[slot], g[slot + 1], g[slot + 2]);
        return (gradient.X * dx) + (gradient.Y * dy) + (gradient.Z * dz);
    }

    private static float Blend(float a000, float a100, float a010, float a110, float a001, float a101, float a011, float a111, float u, float v, float w)
    {
        var x00 = a000 + (u * (a100 - a000));
        var x10 = a010 + (u * (a110 - a010));
        var x01 = a001 + (u * (a101 - a001));
        var x11 = a011 + (u * (a111 - a011));
        var y0 = x00 + (v * (x10 - x00));
        var y1 = x01 + (v * (x11 - x01));
        return y0 + (w * (y1 - y0));
    }

    private static float Fade(float t) => t * t * t * ((t * ((t * NoiseConstants.FadeA) - NoiseConstants.FadeB)) + NoiseConstants.FadeC);

    private static float FadeSlope(float t)
    {
        var s = t * (t - 1);
        return NoiseConstants.FadeSlope * s * s;
    }

    private static float2 Scan(in NoiseKey key, float3 point, uint3 period, bool periodic)
    {
        var cx = MathF.Floor(point.X);
        var cy = MathF.Floor(point.Y);
        var cz = MathF.Floor(point.Z);
        var fx = point.X - cx;
        var fy = point.Y - cy;
        var fz = point.Z - cz;
        var ix = (int)cx;
        var iy = (int)cy;
        var iz = (int)cz;
        var f1 = NoiseConstants.WorleyFar;
        var f2 = f1;
        for (var oz = -1; oz <= 1; oz++)
        {
            for (var oy = -1; oy <= 1; oy++)
            {
                for (var ox = -1; ox <= 1; ox++)
                {
                    var cell = periodic
                        ? new uint3(NoiseHash.Wrap(ix + ox, period.X), NoiseHash.Wrap(iy + oy, period.Y), NoiseHash.Wrap(iz + oz, period.Z))
                        : new uint3((uint)(ix + ox), (uint)(iy + oy), (uint)(iz + oz));
                    var jitter = NoiseHash.Pcg3d(new uint3(cell.X ^ key.X, cell.Y ^ key.Y, cell.Z ^ key.Z));
                    var dx = (ox + NoiseHash.ToUnit(jitter.X)) - fx;
                    var dy = (oy + NoiseHash.ToUnit(jitter.Y)) - fy;
                    var dz = (oz + NoiseHash.ToUnit(jitter.Z)) - fz;
                    var d = (dx * dx) + (dy * dy) + (dz * dz);
                    if (d < f1)
                    {
                        f2 = f1;
                        f1 = d;
                    }
                    else if (d < f2)
                    {
                        f2 = d;
                    }
                }
            }
        }

        return new float2(f1, f2);
    }
}
