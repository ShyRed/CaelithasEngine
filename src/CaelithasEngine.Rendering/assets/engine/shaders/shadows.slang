// The sun's shadow maps as receivers read them (CaelithasEngine.Rendering.Views.SunShadows): included by mesh.slang,
// impostor.slang and terrain.slang after instances.slang, whose ShadowConstants they take. Each pipeline that includes
// it binds the maps in set 1. SunShadows.Select and Weights are the CPU mirror of the choice of cascade;
// docs/design/rendering.md#lighting gives the reasons.

// Every cascade's map, a layer each, with a GREATER_OR_EQUAL compare: a receiver is lit where its depth is at least
// the caster's, as reversed-Z puts the side towards the sun at 1. The sampler repeats: a cached cascade's layer wraps,
// and every tap is held inside its cascade's box first (tapAt), so no tap ever reads past a box's edge.
[[vk::binding(0, 1)]] Sampler2DArrayShadow shadowMaps;

// The share of a cascade blended into the next, from its edge inwards (ShadowSettings.Band).
static const float ShadowBand = 0.1;

// A receiver's depth is pulled this far towards the sun, in texels of the cascade, on top of the normal offset and the
// casters' slope bias: what remains of acne on a flat ground facing the sun.
static const float ShadowDepthTexels = 0.5;

// A point in the View's axes in a cascade's light axes, metres from its centre.
float3 inCascade(ShadowCascade c, float3 p)
{
    return float3(dot(c.rowX.xyz, p) + c.rowX.w, dot(c.rowY.xyz, p) + c.rowY.w, dot(c.rowZ.xyz, p) + c.rowZ.w);
}

// Whether a cascade's box holds a point in light axes, and the larger of its two coordinates across the box, 0 at
// the centre and 1 at the edge (SunShadows.Inside).
bool insideCascade(ShadowCascade c, float3 q, out float edge)
{
    edge = max(abs(q.x), abs(q.y)) * c.scales.x;
    float depth = (q.z * c.scales.y) + c.scales.z;
    return edge < 1.0 && depth >= 0.0 && depth <= 1.0;
}

// A tap texels into a cascade's box, held half a texel inside its edges (less a hair, so a wrapped neighbour never
// takes a share of the bilinear weight), moved to where the box lives in its layer, as uv (SunShadows.TapTexel).
float2 tapAt(ShadowCascade c, float2 texels, float size, float invSize)
{
    float high = size - 0.5 - (1.0 / 512.0);
    return (clamp(texels, float2(0.5, 0.5), float2(high, high)) + c.offset.xy) * invSize;
}

float compareAt(ShadowCascade c, float2 base, float2 offset, float size, float invSize, float layer, float depth)
{
    return shadowMaps.SampleCmpLevelZero(float3(tapAt(c, base + offset, size, invSize), layer), depth);
}

