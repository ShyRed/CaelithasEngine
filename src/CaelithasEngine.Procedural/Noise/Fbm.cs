using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Noise;

/// <summary>
/// Fractional Brownian motion: octaves of <see cref="GradientNoise"/>, each at twice the frequency and half the
/// amplitude of the one before, with its gradient and a conservative range over any ball.
/// </summary>
/// <remarks>
/// <para>
/// Octave <c>k</c> reads its own field (<see cref="NoiseKey.From"/> of <c>seed.At(k)</c>) at
/// <c>point · frequency · 2^k + offset_k</c>, where the offset, from the same Seed, moves the octaves' lattices apart so
/// their zeros never line up. The value is the sum of <c>amplitude · 2^-k · noise</c>. Immutable, so any thread may
/// sample it at once; sampling allocates nothing.
/// </para>
/// <para>
/// <see cref="Range"/> bounds every value in a ball without sampling it: an octave whose cells are much larger than the
/// ball is sampled once at the centre and bounded by its Taylor expansion, using the summed gradient and
/// <see cref="GradientNoise.MaxCurvature"/>; any other octave by <see cref="GradientNoise.MaxValue"/>. So the range
/// shrinks with the ball, at the cost of one sample of the octaves coarser than it.
/// </para>
/// </remarks>
[Deterministic]
public sealed class Fbm
{
    private readonly NoiseKey[] _keys;
    private readonly double3[] _offsets;
    private readonly double[] _frequencies;
    private readonly double[] _amplitudes;

    /// <summary>fBm of <paramref name="octaves"/> octaves from a Seed.</summary>
    /// <param name="seed">Picks the fields and offsets.</param>
    /// <param name="octaves">Octaves, from 0 to 32.</param>
    /// <param name="frequency">The first octave's lattice cells per unit of input.</param>
    /// <param name="amplitude">The first octave's amplitude: a noise value of 1 gives this much.</param>
    /// <exception cref="ArgumentOutOfRangeException">Octaves outside 0 to 32, or a frequency or amplitude that is not
    /// a positive finite number.</exception>
    public Fbm(Seed seed, int octaves, double frequency, double amplitude)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)octaves, 32u, nameof(octaves));
        if (!(double.IsFinite(frequency) && frequency > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Expected a positive finite frequency.");
        }

        if (!(double.IsFinite(amplitude) && amplitude > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(amplitude), amplitude, "Expected a positive finite amplitude.");
        }

        Octaves = octaves;
        Frequency = frequency;
        Amplitude = amplitude;
        _keys = new NoiseKey[octaves];
        _offsets = new double3[octaves];
        _frequencies = new double[octaves];
        _amplitudes = new double[octaves];
        var bound = 0.0;
        for (var k = 0; k < octaves; k++)
        {
            var octave = seed.At((ulong)k);
            _keys[k] = NoiseKey.From(octave);
            _offsets[k] = new double3(octave.At(1).ToUnitDouble(), octave.At(2).ToUnitDouble(), octave.At(3).ToUnitDouble());
            _frequencies[k] = frequency * (1L << k);
            _amplitudes[k] = amplitude / (1L << k);
            bound += _amplitudes[k] * GradientNoise.MaxValue;
        }

        Bound = bound;
    }

    /// <summary>The octaves.</summary>
    public int Octaves { get; }

    /// <summary>The first octave's lattice cells per unit of input.</summary>
    public double Frequency { get; }

    /// <summary>The first octave's amplitude.</summary>
    public double Amplitude { get; }

    /// <summary>No value is larger in magnitude.</summary>
    public double Bound { get; }

    /// <summary>The value at a point.</summary>
    public double Sample(double3 point)
    {
        var sum = 0.0;
        for (var k = 0; k < _keys.Length; k++)
        {
            sum += _amplitudes[k] * GradientNoise.Sample(_keys[k], (point * _frequencies[k]) + _offsets[k]);
        }

        return sum;
    }

    /// <summary>The value at a point, and its gradient there per unit of input.</summary>
    public double Sample(double3 point, out double3 gradient)
    {
        var sum = 0.0;
        gradient = default;
        for (var k = 0; k < _keys.Length; k++)
        {
            sum += _amplitudes[k] * GradientNoise.Sample(_keys[k], (point * _frequencies[k]) + _offsets[k], out var g);
            gradient += g * (_amplitudes[k] * _frequencies[k]);
        }

        return sum;
    }

    /// <summary>Conservative bounds on every value within <paramref name="reach"/> of <paramref name="centre"/>.</summary>
    public (double Min, double Max) Range(double3 centre, double reach)
    {
        var value = 0.0;
        var gradient = default(double3);
        var slack = 0.0;
        for (var k = 0; k < _keys.Length; k++)
        {
            // The octave's reach in its own lattice cells. Its Taylor bound is |gradient|·r + MaxCurvature·r²/2, at
            // worst MaxSlope·r + MaxCurvature·r²/2: sample it only where that beats the value bound.
            var r = reach * _frequencies[k];
            var curvature = 0.5 * GradientNoise.MaxCurvature * r * r;
            if ((GradientNoise.MaxSlope * r) + curvature < GradientNoise.MaxValue)
            {
                value += _amplitudes[k] * GradientNoise.Sample(_keys[k], (centre * _frequencies[k]) + _offsets[k], out var g);
                gradient += g * (_amplitudes[k] * _frequencies[k]);
                slack += _amplitudes[k] * curvature;
            }
            else
            {
                slack += _amplitudes[k] * GradientNoise.MaxValue;
            }
        }

        // A few ulps for the rounding of the sums above.
        var width = (Math.Sqrt((gradient.X * gradient.X) + (gradient.Y * gradient.Y) + (gradient.Z * gradient.Z)) * reach)
            + slack + ((Math.Abs(value) + Bound) * 1e-14);
        return (Math.Max(value - width, -Bound), Math.Min(value + width, Bound));
    }
}
