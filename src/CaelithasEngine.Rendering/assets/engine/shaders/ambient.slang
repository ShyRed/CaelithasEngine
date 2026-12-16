// The lights and the ambient at a lit point (docs/design/sky-ambient.md): included by mesh.slang, impostor.slang and
// terrain.slang after shadows.slang and `import shading;`, so every lit draw builds its LightSamples and its
// AmbientSample the same way. Set 1 is the receivers' set (ShadowMaps.CreateSetLayout): the shadow maps at binding 0,
// then what this file reads.

// Per View a layer: its sky-view table at mip 0 and its mips below (SkyRadiance), linear, clamped.
[[vk::binding(1, 1)]] Sampler2DArray<float4> skyRadiance;

// The last Frame's GTAO at half resolution (AmbientOcclusion): bent normal in its view axes and visibility, packed as
// four unorm8; and its view depth in metres at the same texels. Both read with Load.
[[vk::binding(2, 1)]] Texture2D<uint> occlusionHistory;
[[vk::binding(3, 1)]] Texture2D<float> occlusionDepth;

// The forest canopy over the first View's ground (Canopy): x the crowns' cover, 0 to 1, blurred over a few metres; y
// their tops' height above the map's plane in metres. Linear, clamped.
[[vk::binding(4, 1)]] Sampler2D<float2> canopyMap;

// How far the canopy's full cover lets sky light through: exp(-CanopyDensity), a fifth (docs/design/sky-ambient.md).
static const float CanopyDensity = 1.6;

// Below a crown's top, its cover takes hold over this many metres, so a crown's own upper leaves are not darkened.
static const float CanopyDepth = 3.0;

// Last Frame's depth at a texel may differ from this point's by this share of its distance and still be the same
// surface; past it the texel is something the camera now sees past, and gives no occlusion.
static const float HistoryTolerance = 0.06;

// The two directional lights at a point whose shadow-map visibility is shadow: the first casts, as much as the View's
// shadow strength says; the second does not. A geometric normal facing away from a light leaves it unlit, as at a
// terminator.
void lightsAt(ViewConstants* view, float shadow, out LightSample first, out LightSample second)
{
    first.toLight = view->toLight.xyz;
    first.color = view->light.rgb;
    first.visibility = shadow;
    first.strength = view->toLight.w;
    second.toLight = view->toLight2.xyz;
    second.color = view->light2.rgb;
    second.visibility = 1.0;
    second.strength = 0.0;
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

// Last Frame's GTAO at a camera-relative point in view axes, found where the point was then: its visibility and bent
// normal, turned into this Frame's view axes. Bilinear over the four nearest texels, each weighted by whether its
// depth is this point's; none that match, or no history, give visibility 1 and the normal itself.
void occlusionAt(ViewConstants* view, float3 p, float3 normal, out float visibility, out float3 bent)
{
    visibility = 1.0;
    bent = normal;
    float4 projection = view->historyProjection;
    if (projection.z == 0.0)
    {
        return;
    }

    float3 last = float3(
        dot(view->history0.xyz, p) + view->history0.w,
        dot(view->history1.xyz, p) + view->history1.w,
        dot(view->history2.xyz, p) + view->history2.w);
    float distance = -last.z;
    if (distance <= 1e-3)
    {
        return;
    }

    float4 area = view->historyArea;
    float2 ndc = float2(last.x * projection.x, -last.y * projection.y) / distance;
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
        if ((asuint(stored) & 7u) != (uint(projection.w) & 7u) || abs(stored - distance) > (HistoryTolerance * distance) + 0.02)
        {
            continue;
        }

        packedSum += w * unpackOcclusion(occlusionHistory.Load(int3(t, 0)));
        sum += w;
    }

    if (sum <= 1e-4)
    {
        return;
    }

    // Partly matched: what did not match counts as unoccluded.
    float4 o = packedSum / sum;
    float trust = saturate(sum * 2.0);
    float3 lastBent = (o.xyz * 2.0) - 1.0;
    float3 turned = (view->history0.xyz * lastBent.x) + (view->history1.xyz * lastBent.y) + (view->history2.xyz * lastBent.z);
    visibility = lerp(1.0, o.w, trust);
    bent = normalize(lerp(normal, turned, trust) + float3(0.0, 0.0, 1e-6));
}

// How much sky the forest canopy above a camera-relative point leaves it: none of the darkening above the crowns'
// tops, all of it CanopyDepth below them, fading out at the map's edge.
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

    float2 crowns = canopyMap.SampleLevel(m.xy / side, 0);
    float under = saturate((crowns.y - m.z) / CanopyDepth) * saturate(edge / info.z);
    return exp(-CanopyDensity * crowns.x * under);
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
    sample.visibility = visibility * canopyAt(view, p);
    return sample;
}
