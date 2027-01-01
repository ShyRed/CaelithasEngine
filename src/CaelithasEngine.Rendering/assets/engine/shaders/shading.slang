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
    float rim;                    // Anime's rim light: 1 for objects, 0 for ground and grass (grazing everywhere)
    float highlight;              // Anime's highlight: 1, or 0 for grass, where it turned whole blades and stems white
    float3 transmission;          // the light a thin foliage surface passes from behind, linear; 0 for anything else
    float3 emitted;               // in Scene Target units
};

// One directional light, the sun or the moon, pre-exposed: colour is a white Lambertian's response facing it.
struct LightSample
{
    float3 toLight;               // unit, in view axes
    float3 color;
    float visibility;             // 1 lit, 0 in shadow
    float strength;               // how much of the model's shadow holds, 0 to 1: the twilight cross-fade
};

// The light from everywhere else at a point, pre-exposed (docs/design/sky-ambient.md): the sky above the horizon, the
// ground below it and the night's floor, already looked up for this surface.
struct AmbientSample
{
    float3 irradiance;            // what a white Lambertian shows facing the surface's bent normal
    float3 radiance;              // the sky prefiltered for the surface's roughness in its mirror direction, with the
                                  // horizon term: what a perfect mirror of that roughness shows
    float3 average;               // what a white Lambertian shows on average over every way it could face
    float visibility;             // how much of the sky the scene nearby leaves the point, 0 to 1: GTAO's visibility; the
                                  // material's own occlusion is SurfaceData.occlusion. Multi-bounce lifts it
    float canopy;                 // how much of the sky the forest canopy above lets through, 0 to 1: a measured floor
                                  // light, interreflection included, so it multiplies after multi-bounce
};

#include "brdf.slang"

// The depth pre-pass's thin G-buffer (ThinGBuffer, docs/design/depth-prepass.md): every lit draw
// writes it once per pixel before any shading, which then tests depth EQUAL. A multisampled one resolves its integer
// targets to sample 0, as the stencil, and motion to the average (ThinGBuffer).
struct PrepassOut
{
    uint2 normal : SV_Target0;    // R16G16_UINT: the view-axes normal, octahedral, each half unorm16
    uint2 material : SV_Target1;  // R8G8_UINT: x perceptual roughness in 255ths; y the material byte
    float2 motion : SV_Target2;   // R16G16_SFLOAT: motionOf
};

// The most motion the target keeps, in View widths and heights: far inside a half float's range.
static const float MotionLargest = 64.0;

// A pixel's motion (ThinGBuffer.MotionOf): where its surface was on the last Frame's screen less where it is on this
// one, in units of the View's width and height, +y down, from the two clip positions' x, y and w, which the vertex
// shader placed through the same function. Where nothing moved the two are the same bits, so it is exactly 0. A point
// behind the last Frame's camera has no place on its screen: its w is held above 0, and the motion clamped, NaN to 0.
float2 motionOf(float3 now, float3 before)
{
    float2 m = ((before.xy / max(before.z, 1e-6)) - (now.xy / max(now.z, 1e-6))) * 0.5;
    m = float2(isnan(m.x) ? 0.0 : m.x, isnan(m.y) ? 0.0 : m.y);
    return clamp(m, float2(-MotionLargest), float2(MotionLargest));
}

// The material byte (ThinGBuffer.Surface): bits 0 and 1 the Shading Preset's index, bits 2 to 4 what drew the pixel,
// bit 5 set where it sways in the wind, bit 6 inside a Detail Level fade, bit 7 where it is thin. 0 where nothing drew.
static const uint SurfaceSolid = 1;
static const uint SurfaceCutout = 2;
static const uint SurfaceTerrain = 3;
static const uint SurfaceImpostor = 4;
static const uint SurfaceOutline = 5;
static const uint SurfaceWater = 6;
static const uint SwaysBit = 1u << 5;
static const uint FadingBit = 1u << 6;
static const uint ThinSurfaceBit = 1u << 7;

// A unit vector as its octahedral pair in [0, 65535] (ThinGBuffer.EncodeNormal): the octahedron's upper half kept,
// the lower half folded over its edges.
uint2 octahedralUnorm(float3 n)
{
    float3 o = n / max(abs(n.x) + abs(n.y) + abs(n.z), 1e-12);
    float2 e = o.z >= 0.0 ? o.xy : (1.0 - abs(o.yx)) * select(o.xy >= 0.0, float2(1.0, 1.0), float2(-1.0, -1.0));
    return uint2(round(saturate((e * 0.5) + 0.5) * 65535.0));
}

