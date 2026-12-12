using CaelithasEngine.Universe.Rails;
using CsCheck;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// Kepler's equation is solved to the last few bits for every bound eccentricity up to 0.999 and for hyperbolic
/// orbits, and the near-parabolic band, where no double can hold the answer, is refused.
/// </summary>
public sealed class KeplerSolverTests
{
    // Mean anomalies near zero are where e = 0.999 is hardest (f' = 1 − e cos E is 0.001 there), so half the samples land
    // within a milliradian of periapsis; the rest cover a whole turn, as Rails pass them.
    private static readonly Gen<double> MeanAnomaly = Gen.OneOf(Gen.Double[0, 2 * Math.PI], Gen.Double[0, 1e-3], Gen.Double[(2 * Math.PI) - 1e-3, 2 * Math.PI]);

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.1)]
    [InlineData(0.5)]
    [InlineData(0.9)]
    [InlineData(0.99)]
    [InlineData(0.999)]
    public void Elliptic_ResidualIsUnderOneE14(double eccentricity)
    {
        var worst = 0.0;
        Gen.Select(MeanAnomaly, Gen.Double[0, 1]).Sample((meanAnomaly, wobble) =>
        {
            var e = eccentricity * (1 - (wobble * 1e-3)); // a little below each row too
            var anomaly = KeplerSolver.Solve(meanAnomaly, e);

            var residual = Math.Abs(anomaly - (e * Math.Sin(anomaly)) - meanAnomaly);
            worst = Math.Max(worst, residual);
            Assert.True(residual < 1e-14, $"M = {meanAnomaly:R}, e = {e:R}: E = {anomaly:R} leaves {residual:e2}.");
        }, iter: 20_000);

        TestContext.Current.TestOutputHelper?.WriteLine($"Worst residual at e = {eccentricity}: {worst:e2}");
    }

    [Theory]
    [InlineData(1.001)]
    [InlineData(1.5)]
    [InlineData(5.0)]
    public void Hyperbolic_ResidualIsUnderOneE14OfTheMeanAnomaly(double eccentricity)
    {
        Gen.Double[-100, 100].Sample(meanAnomaly =>
        {
            var anomaly = KeplerSolver.Solve(meanAnomaly, eccentricity);

            var residual = Math.Abs((eccentricity * Math.Sinh(anomaly)) - anomaly - meanAnomaly);
            Assert.True(residual < 1e-14 * Math.Max(1, Math.Abs(meanAnomaly)), $"M = {meanAnomaly:R}, e = {eccentricity:R}: H = {anomaly:R} leaves {residual:e2}.");
        }, iter: 20_000);
    }

    [Theory]
    [InlineData(0.9991)]
    [InlineData(1.0)]
    [InlineData(1.0009)]
    [InlineData(-0.1)]
    [InlineData(double.NaN)]
    public void NearParabolicOrInvalidEccentricity_IsRefused(double eccentricity) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => KeplerSolver.Solve(1.0, eccentricity));
}
