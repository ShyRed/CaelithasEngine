using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Noise;

/// <summary>
/// Gradient noise stays inside its stated value, slope and curvature bounds, and its analytic gradient is the
/// derivative of its value. fBm's range over a ball contains every value inside the ball, and shrinks with the ball.
/// These bounds are what terrain's Node bounds rest on.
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

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 a) => Math.Sqrt(Dot(a, a));
}
