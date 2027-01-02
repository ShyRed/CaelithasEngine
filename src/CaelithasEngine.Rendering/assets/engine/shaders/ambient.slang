// The lights and the ambient at a lit point (docs/design/sky-ambient.md): included by mesh.slang, impostor.slang and
// terrain.slang after shadows.slang and `import shading;`, so every lit draw builds its LightSamples and its
// AmbientSample the same way. Set 1 is the receivers' set (ShadowMaps.CreateSetLayout): the shadow maps at binding 0,
// then what this file reads, the sun's contact shadows at binding 5 among them.

// Per View a layer: its sky-view table at mip 0 and its mips below (SkyRadiance), linear, clamped.
[[vk::binding(1, 1)]] Sampler2DArray<float4> skyRadiance;

// This Frame's GTAO at half resolution (AmbientOcclusion), written between the View's depth pre-pass and its shading:
// bent normal in view axes and visibility, packed as four unorm8; and the view depth in metres at the same texels.
// Both read with Load.
[[vk::binding(2, 1)]] Texture2D<uint> occlusionResult;
[[vk::binding(3, 1)]] Texture2D<float> occlusionDepth;

// The forest canopy over the first View's ground (Canopy): x the share of the sky the crowns let through to the floor,
// averaged over a few metres; y their tops' and z their bases' heights above the map's plane in metres. Linear, clamped.
[[vk::binding(4, 1)]] Sampler2D<float4> canopyMap;

// This Frame's contact shadows (ContactShadows), written between the View's depth pre-pass and its shading at the
// Scene Target's resolution: 1 lit, 0 in full contact shadow. Read with Load at the shaded pixel.
[[vk::binding(5, 1)]] Texture2D<float> contactShadows;

// The clouds' shadow map (AtmospherePass's shadowMain in clouds.slang), read with Load: a Beer shadow map along the light
// that casts the shadows, x the distance up the light's ray from the layer's base to where the light first meets cloud,
// y the mean extinction below it, z the most optical depth.
[[vk::binding(6, 1)]] Texture2D<float4> cloudShadowMap;

// The Ground Cover map (GroundCover): the grass's fields from above around the first View's camera, two layers, one
// per anchor, with mips. The sward map holds the square root of the sward's colour and its cover; the ground map the
// litter that shows through it, the share of a field's full arrival, and the grass's height in 2 m. Linear; the images
// hold the map toroidally and wrap, so groundCoverAt clamps to the map's edge itself.
[[vk::binding(7, 1)]] Sampler2DArray<float4> groundSwardMap;
[[vk::binding(8, 1)]] Sampler2DArray<float4> groundCoverMap;

// A GTAO texel's depth, taken at one pixel of its 2 x 2, may differ from this point's by this share of its distance and
// still be the same surface; past it the texel is another surface, across an edge, and gives no occlusion.
static const float OcclusionTolerance = 0.06;

// The clouds' shadow map's texel at a point of the map image, between the four around it by smoothstep weights, wrapping
// at its side: plain bilinear spreads an edge over a whole 20 m texel, these over about 0.7 of one, still continuous.
float4 cloudShadowTexel(float2 at, int side)
{
    at -= 0.5;
    float2 i = floor(at);
    float2 f = at - i;
    f = f * f * (3.0 - (2.0 * f));
    // The wrap in floats: an integer remainder is tens of instructions on a GPU, and every lit pixel takes this.
    int2 a = clamp(int2(i - (float(side) * floor(i / float(side)))), int2(0), int2(side - 1));
    int2 b = select(a + 1 == side, int2(0), a + 1);
    float4 low = lerp(cloudShadowMap.Load(int3(a.x, a.y, 0)), cloudShadowMap.Load(int3(b.x, a.y, 0)), f.x);
    float4 high = lerp(cloudShadowMap.Load(int3(a.x, b.y, 0)), cloudShadowMap.Load(int3(b.x, b.y, 0)), f.x);
    return lerp(low, high, f.y);
}

