using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Noise;

/// <summary>How far a GPU's noise matches the CPU's, as the parity probe grades it.</summary>
public enum NoiseParity
{
    /// <summary>Not graded yet, or no probe ran.</summary>
    Unknown,

    /// <summary>Every hash word matches the <see cref="FloatNoise"/> twin, and every float matches it bit for bit or
    /// differs only as flushing denormals to zero can make it (by under 2^-124; zeros of either sign count as
    /// equal).</summary>
    Exact,

    /// <summary>Every hash word matches, and every float value is within the tolerance of the <c>double</c> path, but
    /// some differ from the twin by more than flushed denormals explain: the device rounds differently, such as by fusing
    /// a multiply and an add.</summary>
    Bounded,

    /// <summary>A hash word differs, a value is outside the tolerance, or the shader is another noise version. GPU work
    /// that must match the CPU falls back to the CPU.</summary>
    Failed,
}

/// <summary>One noise kind's result in a <see cref="NoiseProbeReport"/>.</summary>
/// <param name="Name">The kind, such as <c>gradient</c> or <c>pcg3d</c>.</param>
/// <param name="TwinMismatches">Points whose GPU words differ from the twin's by more than flushed denormals explain.</param>
/// <param name="Flushed">Points whose GPU words differ from the twin's only as flushing denormals to zero can make
/// them, which <see cref="NoiseParity.Exact"/> allows.</param>
/// <param name="WorstError">The largest absolute difference from the <c>double</c> path over the kind's values and
/// gradients; 0 for hashes.</param>
/// <param name="WorstRatio">The largest such difference as a fraction of its tolerance: above 1 fails.</param>
public readonly record struct NoiseProbeKind(string Name, int TwinMismatches, int Flushed, double WorstError, double WorstRatio);

/// <summary>What the parity probe found: the grade, and per kind the twin mismatches and the worst error.</summary>
/// <param name="Parity">The grade.</param>
/// <param name="Points">How many points were compared.</param>
/// <param name="Kinds">Per noise kind, in output order.</param>
/// <param name="Problem">Why the grade is <see cref="NoiseParity.Failed"/>, or empty.</param>
public sealed record NoiseProbeReport(NoiseParity Parity, int Points, ImmutableArray<NoiseProbeKind> Kinds, string Problem)
{
    /// <summary>One line per kind, for a log or a test's output.</summary>
    public override string ToString()
    {
        var text = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{Parity} over {Points} points{(Problem.Length > 0 ? ": " + Problem : "")}");
        foreach (var kind in Kinds)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n  {kind.Name}: {kind.TwinMismatches} twin mismatches ({kind.Flushed} flushed), worst error {kind.WorstError:E2} ({kind.WorstRatio:P1} of tolerance)");
        }

        return text.ToString();
    }
}

/// <summary>
/// The parity probe's CPU half: a fixed point set, the setup a shader reads, the <see cref="FloatNoise"/> twin's
/// expected words and the grading of a GPU's words against the twin and the <c>double</c> path.
/// </summary>
/// <remarks>
/// <para>
/// The points come from <see cref="NoiseHash.Pcg3d"/> of their index, so nothing is stored: a quarter spread over
/// ±64 cells, a quarter on or just beside cell faces (ties for floor), a quarter a few cells from ±2^20, and a quarter of
/// tiny magnitudes down to 2^-126 and zero. Any prefix is a fair sample: the start-up probe takes the first 64.
/// </para>
/// <para>
/// Each point gives <see cref="WordsPerPoint"/> words: <c>pcg3d</c> of its cell XOR the key (3), <c>pcg4d</c> of its cell
/// and index (4), then value and gradient (4 each) of gradient noise, periodic gradient noise, fBm, ridged fBm and the
/// domain warp, Worley's F1² and F2² (2), periodic Worley (2), and <see cref="NoiseConstants.Version"/>.
/// </para>
/// <para>
/// Tolerance against the <c>double</c> path: 1e-5 per unit of noise for values and 1e-4 for gradients, plus, for the
/// kinds that scale or move their input (fBm, ridged, the warp), what rounding that input in float can change, bounded
/// by <see cref="GradientNoise.MaxSlope"/> and <see cref="GradientNoise.MaxCurvature"/>. Far from the origin that term
/// dominates, as it must: float input has less precision there.
/// </para>
/// </remarks>
[Deterministic]
public static class NoiseProbe
{
    /// <summary>Points in the full probe set.</summary>
    public const int MaxPoints = 4096;

