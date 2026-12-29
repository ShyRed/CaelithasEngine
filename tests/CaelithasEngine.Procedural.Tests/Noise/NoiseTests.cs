using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Noise;

/// <summary>
/// Gradient noise stays inside its stated value, slope and curvature bounds, and its analytic gradient is the
/// derivative of its value. fBm's range over a ball contains every value inside the ball, and shrinks with the ball.
/// These bounds are what terrain's Node bounds rest on. Every kind's gradient is its derivative, periodic kinds repeat,
/// each kind's output is pinned on both OSes, and the float twin stays within the parity probe's tolerance of the
/// double path, which the probe's grading relies on.
/// </summary>
public sealed class NoiseTests
{
    private static readonly Gen<double3> AnyPoint = Gen.Select(Gen.Double[-1e6, 1e6], Gen.Double[-1e6, 1e6], Gen.Double[-1e6, 1e6], (x, y, z) => new double3(x, y, z));

    [Fact]
    public void GradientNoise_AnyPoint_StaysInBoundsAndItsGradientIsItsDerivative()
    {
        var unit = Gen.Select(Gen.Double[-1, 1], Gen.Double[-1, 1], Gen.Double[-1, 1], (x, y, z) => new double3(x, y, z))
            .Where(u => Length(u) > 1e-3)
            .Select(u => u / Length(u));

        // Pinned: at |x| near 1e6 a double's step is about 1.2e-10, so point ± along · 1e-4 lands up to 1e-6 of the step
        // off. Scored against the nominal step, this case's slope missed the gradient's by 1.75e-6.
        Check(30, new double3(-9.43e-85, 864776.4492034039, -788499.3893051103), new double3(3.2773972259227478e-34, 0.3648182391064529, -0.9310787573644169));
        Gen.Select(Gen.ULong, AnyPoint, unit).Sample(Check);

        static void Check(ulong seed, double3 point, double3 along)
        {
            var key = NoiseKey.From(seed);
            var value = GradientNoise.Sample(key, point, out var gradient);
            Assert.Equal(value, GradientNoise.Sample(key, point));
            Assert.InRange(Math.Abs(value), 0, GradientNoise.MaxValue);

            // Central differences along a direction: first and second derivative. They are scored against the points
            // actually sampled, as rounding moves them off point ± along · Step; the differences of nearby doubles
            // below are exact (Sterbenz). What is left is the differences' truncation, Step² times the third derivative
            // over 6, and the values' rounding over 2 · Step: together under 2e-8 in 9 million samples, against 1e-6.
            const double Step = 1e-4;
            var aheadPoint = point + (along * Step);
            var behindPoint = point - (along * Step);
            var ahead = GradientNoise.Sample(key, aheadPoint);
            var behind = GradientNoise.Sample(key, behindPoint);
            var slope = (ahead - behind) / (2 * Step);
            var expected = Dot(gradient, aheadPoint - behindPoint) / (2 * Step);
            var curvature = (ahead - (2 * value) + behind - Dot(gradient, (aheadPoint - point) + (behindPoint - point))) / (Step * Step);
            Assert.True(Math.Abs(slope - expected) < 1e-6, $"slope {slope} against the gradient's {expected}");
            Assert.InRange(Math.Abs(Dot(gradient, along)), 0, GradientNoise.MaxSlope);
            Assert.InRange(Math.Abs(curvature), 0, GradientNoise.MaxCurvature * 1.01);
        }
    }

    // Ground that asks many noises at once must be the ground they gave one by one, value and slope.
    [Fact]
    public void EightNoises_AnyPlace_GivesWhatEachOctaveGivesAlone()
    {
        var random = new Random(12);
        for (var n = 0; n < 200; n++)
        {
            var seed = Seed.From((ulong)n);
            var three = new Fbm(seed.At(1), 3, Math.Pow(10, random.NextDouble() * 5), 0.7, 0, 0.6, 0);
            var single = Enumerable.Range(0, 5).Select(k => new Fbm(seed.At(2).At((ulong)k), 1, Math.Pow(10, random.NextDouble() * 5), 1 + k)).ToArray();
            var eight = new EightNoises([(single[0], 0), (three, 0), (three, 1), (three, 2), (single[1], 0), (single[2], 0), (single[3], 0), (single[4], 0)]);
            for (var m = 0; m < 50; m++)
            {
                var place = new double3((random.NextDouble() * 2) - 1, (random.NextDouble() * 2) - 1, (random.NextDouble() * 2) - 1);
                var values = eight.At(place, out var slopes);
                Assert.Equal(values, eight.At(place));
                Assert.Equal(three.Sample(place, out var slope), values[1] + values[2] + values[3]);
                Assert.Equal(slope, slopes[1] + slopes[2] + slopes[3]);
                for (var k = 0; k < single.Length; k++)
                {
                    var lane = k == 0 ? 0 : k + 3;
                    Assert.Equal(single[k].Sample(place, out slope), values[lane]);
                    Assert.Equal(slope, slopes[lane]);
                }
            }
        }
    }

