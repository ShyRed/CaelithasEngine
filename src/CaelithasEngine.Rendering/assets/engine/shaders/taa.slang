// TAA's resolve (CaelithasEngine.Rendering.Views.TemporalAa, docs/design/temporal-aa.md): per View, each pixel of this
// Frame's jittered colour blends into its history, reprojected by the pre-pass's motion. Karis (SIGGRAPH 2014) and
// Salvi (GDC 2016) as docs/research/nature-taa.md reads them: the front-most motion of the 3 x 3; history read with a
// Catmull-Rom filter from texel loads; clipped towards the neighbourhood's box (mean +- gamma sigma, inside its min
// and max) in YCoCg; blended in the reversible c / (1 + luma) space, so a bright sample cannot dominate; a current
// weight of 1 / samples down to a floor, raised where the motion changed or the history saw a nearer surface; history
// off the View's area or after a reset is not used. NaN and negatives become 0 and colour, infinity too, is capped under
// the FP16 limit before anything is stored, so neither the Scene Target nor the history can carry one. Compiled precise: only
// correctly rounded operations (add, multiply, divide, sqrt, min, max), so lavapipe's result is the same bits on every
// CPU of one vector width.

[[vk::push_constant]] cbuffer Taa
{
    int2 offset;          // the View's area in the targets, in pixels: its top left corner
    int2 size;            //   and its size
    float4 projection;    // this Frame's projection scales (f / aspect, f) and near plane, unjittered; w: how far the
                          // camera moved since the last Frame, in metres
    float4 previous;      // the last Frame's projection scales; z: this Frame's exposure over the last one's; w: 1 to reset
    float4 turn0;         // rows of the turn from this Frame's view axes into the last Frame's, which reprojects the sky
    float4 turn1;
    float4 turn2;
};

[[vk::binding(0, 0)]] Texture2D<float4> source;          // this Frame's Scene Target, copied before the resolve
[[vk::binding(1, 0)]] Texture2D<float> depthTarget;      // reversed-Z, 0 where nothing drew
[[vk::binding(2, 0)]] Texture2D<float2> motionTarget;    // the pre-pass's motion (ThinGBuffer), unjittered
[[vk::binding(3, 0)]] Texture2D<uint2> materialTarget;   // roughness and the material byte (ThinGBuffer)
[[vk::binding(4, 0)]] Texture2D<float4> history;         // the last Frame's result; a: its samples
[[vk::binding(5, 0)]] Texture2D<float4> historyInfo;     // the last Frame's front-most motion (xy) and distance (z)
[[vk::binding(6, 0)]] [format("rgba16f")] RWTexture2D<float4> scene;      // this Frame's result, alpha kept
[[vk::binding(7, 0)]] [format("rgba16f")] RWTexture2D<float4> historyOut;
[[vk::binding(8, 0)]] [format("rgba16f")] RWTexture2D<float4> historyInfoOut;

// Variance clipping's width in standard deviations: Salvi's 1 for a pixel that moves a pixel or more a Frame, inside the
// neighbourhood's min and max; wider for a still one, and not held to the min and max, whose 3 x 3 of one jittered
// Frame can miss a twig that half the phases see (Salvi: thin features shrink the variance and flicker).
static const float Gamma = 1.0;
static const float StillGamma = 2.5;

// The least share of the current Frame: the history averages at most this many samples.
static const float MostSamples = 16.0;

// Godot's disocclusion by motion: past this change, in pixels, each further pixel adds this to the current weight.
static const float MotionSlack = 2.5;
static const float MotionWeight = 0.01;

// A history surface nearer than this share of the current distance, less the camera's move, was an occluder: the pixel
// was disoccluded. The move keeps a surface the camera backs away from.
static const float NearerShare = 0.9;

// Where nothing drew, or past half precision: a distance no surface reaches.
static const float FarDistance = 65504.0;

// The most motion the history keeps, as the motion target does (shading.slang's MotionLargest).
static const float MotionLargest = 64.0;

// The brightest a stored channel may be, under the FP16 limit (65504).
static const float Brightest = 60000.0;

// The current weight at least where an Anime hull's line is: it has no motion of its own to follow.
static const float ReactiveWeight = 0.5;
static const uint SurfaceOutline = 5;

