using Brutal.Numerics;
using CaelithasEngine.Rendering.Materials;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Materials;

// Photoreal's BRDF (Brdf, the CPU mirror of brdf.slang) integrated over the hemisphere by a quadrature of its own: GGX
// is a normalised distribution, the single-scattering lobe never reflects more than it receives, the DFG table's
// compensation makes up what it loses, and every lobe is reciprocal.
public sealed class BrdfTests
{
    private static readonly float2[] Table = Brdf.BuildDfgTable();

    // A white furnace: f0 = 1 lights every direction alike, so the reflected fraction is the lobe's whole energy.
    [Theory]
    [InlineData(0.045f)]
    [InlineData(0.2f)]
    [InlineData(0.35f)]
    [InlineData(0.5f)]
    [InlineData(0.7f)]
    [InlineData(0.85f)]
    [InlineData(1f)]
    public void The_white_furnace_gains_no_energy_at_any_roughness_and_loses_under_5_percent_with_compensation(float perceptualRoughness)
    {
        var roughness = perceptualRoughness * perceptualRoughness;
        Assert.InRange(Integrate(1, perceptualRoughness, normalisation: true), 0.998, 1.002);
        foreach (var noV in (ReadOnlySpan<float>)[0.05f, 0.15f, 0.3f, 0.5f, 0.7f, 0.9f, 1f])
        {
            var single = Integrate(noV, perceptualRoughness, normalisation: false);
            var dfg = Brdf.Dfg(Table, noV, perceptualRoughness);
            var compensated = single * Brdf.EnergyCompensation(1, dfg.Y);
            Assert.True(single <= 1.001, $"roughness {roughness}, n·v {noV}: the single lobe reflects {single}");
            Assert.True(compensated is >= 0.95 and <= 1.01, $"roughness {roughness}, n·v {noV}: compensated it reflects {compensated}, single {single}, table {dfg.Y}");

            // A white dielectric: what specular leaves, diffuse returns, so the total stays at most what came in.
            var dielectric = (Integrate(noV, perceptualRoughness, normalisation: false, f0: 0.04f) * Brdf.EnergyCompensation(0.04f, dfg.Y))
                + (1 - Brdf.SpecularAlbedo(dfg, 0.04f));
            Assert.True(dielectric <= 1.01, $"roughness {roughness}, n·v {noV}: a white dielectric reflects {dielectric}");
        }
    }

    [Fact]
    public void Each_lobe_is_reciprocal_and_specular_anti_aliasing_only_widens_it_within_its_threshold()
    {
        var directions = from theta in Gen.Float[0.001f, 1.569f] from phi in Gen.Float[0, 2 * MathF.PI] select Direction(theta, phi);
        Gen.Select(directions, directions, Gen.Float[Brdf.MinPerceptualRoughness, 1], Gen.Float[0, 1], Gen.Float[0, 4]).Sample((v, l, perceptual, f0, derivatives) =>
        {
            var there = Lobe(v, l, perceptual, f0);
            var back = Lobe(l, v, perceptual, f0);
            Assert.True(Math.Abs(there - back) <= 1e-5f * Math.Max(1, there), $"{there} there, {back} back");

            var filtered = Brdf.FilteredPerceptualRoughness(perceptual, derivatives);
            var widened = Math.Pow(filtered, 4) - Math.Pow(perceptual, 4);
            Assert.True(filtered >= perceptual * 0.99999f && widened <= Brdf.SpecularAaThreshold + 1e-5, $"{perceptual} filtered to {filtered}");
            Assert.Equal(perceptual, Brdf.FilteredPerceptualRoughness(perceptual, 0), 5);
        });
    }

    private static float Lobe(float3 v, float3 l, float perceptual, float f0)
    {
        var h = Normalize(v + l);
        return Brdf.Specular(v.Z, l.Z, h.Z, Dot(l, h), perceptual, f0) + Brdf.Lambert;
    }

    // ∫ f n·l dω over the hemisphere of l, as an integral over half vectors h (dω_l = 4 v·h dω_h); or with
    // normalisation, ∫ D n·h dω_h. θ_h runs through t with tan θ_h = α tan(π t / 2), which spreads GGX's peak evenly
    // over t, so a midpoint rule converges at every roughness.
    private static double Integrate(float noV, float perceptual, bool normalisation, float f0 = 1)
    {
        const int Steps = 768;
        const int Turns = 384;
        var roughness = perceptual * perceptual;
        var v = new float3(MathF.Sqrt(1 - (noV * noV)), 0, noV);
        double sum = 0;
        for (var i = 0; i < Steps; i++)
        {
            var t = (i + 0.5) / Steps;
            var tan = Math.Tan(Math.PI * t / 2);
            var theta = Math.Atan(roughness * tan);
            var dTheta = roughness * (Math.PI / 2) / (Math.Cos(Math.PI * t / 2) * Math.Cos(Math.PI * t / 2)) * Math.Cos(theta) * Math.Cos(theta) / Steps;
            for (var j = 0; j < Turns; j++)
            {
                var phi = 2 * Math.PI * (j + 0.5) / Turns;
                var h = Direction((float)theta, (float)phi);
                var area = Math.Sin(theta) * dTheta * (2 * Math.PI / Turns);
                var d = Brdf.DistributionGgx(h.Z, roughness);
                if (normalisation)
                {
                    sum += d * h.Z * area;
                    continue;
                }

                var voH = Dot(v, h);
                var noL = (2 * voH * h.Z) - v.Z;
                if (voH <= 0 || noL <= 0)
                {
                    continue;
                }

                var f = d * Brdf.VisibilitySmithGgxCorrelated(noV, noL, roughness) * Brdf.FresnelSchlick(f0, voH);
                sum += f * noL * 4 * voH * area;
            }
        }

        return sum;
    }

    private static float3 Direction(float theta, float phi) => new(MathF.Sin(theta) * MathF.Cos(phi), MathF.Sin(theta) * MathF.Sin(phi), MathF.Cos(theta));

    private static float Dot(float3 a, float3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static float3 Normalize(float3 a) => a * (1 / MathF.Sqrt(Dot(a, a)));
}
