// Mist with light shafts (CaelithasEngine.Rendering.Atmospheres.MistPass), after Wronski 2014 and Hillaire 2015: per View
// a grid of Froxels out to MistFar, finer near the eye. mistLight fills each Froxel with the mist's light, the casting
// light through the sun's shadow cascades and the clouds' shadow map, and the sky's mean under the canopy; mistSum adds
// them up from the eye outwards; and mistFragment lays the sum over the drawn scene, with the rest of the way past the
// grid in closed form. docs/design/mist.md gives the reasons; MistMath is this file's march on the CPU, so a change here
// changes it there.

#include "instances.slang"
#include "shadows.slang"
import shading;
#include "ambient.slang"

[[vk::push_constant]] cbuffer Mist
{
    ViewConstants* view;
    float2 grown;        // x: e^MistCurve - 1; y: this Frame's offset along each Froxel's depth, 0 to 1
    int3 grid;           // the grid's Froxels
    float underCanopy;   // scattering a metre more under closed crowns
    float4 layer;        // x: scattering a metre at the layer's base; y: metres it thins to 1/e over; z: the eye's height
                         // above its base; w: 1 / (2 x the body's radius)
    float4 area;         // the View's area in the target's pixels: xy offset, zw size
    float4 last0;        // rows from view axes, camera-relative, into the last Frame's
    float4 last1;
    float4 last2;
    float4 lastView;     // xy: the last Frame's projection scales; z: this exposure over the last one's; w: the last grid's
                         // share, 0 for none
};

[[vk::binding(0, 0)]] [format("rgba16f")] RWTexture3D<float4> lit;     // rgb: light scattered in a metre; a: extinction a metre
[[vk::binding(1, 0)]] [format("rgba16f")] RWTexture3D<float4> sum;     // rgb: light gathered up to a slice's end; a: transmittance
[[vk::binding(2, 0)]] Sampler3D<float4> summed;                        // the same, linear, clamped
[[vk::binding(3, 0)]] Sampler2D<float> depthTarget;                    // reversed-Z, 0 at infinity; nearest
[[vk::binding(4, 0)]] Sampler3D<float4> lastLit;                       // the last Frame's lit, linear, clamped

// The grid's reach and its slices' growth: slice k ends at MistFar (e^(MistCurve k / slices) - 1) / (e^MistCurve - 1).
static const float MistFar = 200.0;
static const float MistCurve = 4.0;

// Henyey and Greenstein's forward share: mist droplets throw light onwards, and a second lobe back lifts the side away
// from the sun a little.
static const float Forward = 0.7;
static const float Backward = -0.2;
static const float BackwardShare = 0.35;

// Past this far the mist ends: the sky's own haze has taken over.
static const float MistEnd = 30000.0;

static const float InverseFourPi = 0.0795774715;
static const float MistPi = 3.14159265;

float lobe(float g, float cosTheta)
{
    float d = 1.0 + (g * g) - (2.0 * g * cosTheta);
    return InverseFourPi * (1.0 - (g * g)) / (d * sqrt(d));
}

float phaseOf(float cosTheta)
{
    return lerp(lobe(Forward, cosTheta), lobe(Backward, cosTheta), BackwardShare);
}

float sliceDepth(float slice)
{
    return MistFar * (exp(MistCurve * slice / float(grid.z)) - 1.0) / grown.x;
}

float3 rayAt(float2 uv)
{
    float2 ndc = (uv * 2.0) - 1.0;
    return float3(ndc.x / view->projection.x, -ndc.y / view->projection.y, -1.0);
}

// The layer thins with its height; what lies under crowns reaches up to their tops, where the canopy lets all light in.
float densityAt(float height, float canopy)
{
    return (layer.x * exp(-max(height, 0.0) / layer.y)) + (underCanopy * (1.0 - canopy));
}

float sliceOf(float depth)
{
    return float(grid.z) * log(1.0 + (min(depth, MistFar) * grown.x / MistFar)) / MistCurve;
}

float heightOf(float3 p)
{
    float up = dot(view->local2.xyz, p);
    return layer.z + up + (max(dot(p, p) - (up * up), 0.0) * layer.w);
}

// The casting light at a point in the air: one compare tap in the first cascade that holds it. The mist has no surface to
// offset from, and the grid is coarser than any filter.
float shadowAt(float3 p)
{
    uint count = uint(view->shadow.params.x);
    for (uint c = 0; c < count; c++)
    {
        ShadowCascade cascade = view->shadow.cascades[c];
        float3 q = inCascade(cascade, p);
        float edge;
        if (insideCascade(cascade, q, edge))
        {
            float size = view->shadow.params.y;
            float2 texels = ((float2(q.x, -q.y) * cascade.scales.x * 0.5) + 0.5) * size;
            return shadowMaps.SampleCmpLevelZero(float3(tapAt(cascade, texels, size, 1.0 / size), float(c)), (q.z * cascade.scales.y) + cascade.scales.z);
        }
    }

    return 1.0;
}

// What the mist scatters towards the eye from the casting light, per unit of it, and from the sky.
float3 lightTowards(float3 direction, float shadow)
{
    // light holds what a white surface facing it shows: its irradiance over pi.
    return view->light.rgb * (MistPi * phaseOf(dot(direction, view->toLight.xyz)) * shadow);
}

