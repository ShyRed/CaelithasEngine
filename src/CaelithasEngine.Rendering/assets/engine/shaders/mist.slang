// Mist with light shafts (CaelithasEngine.Rendering.Atmospheres.MistPass), after Wronski 2014 and Hillaire 2015: per View
// a grid of Froxels out to MistFar, finer near the eye. mistLight fills each Froxel with the mist's light, the casting
// light through the sun's shadow cascades and the clouds' shadow map, and the sky's mean under the canopy; mistGlow, where
// a View has local lights, fills a second grid with theirs, through their shadow maps; mistSum adds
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
    float4 area;         // the View's area in the target's pixels: xy offset, zw size; for the dispatches x: how much of the
                         // local lights' light the mist takes, MistLayer.LocalLights; y: metres before the eye over which
                         // it comes in, MistLayer.LocalLightsNear, over 0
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

[[vk::binding(5, 0)]] [format("rgba16f")] RWTexture3D<float4> glow;    // rgb: what the local lights give a Froxel's mist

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
        float shadow = lerp(1.0, airShadowAt(view, p), view->toLight.w) * cloudShadowAt(view, p);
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

// How many points of a Froxel's depth a local light's shadow and angle are looked up at.
static const uint GlowSteps = 4;

// A Froxel shows the mean over its width of light that falls as 1 over the distance h of its rays from the light. A disc as large as the
// Froxel, w wide, has the mean 2 / R = 1 / (0.28 w) at its middle: so h ends there.
static const float GlowSpread = 0.28;

// A light near a ray lights a short piece of it far more than the rest, and a Froxel is metres deep. So along each Froxel's depth the
// square's fall is added up in closed form, and the points where the shadow, the angle and the reach are looked up lie at even angles
// seen from the light, close together where it is near (Kulla and Fajardo 2012). It needs no other Frames to settle: a carried torch
// leaves no trail and a fire that is put out leaves no glow, and it doesn't flicker as a chance point does.
//
// Right before the eye the glow fades out: a torch in the player's own hand lights that air most, straight into the eye, and hid the wood
// it should light.
[shader("compute")]
[numthreads(4, 4, 4)]
void mistGlow(uint3 id : SV_DispatchThreadID)
{
    if (any(int3(id) >= grid.xyz))
    {
        return;
    }

    float4 info = view->localLights;
    float2 scales = view->projection.xy;
    float comesIn = 0.0;
    float3 sum = float3(0.0);
    if (lit[id].a > 1e-7)
    {
        float3 ray = rayAt((float2(id.xy) + 0.5) / float2(grid.xy));
        float along = length(ray);
        float3 direction = ray / along;
        float middle = sliceDepth(float(id.z) + 0.5);
        comesIn = smoothstep(0.0, area.y, middle * along);
        float start = sliceDepth(float(id.z)) * along;
        float end = sliceDepth(float(id.z) + 1.0) * along;
        float2 width = 2.0 * middle / (scales * float2(grid.xy));
        float spread = GlowSpread * GlowSpread * width.x * width.y;
        uint2 mask = lightsAt(scales, info, ray * middle);
        uint first = uint(info.z);
        for (uint word = 0; word < 2; word++)
        {
            uint bits = mask[word];
            while (bits != 0)
            {
                LocalLight light = localLights[first + (32 * word) + firstbitlow(bits)];
                bits &= bits - 1;
                float ahead = dot(light.place.xyz, direction);
                float3 beside = (direction * ahead) - light.place.xyz;
                float square = dot(beside, beside);
                float h = sqrt(max(max(square, light.color.w) + spread, 1e-6));
                float a = start - ahead;
                float b = end - ahead;
                float angle = atan2(h * (b - a), (h * h) + (a * b));
                float from = atan2(a, h);
                float mean = 0.0;
                for (uint i = 0; i < GlowSteps; i++)
                {
                    float t = clamp(h * tan(from + (angle * (float(i) + 0.5) / float(GlowSteps))), a, b);
                    float3 away = -(beside + (direction * t));
                    float far = dot(away, away);
                    float3 toLight = away * rsqrt(max(far, 1e-8));
                    float share = lightShare(light, far, toLight);
                    if (share > 0.0)
                    {
                        // One tap: the grid is coarser than any filter. The air has no normal.
                        float shadow = light.more.y > 0.0 ? lerp(1.0, localShadow(view, light.more, away, float3(0.0), 1), light.more.w) : 1.0;
                        mean += share * shadow * phaseOf(dot(direction, toLight));
                    }
                }

                // The light's colour is its strength over pi.
                sum += light.color.rgb * (MistPi * mean * angle / (float(GlowSteps) * h * (b - a)));
            }
        }
    }

    // Beside a small lamp more than a half float holds.
    glow[id] = float4(min(sum * (area.x * comesIn), float3(60000.0)), 0.0);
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
    float3 glowing = float3(0.0);
    bool lamps = view->localLights.x > 0.0;
    float heldFrom = view->localLook.x;
    float through = 1.0;
    float start = 0.0;
    for (int k = 0; k < grid.z; k++)
    {
        float end = sliceDepth(float(k) + 1.0);
        float4 here = lit[int3(id.xy, k)];
        float passes = exp(-here.a * (end - start) * along);
        gathered += here.rgb * (through * (1.0 - passes) / max(here.a, 1e-9));
        if (lamps)
        {
            glowing += glow[int3(id.xy, k)].rgb * (through * (1.0 - passes));
        }

        through *= passes;
        start = end;

        // The local lights' part keeps its colour by the rule of what they light (hold-color.slang), as a whole: else it would outshine
        // the ground beside the fire at night and turn white. The sun's part stays as it is.
        sum[int3(id.xy, k)] = float4(lamps ? gathered + holdColor(glowing, heldFrom) : gathered, through);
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