    /// <summary>Points the start-up probe takes.</summary>
    public const int StartupPoints = 64;

    /// <summary>Output words per point.</summary>
    public const int WordsPerPoint = 32;

    /// <summary>Octaves of each of the probe's fBm and ridged fBm.</summary>
    public const int Octaves = 4;

    /// <summary>Words of setup: keys, periods, the warp and both octave lists.</summary>
    public const int SetupWords = 21 + (2 * Octaves * 9);

    private const double ValueTolerance = 1e-5;
    private const double GradientTolerance = 1e-4;
    private const double Root3 = 1.7320508075688772;
    private const double FloatStep = 1.0 / (1 << 23);

    // A flushed denormal is below 2^-126. On lavapipe and an RTX 5090 every word it changed moved by under 2^-126
    // (at most 1.1e-38), including tiny normal results of a flushed intermediate; this allows four times that. A fused
    // multiply-add instead moves a result by at least an ulp, which is above this for any result over 2^-101.
    private const float FlushLimit = 4.7019774e-38f; // 2^-124

    private static readonly NoiseKey Key = NoiseKey.From(Seed.From(2026));
    private static readonly uint3 Period = new(5, 7, 3);
    private static readonly Fbm FbmField = new(Seed.From(7), Octaves, frequency: 1, amplitude: 1);
    private static readonly Fbm RidgedField = new(Seed.From(8), Octaves, frequency: 0.5, amplitude: 0.5, period: 6);
    private static readonly DomainWarp Warp = new(Seed.From(9), strength: 0.75);

    private static readonly string[] KindNames = ["pcg3d", "pcg4d", "gradient", "periodic gradient", "fbm", "ridged", "warp", "worley", "periodic worley"];

    /// <summary>The first <c>points.Length</c> points of the set, at most <see cref="MaxPoints"/>; w is 0.</summary>
    public static void WritePoints(Span<float4> points)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(points.Length, MaxPoints, nameof(points));
        for (var i = 0; i < points.Length; i++)
        {
            var h = NoiseHash.Pcg3d(new uint3((uint)i, 0x9E3779B9u, 0x85EBCA6Bu));
            points[i] = (i & 3) switch
            {
                0 => new float4(Spread(h.X), Spread(h.Y), Spread(h.Z), 0),
                1 => new float4(Face(h.X), Face(h.Y), Face(h.Z), 0),
                2 => new float4(Far(h.X), Far(h.Y), Far(h.Z), 0),
                _ => new float4(Tiny(h.X), Tiny(h.Y), Tiny(h.Z), 0),
            };
        }

        // Within ±64 cells, in steps of 2^-17.
        static float Spread(uint h) => ((int)(h >> 8) - (1 << 23)) * (1f / (1 << 17));

        // On a cell face within ±1,000 cells, or within ±7 cells a step of 2^-20 either side of one, or the largest normal
        // float before the next.
        static float Face(uint h)
        {
            var near = (float)((int)(h % 15) - 7);
            return (h >> 28) switch
            {
                < 4 => (int)(h % 2001) - 1000,
                < 7 => near + (1f / (1 << 20)),
                < 10 => near - (1f / (1 << 20)),
                // Below the face at 0 the largest float is a denormal, which a GPU without DenormPreserve reads as zero.
                _ => near == -1 ? -1f / (1 << 24) : MathF.BitDecrement(near + 1),
            };
        }

        // A few cells from ±2^20, in eighths, the finest step there.
        static float Far(uint h) => ((h & 1) == 0 ? 1 : -1) * ((1 << 20) + ((int)((h >> 1) & 0x3F) - 32) + (((h >> 7) & 7) * 0.125f));

