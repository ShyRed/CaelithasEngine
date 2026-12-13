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

        Gen.Select(Gen.ULong, AnyPoint, unit).Sample((seed, point, along) =>
        {
            var key = NoiseKey.From(seed);
            var value = GradientNoise.Sample(key, point, out var gradient);
            Assert.Equal(value, GradientNoise.Sample(key, point));
            Assert.InRange(Math.Abs(value), 0, GradientNoise.MaxValue);

            // Central differences along a direction: first and second derivative.
            const double Step = 1e-4;
            var ahead = GradientNoise.Sample(key, point + (along * Step));
            var behind = GradientNoise.Sample(key, point - (along * Step));
            var slope = (ahead - behind) / (2 * Step);
            var curvature = (ahead - (2 * value) + behind) / (Step * Step);
            Assert.True(Math.Abs(slope - Dot(gradient, along)) < 1e-6, $"slope {slope} against the gradient's {Dot(gradient, along)}");
            Assert.InRange(Math.Abs(Dot(gradient, along)), 0, GradientNoise.MaxSlope);
            Assert.InRange(Math.Abs(curvature), 0, GradientNoise.MaxCurvature * 1.01);
        });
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
