// Photoreal's BRDF (CaelithasEngine.Rendering.Materials.Brdf is its CPU mirror, which the furnace and reciprocity
// tests integrate): GGX with height-correlated Smith visibility and Schlick Fresnel, Lambert diffuse scaled by what
// specular leaves, Kulla-Conty energy compensation from the DFG table, and Tokuyoshi-Kaplanyan specular
// anti-aliasing, as Filament does (docs/research/pbr-pom-and-presets.md). Included by shading.slang, which declares
// SurfaceData; photoreal.slang wraps it as the Photoreal Shading Preset.

static const float Pi = 3.14159265358979;
static const float MinPerceptualRoughness = 0.045;
static const float SpecularAaVariance = 0.15;
static const float SpecularAaThreshold = 0.2;
static const uint DfgSize = 64;
static const float MinNoV = 1e-4;

float pow5(float x)
{
    float x2 = x * x;
    return x2 * x2 * x;
}

float distributionGgx(float noH, float roughness)
{
    float a = noH * roughness;
    float k = roughness / ((1.0 - (noH * noH)) + (a * a));
    return k * k * (1.0 / Pi);
}

float visibilitySmithGgxCorrelated(float noV, float noL, float roughness)
{
    float a2 = roughness * roughness;
    float ggxV = noL * sqrt((noV * noV * (1.0 - a2)) + a2);
    float ggxL = noV * sqrt((noL * noL * (1.0 - a2)) + a2);
    return 0.5 / (ggxV + ggxL);
}

float3 fresnelSchlick(float3 f0, float voH)
{
    float f = pow5(1.0 - voH);
    return f + (f0 * (1.0 - f));
}

// The lobe widened by the normal's variance across the pixel, by at most the threshold; then floored.
float filteredPerceptualRoughness(float perceptualRoughness, float3 normal)
{
    float3 du = ddx(normal);
    float3 dv = ddy(normal);
    float variance = SpecularAaVariance * (dot(du, du) + dot(dv, dv));
    float roughness = perceptualRoughness * perceptualRoughness;
    float kernel = min(2.0 * variance, SpecularAaThreshold);
    float squared = saturate((roughness * roughness) + kernel);
    return max(sqrt(sqrt(squared)), MinPerceptualRoughness);
}

// The DFG table at (n·v, perceptual roughness), bilinear between its nodes: x is the specular albedo for f0 = 0, y for
// f0 = 1.
float2 dfgAt(float2* table, float noV, float perceptualRoughness)
{
    float x = saturate(noV) * float(DfgSize - 1);
    float y = saturate(perceptualRoughness) * float(DfgSize - 1);
    uint x0 = min(uint(x), DfgSize - 2);
    uint y0 = min(uint(y), DfgSize - 2);
    float fx = x - float(x0);
    float fy = y - float(y0);
    float2 top = lerp(table[(y0 * DfgSize) + x0], table[(y0 * DfgSize) + x0 + 1], fx);
    float2 bottom = lerp(table[((y0 + 1) * DfgSize) + x0], table[((y0 + 1) * DfgSize) + x0 + 1], fx);
    return lerp(top, bottom, fy);
}

// What the surface keeps of light for its specular lobe at this n·v, compensated: the DFG table's mix by f0.
float3 specularAlbedoOf(SurfaceData s, float2* dfgTable)
{
    float noV = max(dot(s.normal, s.toEye), MinNoV);
    float2 dfg = dfgAt(dfgTable, noV, s.perceptualRoughness);
    float3 compensation = 1.0 + (s.f0 * ((1.0 / dfg.y) - 1.0));
    return lerp(dfg.xxx, dfg.yyy, s.f0) * compensation;
}

// Reflected radiance from one directional light whose white Lambertian response is lightColor (its illuminance over
// pi, pre-exposed).
float3 photorealDirect(SurfaceData s, float3 toLight, float3 lightColor, float2* dfgTable)
{
    float noV = max(dot(s.normal, s.toEye), MinNoV);
    float2 dfg = dfgAt(dfgTable, noV, s.perceptualRoughness);
    float3 compensation = 1.0 + (s.f0 * ((1.0 / dfg.y) - 1.0));
    float3 specularAlbedo = lerp(dfg.xxx, dfg.yyy, s.f0) * compensation;
    float3 diffuse = s.diffuseColor * (1.0 - specularAlbedo);

    float3 direct = 0.0;
    float noL = dot(s.normal, toLight);
    if (noL > 0.0)
    {
        // The half vector, guarded: toward the eye and toward the light can be opposite, with no half vector.
        float3 halfway = s.toEye + toLight;
        float3 h = halfway * rsqrt(max(dot(halfway, halfway), 1e-12));
        float noH = saturate(dot(s.normal, h));
        float loH = saturate(dot(toLight, h));
        float roughness = s.perceptualRoughness * s.perceptualRoughness;
        float3 specular = distributionGgx(noH, roughness) * visibilitySmithGgxCorrelated(noV, noL, roughness)
            * fresnelSchlick(s.f0, loH) * compensation;

        // lightColor is E / pi, so pi (Fd + Fr) E n·l / pi; Fd = diffuse / pi.
        direct = (diffuse + (specular * Pi)) * lightColor * noL;
    }

    return direct;
}

// photorealDirect for a local light, without the DFG table: the diffuse keeps what the surface doesn't mirror head-on.
float3 photorealLocal(SurfaceData s, float3 toLight, float3 lightColor)
{
    float noL = saturate(dot(s.normal, toLight));
    float noV = max(dot(s.normal, s.toEye), MinNoV);
    float3 halfway = s.toEye + toLight;
    float3 h = halfway * rsqrt(max(dot(halfway, halfway), 1e-12));
    float roughness = s.perceptualRoughness * s.perceptualRoughness;
    float3 specular = distributionGgx(saturate(dot(s.normal, h)), roughness) * visibilitySmithGgxCorrelated(noV, max(noL, 1e-4), roughness)
        * fresnelSchlick(s.f0, saturate(dot(toLight, h)));
    return ((s.diffuseColor * (1.0 - s.f0)) + (specular * Pi)) * lightColor * noL;
}

// The sky's light on both lobes: diffuse as what specular leaves, from the irradiance at the bent normal, darkened by
// the surface's and the scene's occlusion with GTAO's multi-bounce; specular by its albedo from the prefiltered sky,
// darkened by Lagarde's specular occlusion. Both then by the canopy, whose measured floor light holds its own bounces.
// The split sum (Karis 2013), with the DFG table as its second factor.
float3 photorealAmbient(SurfaceData s, AmbientSample ambient, float2* dfgTable)
{
    float noV = max(dot(s.normal, s.toEye), MinNoV);
    float3 specularAlbedo = specularAlbedoOf(s, dfgTable);
    float3 diffuse = s.diffuseColor * (1.0 - specularAlbedo);
    float visibility = s.occlusion * ambient.visibility;
    float roughness = s.perceptualRoughness * s.perceptualRoughness;
    return ((diffuse * ambient.irradiance * multiBounce(visibility, s.diffuseColor))
        + (specularAlbedo * ambient.radiance * specularOcclusion(noV, visibility, roughness))) * ambient.canopy;
}