        // ±2^-e for e in 1 to 126, or zero.
        static float Tiny(uint h)
        {
            var e = (int)((h >> 8) % 127);
            return e == 0 ? 0 : ((h & 1) == 0 ? 1 : -1) * BitConverter.Int32BitsToSingle((127 - e) << 23);
        }
    }

    /// <summary>The setup the probe shader reads, <see cref="SetupWords"/> words: floats as their bits.</summary>
    public static void WriteSetup(Span<uint> setup)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(setup.Length, SetupWords, nameof(setup));
        Span<NoiseOctave> octaves = stackalloc NoiseOctave[Octaves];
        Write3(setup, 0, Key);
        (setup[3], setup[4], setup[5]) = (Period.X, Period.Y, Period.Z);
        Write3(setup, 6, Warp.WarpX);
        Write3(setup, 9, Warp.WarpY);
        Write3(setup, 12, Warp.WarpZ);
        Write3(setup, 15, Warp.Target);
        setup[18] = BitConverter.SingleToUInt32Bits((float)Warp.Strength);
        setup[19] = Octaves;
        setup[20] = Octaves;
        FbmField.WriteOctaves(octaves);
        WriteOctaves(setup[21..], octaves);
        RidgedField.WriteOctaves(octaves);
        WriteOctaves(setup[(21 + (Octaves * 9))..], octaves);

        static void Write3(Span<uint> words, int at, NoiseKey key) => (words[at], words[at + 1], words[at + 2]) = (key.X, key.Y, key.Z);

        static void WriteOctaves(Span<uint> words, ReadOnlySpan<NoiseOctave> octaves)
        {
            for (var k = 0; k < octaves.Length; k++)
            {
                var o = octaves[k];
                var w = words.Slice(k * 9, 9);
                Write3(w, 0, o.Key);
                w[3] = BitConverter.SingleToUInt32Bits(o.Offset.X);
                w[4] = BitConverter.SingleToUInt32Bits(o.Offset.Y);
                w[5] = BitConverter.SingleToUInt32Bits(o.Offset.Z);
                w[6] = BitConverter.SingleToUInt32Bits(o.Frequency);
                w[7] = BitConverter.SingleToUInt32Bits(o.Amplitude);
                w[8] = o.Period;
            }
        }
    }

    /// <summary>The <see cref="FloatNoise"/> twin's words for each point: what an exact GPU writes.</summary>
    public static void WriteExpected(ReadOnlySpan<float4> points, Span<uint> words)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(words.Length, points.Length * WordsPerPoint, nameof(words));
        Span<NoiseOctave> fbm = stackalloc NoiseOctave[Octaves];
        Span<NoiseOctave> ridged = stackalloc NoiseOctave[Octaves];
        FbmField.WriteOctaves(fbm);
        RidgedField.WriteOctaves(ridged);
        var strength = (float)Warp.Strength;
        for (var i = 0; i < points.Length; i++)
        {
            var p = new float3(points[i].X, points[i].Y, points[i].Z);
            var w = words.Slice(i * WordsPerPoint, WordsPerPoint);
            var cell = new uint3((uint)(int)MathF.Floor(p.X), (uint)(int)MathF.Floor(p.Y), (uint)(int)MathF.Floor(p.Z));
            var h3 = NoiseHash.Pcg3d(new uint3(cell.X ^ Key.X, cell.Y ^ Key.Y, cell.Z ^ Key.Z));
            var h4 = NoiseHash.Pcg4d(new uint4(cell.X, cell.Y, cell.Z, (uint)i));
            (w[0], w[1], w[2]) = (h3.X, h3.Y, h3.Z);
            (w[3], w[4], w[5], w[6]) = (h4.X, h4.Y, h4.Z, h4.W);
            Put(w, 7, FloatNoise.Gradient(Key, p, out var g), g);
            Put(w, 11, FloatNoise.Gradient(Key, p, Period, out g), g);
            Put(w, 15, FloatNoise.Fbm(fbm, p, out g), g);
            Put(w, 19, FloatNoise.Ridged(ridged, p, out g), g);
            Put(w, 23, FloatNoise.Warp(Warp.WarpX, Warp.WarpY, Warp.WarpZ, Warp.Target, strength, p, out g), g);
            var f = FloatNoise.Worley(Key, p);
            (w[27], w[28]) = (Bits(f.X), Bits(f.Y));
            f = FloatNoise.Worley(Key, p, Period);
            (w[29], w[30]) = (Bits(f.X), Bits(f.Y));
            w[31] = NoiseConstants.Version;
        }

        static void Put(Span<uint> w, int at, float value, float3 gradient) =>
            (w[at], w[at + 1], w[at + 2], w[at + 3]) = (Bits(value), Bits(gradient.X), Bits(gradient.Y), Bits(gradient.Z));
    }

    /// <summary>Grades a GPU's words for <paramref name="points"/> against the twin and the <c>double</c> path.</summary>
    /// <param name="points">The points the GPU sampled, a prefix of <see cref="WritePoints"/>.</param>
    /// <param name="gpu">The GPU's words, <see cref="WordsPerPoint"/> per point.</param>
    public static NoiseProbeReport Grade(ReadOnlySpan<float4> points, ReadOnlySpan<uint> gpu)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gpu.Length, points.Length * WordsPerPoint, nameof(gpu));
        var expected = new uint[points.Length * WordsPerPoint];
        WriteExpected(points, expected);
        var tally = new Tally();
        for (var i = 0; i < points.Length; i++)
        {
            var p = new double3(points[i].X, points[i].Y, points[i].Z);
            var w = gpu.Slice(i * WordsPerPoint, WordsPerPoint);
            var e = expected.AsSpan(i * WordsPerPoint, WordsPerPoint);
            tally.Point = i;
            if (w[31] != NoiseConstants.Version)
            {
                tally.Fail($"the shader is noise version {w[31]}, the CPU {NoiseConstants.Version}");
            }

            tally.Hash(0, w[..3], e[..3]);
            tally.Hash(1, w[3..7], e[3..7]);
            var scale = Math.Max(Math.Abs(p.X), Math.Max(Math.Abs(p.Y), Math.Abs(p.Z)));
            tally.Compare(2, w[7..11], e[7..11], GradientNoise.Sample(Key, p, out var g), g, ValueTolerance, GradientTolerance);
            tally.Compare(3, w[11..15], e[11..15], GradientNoise.Sample(Key, p, Period, out g), g, ValueTolerance, GradientTolerance);
            var (fbmValue, fbmGradient) = Tolerance(FbmField, p, scale, ridged: false);
            tally.Compare(4, w[15..19], e[15..19], FbmField.Sample(p, out g), g, fbmValue, fbmGradient);
            var (ridgedValue, ridgedGradient) = Tolerance(RidgedField, p, scale, ridged: true);
            tally.Compare(5, w[19..23], e[19..23], RidgedField.Ridged(p, out g), g, ridgedValue, ridgedGradient);

            // The warped point rounds in float, and the warp fields' own errors move it too.
            var s = Warp.Strength;
            var moved = Root3 * ((FloatStep * (scale + s)) + (s * ValueTolerance));
            var stretch = 1 + (3 * s * GradientNoise.MaxSlope);
            tally.Compare(
                6, w[23..27], e[23..27], Warp.Sample(p, out g), g,
                ValueTolerance + (GradientNoise.MaxSlope * moved), (GradientTolerance + (GradientNoise.MaxCurvature * moved)) * stretch);
            tally.Compare(7, w[27..29], e[27..29], WorleyNoise.Sample(Key, p));
            tally.Compare(8, w[29..31], e[29..31], WorleyNoise.Sample(Key, p, Period));
        }

        var kinds = ImmutableArray.CreateBuilder<NoiseProbeKind>(KindNames.Length);
        var exact = true;
        for (var kind = 0; kind < KindNames.Length; kind++)
        {
            kinds.Add(new NoiseProbeKind(KindNames[kind], tally.Mismatches[kind], tally.Flushed[kind], tally.Worst[kind], tally.Ratios[kind]));
            exact &= tally.Mismatches[kind] == 0;
        }

        var parity = tally.Problem.Length > 0 ? NoiseParity.Failed : exact ? NoiseParity.Exact : NoiseParity.Bounded;
        return new NoiseProbeReport(parity, points.Length, kinds.MoveToImmutable(), tally.Problem);
    }

    // Bit for bit, but a zero of either sign equals a zero; Flushed if the only differences are what flushing
    // denormals to zero explains.
    private static Match Against(ReadOnlySpan<uint> gpu, ReadOnlySpan<uint> twin)
    {
        var match = Match.Same;
        for (var i = 0; i < gpu.Length; i++)
        {
            if (gpu[i] == twin[i] || ((gpu[i] | twin[i]) & 0x7FFFFFFFu) == 0)
            {
                continue;
            }

            var difference = MathF.Abs(BitConverter.UInt32BitsToSingle(gpu[i]) - BitConverter.UInt32BitsToSingle(twin[i]));
            if (!(difference < FlushLimit))
            {
                return Match.Differs;
            }

            match = Match.Flushed;
        }

        return match;
    }

    // What rounding an octave's input in float can change: p·f and the offset's add each round by half a step of
    // their result, and the offset itself by half a step of 1. A ridged octave whose noise is that close to zero may
    // have its crease on the other side in float: its gradient may then flip, by twice its largest slope.
    private static (double Value, double Gradient) Tolerance(Fbm fbm, double3 point, double scale, bool ridged)
    {
        var value = 0.0;
        var gradient = 0.0;
        var amplitude = fbm.Amplitude;
        var frequency = fbm.Frequency;
        for (var k = 0; k < fbm.Octaves; k++)
        {
            var moved = Root3 * FloatStep * ((scale * frequency) + 1);
            value += amplitude * (ValueTolerance + (GradientNoise.MaxSlope * moved));
            gradient += amplitude * frequency * (GradientTolerance + (GradientNoise.MaxCurvature * moved));
            if (ridged && Math.Abs(fbm.OctaveNoise(k, point)) <= ValueTolerance + (GradientNoise.MaxSlope * moved))
            {
                gradient += amplitude * frequency * 2 * GradientNoise.MaxSlope;
            }

            amplitude *= 0.5;
            frequency *= 2;
        }

        return (value, gradient);
    }

    private static uint Bits(float value) => BitConverter.SingleToUInt32Bits(value);

    // Per kind: points that differ from the twin, the worst error against the double path and its share of the
    // tolerance; and the first problem found.
    private sealed class Tally
    {
        public int[] Mismatches { get; } = new int[KindNames.Length];

        public int[] Flushed { get; } = new int[KindNames.Length];

        public double[] Worst { get; } = new double[KindNames.Length];

        public double[] Ratios { get; } = new double[KindNames.Length];

        public string Problem { get; private set; } = "";

        public int Point { get; set; }

        public void Fail(string problem)
        {
            if (Problem.Length == 0)
            {
                Problem = problem;
            }
        }

        public void Hash(int kind, ReadOnlySpan<uint> gpu, ReadOnlySpan<uint> twin)
        {
            if (!gpu.SequenceEqual(twin))
            {
                Mismatches[kind]++;
                Fail($"{KindNames[kind]} differs at point {Point}");
            }
        }

        public void Compare(int kind, ReadOnlySpan<uint> gpu, ReadOnlySpan<uint> twin, double value, double3 gradient, double valueTolerance, double gradientTolerance)
        {
            Count(kind, gpu, twin);

            Score(kind, gpu[0], value, valueTolerance);
            Score(kind, gpu[1], gradient.X, gradientTolerance);
            Score(kind, gpu[2], gradient.Y, gradientTolerance);
            Score(kind, gpu[3], gradient.Z, gradientTolerance);
        }

        public void Compare(int kind, ReadOnlySpan<uint> gpu, ReadOnlySpan<uint> twin, double2 squared)
        {
            Count(kind, gpu, twin);

            Score(kind, gpu[0], squared.X, ValueTolerance);
            Score(kind, gpu[1], squared.Y, ValueTolerance);
        }

        private void Count(int kind, ReadOnlySpan<uint> gpu, ReadOnlySpan<uint> twin)
        {
            switch (Against(gpu, twin))
            {
                case Match.Differs:
                    Mismatches[kind]++;
                    break;
                case Match.Flushed:
                    Flushed[kind]++;
                    break;
            }
        }

        private void Score(int kind, uint bits, double reference, double tolerance)
        {
            var got = (double)BitConverter.UInt32BitsToSingle(bits);
            var error = double.IsFinite(got) ? Math.Abs(got - reference) : double.PositiveInfinity;
            Worst[kind] = Math.Max(Worst[kind], error);
            Ratios[kind] = Math.Max(Ratios[kind], error / tolerance);
            if (!(error <= tolerance))
            {
                Fail($"{KindNames[kind]} is {got} at point {Point}, the double path {reference}, beyond {tolerance:E2}");
            }
        }
    }

    private enum Match
    {
        Same,
        Flushed,
        Differs,
    }
}