    [Fact]
    public void FbmRange_AnyBall_ContainsEveryValueInsideAndShrinksWithTheBall()
    {
        var unit = Gen.Select(Gen.Double[-1, 1], Gen.Double[-1, 1], Gen.Double[-1, 1], (x, y, z) => new double3(x, y, z))
            .Where(u => Length(u) > 1e-3)
            .Select(u => u / Length(u));

        Gen.Select(Gen.ULong, Gen.Int[1, 20], Gen.Double[0.5, 1e4], unit, unit, Gen.Double[-9, 0], Gen.Double[0, 1]).Sample(
            (seed, octaves, frequency, centre, toward, reachLog, fraction) =>
            {
                var fbm = new Fbm(Seed.From(seed), octaves, frequency, amplitude: 1000);
                var reach = Math.Pow(10, reachLog);
                var (min, max) = fbm.Range(centre, reach);
                var point = centre + (toward * (reach * fraction));

                Assert.InRange(fbm.Sample(point), min, max);
                Assert.InRange(min, -fbm.Bound, max);
                Assert.InRange(max, min, fbm.Bound);

                // In a ball a thousand times smaller than the finest octave's cell, the range is set by slope, not by
                // the noise's whole amplitude: each octave adds at most 1,000 m · frequency · MaxSlope per unit.
                var finest = frequency * Math.Pow(2, octaves - 1);
                if (reach * finest < 1e-3)
                {
                    var steepest = 1000 * frequency * GradientNoise.MaxSlope * octaves;
                    Assert.True(max - min <= (2.01 * reach * steepest) + 1e-9, $"range {max - min} for reach {reach}");
                }
            });
    }

    [Theory]
    [InlineData("periodic gradient")]
    [InlineData("fbm")]
    [InlineData("periodic fbm")]
    [InlineData("ridged")]
    [InlineData("warp")]
    public void AnyKind_AnyPoint_ItsGradientIsItsDerivative(string kind)
    {
        // Within ±1,000 cells, where a step of 1e-5 is far above a double's: the fBm's finest octave (8 cells a unit)
        // stays smooth across it, and the ridged sum is only creased exactly where an octave is zero. A ridged sample
        // whose octave could reach zero within the step is skipped: no threshold on the difference tells a crease from
        // curvature at this step.
        var point = Gen.Select(Gen.Double[-1000, 1000], Gen.Double[-1000, 1000], Gen.Double[-1000, 1000], (x, y, z) => new double3(x, y, z));
        Gen.Select(Gen.ULong, point).Sample((seed, p) =>
        {
            var sample = Kind(kind, Seed.From(seed));
            sample(p, out var gradient);
            const double Step = 1e-5;
            if (kind == "ridged" && NearCrease(new Fbm(Seed.From(seed), 4, frequency: 1, amplitude: 1), p, Step))
            {
                return;
            }

            for (var axis = 0; axis < 3; axis++)
            {
                var along = axis == 0 ? double3.UnitX : axis == 1 ? double3.UnitY : double3.UnitZ;
                var ahead = sample(p + (along * Step), out _);
                var behind = sample(p - (along * Step), out _);
                var slope = (ahead - behind) / (2 * Step);
                var analytic = axis == 0 ? gradient.X : axis == 1 ? gradient.Y : gradient.Z;

                Assert.True(Math.Abs(slope - analytic) < 2e-5 * (1 + Math.Abs(analytic)), $"{kind} slope {slope} against the gradient's {analytic} along axis {axis}");
            }
        });
    }