// The sky's light, dimmed by the crowns above, and what open ground throws back, each half of the way around. Crowns let in
// the sky overhead and not the horizon's glow, so the shade's mist is bluer; and the ground under them is dark itself, so
// its light passes them twice.
float3 skyTowards(float canopy)
{
    AmbientLight* a = view->ambient;
    float3 mean = max(a->sh[0].rgb, float3(0.0));
    float3 below = min(0.5 * max(a->ground.rgb, float3(0.0)), mean);
    float3 above = lerp(0.5 * shWhite(a->sh, float3(0.0, 0.0, 1.0)), mean - below, canopy);
    return canopy * (above + (below * canopy));
}

[shader("compute")]
[numthreads(4, 4, 4)]
void mistLight(uint3 id : SV_DispatchThreadID)
{
    if (any(int3(id) >= grid.xyz))
    {
        return;
    }

    float2 uv = (float2(id.xy) + 0.5) / float2(grid.xy);
    float3 ray = rayAt(uv);
    float at = frac(grown.y + (0.5 * float((id.x ^ id.y) & 1u)) + (0.25 * float(id.y & 1u)));
    float3 p = ray * sliceDepth(float(id.z) + at);
    float canopy = canopyAt(view, p);
    float extinction = densityAt(heightOf(p), canopy);
    float3 light = float3(0.0);
    if (extinction > 1e-7)
    {
        float shadow = lerp(1.0, shadowAt(p), view->toLight.w) * cloudShadowAt(view, p);
        light = lightTowards(normalize(ray), shadow) + skyTowards(canopy);
    }

    float4 now = float4(light * extinction, extinction);

    // The last Frame's grid where this Froxel's middle was, so that the offsets of many Frames average out.
    if (lastView.w > 0.0)
    {
        float3 middle = ray * sliceDepth(float(id.z) + 0.5);
        float3 q = float3(dot(last0.xyz, middle) + last0.w, dot(last1.xyz, middle) + last1.w, dot(last2.xyz, middle) + last2.w);
        float2 across = (float2(q.x * lastView.x, -q.y * lastView.y) / max(-q.z, 1e-4) * 0.5) + 0.5;
        float3 coordinates = float3(across, sliceOf(max(-q.z, 0.0)) / float(grid.z));
        if (q.z < 0.0 && all(coordinates >= 0.0) && all(coordinates <= 1.0))
        {
            float4 before = lastLit.SampleLevel(coordinates, 0);
            now = lerp(now, float4(before.rgb * lastView.z, before.a), lastView.w);
        }
    }

    lit[id] = now;
}

[shader("compute")]
[numthreads(8, 8, 1)]
void mistSum(uint3 id : SV_DispatchThreadID)
{
    if (any(int2(id.xy) >= grid.xy))
    {
        return;
    }

    float along = length(rayAt((float2(id.xy) + 0.5) / float2(grid.xy)));
    float3 gathered = float3(0.0);
    float through = 1.0;
    float start = 0.0;
    for (int k = 0; k < grid.z; k++)
    {
        float end = sliceDepth(float(k) + 1.0);
        float4 here = lit[int3(id.xy, k)];
        float passes = exp(-here.a * (end - start) * along);
        gathered += here.rgb * (through * (1.0 - passes) / max(here.a, 1e-9));
        through *= passes;
        start = end;
        sum[int3(id.xy, k)] = float4(gathered, through);
    }
}

[shader("vertex")]
float4 mistVertex(uint vertex : SV_VertexID) : SV_Position
{
    return float4((float2(float((vertex << 1) & 2u), float(vertex & 2u)) * 2.0) - 1.0, 0.0, 1.0);
}

// The optical depth from height h over a way of this length that climbs mu a metre: the layer's full density below its
// base, thinning above it.
float opticalDepth(float h, float mu, float way)
{
    float end = h + (mu * way);
    float steep = max(abs(mu), 1e-5);
    float low = min(h, end);
    float high = low + (steep * way);
    float below = max(min(high, 0.0) - low, 0.0);
    float above = layer.y * (exp(-max(low, 0.0) / layer.y) - exp(-max(high, 0.0) / layer.y));
    return layer.x * (below + max(above, 0.0)) / steep;
}

[shader("fragment")]
float4 mistFragment(float4 position : SV_Position) : SV_Target
{
    float2 uv = (position.xy - area.xy) / area.zw;
    float3 ray = rayAt(uv);
    float along = length(ray);
    float z = depthTarget.Load(int3(int2(position.xy), 0));
    float depth = min(view->projection.z / max(z, 1e-9), MistEnd);
    float slice = sliceOf(depth);
    float4 near = summed.SampleLevel(float3(uv, (slice - 0.5) / float(grid.z)), 0);
    near = lerp(float4(0.0, 0.0, 0.0, 1.0), near, saturate(slice));
    if (depth > MistFar)
    {
        float3 from = ray * MistFar;
        float way = (depth - MistFar) * along;
        float rest = exp(-opticalDepth(heightOf(from), dot(view->local2.xyz, ray) / along, way));
        float3 light = lightTowards(ray / along, cloudShadowAt(view, from)) + skyTowards(1.0);
        near.rgb += near.a * light * (1.0 - rest);
        near.a *= rest;
    }

    return near;
}
