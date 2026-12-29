using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Brutal.Numerics;

namespace CaelithasEngine.Procedural.Noise;

// Four at a time, for processors without AVX-512: line by line what EightNoises.cs does with eight, where the comments are. A test holds both to
// GradientNoise.
internal sealed partial class EightNoises
{
    private readonly record struct FourSlopes(Vector256<double> X, Vector256<double> Y, Vector256<double> Z);

    private static Vector256<double> Half(in Vector512<double> all, bool isUpper) => isUpper ? all.GetUpper() : all.GetLower();

    private static Vector128<uint> Half(in Vector256<uint> all, bool isUpper) => isUpper ? all.GetUpper() : all.GetLower();

    private Vector256<double> Four(double3 place, bool isUpper)
    {
        var cell = CellOf(place, isUpper);
        var one = Vector256<double>.One;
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
        return Half(_amplitude, isUpper) * Lerp(w, y0, y1);
    }

    private Vector256<double> Four(double3 place, bool isUpper, out FourSlopes slopes)
    {
        var cell = CellOf(place, isUpper);
        var one = Vector256<double>.One;
        var (dx, dy, dz) = (cell.X, cell.Y, cell.Z);
        var (a000, a100) = (Ramp(Slot(cell.X0, cell.Y0, cell.Z0), dx, dy, dz, out var g000), Ramp(Slot(cell.X1, cell.Y0, cell.Z0), dx - one, dy, dz, out var g100));
        var (a010, a110) = (Ramp(Slot(cell.X0, cell.Y1, cell.Z0), dx, dy - one, dz, out var g010), Ramp(Slot(cell.X1, cell.Y1, cell.Z0), dx - one, dy - one, dz, out var g110));
        var (a001, a101) = (Ramp(Slot(cell.X0, cell.Y0, cell.Z1), dx, dy, dz - one, out var g001), Ramp(Slot(cell.X1, cell.Y0, cell.Z1), dx - one, dy, dz - one, out var g101));
        var (a011, a111) = (Ramp(Slot(cell.X0, cell.Y1, cell.Z1), dx, dy - one, dz - one, out var g011), Ramp(Slot(cell.X1, cell.Y1, cell.Z1), dx - one, dy - one, dz - one, out var g111));
        var (u, v, w) = (Fade(dx), Fade(dy), Fade(dz));

        var (k1, k2, k3) = (a100 - a000, a010 - a000, a001 - a000);
        var k4 = a000 - a100 - a010 + a110;
        var k5 = a000 - a010 - a001 + a011;
        var k6 = a000 - a100 - a001 + a101;
        var k7 = -a000 + a100 + a010 - a110 + a001 - a101 - a011 + a111;
        var steepness = Half(_steepness, isUpper);
        slopes = new FourSlopes(
            (Blend(g000.X, g100.X, g010.X, g110.X, g001.X, g101.X, g011.X, g111.X, u, v, w) + (FadeSlope(dx) * (k1 + (k4 * v) + (k6 * w) + (k7 * v * w)))) * steepness,
            (Blend(g000.Y, g100.Y, g010.Y, g110.Y, g001.Y, g101.Y, g011.Y, g111.Y, u, v, w) + (FadeSlope(dy) * (k2 + (k4 * u) + (k5 * w) + (k7 * u * w)))) * steepness,
            (Blend(g000.Z, g100.Z, g010.Z, g110.Z, g001.Z, g101.Z, g011.Z, g111.Z, u, v, w) + (FadeSlope(dz) * (k3 + (k5 * v) + (k6 * u) + (k7 * u * v)))) * steepness);
        return Half(_amplitude, isUpper) * Blend(a000, a100, a010, a110, a001, a101, a011, a111, u, v, w);
    }