    [Theory]
    [InlineData("periodic gradient")]
    [InlineData("periodic fbm")]
    [InlineData("periodic worley")]
    public void PeriodicKind_ShiftedByWholeRepeats_GivesTheSameValue(string kind)
    {
        // The repeats are 5, 7 and 3 cells; the fBm's is 6 cells of its first octave at 0.5 cells a unit, 12 units.
        var period = new uint3(5, 7, 3);
        var repeat = kind == "periodic fbm" ? new double3(12, 12, 12) : new double3(5, 7, 3);
        var fbm = new Fbm(Seed.From(3), 5, frequency: 0.5, amplitude: 1, period: 6);
        var key = NoiseKey.From(Seed.From(4));
        Gen.Select(Gen.Double[-100, 100], Gen.Double[-100, 100], Gen.Double[-100, 100], Gen.Int[-50, 50], Gen.Int[-50, 50], Gen.Int[-50, 50]).Sample(
            (x, y, z, i, j, k) =>
            {
                var p = new double3(x, y, z);
                var shifted = p + new double3(i * repeat.X, j * repeat.Y, k * repeat.Z);
                var (a, b) = kind switch
                {
                    "periodic gradient" => (GradientNoise.Sample(key, p, period, out _), GradientNoise.Sample(key, shifted, period, out _)),
                    "periodic fbm" => (fbm.Sample(p), fbm.Sample(shifted)),
                    _ => (WorleyNoise.Sample(key, p, period).Y, WorleyNoise.Sample(key, shifted, period).Y),
                };

                // The shift rounds the point's fraction by a few ulps of 1,000 cells.
                Assert.Equal(a, b, 1e-9);
            });
    }

    // One row per kind: the double path and the float twin over the parity probe's 4,096 points, pinned with the noise
    // version. Rerun on Windows and Linux in PR CI: that is where the hashes are proven the same.
    [Theory]
    [InlineData("hashes", "54d1249120bfd9916f1b9178096eb3da")]
    [InlineData("gradient", "46e33263892ec261a02c0c1fb8dfc56f")]
    [InlineData("periodic gradient", "a23b3df4c224621e16647563e61003df")]
    [InlineData("fbm", "d8ea6d9e2e1123a8391fc8d25d566fd4")]
    [InlineData("ridged", "4d3ce4efe583101505cfd22af1bea86d")]
    [InlineData("warp", "63f94e509b57f4364b5ca16113982dc2")]
    [InlineData("worley", "d3c8877c7797f278380ffecfe810448f")]
    [InlineData("periodic worley", "fb1f6ca2cdcaeab7dca561dd37dd6940")]
    [InlineData("float twin", "18e63bb4885b76f98507babf7b442a93")]
    public void NoiseKind_ProbePoints_GivesPinnedOutput(string kind, string hash)
    {
        var points = new float4[NoiseProbe.MaxPoints];
        NoiseProbe.WritePoints(points);
        var key = NoiseKey.From(Seed.From(2026));
        var period = new uint3(5, 7, 3);
        var fbm = new Fbm(Seed.From(7), 4, frequency: 1, amplitude: 1);
        var ridged = new Fbm(Seed.From(8), 4, frequency: 0.5, amplitude: 0.5, period: 6);
        var warp = new DomainWarp(Seed.From(9), 0.75);
        using var golden = new GoldenHash();
        golden.Add(NoiseConstants.Version);
        if (kind == "float twin")
        {
            var words = new uint[points.Length * NoiseProbe.WordsPerPoint];
            NoiseProbe.WriteExpected(points, words);
            golden.Add<uint>(words);
        }

        foreach (var point in points)
        {
            var p = new double3(point.X, point.Y, point.Z);
            double3 g;
            switch (kind)
            {
                case "hashes":
                    var h3 = NoiseHash.Pcg3d(new uint3(BitConverter.SingleToUInt32Bits(point.X), BitConverter.SingleToUInt32Bits(point.Y), BitConverter.SingleToUInt32Bits(point.Z)));
                    var h4 = NoiseHash.Pcg4d(new uint4(h3.X, h3.Y, h3.Z, BitConverter.SingleToUInt32Bits(point.X)));
                    golden.Add(h3.X).Add(h3.Y).Add(h3.Z).Add(h4.X).Add(h4.Y).Add(h4.Z).Add(h4.W);
                    break;
                case "gradient":
                    golden.Add(GradientNoise.Sample(key, p, out g)).Add(g.X).Add(g.Y).Add(g.Z);
                    break;
                case "periodic gradient":
                    golden.Add(GradientNoise.Sample(key, p, period, out g)).Add(g.X).Add(g.Y).Add(g.Z);
                    break;
                case "fbm":
                    golden.Add(fbm.Sample(p, out g)).Add(g.X).Add(g.Y).Add(g.Z);
                    break;
                case "ridged":
                    golden.Add(ridged.Ridged(p, out g)).Add(g.X).Add(g.Y).Add(g.Z);
                    break;
                case "warp":
                    golden.Add(warp.Sample(p, out g)).Add(g.X).Add(g.Y).Add(g.Z);
                    break;
                case "worley":
                    var f = WorleyNoise.Sample(key, p);
                    golden.Add(f.X).Add(f.Y);
                    break;
                case "periodic worley":
                    f = WorleyNoise.Sample(key, p, period);
                    golden.Add(f.X).Add(f.Y);
                    break;
            }
        }

        Assert.Equal(hash, golden.ToString());
    }

