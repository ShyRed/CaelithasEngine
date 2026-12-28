using System.Runtime.Intrinsics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Bends space by smooth noise, eight places at a time, so that what lies along a line winds.</summary>
/// <remarks>
/// <para>
/// <b>It doesn't fold,</b> so what doesn't cross never does, and what meets stays together. All of the way at once was seen to fold. So
/// it is taken in steps, each from where the one before led. That is found, not proven: of 300 million places on four Seeds the one
/// squeezed most kept a fiftieth of its area.
/// </para>
/// <para>
/// The same places give the same bits in whichever lane they stand and whatever stands beside them: arithmetic only, never fused.
/// Ways are worked out in single precision, to a tenth of a millimetre, and places in double.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class SpaceBending
{
    // Of the two lengths of the noise, in metres on a body of Earth's cells, and how far it leads for a value of 1. It rarely reaches a half.
    private const double Long = 3_100;
    private const double Short = 1_300;
    private const double LongWay = 1_620;
    private const double ShortWay = 465;
    private const double EarthsCell = 9_773;

    // Steps of each length's way. With one for the short one places folded, one in millions.
    private const int Steps = 2;

    private readonly double _perLong;
    private readonly double _perShort;
    private readonly float _longWay;
    private readonly float _shortWay;
    private readonly uint _longKey;
    private readonly uint _shortKey;

    /// <param name="seed">Which bending.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    /// <param name="cell">The side of its fine cells, in metres: on a small body all is smaller.</param>
    public SpaceBending(Seed seed, double radius, double cell)
    {
        var size = Math.Min(1, cell / EarthsCell);
        (_perLong, _perShort) = (radius / (Long * size), radius / (Short * size));
        (_longWay, _shortWay) = ((float)(LongWay * size / radius), (float)(ShortWay * size / radius));
        (_longKey, _shortKey) = ((uint)seed.At(0).Value, (uint)seed.At(1).Value);
        Step = Short * size / 16;

        // Each of the noise's three values stays under 1.8: gradients of three numbers up to 1, half a cell away on each axis.
        Farthest = 1.8 * Math.Sqrt(3) * (LongWay + ShortWay) * size;
    }

    /// <summary>Metres that are short against it.</summary>
    public double Step { get; }

    /// <summary>It leads no place farther, in metres.</summary>
    public double Farthest { get; }

    /// <summary>Takes eight places along, and leaves them unit directions.</summary>
    /// <param name="x">Nearly unit directions, as are the others.</param>
    /// <param name="y">As <paramref name="x"/>.</param>
    /// <param name="z">As <paramref name="x"/>.</param>
    /// <param name="share">How much of the bending holds there, 0 to 1.</param>
    [HotPath]
    public void Bend(ref Vector512<double> x, ref Vector512<double> y, ref Vector512<double> z, Vector256<float> share)
    {
        for (var step = 0; step < Steps; step++)
        {
            Take(ref x, ref y, ref z, _perLong, _longKey, share * (_longWay / Steps));
            Take(ref x, ref y, ref z, _perShort, _shortKey, share * (_shortWay / Steps));
        }

        var length = Vector512<double>.One / Vector512.Sqrt((x * x) + (y * y) + (z * z));
        (x, y, z) = (x * length, y * length, z * length);
    }

    private static void Take(ref Vector512<double> x, ref Vector512<double> y, ref Vector512<double> z, double perLength, uint key, Vector256<float> way)
    {
        Noise(x * perLength, y * perLength, z * perLength, key, out var wx, out var wy, out var wz);
        (wx, wy, wz) = (wx * way, wy * way, wz * way);

        // Along the ground only.
        var (ux, uy, uz) = (Single(x), Single(y), Single(z));
        var up = (wx * ux) + (wy * uy) + (wz * uz);
        x += Double(wx - (ux * up));
        y += Double(wy - (uy * up));
        z += Double(wz - (uz * up));
    }

    internal static Vector256<float> Single(Vector512<double> value) => Vector256.Narrow(value.GetLower(), value.GetUpper());

    internal static Vector512<double> Double(Vector256<float> value)
    {
        var (low, high) = Vector256.Widen(value);
        return Vector512.Create(low, high);
    }

    // Gradient noise with three values, each from gradients of its own at the lattice's corners.
    private static void Noise(Vector512<double> x, Vector512<double> y, Vector512<double> z, uint key, out Vector256<float> a, out Vector256<float> b, out Vector256<float> c)
    {
        var (fx, fy, fz) = (Vector512.Floor(x), Vector512.Floor(y), Vector512.Floor(z));
        var (dx, dy, dz) = (Single(x - fx), Single(y - fy), Single(z - fz));
        var one = Vector256<float>.One;
        var next = Vector256<uint>.One;
        var (cx, cy, cz) = (Cell(fx), Cell(fy), Cell(fz));
        var (kx0, kx1) = ((cx * 0x9E3779B1u) ^ Vector256.Create(key), ((cx + next) * 0x9E3779B1u) ^ Vector256.Create(key));
        var (ky0, ky1) = (cy * 0x85EBCA77u, (cy + next) * 0x85EBCA77u);
        var (kz0, kz1) = (cz * 0xC2B2AE3Du, (cz + next) * 0xC2B2AE3Du);
        var (u, v, w) = (Fade(dx), Fade(dy), Fade(dz));
        (a, b, c) = (Vector256<float>.Zero, Vector256<float>.Zero, Vector256<float>.Zero);
        for (var corner = 0; corner < 8; corner++)
        {
            var (isX, isY, isZ) = ((corner & 1) != 0, (corner & 2) != 0, (corner & 4) != 0);
            var (ox, oy, oz) = (isX ? dx - one : dx, isY ? dy - one : dy, isZ ? dz - one : dz);
            var weight = (isX ? u : one - u) * (isY ? v : one - v) * (isZ ? w : one - w);
            var hash = Mix((isX ? kx1 : kx0) ^ (isY ? ky1 : ky0) ^ (isZ ? kz1 : kz0));
            a += weight * Ramp(hash, ox, oy, oz);
            hash = Mix(hash + Vector256.Create(0x9E3779B9u));
            b += weight * Ramp(hash, ox, oy, oz);
            hash = Mix(hash + Vector256.Create(0x9E3779B9u));
            c += weight * Ramp(hash, ox, oy, oz);
        }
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

    // A gradient from ten bits an axis, each from −1 to 1.
    private static Vector256<float> Ramp(Vector256<uint> hash, Vector256<float> x, Vector256<float> y, Vector256<float> z)
    {
        var (mask, scale, one) = (Vector256.Create(1023u), Vector256.Create(1 / 511.5f), Vector256<float>.One);
        return (((Vector256.ConvertToSingle((hash & mask).AsInt32()) * scale) - one) * x)
            + (((Vector256.ConvertToSingle(((hash >>> 10) & mask).AsInt32()) * scale) - one) * y)
            + (((Vector256.ConvertToSingle(((hash >>> 20) & mask).AsInt32()) * scale) - one) * z);
    }

    private static Vector256<float> Fade(Vector256<float> t) => t * t * t * ((t * ((t * 6f) - Vector256.Create(15f))) + Vector256.Create(10f));
}
