using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Materials;

// Photoreal's BRDF on the CPU, operation for operation as engine/shaders/brdf.slang writes it: GGX, height-correlated
// Smith visibility and Schlick Fresnel (f90 = 1) for specular, Lambert for diffuse, Kulla-Conty energy compensation
// from the DFG table, and Tokuyoshi-Kaplanyan specular anti-aliasing, as Filament does
// (docs/research/pbr-pom-and-presets.md). Diffuse is also scaled by 1 - E, the light specular reflected, so a white
// surface never returns more than it receives. Tests integrate it to check energy; the renderer builds the DFG table
// with it at start-up.
internal static class Brdf
{
    // The least perceptual roughness, Filament's for fp32 shading: below it a highlight is too small to sample.
    public const float MinPerceptualRoughness = 0.045f;

    // Specular anti-aliasing: the screen-space variance of the normal times this widens the lobe, by at most Threshold.
    public const float SpecularAaVariance = 0.15f;
    public const float SpecularAaThreshold = 0.2f;

    // The DFG table: Size x Size nodes, n·v across and perceptual roughness down, each from 0 to 1 inclusive; nodes at
    // n·v = 0 use MinNoV. Samples per node when it is built.
    public const int DfgSize = 64;
    public const int DfgSamples = 1024;
    public const float MinNoV = 1e-4f;

    public const float Pi = MathF.PI;

    // GGX's distribution of normals, Filament's form, which keeps precision near n·h = 1.
    public static float DistributionGgx(float noH, float roughness)
    {
        var a = noH * roughness;
        var k = roughness / ((1f - (noH * noH)) + (a * a));
        return k * k * (1f / Pi);
    }

    // Height-correlated Smith masking and shadowing over 4 n·l n·v.
    public static float VisibilitySmithGgxCorrelated(float noV, float noL, float roughness)
    {
        var a2 = roughness * roughness;
        var ggxV = noL * MathF.Sqrt((noV * noV * (1f - a2)) + a2);
        var ggxL = noV * MathF.Sqrt((noL * noL * (1f - a2)) + a2);
        return 0.5f / (ggxV + ggxL);
    }

    // Schlick's Fresnel with f90 = 1.
    public static float FresnelSchlick(float f0, float voH)
    {
        var f = Pow5(1f - voH);
        return f + (f0 * (1f - f));
    }

    // The single-scattering specular lobe for one channel's f0, perceptual roughness already floored and filtered.
    public static float Specular(float noV, float noL, float noH, float loH, float perceptualRoughness, float f0)
    {
        var roughness = perceptualRoughness * perceptualRoughness;
        return DistributionGgx(noH, roughness) * VisibilitySmithGgxCorrelated(noV, noL, roughness) * FresnelSchlick(f0, loH);
    }

    public static float Lambert => 1f / Pi;

    // Kulla-Conty's compensation, simplified as Filament does: specular times this makes up the energy the single
    // lobe loses to multiple scattering; dfgY is the table's E for f0 = 1.
    public static float EnergyCompensation(float f0, float dfgY) => 1f + (f0 * ((1f / dfgY) - 1f));

    // E: the fraction of light from every direction that specular reflects towards v, compensated; diffuse gets the rest.
    public static float SpecularAlbedo(float2 dfg, float f0) => ((dfg.X * (1f - f0)) + (dfg.Y * f0)) * EnergyCompensation(f0, dfg.Y);

    // Tokuyoshi and Kaplanyan's geometric specular anti-aliasing: the lobe widens by the normal's variance across the
    // pixel, from the squared lengths of its screen derivatives, by at most SpecularAaThreshold; then floored.
    public static float FilteredPerceptualRoughness(float perceptualRoughness, float normalDerivatives2)
    {
        var variance = SpecularAaVariance * normalDerivatives2;
        var roughness = perceptualRoughness * perceptualRoughness;
        var kernel = MathF.Min(2f * variance, SpecularAaThreshold);
        var squared = Math.Clamp((roughness * roughness) + kernel, 0f, 1f);
        return MathF.Max(MathF.Sqrt(MathF.Sqrt(squared)), MinPerceptualRoughness);
    }