    [Fact]
    public void FloatTwin_ProbeAndRandomPoints_GradesExactAgainstItselfWithinTheDoublePathsTolerance()
    {
        var points = new float4[NoiseProbe.MaxPoints];
        NoiseProbe.WritePoints(points);
        var words = new uint[points.Length * NoiseProbe.WordsPerPoint];
        NoiseProbe.WriteExpected(points, words);
        var report = NoiseProbe.Grade(points, words);
        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        Assert.True(report.Parity == NoiseParity.Exact, report.ToString());

        // Worley's squared distances are ordered and within the 3 × 3 × 3 scan.
        for (var i = 0; i < points.Length; i++)
        {
            var f1 = BitConverter.UInt32BitsToSingle(words[(i * NoiseProbe.WordsPerPoint) + 27]);
            var f2 = BitConverter.UInt32BitsToSingle(words[(i * NoiseProbe.WordsPerPoint) + 28]);
            Assert.InRange(f1, 0, f2);
            Assert.InRange(f2, f1, 12);
        }

        // Anywhere within ±2^20 cells, in float.
        var point = Gen.Select(Gen.Float[-1 << 20, 1 << 20], Gen.Float[-1 << 20, 1 << 20], Gen.Float[-1 << 20, 1 << 20], (x, y, z) => new float4(x, y, z, 0));
        point.Array[1, 64].Sample(sample =>
        {
            var expected = new uint[sample.Length * NoiseProbe.WordsPerPoint];
            NoiseProbe.WriteExpected(sample, expected);
            var graded = NoiseProbe.Grade(sample, expected);
            Assert.True(graded.Parity == NoiseParity.Exact, graded.ToString());
        });
    }

    [Theory]
    [InlineData(0, NoiseParity.Failed)]     // a pcg3d word
    [InlineData(31, NoiseParity.Failed)]    // the noise version
    [InlineData(7, NoiseParity.Bounded)]    // gradient noise's value, one ulp off
    [InlineData(27, NoiseParity.Bounded)]   // Worley's F1², one ulp off
    [InlineData(-1, NoiseParity.Exact)]     // the first denormal float word flushed to zero, as most GPUs do
    public void Grade_OneWordChanged_GradesTheDevice(int word, NoiseParity parity)
    {
        var points = new float4[NoiseProbe.StartupPoints];
        NoiseProbe.WritePoints(points);
        var words = new uint[points.Length * NoiseProbe.WordsPerPoint];
        NoiseProbe.WriteExpected(points, words);

        if (word < 0)
        {
            var at = 0;
            while (at % NoiseProbe.WordsPerPoint is < 7 or > 30 || (words[at] & 0x7F800000u) != 0 || (words[at] & 0x007FFFFFu) == 0)
            {
                at++;
            }
            words[at] = 0;
        }
        else
        {
            // Point 4 is spread over ±64 cells, so its values are well clear of zero.
            words[(4 * NoiseProbe.WordsPerPoint) + word]++;
        }

        var report = NoiseProbe.Grade(points, words);
        Assert.True(report.Parity == parity, report.ToString());
    }

    private delegate double Sampler(double3 point, out double3 gradient);

    // Whether an octave of the ridged sum may cross zero within `step` of the point: its noise moves by at most
    // MaxSlope per cell, and the float offsets WriteOctaves gives move it by under 1e-6.
    private static bool NearCrease(Fbm fbm, double3 point, double step)
    {
        Span<NoiseOctave> octaves = stackalloc NoiseOctave[fbm.Octaves];
        fbm.WriteOctaves(octaves);
        foreach (var octave in octaves)
        {
            var at = (point * octave.Frequency) + new double3(octave.Offset.X, octave.Offset.Y, octave.Offset.Z);
            if (Math.Abs(GradientNoise.Sample(octave.Key, at)) <= (step * octave.Frequency * GradientNoise.MaxSlope) + 1e-6)
            {
                return true;
            }
        }

        return false;
    }

    private static Sampler Kind(string kind, Seed seed)
    {
        var key = NoiseKey.From(seed);
        var fbm = new Fbm(seed, 4, frequency: 1, amplitude: 1);
        var periodic = new Fbm(seed, 4, frequency: 0.5, amplitude: 1, period: 6);
        var warp = new DomainWarp(seed, 0.75);
        return kind switch
        {
            "periodic gradient" => (double3 p, out double3 g) => GradientNoise.Sample(key, p, new uint3(5, 7, 3), out g),
            "fbm" => fbm.Sample,
            "periodic fbm" => periodic.Sample,
            "ridged" => fbm.Ridged,
            _ => warp.Sample,
        };
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 a) => Math.Sqrt(Dot(a, a));
}