// The light reaching a point from one cascade's map, 0 to 1: hardware-compare PCF, as one 2 x 2 tap, or Castaño's
// 3 x 3 in four bilinear taps or 5 x 5 in nine (The Witness; MJP's Shadows sample, MIT, notices/MJP-Shadows-LICENSE.txt).
// The point first moves along its surface's normal by the normal offset in this cascade's texels.
float cascadeLight(ShadowConstants s, uint cascade, float3 p, float3 normal)
{
    ShadowCascade c = s.cascades[cascade];
    float texel = c.scales.w;
    float3 q = inCascade(c, p + (normal * (s.params.w * texel)));
    float depth = (q.z * c.scales.y) + c.scales.z + (ShadowDepthTexels * texel * c.scales.y);
    float size = s.params.y;
    float invSize = 1.0 / size;
    float layer = float(cascade);
    float2 uv = (float2(q.x, -q.y) * c.scales.x * 0.5) + 0.5;
    float2 texels = uv * size;
    uint taps = uint(s.params.z);
    if (taps <= 1)
    {
        return shadowMaps.SampleCmpLevelZero(float3(tapAt(c, texels, size, invSize), layer), depth);
    }

    float2 base = floor(texels + 0.5);
    float2 st = texels + 0.5 - base;
    base = base - 0.5;
    float sum = 0.0;
    if (taps == 2)
    {
        float2 w0 = 3.0 - (2.0 * st);
        float2 w1 = 1.0 + (2.0 * st);
        float2 o0 = ((2.0 - st) / w0) - 1.0;
        float2 o1 = (st / w1) + 1.0;
        sum += w0.x * w0.y * compareAt(c, base, float2(o0.x, o0.y), size, invSize, layer, depth);
        sum += w1.x * w0.y * compareAt(c, base, float2(o1.x, o0.y), size, invSize, layer, depth);
        sum += w0.x * w1.y * compareAt(c, base, float2(o0.x, o1.y), size, invSize, layer, depth);
        sum += w1.x * w1.y * compareAt(c, base, float2(o1.x, o1.y), size, invSize, layer, depth);
        return sum * (1.0 / 16.0);
    }

    float2 w0 = 4.0 - (3.0 * st);
    float2 w1 = float2(7.0, 7.0);
    float2 w2 = 1.0 + (3.0 * st);
    float2 o0 = ((3.0 - (2.0 * st)) / w0) - 2.0;
    float2 o1 = (3.0 + st) / w1;
    float2 o2 = (st / w2) + 2.0;
    sum += w0.x * w0.y * compareAt(c, base, float2(o0.x, o0.y), size, invSize, layer, depth);
    sum += w1.x * w0.y * compareAt(c, base, float2(o1.x, o0.y), size, invSize, layer, depth);
    sum += w2.x * w0.y * compareAt(c, base, float2(o2.x, o0.y), size, invSize, layer, depth);
    sum += w0.x * w1.y * compareAt(c, base, float2(o0.x, o1.y), size, invSize, layer, depth);
    sum += w1.x * w1.y * compareAt(c, base, float2(o1.x, o1.y), size, invSize, layer, depth);
    sum += w2.x * w1.y * compareAt(c, base, float2(o2.x, o1.y), size, invSize, layer, depth);
    sum += w0.x * w2.y * compareAt(c, base, float2(o0.x, o2.y), size, invSize, layer, depth);
    sum += w1.x * w2.y * compareAt(c, base, float2(o1.x, o2.y), size, invSize, layer, depth);
    sum += w2.x * w2.y * compareAt(c, base, float2(o2.x, o2.y), size, invSize, layer, depth);
    return sum * (1.0 / 144.0);
}

// The cascades whose casters sway in the wind (ViewPass.SwayingCascades); the rest keep their casters' rest pose.
static const uint SwayingCascades = 1;

// The sun's light reaching a point in the View's axes, camera-relative, with its surface's geometric normal: 1 lit,
// 0 in shadow. The first cascade whose box holds the point gives it; across that box's outer band it blends into the
// next, or into lit where the next does not hold it, so the choice never shows as a seam. Past the last cascade, or
// with no shadows, everything is lit. A swaying Foliage point gives its move in the wind too: a cascade whose casters
// keep the rest pose looks the point up where it rests, so its shadow sways with it instead of flickering over it.
float sunLight(ShadowConstants s, float3 p, float3 sway, float3 normal)
{
    uint count = uint(s.params.x);
    for (uint c = 0; c < count; c++)
    {
        float edge;
        if (!insideCascade(s.cascades[c], inCascade(s.cascades[c], p), edge))
        {
            continue;
        }

        float light = cascadeLight(s, c, c < SwayingCascades ? p : p - sway, normal);
        float blend = saturate((edge - (1.0 - ShadowBand)) / ShadowBand);
        if (blend > 0.0)
        {
            float next = 1.0;
            float nextEdge;
            if (c + 1 < count && insideCascade(s.cascades[c + 1], inCascade(s.cascades[c + 1], p), nextEdge))
            {
                next = cascadeLight(s, c + 1, c + 1 < SwayingCascades ? p : p - sway, normal);
            }

            light = lerp(light, next, blend);
        }

        return light;
    }

    return 1.0;
}

// A point that does not sway.
float sunLight(ShadowConstants s, float3 p, float3 normal)
{
    return sunLight(s, p, float3(0.0), normal);
}
