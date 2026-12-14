using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Noise;

/// <summary>
/// Domain-warped gradient noise: three <see cref="GradientNoise"/> fields push the point, and a fourth is read where it
/// lands. Its gradient follows by the chain rule.
/// </summary>
/// <remarks>
/// The value at <c>p</c> is <c>n(q)</c> with <c>q = p + strength · (nx(p), ny(p), nz(p))</c>. Its gradient is
/// <c>Jᵀ ∇n(q)</c>, where <c>J = I + strength · [∇nx; ∇ny; ∇nz]</c>, written out per component. Immutable and
/// allocation-free; any thread may sample it.
/// </remarks>
[Deterministic]
public sealed class DomainWarp
{
    /// <summary>A warp from a Seed: <c>seed.At(0)</c> to <c>seed.At(2)</c> push, <c>seed.At(3)</c> is read.</summary>
    /// <param name="seed">Picks the four fields.</param>
    /// <param name="strength">How far the point moves per unit of noise, in lattice cells; finite.</param>
    /// <exception cref="ArgumentOutOfRangeException">The strength is not finite.</exception>
    public DomainWarp(Seed seed, double strength)
    {
        if (!double.IsFinite(strength))
        {
            throw new ArgumentOutOfRangeException(nameof(strength), strength, "Expected a finite warp strength.");
        }

        WarpX = NoiseKey.From(seed.At(0));
        WarpY = NoiseKey.From(seed.At(1));
        WarpZ = NoiseKey.From(seed.At(2));
        Target = NoiseKey.From(seed.At(3));
        Strength = strength;
    }

    /// <summary>The field that pushes along x.</summary>
    public NoiseKey WarpX { get; }

    /// <summary>The field that pushes along y.</summary>
    public NoiseKey WarpY { get; }

    /// <summary>The field that pushes along z.</summary>
    public NoiseKey WarpZ { get; }

    /// <summary>The field read at the warped point.</summary>
    public NoiseKey Target { get; }

    /// <summary>How far the point moves per unit of noise, in lattice cells.</summary>
    public double Strength { get; }

    /// <summary>The value at a point, and its gradient there.</summary>
    public double Sample(double3 point, out double3 gradient)
    {
        var s = Strength;
        var nx = GradientNoise.Sample(WarpX, point, out var gx);
        var ny = GradientNoise.Sample(WarpY, point, out var gy);
        var nz = GradientNoise.Sample(WarpZ, point, out var gz);
        var warped = new double3(point.X + (s * nx), point.Y + (s * ny), point.Z + (s * nz));
        var value = GradientNoise.Sample(Target, warped, out var g);
        gradient = new double3(
            g.X + (s * ((g.X * gx.X) + (g.Y * gy.X) + (g.Z * gz.X))),
            g.Y + (s * ((g.X * gx.Y) + (g.Y * gy.Y) + (g.Z * gz.Y))),
            g.Z + (s * ((g.X * gx.Z) + (g.Y * gy.Z) + (g.Z * gz.Z))));
        return value;
    }
}
