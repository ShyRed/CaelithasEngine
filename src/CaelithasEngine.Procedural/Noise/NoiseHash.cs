using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Noise;

/// <summary>
/// The counter-based integer hashes behind every noise function: Jarzynski and Olano's <c>pcg3d</c> and <c>pcg4d</c>
/// (JCGT 9(3), 2020; MIT, restated). Exact on every CPU and GPU.
/// </summary>
/// <remarks>
/// Only 32-bit unsigned multiplies, adds, xors and logical right shifts, which wrap the same in C# and SPIR-V: no
/// <c>%</c>, no signed shift. So the shader copy gives the same words bit for bit, and a parity probe may demand that.
/// </remarks>
[Deterministic]
public static class NoiseHash
{
    /// <summary>Three words from three: <c>pcg3d</c>.</summary>
    public static uint3 Pcg3d(uint3 value)
    {
        var x = (value.X * NoiseConstants.PcgMultiplier) + NoiseConstants.PcgIncrement;
        var y = (value.Y * NoiseConstants.PcgMultiplier) + NoiseConstants.PcgIncrement;
        var z = (value.Z * NoiseConstants.PcgMultiplier) + NoiseConstants.PcgIncrement;
        x += y * z;
        y += z * x;
        z += x * y;
        x ^= x >> NoiseConstants.PcgShift;
        y ^= y >> NoiseConstants.PcgShift;
        z ^= z >> NoiseConstants.PcgShift;
        x += y * z;
        y += z * x;
        z += x * y;
        return new uint3(x, y, z);
    }

    /// <summary>Four words from four: <c>pcg4d</c>, for per-instance values such as scale, turn and wind phase.</summary>
    public static uint4 Pcg4d(uint4 value)
    {
        var x = (value.X * NoiseConstants.PcgMultiplier) + NoiseConstants.PcgIncrement;
        var y = (value.Y * NoiseConstants.PcgMultiplier) + NoiseConstants.PcgIncrement;
        var z = (value.Z * NoiseConstants.PcgMultiplier) + NoiseConstants.PcgIncrement;
        var w = (value.W * NoiseConstants.PcgMultiplier) + NoiseConstants.PcgIncrement;
        x += y * w;
        y += z * x;
        z += x * y;
        w += y * z;
        x ^= x >> NoiseConstants.PcgShift;
        y ^= y >> NoiseConstants.PcgShift;
        z ^= z >> NoiseConstants.PcgShift;
        w ^= w >> NoiseConstants.PcgShift;
        x += y * w;
        y += z * x;
        z += x * y;
        w += y * z;
        return new uint4(x, y, z, w);
    }

    /// <summary>A hash word as a fraction in [0, 1): its top 24 bits times 2^-24, exact in float and double.</summary>
    public static float ToUnit(uint word) => (word >> NoiseConstants.UnitShift) * NoiseConstants.UnitScale;

    /// <summary>A lattice cell, wrapped into [0, <paramref name="period"/>) as a floor modulo, with unsigned remainders
    /// only (a signed <c>%</c> of a negative is undefined in Vulkan).</summary>
    internal static uint Wrap(int cell, uint period) =>
        cell >= 0 ? (uint)cell % period : period - 1 - ((uint)(-(cell + 1)) % period);

    /// <summary>The cell after a wrapped one, wrapped.</summary>
    internal static uint Next(uint wrapped, uint period) => wrapped + 1 == period ? 0 : wrapped + 1;
}