float luminance(float3 c)
{
    return dot(c, float3(0.2126, 0.7152, 0.0722));
}

// 0 for NaN or a negative channel; the rest, infinity too, capped under the FP16 limit, so a bright value the resolve
// computes, such as a filter's overshoot or a rescaled history, stays bright.
float channel(float c)
{
    return c >= 0.0 ? min(c, Brightest) : 0.0;
}

float3 sanitised(float3 c)
{
    return float3(channel(c.r), channel(c.g), channel(c.b));
}

// Lottes' reversible tonemap with luma, Karis's 1 / (1 + luma) weight: blending here weighs each sample by it.
float3 tonemapped(float3 c)
{
    return c / (1.0 + luminance(c));
}

float3 untonemapped(float3 t)
{
    return t / max(1.0 - luminance(t), 1.0 / (1.0 + Brightest));
}

float3 toYCoCg(float3 c)
{
    return float3((0.25 * c.r) + (0.5 * c.g) + (0.25 * c.b), (0.5 * c.r) - (0.5 * c.b), (-0.25 * c.r) + (0.5 * c.g) - (0.25 * c.b));
}

float3 fromYCoCg(float3 y)
{
    return float3(y.x + y.y - y.z, y.x + y.z, y.x - y.y - y.z);
}

int2 clampedToArea(int2 p)
{
    return clamp(p, offset, offset + size - 1);
}

// A pixel's own reprojection where nothing drew: the sky, turned by the camera alone. Its motion as the pre-pass
// writes it, in widths and heights of the View, +y down.
float2 skyMotion(float2 ndc)
{
    float3 ray = float3(ndc.x / projection.x, -ndc.y / projection.y, -1.0);
    float3 before = float3(dot(turn0.xyz, ray), dot(turn1.xyz, ray), dot(turn2.xyz, ray));
    if (!(before.z < 0.0))
    {
        // Behind the last camera: far off its screen.
        return float2(MotionLargest, MotionLargest);
    }

    float2 last = float2(before.x * previous.x, -before.y * previous.y) / -before.z;
    return clamp((last - ndc) * 0.5, float2(-MotionLargest), float2(MotionLargest));
}

// Catmull-Rom's four weights for a texel offset f in [0, 1) from the second tap.
float4 catmullRom(float f)
{
    float f2 = f * f;
    float f3 = f2 * f;
    return float4(
        (-0.5 * f3) + f2 - (0.5 * f),
        (1.5 * f3) - (2.5 * f2) + 1.0,
        (-1.5 * f3) + (2.0 * f2) + (0.5 * f),
        (0.5 * f3) - (0.5 * f2));
}

// The history at a point in pixels of the targets, Catmull-Rom filtered over 4 x 4 texels loaded inside the View's
// area, never below 0.
float3 historyAt(float2 at)
{
    float2 centre = at - 0.5;
    float2 base = floor(centre);
    float2 f = centre - base;
    float4 wx = catmullRom(f.x);
    float4 wy = catmullRom(f.y);
    int2 first = int2(base) - 1;
    float3 sum = float3(0.0);
    [unroll]
    for (int j = 0; j < 4; j++)
    {
        float3 row = float3(0.0);
        [unroll]
        for (int i = 0; i < 4; i++)
        {
            row += history.Load(int3(clampedToArea(first + int2(i, j)), 0)).rgb * wx[i];
        }

        sum += row * wy[j];
    }

    return max(sum, float3(0.0));
}

// Clips a point towards the box's centre onto the box (Playdead's INSIDE, Pedersen 2016).
float3 clipped(float3 h, float3 low, float3 high)
{
    float3 centre = (low + high) * 0.5;
    float3 extent = ((high - low) * 0.5) + float3(1e-6);
    float3 v = h - centre;
    float3 units = abs(v) / extent;
    float most = max(units.x, max(units.y, units.z));
    return most > 1.0 ? centre + (v / most) : h;
}

