// The Shading Preset interface (docs/design/shading-presets.md). A module, imported rather than included: mesh.slang
// declares `extern struct ShadingModel : IShadingModel;` and each preset's module (photoreal.slang, anime.slang)
// exports one, so both sides must see the one IShadingModel and SurfaceData this module declares. ViewPass compiles
// mesh.slang once per preset, linked with that preset's module (ShaderRequest.Links).

// A lit point, in view axes: the glTF data after the normal map, specular anti-aliasing and the back-face flip.
struct SurfaceData
{
    float3 normal;
    float3 toEye;
    float3 baseColor;             // linear, the vertex colour and the instance's tint applied
    float3 diffuseColor;          // base colour times 1 - metalness
    float3 f0;                    // 0.04 for a dielectric, the base colour for a metal
    float metallic;
    float perceptualRoughness;    // floored and filtered
    float occlusion;
    float threshold;              // Anime's shadow threshold: 1 neutral, 0 always in shade (a Static vertex's alpha)
    float rim;                    // Anime's rim light: 1 for objects, 0 for ground (grazing everywhere)
    float3 emitted;               // in Scene Target units
};

// The one directional light, pre-exposed: colour is a white Lambertian's response facing it.
struct LightSample
{
    float3 toLight;               // unit, in view axes
    float3 color;
    float visibility;             // 1 lit, 0 in shadow; always 1 until shadow maps
};

#include "brdf.slang"

// How a Shading Preset turns a surface and its light into Scene Target light. Emission is added by the caller.
interface IShadingModel
{
    // Reflected light from the directional light.
    static float3 shade(SurfaceData s, LightSample light, float2* dfg);

    // Reflected light from the surroundings, ambientColor from every direction.
    static float3 ambient(SurfaceData s, float3 ambientColor, float2* dfg);

    // The light's visibility as the model wants it: Photoreal keeps it, a toon model thresholds it.
    static float shadow(float visibility, SurfaceData s);
};

// A surface lit by model M: the directional light at visibility (1 lit, 0 in shadow), through M's shadow, plus the
// flat ambient, light.rgb times light.w; emission is not added. Every lit draw (mesh, Impostor, terrain) goes through
// here, so shadows and sky ambient change in one place.
float3 lightSurface<M : IShadingModel>(SurfaceData s, float3 toLight, float4 light, float visibility, float2* dfg)
{
    LightSample sample;
    sample.toLight = toLight;
    sample.color = light.rgb;
    sample.visibility = M.shadow(visibility, s);
    return M.shade(s, sample, dfg) + M.ambient(s, light.rgb * light.w, dfg);
}