// A pixel's pre-pass record: its normal in view axes, its perceptual roughness, its material byte and its motion.
PrepassOut prepassOf(float3 normal, float roughness, uint material, float2 motion)
{
    PrepassOut o;
    o.normal = octahedralUnorm(normal);
    o.material = uint2(uint(round(saturate(roughness) * 255.0)), material);
    o.motion = motion;
    return o;
}

// How a Shading Preset turns a surface and its light into Scene Target light. Emission is added by the caller.
interface IShadingModel
{
    // Reflected light from the directional light.
    static float3 shade(SurfaceData s, LightSample light, float2* dfg);

    // Reflected light from the sky, the ground and the night's floor.
    static float3 ambient(SurfaceData s, AmbientSample ambient, float2* dfg);

    // The light's visibility as the model wants it: Photoreal keeps it, a toon model thresholds it.
    static float shadow(float visibility, SurfaceData s);

    // Light from the directional light that a thin foliage surface passes through from behind, by s.transmission.
    static float3 transmitted(SurfaceData s, LightSample light);

    // Light from one local light, reflected and passed through. It runs in a loop over a cell's lights, so it reads no
    // table and takes no screen derivative.
    static float3 local(SurfaceData s, LightSample light);
};

// How much of the light behind a thin leaf comes through towards the eye, 0 to 1 (Unreal's Two Sided Foliage): a
// wrapped diffuse term on the far side's normal, times a forward-scattering GGX lobe around the light's direction,
// scaled to 1 at its peak and floored for light from the side. docs/research/foliage-shading-and-wind.md.
static const float FoliageWrap = 0.5;
static const float FoliageScatterA2 = 0.36;     // GGX alpha squared, as Unreal's
static const float FoliageScatterFloor = 0.25;

float foliageTransmission(SurfaceData s, float3 toLight)
{
    float back = saturate((FoliageWrap - dot(s.normal, toLight)) / ((1.0 + FoliageWrap) * (1.0 + FoliageWrap)));
    float through = saturate(-dot(s.toEye, toLight));
    float denominator = (through * through * (FoliageScatterA2 - 1.0)) + 1.0;
    float lobe = (FoliageScatterA2 * FoliageScatterA2) / (denominator * denominator);
    return back * lerp(FoliageScatterFloor, 1.0, lobe);
}

// A foliage material's transmission colour from its diffuse colour: as bright as it, less where reflection and
// transmission would together pass more than the light (luminance 1).
float3 foliageColor(float3 diffuseColor)
{
    float luminance = dot(diffuseColor, float3(0.2126, 0.7152, 0.0722));
    return diffuseColor * min(1.0, (1.0 - luminance) / max(luminance, 1e-4));
}

// A surface lit by model M: the light that casts the shadows at visibility (1 lit, 0 in shadow), through M's shadow and
// then its strength, so a toon threshold keeps its shape through the twilight cross-fade; the second light unshadowed, what a foliage surface passes of each from behind, and the ambient; emission is not
// added. Every lit draw (mesh, Impostor, terrain) goes through here, so lights and sky ambient change in one place.
float3 lightSurface<M : IShadingModel>(SurfaceData s, LightSample first, LightSample second, AmbientSample ambient, float2* dfg)
{
    first.visibility = lerp(1.0, M.shadow(first.visibility, s), first.strength);
    float3 lit = M.shade(s, first, dfg) + M.transmitted(s, first) + M.ambient(s, ambient, dfg);

    // The second light is the moon by day or the sun by night, often none: the branch is uniform across a draw.
    if (any(second.color > float3(0.0)))
    {
        second.visibility = lerp(1.0, M.shadow(second.visibility, s), second.strength);
        lit += M.shade(s, second, dfg) + M.transmitted(s, second);
    }

    return lit;
}

// GTAO's multi-bounce fit (Jimenez et al. 2016, eq. 10): the light that bounces back into a crease of this albedo
// lifts visibility a towards 1, per channel. Never below a.
float3 multiBounce(float a, float3 albedo)
{
    float3 x = (2.0404 * albedo) - 0.3324;
    float3 y = (-4.7951 * albedo) + 0.6417;
    float3 z = (2.7552 * albedo) + 0.6903;
    return max(float3(a), (((a * x) + y) * a + z) * a);
}

// Lagarde and de Rousiers' specular occlusion (Moving Frostbite to PBR, 2014) from diffuse visibility a, with roughness
// as GGX's alpha, the perceptual roughness squared.
float specularOcclusion(float noV, float a, float roughness)
{
    return saturate(pow(noV + a, exp2((-16.0 * roughness) - 1.0)) - 1.0 + a);
}
