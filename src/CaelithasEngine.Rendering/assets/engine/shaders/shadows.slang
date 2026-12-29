// The sun's shadow maps as receivers read them (CaelithasEngine.Rendering.Views.SunShadows): included after
// instances.slang, whose ViewConstants hold their ShadowConstants. Each pipeline that includes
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

// Whether a cascade takes a point in light axes, and the larger of its two coordinates across the part of its box that
// takes points, 0 at the centre and 1 at the edge (SunShadows.Inside). That part follows the camera smoothly where the
// box moves by steps, so the blend does not jump.
bool insideCascade(ShadowCascade c, float3 q, out float edge)
{
    edge = max(abs(q.x - c.pick.x), abs(q.y - c.pick.y)) * c.pick.z;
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
// Reads the constants through the View's pointer: ShadowConstants by value copies the array of cascades into every
// pipeline. With that copy, an AMD integrated GPU lost the device on the terrain (#402).
float cascadeLight(ViewConstants* view, uint cascade, float3 p, float3 normal)
{
    ShadowCascade c = view->shadow.cascades[cascade];
    float texel = c.scales.w;
    float3 q = inCascade(c, p + (normal * (view->shadow.params.w * texel)));
    float depth = (q.z * c.scales.y) + c.scales.z + (ShadowDepthTexels * texel * c.scales.y);
    float size = view->shadow.params.y;
    float invSize = 1.0 / size;
    float layer = float(cascade);
    float2 uv = (float2(q.x, -q.y) * c.scales.x * 0.5) + 0.5;
    float2 texels = uv * size;
    uint taps = uint(view->shadow.params.z);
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

// Where a receiver was when a cascade drew its casters, and the point that picks the cascade.
interface IReceiver
{
    float3 at(ViewConstants* view, uint cascade, float3 p);

    float3 picks(ViewConstants* view, uint cascade, float3 p);
};

// A swaying point rests in a cascade whose casters keep the rest pose.
struct SwayingPoint : IReceiver
{
    float3 sway;

    float3 at(ViewConstants* view, uint cascade, float3 p)
    {
        return p - (sway * (1.0 - view->shadow.cascades[cascade].offset.z));
    }

    float3 picks(ViewConstants* view, uint cascade, float3 p)
    {
        return p;
    }
};

// The sun's light reaching a point in the View's axes, camera-relative, with its surface's geometric normal: 1 lit,
// 0 in shadow. The first cascade whose box holds the point gives it; across that box's outer band it blends into the
// next, or into lit where the next does not hold it, so the choice never shows as a seam. Past the last cascade, or
// with no shadows, everything is lit. A swaying Foliage point gives its move in the wind too: a cascade whose casters
// keep the rest pose looks the point up where it rests, so its shadow sways with it instead of flickering over it.
float sunLight<Receiver : IReceiver>(ViewConstants* view, float3 p, Receiver receiver, float3 normal)
{
    // One call of cascadeLight in the loop, for the cascade and for the one it blends into: each call inlines its 14 taps.
    // With two of them, an AMD integrated GPU lost the device in the grass blades' pass (#402).
    uint count = uint(view->shadow.params.x);
    float light = 1.0;
    float blend = 0.0;
    bool found = false;
    for (uint c = 0; c < count; c++)
    {
        float edge;
        bool inside = insideCascade(view->shadow.cascades[c], inCascade(view->shadow.cascades[c], receiver.picks(view, c, p)), edge);
        if (!inside && !found)
        {
            continue;
        }

        float here = 1.0;
        if (inside)
        {
            here = cascadeLight(view, c, receiver.at(view, c, p), normal);
        }

        if (found)
        {
            return lerp(light, here, blend);
        }

        light = here;
        blend = saturate((edge - (1.0 - ShadowBand)) / ShadowBand);
        if (blend <= 0.0)
        {
            return light;
        }

        found = true;
    }

    // The last cascade's outer band, or no cascade at all: into lit.
    return found ? lerp(light, 1.0, blend) : 1.0;
}

// A point that sways by so much, or not at all.
float sunLight(ViewConstants* view, float3 p, float3 sway, float3 normal)
{
    SwayingPoint point;
    point.sway = sway;
    return sunLight<SwayingPoint>(view, p, point, normal);
}

float sunLight(ViewConstants* view, float3 p, float3 normal)
{
    return sunLight(view, p, float3(0.0), normal);
}

// The casting light at a point in the air: one compare tap in the first cascade that holds it. Mist and smoke have no
// surface to offset from, and their grid and puffs are coarser than any filter.
float airShadowAt(ViewConstants* view, float3 p)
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