// The clouds' transmittance towards the light that casts the shadows, at a camera-relative point p in view axes: the
// point moved along the light onto the layer's base plane picks the map's texel, and its distance up the light's ray
// against where the light meets cloud gives Hillaire's Beer optical depth, min(most, mean x max(0, front - t)). It
// fades to none over the outer fifth of the window's radius, with the clouds for an eye high above them, and below 6
// degrees to the clouds' transmittance towards the sun from the camera (a casting moon's: a uniform dimming). 1
// without clouds.
float cloudShadowAt(ViewConstants* view, float3 p)
{
    float4 info = view->cloudInfo;
    if (info.x == 0.0)
    {
        return 1.0;
    }

    float up = dot(view->cloud2.xyz, p);
    float altitude = up + view->cloud2.w - (max(dot(p, p) - (up * up), 0.0) * info.w);
    float2 across = float2(dot(view->cloud0.xyz, p) + view->cloud0.w, dot(view->cloud1.xyz, p) + view->cloud1.w);
    float4 light = view->cloudSun;
    float below = light.z - altitude;
    float2 at = across + (light.xy * below);
    float half = 0.5 * info.x;
    float reach = saturate((1.0 - (length(at - half) / half)) * 5.0) * view->cloudFade.w;
    float4 beer = cloudShadowTexel(at + info.yz, int(info.x));
    float depth = min(beer.z, beer.y * max(0.0, beer.x + (below * light.w)));
    // As the light sets the map fades out, its slant through the layer too long to trace, and the rest takes the clouds'
    // transmittance towards the sun from the View's camera: the sun disc showing gives full direct light and long, hard
    // geometry shadows, hidden behind a cloud none, as the player sees it. A casting moon keeps a coverage dimming.
    float4 fade = view->cloudFade;
    float low = fade.z > 0.0 ? (1.0 - fade.x) * view->cloudSunThrough[0] : fade.y;
    return lerp(fade.x + low, (exp(-depth) * fade.x) + low, reach);
}

// The two directional lights at a point whose shadow-map visibility is shadow: the first casts, as much as the View's
// shadow strength says; the second does not. A geometric normal facing away from a light leaves it unlit, as at a
// terminator.
// The clouds' shadow at a camera-relative point p (view axes) dims the first light's colour, as the air's transmittance
// does, not its visibility: the twilight fade and Anime's threshold shape the shadow maps' shadow alone.
void lightsAt(ViewConstants* view, float shadow, float3 p, out LightSample first, out LightSample second)
{
    first.toLight = view->toLight.xyz;
    first.color = view->light.rgb * cloudShadowAt(view, p);
    first.visibility = shadow;
    first.strength = view->toLight.w;
    second.toLight = view->toLight2.xyz;
    second.color = view->light2.rgb;
    second.visibility = 1.0;
    second.strength = 0.0;
}

// The sun's contact shadow at the pixel being shaded (its SV_Position), which multiplies the shadow maps' visibility
// of the light that casts: 1 while contact shadows are off, or outside the View's area.
float contactAt(ViewConstants* view, float4 position)
{
    float4 area = view->contactArea;
    int2 pixel = int2(position.xy);
    if (area.z == 0.0 || any(float2(pixel) < area.xy) || any(float2(pixel) >= area.xy + area.zw))
    {
        return 1.0;
    }

    return contactShadows.Load(int3(pixel, 0));
}

float3 toLocal(ViewConstants* view, float3 v)
{
    return float3(dot(view->local0.xyz, v), dot(view->local1.xyz, v), dot(view->local2.xyz, v));
}

// The sky-view table's coordinates of a local direction, 0 to 1 across its tile, as atmosphere-common.slang's
// skyViewAt: the latitude squared towards the horizon, the azimuth from the sun's, mirrored.
float2 skyCoordinates(float4 horizon, float3 direction)
{
    float zenithHorizonAngle = horizon.x;
    float beta = horizon.y;
    float zenith = acos(clamp(direction.z, -1.0, 1.0));
    float y = zenith < zenithHorizonAngle
        ? 0.5 * (1.0 - sqrt(max(0.0, 1.0 - (zenith / zenithHorizonAngle))))
        : 0.5 + (0.5 * sqrt(min(1.0, (zenith - zenithHorizonAngle) / max(beta, 1e-6))));
    float flat = length(direction.xy);
    float cosAzimuth = flat > 1e-6 ? direction.x / flat : 1.0;
    float x = sqrt(saturate(0.5 - (0.5 * cosAzimuth)));
    return float2((0.5 / 192.0) + (x * (1.0 - (1.0 / 192.0))), (0.5 / 108.0) + (y * (1.0 - (1.0 / 108.0))));
}

