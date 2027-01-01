// Local lights at a lit point (docs/design/local-lights.md): included by ambient.slang, so every lit draw adds them the
// same way. The lights and the cells are bound buffers read by an index, never through an address: AMD's compiler has
// worked out addresses wrongly where a shader reads a row through one inside a branch (docs/design/gpu-workarounds.md).

#include "local-light.slang"
#include "hold-color.slang"

[[vk::binding(9, 1)]] StructuredBuffer<uint2> lightCells;
[[vk::binding(10, 1)]] StructuredBuffer<LocalLight> localLights;

// The shadow maps of the lights that cast, a cube each, along the axes of the shadows' frame, reversed-Z; the compare is
// GREATER_OR_EQUAL, as the sun's (shadows.slang). LocalShadows.Near is their near plane.
[[vk::binding(11, 1)]] SamplerCubeArrayShadow localShadows;

static const float LocalShadowNear = 0.05;

// How far a receiver steps out along its normal, in texels: little where it faces the light, and up to the slope's more
// where the light grazes it, which is where a texel spans the most depth; further where its taps lie around it. Then
// towards the light, in texels and in metres: a light may stand up to LocalShadows.MovedMetres, 5 cm, from where its map
// was drawn, as one that flickers does, and what it lights must not shade itself for that.
static const float LocalShadowNormalTexels = 0.5;
static const float LocalShadowSlopeTexels = 1.5;
static const float LocalShadowTapTexels = 1.0;
static const float LocalShadowDepthTexels = 0.5;
static const float LocalShadowDepthMetres = 0.06;

// How much of a light reaches a point, 0 to 1; away points from the point to the light, in view axes.
float localShadow(ViewConstants* view, float4 more, float3 away, float3 normal, uint taps)
{
    float3 d = -((view->view0.xyz * away.x) + (view->view1.xyz * away.y) + (view->view2.xyz * away.z));
    float3 n = (view->view0.xyz * normal.x) + (view->view1.xyz * normal.y) + (view->view2.xyz * normal.z);
    float texel = more.z * max(max(abs(d.x), abs(d.y)), abs(d.z));
    float facing = saturate(dot(normal, away) * rsqrt(max(dot(away, away), 1e-8)));
    float slope = sqrt(1.0 - (facing * facing));
    d += n * ((LocalShadowNormalTexels + (slope * (LocalShadowSlopeTexels + (taps > 1 ? LocalShadowTapTexels : 0.0)))) * texel);
    float along = max(max(abs(d.x), abs(d.y)), abs(d.z)) - (LocalShadowDepthTexels * texel) - LocalShadowDepthMetres;
    float depth = LocalShadowNear / max(along, LocalShadowNear);
    float cube = more.y - 1.0;
    if (taps <= 1)
    {
        return localShadows.SampleCmpLevelZero(float4(d, cube), depth);
    }

    // Around the point: a tetrahedron's corners with 4 taps, a cube's with 8.
    float sum = 0.0;
    for (uint i = 0; i < taps; i++)
    {
        uint k = i ^ (i << 1);
        float3 corner = (float3(float(k & 1), float((k >> 1) & 1), float((k >> 2) & 1)) * 2.0) - 1.0;
        sum += localShadows.SampleCmpLevelZero(float4(d + (corner * texel), cube), depth);
    }

    return sum / float(taps);
}

// The lights whose reach may take in a camera-relative point p in view axes, a bit each from the View's first light on: its cell's
// words. scales and info are the View's projection.xy and localLights, read by the caller outside every branch; only for a View that has
// lights, info.x.
uint2 lightsAt(float2 scales, float4 info, float3 p)
{
    float depth = max(-p.z, 1e-3);
    float2 at = ((float2(p.x * scales.x, -p.y * scales.y) / depth) * 0.5) + 0.5;
    uint2 tile = uint2(clamp(int2(at * float2(GridCells.xy)), int2(0), int2(GridCells.xy) - 1));
    uint slice = min(uint(gridSlice(depth)), GridCells.z - 1);
    return lightCells[uint(info.y) + tile.x + (GridCells.x * (tile.y + (GridCells.y * slice)))];
}

// How much of a light's strength is left by its reach and its cone, square metres squared from it; the square's own fall comes on top.
float lightShare(LocalLight light, float square, float3 toLight)
{
    float window = saturate(1.0 - (square * light.place.w * square * light.place.w));
    float edge = saturate((-dot(toLight, light.cone.xyz) * light.cone.w) + light.more.x);
    return window * window * edge * edge;
}

// What model M gives for every local light that reaches a camera-relative point p in view axes, added up as it is: for
// what isn't a colour to show yet, such as a particle's light worked out once at its middle. It uses no derivative.
float3 localLightSum<M : IShadingModel>(ViewConstants* view, SurfaceData s, float3 p)
{
    // x: how many lights this View has, 0 for none; y: its first cell; z: its first light.
    float4 info = view->localLights;
    float2 scales = view->projection.xy;
    float3 sum = float3(0.0);
    if (info.x > 0.0)
    {
        uint2 mask = lightsAt(scales, info, p);
        uint first = uint(info.z);
        for (uint word = 0; word < 2; word++)
        {
            uint bits = mask[word];
            while (bits != 0)
            {
                LocalLight light = localLights[first + (32 * word) + firstbitlow(bits)];
                bits &= bits - 1;
                float3 away = light.place.xyz - p;
                float square = dot(away, away);
                LightSample sample;
                sample.toLight = away * rsqrt(max(square, 1e-8));
                sample.color = light.color.rgb * (lightShare(light, square, sample.toLight) / max(square, light.color.w));
                sample.visibility = light.more.y > 0.0 ? lerp(1.0, localShadow(view, light.more, away, s.normal, uint(info.w)), light.more.w) : 1.0;
                sample.strength = 1.0;
                sum += M.local(s, sample);
            }
        }
    }

    return sum;
}

// Ground, stone and most leaves send back more than this share of the light, coal, wet soil and dark bark less. What is darker is held
// from as much darker on, and so keeps its darkness: held as the ground is, coal beside a fire comes a stop too near to it.
static const float HeldAlike = 0.08;

// The light of every local light at such a point as a lit surface shows it: with its colour held.
float3 localLight<M : IShadingModel>(ViewConstants* view, SurfaceData s, float3 p)
{
    if (view->localLights.x <= 0.0)
    {
        return float3(0.0);
    }

    // A metal's base colour is what it reflects. A smooth surface, such as water, shows the light itself, whatever its own colour. The
    // share comes to 1 without a step or a bend.
    float own = lerp(1.0, dot(s.baseColor + s.transmission, float3(0.2126, 0.7152, 0.0722)), smoothstep(0.2, 0.5, s.perceptualRoughness));
    float share = own / HeldAlike;
    share *= pow(1.0 + (share * share * share * share), -0.25);
    return holdColor(localLightSum<M>(view, s, p), view->localLook.x * max(share, 0.05));
}