[shader("compute")]
[numthreads(8, 8, 1)]
void resolveMain(uint3 id : SV_DispatchThreadID)
{
    if (any(int2(id.xy) >= size))
    {
        return;
    }

    int2 p = offset + int2(id.xy);
    float4 own = source.Load(int3(p, 0));
    float3 current = tonemapped(sanitised(own.rgb));

    // The 3 x 3's moments in YCoCg, and its front-most surface (reversed-Z: the greatest depth), whose motion the pixel
    // takes, so an edge follows the nearer surface (Karis).
    float3 sum = float3(0.0);
    float3 squares = float3(0.0);
    float3 low = float3(1e30);
    float3 high = float3(-1e30);
    float nearest = 0.0;
    int2 front = p;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            int2 q = clampedToArea(p + int2(x, y));
            float3 c = toYCoCg((x == 0 && y == 0) ? current : tonemapped(sanitised(source.Load(int3(q, 0)).rgb)));
            sum += c;
            squares += c * c;
            low = min(low, c);
            high = max(high, c);
            float d = depthTarget.Load(int3(q, 0));
            if (d > nearest)
            {
                nearest = d;
                front = q;
            }
        }
    }

    float2 uv = (float2(id.xy) + 0.5) / float2(size);
    float2 motion = nearest > 0.0 ? motionTarget.Load(int3(front, 0)) : skyMotion((uv * 2.0) - 1.0);
    float away = nearest > 0.0 ? min(projection.z / nearest, FarDistance) : FarDistance;
    float2 before = uv + motion;

    float3 result = current;
    float samples = 1.0;
    bool onArea = all(before >= 0.0) && all(before <= 1.0);
    if (previous.w == 0.0 && onArea)
    {
        float2 at = (float2(offset) + (before * float2(size)));
        int2 texel = clampedToArea(int2(floor(at)));
        float4 info = historyInfo.Load(int3(texel, 0));

        // The farthest of the 2 x 2 around the point: disoccluded only if all four saw a nearer surface.
        int2 corner = int2(floor(at - 0.5));
        float farthest = max(
            max(historyInfo.Load(int3(clampedToArea(corner), 0)).z, historyInfo.Load(int3(clampedToArea(corner + int2(1, 0)), 0)).z),
            max(historyInfo.Load(int3(clampedToArea(corner + int2(0, 1)), 0)).z, historyInfo.Load(int3(clampedToArea(corner + int2(1, 1)), 0)).z));
        float had = history.Load(int3(texel, 0)).a;
        if (farthest >= (away * NearerShare) - projection.w && had >= 1.0)
        {
            // The last Frame's history at this Frame's exposure.
            float3 old = toYCoCg(tonemapped(sanitised(historyAt(at) * previous.z)));
            float3 mean = sum / 9.0;
            float3 deviation = sqrt(max((squares / 9.0) - (mean * mean), float3(0.0)));
            float2 pixels = motion * float2(size);
            float moving = min(sqrt(dot(pixels, pixels)), 1.0);
            float gamma = StillGamma + ((Gamma - StillGamma) * moving);
            float3 boxLow = mean - (deviation * gamma);
            float3 boxHigh = mean + (deviation * gamma);
            boxLow = boxLow + ((max(boxLow, low) - boxLow) * moving);
            boxHigh = boxHigh + ((min(boxHigh, high) - boxHigh) * moving);
            old = clipped(old, min(boxLow, boxHigh), max(boxLow, boxHigh));

            samples = min(had + 1.0, MostSamples);
            float weight = 1.0 / samples;
            float2 change = (motion - info.xy) * float2(size);
            weight += max(sqrt(dot(change, change)) - MotionSlack, 0.0) * MotionWeight;
            uint material = materialTarget.Load(int3(p, 0)).y;
            if (((material >> 2) & 7u) == SurfaceOutline)
            {
                weight = max(weight, ReactiveWeight);
            }

            weight = min(weight, 1.0);
            result = fromYCoCg(old + ((toYCoCg(current) - old) * weight));
        }
    }

    float3 colour = sanitised(untonemapped(max(result, float3(0.0))));
    float coverage = own.a >= 0.0 ? min(own.a, 1.0) : 0.0;
    scene[uint2(p)] = float4(colour, coverage);
    historyOut[uint2(p)] = float4(colour, samples);
    historyInfoOut[uint2(p)] = float4(motion, away, 0.0);
}