// The sky a lobe of this roughness sees around a local direction: the radiance image's mip for the roughness, as
// Filament maps a prefiltered cube's (lod = last mip times perceptual roughness), the ground below the horizon
// blended over a band that widens with roughness.
float3 skyLightAt(AmbientLight* a, float3 direction, float perceptualRoughness)
{
    float3 sky;
    if (a->ground.w > 0.0)
    {
        float4 horizon = a->horizon;
        sky = skyRadiance.SampleLevel(float3(skyCoordinates(horizon, direction), horizon.z), perceptualRoughness * horizon.w).rgb;
    }
    else
    {
        sky = shWhite(a->sh, direction);
    }

    float band = 0.02 + (0.5 * perceptualRoughness * perceptualRoughness);
    return lerp(a->ground.rgb, sky, smoothstep(-band, band, direction.z));
}

// A GTAO texel's four unorm8: bent normal xyz as n / 2 + 1 / 2, then visibility (gtao.slang's packOcclusion).
float4 unpackOcclusion(uint v)
{
    return float4(float(v & 255u), float((v >> 8) & 255u), float((v >> 16) & 255u), float(v >> 24)) * (1.0 / 255.0);
}

// This Frame's GTAO at a camera-relative point in view axes: its visibility and bent normal, at the texels its pixel
// falls among. Bilinear over the four nearest texels, each weighted by whether its depth is this point's (a depth-aware
// upsample); none that match, or no GTAO this Frame, give visibility 1 and the normal itself.
void occlusionAt(ViewConstants* view, float3 p, float3 normal, out float visibility, out float3 bent)
{
    visibility = 1.0;
    bent = normal;
#ifdef CLEAR
    // Of what lies behind such a surface, not its own (water.slang).
    float4 area = float4(0.0, 0.0, 0.0, 0.0);
#else
    float4 area = view->occlusionArea;
#endif
    float distance = -p.z;
    if (area.z == 0.0 || distance <= 1e-3)
    {
        return;
    }

    float4 projection = view->projection;
    float2 ndc = float2(p.x * projection.x, -p.y * projection.y) / distance;
    float2 texel = area.xy + (((ndc * 0.5) + 0.5) * area.zw) - 0.5;
    float2 base = floor(texel);
    float2 f = texel - base;
    float sum = 0.0;
    float4 packedSum = float4(0.0);
    for (uint i = 0; i < 4; i++)
    {
        int2 t = int2(base) + int2(int(i & 1u), int(i >> 1));
        if (any(float2(t) < area.xy) || any(float2(t) >= area.xy + area.zw))
        {
            continue;
        }

        float w = ((i & 1u) != 0 ? f.x : 1.0 - f.x) * ((i >> 1) != 0 ? f.y : 1.0 - f.y);
        float stored = occlusionDepth.Load(int3(t, 0));
        if (abs(stored - distance) > (OcclusionTolerance * distance) + 0.02)
        {
            continue;
        }

        packedSum += w * unpackOcclusion(occlusionResult.Load(int3(t, 0)));
        sum += w;
    }

    if (sum <= 1e-4)
    {
        return;
    }

    // Partly matched: what did not match counts as unoccluded.
    float4 o = packedSum / sum;
    float trust = saturate(sum * 2.0);
    visibility = lerp(1.0, o.w, trust);
    bent = normalize(lerp(normal, (o.xyz * 2.0) - 1.0, trust) + float3(0.0, 0.0, 1e-6));
}

// How much sky the forest canopy above a camera-relative point leaves it: none above the crowns' tops, all of the
// floor's at and below their bases, and between them as Beer and Lambert have it with the leaf area above the point,
// T^(share of the crown's depth above it); fading out at the map's edge.
float canopyAt(ViewConstants* view, float3 p)
{
    float4 info = view->canopyInfo;
    if (info.x == 0.0)
    {
        return 1.0;
    }

    float3 m = float3(
        dot(view->canopy0.xyz, p) + view->canopy0.w,
        dot(view->canopy1.xyz, p) + view->canopy1.w,
        dot(view->canopy2.xyz, p) + view->canopy2.w);
    float side = info.y;
    float edge = min(min(m.x, side - m.x), min(m.y, side - m.y));
    if (edge <= 0.0)
    {
        return 1.0;
    }

    float4 crowns = canopyMap.SampleLevel(m.xy / side, 0);
    float under = saturate((crowns.y - m.z) / max(crowns.y - crowns.z, 1.0)) * saturate(edge / info.z);
    return pow(max(crowns.x, 1e-3), under);
}

