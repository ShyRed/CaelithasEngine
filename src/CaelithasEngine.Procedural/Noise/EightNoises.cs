using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Noise;

/// <summary>Eight octaves of any <see cref="Fbm"/>s at one place at once, each to the bit what it gives alone.</summary>
/// <remarks>For ground that asks many noises at every point: eight one after another take three times as long. Arithmetic only and never
/// fused, in the order of <see cref="GradientNoise"/>, so every machine gets the same bits. There are two ways, line by line the same: eight at a
/// time here, for AVX-512 only, and four in <c>EightNoises.Four.cs</c>, as a processor without it takes longer to imitate eight than to work out
/// one after another. Immutable.</remarks>
[Deterministic]
internal sealed partial class EightNoises
{
    private readonly Vector512<double> _frequency;
    private readonly Vector512<double> _amplitude;
    private readonly Vector512<double> _steepness;
    private readonly Vector512<double> _offsetX;
    private readonly Vector512<double> _offsetY;
    private readonly Vector512<double> _offsetZ;
    private readonly Vector256<uint> _keyX;
    private readonly Vector256<uint> _keyY;
    private readonly Vector256<uint> _keyZ;

    /// <param name="octaves">Eight noises without a period, and which octave of each.</param>
    public EightNoises(ReadOnlySpan<(Fbm Noise, int Octave)> octaves)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(octaves.Length, 8, nameof(octaves));
        for (var k = 0; k < 8; k++)
        {
            var (noise, octave) = octaves[k];
            ArgumentOutOfRangeException.ThrowIfNotEqual(noise.Period, 0u, nameof(octaves));
            var (frequency, amplitude) = noise.OctaveAt(octave);
            var (key, offset) = noise.FieldAt(octave);
            _frequency = _frequency.WithElement(k, frequency);
            _amplitude = _amplitude.WithElement(k, amplitude);
            _steepness = _steepness.WithElement(k, amplitude * frequency);
            _offsetX = _offsetX.WithElement(k, offset.X);
            _offsetY = _offsetY.WithElement(k, offset.Y);
            _offsetZ = _offsetZ.WithElement(k, offset.Z);
            _keyX = _keyX.WithElement(k, key.X);
            _keyY = _keyY.WithElement(k, key.Y);
            _keyZ = _keyZ.WithElement(k, key.Z);
        }
    }

    /// <summary>Each octave's value at a place, with its amplitude.</summary>
    [HotPath]
    public Vector512<double> At(double3 place) =>
        Avx512F.IsSupported ? Wide(place) : Vector512.Create(Four(place, isUpper: false), Four(place, isUpper: true));

    /// <summary>The same, with how each rises along x, y and z, per unit of the place.</summary>
    [HotPath]
    public Vector512<double> At(double3 place, out Slopes slopes)
    {
        if (Avx512F.IsSupported)
        {
            return Wide(place, out slopes);
        }

        var values = Vector512.Create(Four(place, isUpper: false, out var lower), Four(place, isUpper: true, out var upper));
        slopes = new Slopes(Vector512.Create(lower.X, upper.X), Vector512.Create(lower.Y, upper.Y), Vector512.Create(lower.Z, upper.Z));
        return values;
    }

    /// <summary>How eight values rise along x, y and z.</summary>
    internal readonly record struct Slopes(Vector512<double> X, Vector512<double> Y, Vector512<double> Z)
    {
        /// <summary>One of them.</summary>
        public double3 this[int k] => new(X.GetElement(k), Y.GetElement(k), Z.GetElement(k));
    }

    private Vector512<double> Wide(double3 place)
    {
        var cell = CellOf(place);
        var one = Vector512<double>.One;
        var (dx, dy, dz) = (cell.X, cell.Y, cell.Z);
        var (u, v, w) = (Fade(dx), Fade(dy), Fade(dz));
        var y0 = Lerp(
            v,
            Lerp(u, Ramp(Slot(cell.X0, cell.Y0, cell.Z0), dx, dy, dz), Ramp(Slot(cell.X1, cell.Y0, cell.Z0), dx - one, dy, dz)),
            Lerp(u, Ramp(Slot(cell.X0, cell.Y1, cell.Z0), dx, dy - one, dz), Ramp(Slot(cell.X1, cell.Y1, cell.Z0), dx - one, dy - one, dz)));
        var y1 = Lerp(
            v,
            Lerp(u, Ramp(Slot(cell.X0, cell.Y0, cell.Z1), dx, dy, dz - one), Ramp(Slot(cell.X1, cell.Y0, cell.Z1), dx - one, dy, dz - one)),
            Lerp(u, Ramp(Slot(cell.X0, cell.Y1, cell.Z1), dx, dy - one, dz - one), Ramp(Slot(cell.X1, cell.Y1, cell.Z1), dx - one, dy - one, dz - one)));
        return _amplitude * Lerp(w, y0, y1);
    }

    private Vector512<double> Wide(double3 place, out Slopes slopes)
    {
        var cell = CellOf(place);
        var one = Vector512<double>.One;
        var (dx, dy, dz) = (cell.X, cell.Y, cell.Z);
        var (a000, a100) = (Ramp(Slot(cell.X0, cell.Y0, cell.Z0), dx, dy, dz, out var g000), Ramp(Slot(cell.X1, cell.Y0, cell.Z0), dx - one, dy, dz, out var g100));
        var (a010, a110) = (Ramp(Slot(cell.X0, cell.Y1, cell.Z0), dx, dy - one, dz, out var g010), Ramp(Slot(cell.X1, cell.Y1, cell.Z0), dx - one, dy - one, dz, out var g110));
        var (a001, a101) = (Ramp(Slot(cell.X0, cell.Y0, cell.Z1), dx, dy, dz - one, out var g001), Ramp(Slot(cell.X1, cell.Y0, cell.Z1), dx - one, dy, dz - one, out var g101));
        var (a011, a111) = (Ramp(Slot(cell.X0, cell.Y1, cell.Z1), dx, dy - one, dz - one, out var g011), Ramp(Slot(cell.X1, cell.Y1, cell.Z1), dx - one, dy - one, dz - one, out var g111));
        var (u, v, w) = (Fade(dx), Fade(dy), Fade(dz));

        // As in GradientNoise, which says why.
        var (k1, k2, k3) = (a100 - a000, a010 - a000, a001 - a000);
        var k4 = a000 - a100 - a010 + a110;
        var k5 = a000 - a010 - a001 + a011;
        var k6 = a000 - a100 - a001 + a101;
        var k7 = -a000 + a100 + a010 - a110 + a001 - a101 - a011 + a111;
        slopes = new Slopes(
            (Blend(g000.X, g100.X, g010.X, g110.X, g001.X, g101.X, g011.X, g111.X, u, v, w) + (FadeSlope(dx) * (k1 + (k4 * v) + (k6 * w) + (k7 * v * w)))) * _steepness,
            (Blend(g000.Y, g100.Y, g010.Y, g110.Y, g001.Y, g101.Y, g011.Y, g111.Y, u, v, w) + (FadeSlope(dy) * (k2 + (k4 * u) + (k5 * w) + (k7 * u * w)))) * _steepness,
            (Blend(g000.Z, g100.Z, g010.Z, g110.Z, g001.Z, g101.Z, g011.Z, g111.Z, u, v, w) + (FadeSlope(dz) * (k3 + (k5 * v) + (k6 * u) + (k7 * u * v)))) * _steepness);
        return _amplitude * Blend(a000, a100, a010, a110, a001, a101, a011, a111, u, v, w);
    }

    // Where in its cell the place lies in each lattice, and the hashed words of that cell's six sides.
    private readonly record struct Cell(
        Vector512<double> X, Vector512<double> Y, Vector512<double> Z,
        Vector256<uint> X0, Vector256<uint> X1, Vector256<uint> Y0, Vector256<uint> Y1, Vector256<uint> Z0, Vector256<uint> Z1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Cell CellOf(double3 place)
    {
        var (x, y, z) = ((_frequency * place.X) + _offsetX, (_frequency * place.Y) + _offsetY, (_frequency * place.Z) + _offsetZ);
        var (fx, fy, fz) = (Vector512.Floor(x), Vector512.Floor(y), Vector512.Floor(z));
        var (cx, cy, cz) = (Whole(fx), Whole(fy), Whole(fz));
        var one = Vector256<uint>.One;
        return new Cell(
            x - fx, y - fy, z - fz,
            Lcg(cx ^ _keyX), Lcg((cx + one) ^ _keyX), Lcg(cy ^ _keyY), Lcg((cy + one) ^ _keyY), Lcg(cz ^ _keyZ), Lcg((cz + one) ^ _keyZ));
    }

    // Whole numbers within the 2^31 cells a noise has each way.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<uint> Whole(Vector512<double> floor) => Avx512F.ConvertToVector256Int32WithTruncation(floor).AsUInt32();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<double> Real(Vector256<int> whole) => Avx512F.ConvertToVector512Double(whole);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<uint> Lcg(Vector256<uint> value) => (value * NoiseConstants.PcgMultiplier) + Vector256.Create(NoiseConstants.PcgIncrement);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> Slot(Vector256<uint> x, Vector256<uint> y, Vector256<uint> z)
    {
        x += y * z;
        y += z * x;
        z += x * y;
        x ^= x >>> NoiseConstants.PcgShift;
        y ^= y >>> NoiseConstants.PcgShift;
        z ^= z >>> NoiseConstants.PcgShift;
        x += y * z;
        return (x >>> NoiseConstants.GradientSlotShift).AsInt32();
    }

    // NoiseConstants.Gradients without looking them up: a slot's two low bits are the signs of its edge's two parts, the others say along
    // which axes it lies: x and y, x and z, y and z, x and y again.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Slopes EdgeOf(Vector256<int> slot)
    {
        var (first, second) = (Vector256<int>.One - ((slot & Vector256<int>.One) << 1), Vector256<int>.One - (slot & Vector256.Create(2)));
        var axes = slot & Vector256.Create(12);
        var (isXz, isYz) = (Vector256.Equals(axes, Vector256.Create(4)), Vector256.Equals(axes, Vector256.Create(8)));
        return new Slopes(
            Real(Vector256.AndNot(first, isYz)),
            Real(Vector256.ConditionalSelect(isYz, first, Vector256.AndNot(second, isXz))),
            Real(second & (isXz | isYz)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<double> Ramp(Vector256<int> slot, Vector512<double> dx, Vector512<double> dy, Vector512<double> dz) => Ramp(slot, dx, dy, dz, out _);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<double> Ramp(Vector256<int> slot, Vector512<double> dx, Vector512<double> dy, Vector512<double> dz, out Slopes edge)
    {
        edge = EdgeOf(slot);
        return (edge.X * dx) + (edge.Y * dy) + (edge.Z * dz);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<double> Lerp(Vector512<double> t, Vector512<double> from, Vector512<double> to) => from + (t * (to - from));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<double> Blend(
        Vector512<double> a000, Vector512<double> a100, Vector512<double> a010, Vector512<double> a110,
        Vector512<double> a001, Vector512<double> a101, Vector512<double> a011, Vector512<double> a111,
        Vector512<double> u, Vector512<double> v, Vector512<double> w) =>
        Lerp(w, Lerp(v, Lerp(u, a000, a100), Lerp(u, a010, a110)), Lerp(v, Lerp(u, a001, a101), Lerp(u, a011, a111)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<double> Fade(Vector512<double> t) => t * t * t * ((t * ((t * 6) - Vector512.Create(15.0))) + Vector512.Create(10.0));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<double> FadeSlope(Vector512<double> t)
    {
        var s = t * (t - Vector512<double>.One);
        return s * 30 * s;
    }
}