    // The table at (n·v, perceptual roughness), bilinear between its nodes as brdf.slang reads it.
    [HotPath]
    public static float2 Dfg(ReadOnlySpan<float2> table, float noV, float perceptualRoughness)
    {
        var x = Math.Clamp(noV, 0f, 1f) * (DfgSize - 1);
        var y = Math.Clamp(perceptualRoughness, 0f, 1f) * (DfgSize - 1);
        var x0 = Math.Min((int)x, DfgSize - 2);
        var y0 = Math.Min((int)y, DfgSize - 2);
        var fx = x - x0;
        var fy = y - y0;
        var top = Lerp(table[(y0 * DfgSize) + x0], table[(y0 * DfgSize) + x0 + 1], fx);
        var bottom = Lerp(table[((y0 + 1) * DfgSize) + x0], table[((y0 + 1) * DfgSize) + x0 + 1], fx);
        return Lerp(top, bottom, fy);
    }

    // The DFG table (Karis 2013, in Filament's form): per node, x = the specular albedo of f0 = 0, which is all
    // Fresnel's (1 - v·h)^5, and y = that of f0 = 1, so E(f0) = lerp(x, y, f0). GGX-distributed half vectors from a
    // Hammersley set; each sample weighs V 4 n·l v·h / n·h, as D's probability density cancels D.
    public static float2[] BuildDfgTable()
    {
        var table = new float2[DfgSize * DfgSize];
        for (var j = 0; j < DfgSize; j++)
        {
            var perceptual = Math.Max(j / (float)(DfgSize - 1), MinPerceptualRoughness);
            for (var i = 0; i < DfgSize; i++)
            {
                var noV = Math.Max(i / (float)(DfgSize - 1), MinNoV);
                table[(j * DfgSize) + i] = Integrate(noV, perceptual);
            }
        }

        return table;
    }

    private static float2 Integrate(float noV, float perceptualRoughness)
    {
        var roughness = perceptualRoughness * perceptualRoughness;
        var a2 = (double)roughness * roughness;
        var v = (X: Math.Sqrt(1 - ((double)noV * noV)), Z: (double)noV);
        double x = 0, y = 0;
        for (var s = 0; s < DfgSamples; s++)
        {
            var u = (s + 0.5) / DfgSamples;
            var w = RadicalInverse((uint)s);
            var phi = 2 * Math.PI * u;
            var cosTheta = Math.Sqrt((1 - w) / (1 + ((a2 - 1) * w)));
            var sinTheta = Math.Sqrt(1 - (cosTheta * cosTheta));
            var h = (X: sinTheta * Math.Cos(phi), Y: sinTheta * Math.Sin(phi), Z: cosTheta);
            var voH = (v.X * h.X) + (v.Z * h.Z);
            var noL = (2 * voH * h.Z) - v.Z;
            if (noL <= 0 || voH <= 0)
            {
                continue;
            }

            var visibility = VisibilitySmithGgxCorrelated(noV, (float)noL, roughness);
            var weight = visibility * 4 * noL * voH / h.Z;
            var fc = Math.Pow(1 - voH, 5);
            x += fc * weight;
            y += weight;
        }

        return new float2((float)(x / DfgSamples), (float)(y / DfgSamples));
    }

    // Van der Corput's base-2 radical inverse: the Hammersley set's second coordinate.
    private static double RadicalInverse(uint bits)
    {
        bits = (bits << 16) | (bits >> 16);
        bits = ((bits & 0x55555555u) << 1) | ((bits & 0xAAAAAAAAu) >> 1);
        bits = ((bits & 0x33333333u) << 2) | ((bits & 0xCCCCCCCCu) >> 2);
        bits = ((bits & 0x0F0F0F0Fu) << 4) | ((bits & 0xF0F0F0F0u) >> 4);
        bits = ((bits & 0x00FF00FFu) << 8) | ((bits & 0xFF00FF00u) >> 8);
        return bits * (1.0 / 4294967296.0);
    }

    private static float Pow5(float x)
    {
        var x2 = x * x;
        return x2 * x2 * x;
    }

    private static float2 Lerp(float2 a, float2 b, float t) => a + ((b - a) * t);
}