    private readonly record struct FourCell(
        Vector256<double> X, Vector256<double> Y, Vector256<double> Z,
        Vector128<uint> X0, Vector128<uint> X1, Vector128<uint> Y0, Vector128<uint> Y1, Vector128<uint> Z0, Vector128<uint> Z1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private FourCell CellOf(double3 place, bool isUpper)
    {
        var frequency = Half(_frequency, isUpper);
        var (keyX, keyY, keyZ) = (Half(_keyX, isUpper), Half(_keyY, isUpper), Half(_keyZ, isUpper));
        var (x, y, z) = ((frequency * place.X) + Half(_offsetX, isUpper), (frequency * place.Y) + Half(_offsetY, isUpper), (frequency * place.Z) + Half(_offsetZ, isUpper));
        var (fx, fy, fz) = (Vector256.Floor(x), Vector256.Floor(y), Vector256.Floor(z));
        var (cx, cy, cz) = (Whole(fx), Whole(fy), Whole(fz));
        var one = Vector128<uint>.One;
        return new FourCell(
            x - fx, y - fy, z - fz,
            Lcg(cx ^ keyX), Lcg((cx + one) ^ keyX), Lcg(cy ^ keyY), Lcg((cy + one) ^ keyY), Lcg(cz ^ keyZ), Lcg((cz + one) ^ keyZ));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<uint> Whole(Vector256<double> floor)
    {
        if (Avx.IsSupported)
        {
            return Avx.ConvertToVector128Int32WithTruncation(floor).AsUInt32();
        }

        var whole = Vector256.ConvertToInt64(floor);
        return Vector128.Narrow(whole.GetLower(), whole.GetUpper()).AsUInt32();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> Real(Vector128<int> whole) => Avx.IsSupported
        ? Avx.ConvertToVector256Double(whole)
        : Vector256.ConvertToDouble(Vector256.Create(Vector128.WidenLower(whole), Vector128.WidenUpper(whole)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<uint> Lcg(Vector128<uint> value) => (value * NoiseConstants.PcgMultiplier) + Vector128.Create(NoiseConstants.PcgIncrement);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Slot(Vector128<uint> x, Vector128<uint> y, Vector128<uint> z)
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FourSlopes EdgeOf(Vector128<int> slot)
    {
        var (first, second) = (Vector128<int>.One - ((slot & Vector128<int>.One) << 1), Vector128<int>.One - (slot & Vector128.Create(2)));
        var axes = slot & Vector128.Create(12);
        var (isXz, isYz) = (Vector128.Equals(axes, Vector128.Create(4)), Vector128.Equals(axes, Vector128.Create(8)));
        return new FourSlopes(
            Real(Vector128.AndNot(first, isYz)),
            Real(Vector128.ConditionalSelect(isYz, first, Vector128.AndNot(second, isXz))),
            Real(second & (isXz | isYz)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> Ramp(Vector128<int> slot, Vector256<double> dx, Vector256<double> dy, Vector256<double> dz) => Ramp(slot, dx, dy, dz, out _);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> Ramp(Vector128<int> slot, Vector256<double> dx, Vector256<double> dy, Vector256<double> dz, out FourSlopes edge)
    {
        edge = EdgeOf(slot);
        return (edge.X * dx) + (edge.Y * dy) + (edge.Z * dz);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> Lerp(Vector256<double> t, Vector256<double> from, Vector256<double> to) => from + (t * (to - from));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> Blend(
        Vector256<double> a000, Vector256<double> a100, Vector256<double> a010, Vector256<double> a110,
        Vector256<double> a001, Vector256<double> a101, Vector256<double> a011, Vector256<double> a111,
        Vector256<double> u, Vector256<double> v, Vector256<double> w) =>
        Lerp(w, Lerp(v, Lerp(u, a000, a100), Lerp(u, a010, a110)), Lerp(v, Lerp(u, a001, a101), Lerp(u, a011, a111)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> Fade(Vector256<double> t) => t * t * t * ((t * ((t * 6) - Vector256.Create(15.0))) + Vector256.Create(10.0));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> FadeSlope(Vector256<double> t)
    {
        var s = t * (t - Vector256<double>.One);
        return s * 30 * s;
    }
}
