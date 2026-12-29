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
/// <para>
/// With a <see cref="Period"/>, octave <c>k</c> repeats every <c>Period · 2^k</c> of its cells, so the sum repeats every
/// <c>Period / Frequency</c> units of input along each axis: a tile of that size continues across its opposite edges.
/// The offsets shift each octave by less than a cell, which keeps the repeat. <see cref="Ridged(double3, out double3)"/>
/// sums <c>1 − |noise|</c> per octave instead, for creases along the noise's zeros.
/// </para>
/// </remarks>
[Deterministic]
public sealed class Fbm
{
    private readonly NoiseKey[] _keys;
    private readonly double3[] _offsets;
    private readonly double[] _frequencies;
    private readonly double[] _amplitudes;
    private readonly uint[] _periods;

    /// <summary>fBm of <paramref name="octaves"/> octaves from a Seed.</summary>
    /// <param name="seed">Picks the fields and offsets.</param>
    /// <param name="octaves">Octaves, from 0 to 32.</param>
    /// <param name="frequency">The first octave's lattice cells per unit of input.</param>
    /// <param name="amplitude">The first octave's amplitude: a noise value of 1 gives this much.</param>
    /// <param name="period">The first octave's repeat in its lattice cells, doubling per octave; 0 for none.</param>
    /// <exception cref="ArgumentOutOfRangeException">Octaves outside 0 to 32, a frequency or amplitude that is not
    /// a positive finite number, or a period whose finest octave's repeat passes 2^31 cells.</exception>
    public Fbm(Seed seed, int octaves, double frequency, double amplitude, uint period = 0)
        : this(seed, octaves, frequency, amplitude, period, gain: 0.5, first: 0)
    {
    }

    /// <summary>fBm whose octaves fall off by another factor, or that leaves out the first octaves of a longer sum.</summary>
    /// <param name="seed">Picks the fields and offsets.</param>
    /// <param name="octaves">Octaves, from 0 to 32.</param>
    /// <param name="frequency">The first octave's lattice cells per unit of input.</param>
    /// <param name="amplitude">The first octave's amplitude.</param>
    /// <param name="period">As in the public constructor.</param>
    /// <param name="gain">Each octave's amplitude over the one before.</param>
    /// <param name="first">Which of the Seed's octaves the first one is: two sums of one Seed share the fields of octaves of
    /// the same number.</param>
    internal Fbm(Seed seed, int octaves, double frequency, double amplitude, uint period, double gain, int first)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)octaves, 32u, nameof(octaves));
        if (period != 0 && octaves > 0 && ((ulong)period << (octaves - 1)) > (1UL << 31))
        {
            throw new ArgumentOutOfRangeException(nameof(period), period, "The finest octave's period passes 2^31 cells: use fewer octaves or a smaller period.");
        }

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
        Period = period;
        _keys = new NoiseKey[octaves];
        _periods = new uint[octaves];
        _offsets = new double3[octaves];
        _frequencies = new double[octaves];
        _amplitudes = new double[octaves];
        var bound = 0.0;
        for (var k = 0; k < octaves; k++)
        {
            var octave = seed.At((ulong)(first + k));
            _keys[k] = NoiseKey.From(octave);
            _offsets[k] = new double3(octave.At(1).ToUnitDouble(), octave.At(2).ToUnitDouble(), octave.At(3).ToUnitDouble());
            _frequencies[k] = frequency * (1L << k);
            _amplitudes[k] = k == 0 ? amplitude : _amplitudes[k - 1] * gain;
            _periods[k] = period << k;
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

    /// <summary>The first octave's repeat in its lattice cells, or 0 for none.</summary>
    public uint Period { get; }

    /// <summary>An octave's lattice cells per unit of input, and its amplitude.</summary>
    internal (double Frequency, double Amplitude) OctaveAt(int k) => (_frequencies[k], _amplitudes[k]);

    /// <summary>An octave's field, and where in its lattice the input's origin lies.</summary>
    internal (NoiseKey Key, double3 Offset) FieldAt(int k) => (_keys[k], _offsets[k]);

    /// <summary>No value is larger in magnitude.</summary>
    public double Bound { get; }

    /// <summary>The octaves as a shader takes them, in float: the first <see cref="Octaves"/> entries of
    /// <paramref name="octaves"/>.</summary>
    /// <exception cref="ArgumentException">The span is shorter than <see cref="Octaves"/>.</exception>
    public void WriteOctaves(Span<NoiseOctave> octaves)
    {
        if (octaves.Length < _keys.Length)
        {
            throw new ArgumentException($"Expected room for {_keys.Length} octaves, got {octaves.Length}.", nameof(octaves));
        }

        for (var k = 0; k < _keys.Length; k++)
        {
            var offset = _offsets[k];
            octaves[k] = new NoiseOctave(
                _keys[k], new float3((float)offset.X, (float)offset.Y, (float)offset.Z), (float)_frequencies[k], (float)_amplitudes[k], _periods[k]);
        }
    }

    /// <summary>The value at a point.</summary>
    public double Sample(double3 point)
    {
        var sum = 0.0;
        for (var k = 0; k < _keys.Length; k++)
        {
            sum += _amplitudes[k] * (_periods[k] == 0
                ? GradientNoise.Sample(_keys[k], (point * _frequencies[k]) + _offsets[k])
                : GradientNoise.Sample(_keys[k], (point * _frequencies[k]) + _offsets[k], Repeat(k), out _));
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
            sum += _amplitudes[k] * Octave(k, (point * _frequencies[k]) + _offsets[k], out var g);
            gradient += g * (_amplitudes[k] * _frequencies[k]);
        }

        return sum;
    }

    /// <summary>Ridged fBm at a point: the sum of <c>amplitude · 2^-k · (1 − |noise|)</c>, and its gradient there.</summary>
    /// <remarks>Where an octave's noise is exactly zero, its gradient's sign is taken as for a positive value.</remarks>
    public double Ridged(double3 point, out double3 gradient)
    {
        var sum = 0.0;
        gradient = default;
        for (var k = 0; k < _keys.Length; k++)
        {
            var n = Octave(k, (point * _frequencies[k]) + _offsets[k], out var g);
            var negative = n < 0;
            sum += _amplitudes[k] * (1 - (negative ? -n : n));
            gradient -= g * ((negative ? -1.0 : 1.0) * (_amplitudes[k] * _frequencies[k]));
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
                value += _amplitudes[k] * Octave(k, (centre * _frequencies[k]) + _offsets[k], out var g);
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

    /// <summary>Octave <paramref name="k"/>'s own noise at an unscaled point, before its amplitude.</summary>
    internal double OctaveNoise(int k, double3 point) => Octave(k, (point * _frequencies[k]) + _offsets[k], out _);

    private double Octave(int k, double3 point, out double3 gradient) => _periods[k] == 0
        ? GradientNoise.Sample(_keys[k], point, out gradient)
        : GradientNoise.Sample(_keys[k], point, Repeat(k), out gradient);

    private uint3 Repeat(int k) => new(_periods[k], _periods[k], _periods[k]);
}