// What the Ground Cover map holds under a camera-relative point (groundCoverAt).
struct GroundCoverSample
{
    float3 sward;        // the sward's colour by its kinds, linear
    float cover;         // the grass's density, 0 to 1
    float litter;        // the litter that shows through it, 0 to 1
    float height;        // the grass's height, metres
    float known;         // how far a field reaches the point, 0 to 1: 0 off the map, past its edge and where no Node's
                         // field has arrived, where the terrain's own sward stands in
};

// The Ground Cover map under a camera-relative point p, with p's screen gradients for the mip, crossfading from the
// last anchor's map while a new one fades in. Selects only, no early return (#250).
GroundCoverSample groundCoverAt(ViewConstants* view, float3 p, float3 dpdx, float3 dpdy)
{
    float4 info = view->groundCoverInfo;
    float side = max(info.y, 1.0);
    float2 m = float2(dot(view->groundCover0.xyz, p) + view->groundCover0.w, dot(view->groundCover1.xyz, p) + view->groundCover1.w);
    float2 gx = float2(dot(view->groundCover0.xyz, dpdx), dot(view->groundCover1.xyz, dpdx)) / side;
    float2 gy = float2(dot(view->groundCover0.xyz, dpdy), dot(view->groundCover1.xyz, dpdy)) / side;
    float edge = min(min(m.x, side - m.x), min(m.y, side - m.y));
    float4 shift = view->groundCoverShift;
    float2 at = (clamp(m, 0.5, side - 0.5) + shift.xy) / side;
    float4 sward = groundSwardMap.SampleGrad(float3(at, info.w), gx, gy);
    float4 ground = groundCoverMap.SampleGrad(float3(at, info.w), gx, gy);
    float weight = saturate(edge / max(info.z, 1.0)) * info.x;

    float4 fade = view->groundCoverFade;
    if (fade.x < 1.0)
    {
        float2 b = float2(dot(view->groundCover2.xyz, p) + view->groundCover2.w, dot(view->groundCover3.xyz, p) + view->groundCover3.w);
        float2 bx = float2(dot(view->groundCover2.xyz, dpdx), dot(view->groundCover3.xyz, dpdx)) / side;
        float2 by = float2(dot(view->groundCover2.xyz, dpdy), dot(view->groundCover3.xyz, dpdy)) / side;
        float beforeEdge = min(min(b.x, side - b.x), min(b.y, side - b.y));
        float2 atBefore = (clamp(b, 0.5, side - 0.5) + shift.zw) / side;
        float4 swardBefore = groundSwardMap.SampleGrad(float3(atBefore, fade.y), bx, by);
        float4 groundBefore = groundCoverMap.SampleGrad(float3(atBefore, fade.y), bx, by);
        float weightBefore = saturate(beforeEdge / max(info.z, 1.0)) * info.x;
        sward = lerp(swardBefore, sward, fade.x);
        ground = lerp(groundBefore, ground, fade.x);
        weight = lerp(weightBefore, weight, fade.x);
    }

    GroundCoverSample result;
    result.sward = sward.rgb * sward.rgb;
    result.cover = sward.a;
    result.litter = ground.x;
    result.height = ground.z * 2.0;
    result.known = ground.y * weight;
    return result;
}

// The ambient at a lit point: its position p, camera-relative in view axes, and its interpolated vertex normal, both
// unit normals in view axes. The bent normal moves the shading normal by how far GTAO bent the geometric one, so
// normal maps keep their detail; the mirror direction gets Filament's horizon term from the vertex normal.
AmbientSample ambientAt(ViewConstants* view, SurfaceData s, float3 p, float3 vertexNormal)
{
    AmbientLight* a = view->ambient;
    float visibility;
    float3 bent;
    occlusionAt(view, p, vertexNormal, visibility, bent);
    float3 n = normalize(s.normal + (bent - vertexNormal) + float3(0.0, 0.0, 1e-6));
    float3 r = reflect(-s.toEye, s.normal);
    float horizon = min(1.0 + dot(r, vertexNormal), 1.0);

    AmbientSample sample;
    sample.irradiance = shWhite(a->sh, toLocal(view, n));
    sample.radiance = skyLightAt(a, toLocal(view, r), s.perceptualRoughness) * (horizon * horizon);
    sample.average = max(a->sh[0].rgb, float3(0.0));
    sample.visibility = visibility;
    sample.canopy = canopyAt(view, p);
    return sample;
}

#include "lights.slang"
