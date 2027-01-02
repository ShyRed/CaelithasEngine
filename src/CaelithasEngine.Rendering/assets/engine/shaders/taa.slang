// TAA's resolve (CaelithasEngine.Rendering.Views.TemporalAa, docs/design/temporal-aa.md, docs/design/render-scale.md):
// per View, each pixel of the output takes this Frame's jittered sample nearest its centre from the Scene Target, drawn
// at the Render Scale, and blends it into its history at the output's size, reprojected by the pre-pass's motion. The
// sample's weight falls as it lies farther from the pixel's centre, so the history accumulates a supersampled image at
// the output's size (TAAU); at a Render Scale of 100% the nearest sample is always the pixel's own, at full weight. Karis (SIGGRAPH 2014) and
// Salvi (GDC 2016) as docs/research/nature-taa.md reads them: the front-most motion of the 3 x 3; history read with a
// Catmull-Rom filter from texel loads; clipped towards the neighbourhood's box (mean +- gamma sigma, inside its min
// and max) in YCoCg; blended in the reversible c / (1 + luma) space, so a bright sample cannot dominate; a current
// weight of 1 / samples down to a floor, raised where the motion changed or a nearer surface the history saw has left; history
// off the View's area or after a reset is not used. NaN and negatives become 0 and colour, infinity too, is capped under
// the FP16 limit before anything is stored, so neither the Scene Target nor the history can carry one. Compiled precise: only
// correctly rounded operations (add, multiply, divide, sqrt, min, max), so lavapipe's result is the same bits on every
// CPU of one vector width.
//
// FLEETING compiles the resolve for a View that something fleeting shows in, or did in the last Frames: what has no motion of
// its own in the motion target, such as sparks. The Fleeting Mask says how much of a pixel is its. Such a
// pixel's history is held closer to what is there now, the pixel takes up to ReactiveWeight of the Frame, and the history
// remembers how much of it is fleeting: where that has gone on, the pixel starts again. While upscaling, no later Frame fills
// what this one's samples miss of it, so there the pixel takes them filtered. Without FLEETING none of that is compiled.

[[vk::push_constant]] cbuffer Taa
{
    int2 offset;          // the View's area in the Post Target and the history, in pixels: its top left corner
    int2 size;            //   and its size
    int4 input;           // its area in the Scene Target and the pre-pass's targets: xy the corner, zw the size
    float4 jitter;        // xy: this Frame's jitter in pixels of the Scene Target, +y down; z: the sharpening's strength,
                          // 0 to 1 (sharpenMain); w: how far apart, in pixels a Frame, a vanished surface and what the
                          // pixel shows now may move and still count as at rest (TemporalAa.CalmMotion); at 0 it always left
    float4 projection;    // this Frame's projection scales (f / aspect, f) and near plane, unjittered; w: how far the
                          // camera moved since the last Frame, in metres
    float4 previous;      // the last Frame's projection scales; z: this Frame's exposure over the last one's; w: 1 to reset
    float4 turn0;         // rows of the turn from this Frame's view axes into the last Frame's, which reprojects the sky;
                          // turn0.w: 1 when this Frame wrote the Fleeting Mask
    float4 turn1;
    float4 turn2;
};

[[vk::binding(0, 0)]] Texture2D<float4> source;          // this Frame's Scene Target, at the Render Scale
[[vk::binding(1, 0)]] Texture2D<float> depthTarget;      // reversed-Z, 0 where nothing drew
[[vk::binding(2, 0)]] Texture2D<float2> motionTarget;    // the pre-pass's motion (ThinGBuffer), unjittered
[[vk::binding(3, 0)]] [format("rg8ui")] Texture2D<uint2> materialTarget;   // roughness and the material byte (ThinGBuffer): R8G8_UINT
[[vk::binding(4, 0)]] Texture2D<float4> history;         // the last Frame's result; a: its samples
[[vk::binding(5, 0)]] Texture2D<float4> historyInfo;     // the last Frame's front-most motion (xy), distance (z) and how much is fleeting (w)
[[vk::binding(6, 0)]] [format("rgba16f")] RWTexture2D<float4> scene;      // the Post Target: this Frame's result, alpha kept
[[vk::binding(7, 0)]] [format("rgba16f")] RWTexture2D<float4> historyOut;
[[vk::binding(8, 0)]] [format("rgba16f")] RWTexture2D<float4> historyInfoOut;
#ifdef FLEETING
[[vk::binding(9, 0)]] Texture2D<float> fleetingMask;     // how much of each pixel is something fleeting, at the Render Scale
#endif

// Variance clipping's width in standard deviations: Salvi's 1 for a pixel that moves a pixel or more a Frame, inside the
// neighbourhood's min and max; wider for a still one, and not held to the min and max, whose 3 x 3 of one jittered
// Frame can miss a twig that half the phases see (Salvi: thin features shrink the variance and flicker).
static const float Gamma = 1.0;
static const float StillGamma = 2.5;

// The least share of the current Frame: the history averages at most this many samples.
static const float MostSamples = 16.0;


// The most samples a pixel moving a pixel a Frame or more averages: its history is resampled fewer times, so it stays
// sharper in motion (Unreal TSR's velocity weight clamping; docs/research/nature-render-scale.md).
static const float MovingSamples = 8.0;

// The least weight a restarted pixel's samples count as, however far they lie from the pixel's centre.
static const float LeastSamples = 1.0 / MostSamples;

// While upscaling, a sample's weight in a pixel: 1 within half an output pixel of its centre, in the larger axis, falling
// to 0 at Reach: the pixel's box with a shoulder, so every pixel sees a sample most Frames.
static const float Reach = 0.75;

// While upscaling, how far from a pixel's own place a sample still counts in the box its history is clipped to, in texels of the
// Scene Target: fully at 0, falling to nothing. Up to four pixels of the output take the same 3 x 3, and with one box for
// all of them a history clipped to it came out in blocks, as at the edge of a moving shadow (#666). Weighted, the box changes
// from pixel to pixel (FSR 2 does so; docs/research/nature-render-scale.md). Less than 2 makes a still twig flicker more.
static const float BoxReach = 2.0;

// RCAS's most negative lobe (FSR 1): 1/4 less 1/16, so the sharpened pixel's weights stay positive.
static const float SharpenLimit = 0.1875;

// Godot's disocclusion by motion: past this change, in pixels, each further pixel adds this to the current weight.
static const float MotionSlack = 2.5;
static const float MotionWeight = 0.01;

// A history surface nearer than this share of the current distance, less the camera's move, was an occluder: the pixel
// was disoccluded, if it moved off. The move keeps a surface the camera backs away from.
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

// Water's ripples and the sun's sparkles on them travel over a level that stands still, so its motion can't follow them:
// Photoreal's water always counts as moving, or the sparkles smear into streaks. Anime's flat tones don't show it and
// keep the calmer edge.
static const uint SurfaceWater = 6;
static const uint PresetAnime = 1;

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

int2 clampedToInput(int2 p)
{
    return clamp(p, input.xy, input.xy + input.zw - 1);
}

#ifdef FLEETING
// How much of a texel is fleeting in this Frame.
float fleetingAt(int2 q)
{
    float share = 0.0;
    if (turn0.w > 0.0)
    {
        share = fleetingMask.Load(int3(q, 0));
    }

    return share;
}

// How far a pixel starts again: wholly where what has gone on made up ReactiveWeight of its history.
float goneOf(float kept, float fleeting)
{
    return clamp((kept - fleeting) / ReactiveWeight, 0.0, 1.0);
}

// This Frame at a point in texels of the View's input, between its four nearest samples, in the blended space.
float3 smoothAt(float2 at)
{
    float2 centre = at - 0.5;
    float2 base = floor(centre);
    float2 f = centre - base;
    int2 first = input.xy + int2(base);
    float3 a = tonemapped(sanitised(source.Load(int3(clampedToInput(first), 0)).rgb));
    float3 b = tonemapped(sanitised(source.Load(int3(clampedToInput(first + int2(1, 0)), 0)).rgb));
    float3 c = tonemapped(sanitised(source.Load(int3(clampedToInput(first + int2(0, 1)), 0)).rgb));
    float3 d = tonemapped(sanitised(source.Load(int3(clampedToInput(first + int2(1, 1)), 0)).rgb));
    float3 upper = a + ((b - a) * f.x);
    float3 lower = c + ((d - c) * f.x);
    return upper + ((lower - upper) * f.y);
}
#endif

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

    // The Scene Target's texel whose jittered sample lies nearest this pixel's centre: texel i sampled the scene at
    // i + 0.5 - jitter. At 100% that is the pixel's own texel, its sample within half a pixel, and the pixel takes it
    // alone at a weight of 1. While upscaling, the pixel takes the 3 x 3 around it, each sample weighted by how near
    // its centre it lies (Reach), and the Frame counts as their weights' sum, up to one sample (Filament, FSR 2).
    int2 picked = input.xy + int2(id.xy);
    float near = 1.0;
    bool upscaling = any(input.zw != size);
    float2 ratio = float2(input.zw) / float2(size);
    float2 centre = (float2(id.xy) + 0.5) * ratio;
    if (upscaling)
    {
        float2 texel = clamp(floor(centre + jitter.xy), float2(0.0), float2(input.zw - 1));
        picked = input.xy + int2(texel);
    }

    float4 own = source.Load(int3(picked, 0));
    float3 current = tonemapped(sanitised(own.rgb));
    float3 gathered = float3(0.0);
    float gatheredWeight = 0.0;

    // The 3 x 3's moments in YCoCg, while upscaling each sample weighted by how near it lies to the pixel's own place
    // (BoxReach), but not at 50%, where resolveHalfMain works out one box for a block. And its front-most surface (reversed-Z: the greatest depth), whose motion the pixel
    // takes, so an edge follows the nearer surface (Karis).
    float3 sum = float3(0.0);
    float3 squares = float3(0.0);
    float3 low = float3(1e30);
    float3 high = float3(-1e30);
    float shares = 0.0;
    bool weighs = upscaling && any(input.zw * 2 != size);
    float nearest = 0.0;
    int2 front = picked;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            int2 q = clampedToInput(picked + int2(x, y));
            float3 t = (x == 0 && y == 0) ? current : tonemapped(sanitised(source.Load(int3(q, 0)).rgb));
            if (upscaling && all(q == picked + int2(x, y)))
            {
                // A tap the area's edge clamped repeats a sample already counted.
                float2 apart = abs((float2(q - input.xy) + 0.5 - jitter.xy - centre) / ratio);
                float w = clamp((Reach - max(apart.x, apart.y)) / (Reach - 0.5), 0.0, 1.0);
                gathered += t * w;
                gatheredWeight += w;
            }

            float3 c = toYCoCg(t);
            float share = 1.0;
            if (weighs)
            {
                float2 off = float2(q - input.xy) + 0.5 - jitter.xy - centre;
                float inside = max(1.0 - (dot(off, off) / (BoxReach * BoxReach)), 0.0);
                share = inside * inside;
            }

            shares += share;
            sum += c * share;
            squares += c * c * share;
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

    if (upscaling)
    {
        current = gatheredWeight > 0.0 ? gathered / gatheredWeight : current;
        near = min(gatheredWeight, 1.0);
    }

    float2 uv = (float2(id.xy) + 0.5) / float2(size);
    float2 motion = nearest > 0.0 ? motionTarget.Load(int3(front, 0)) : skyMotion((uv * 2.0) - 1.0);
    float away = nearest > 0.0 ? min(projection.z / nearest, FarDistance) : FarDistance;
    float2 before = uv + motion;

    float3 result = current;
    float samples = max(near, LeastSamples);
    float keeps = 0.0;
#ifdef FLEETING
    float fleeting = fleetingAt(picked);
    keeps = fleeting;
#endif
    bool onArea = all(before >= 0.0) && all(before <= 1.0);
    if (previous.w == 0.0 && onArea)
    {
        float2 at = (float2(offset) + (before * float2(size)));
        int2 texel = clampedToArea(int2(floor(at)));
        float4 info = historyInfo.Load(int3(texel, 0));

        // The farthest of the 2 x 2 around the point, and how far its motion lies from this pixel's at most: disoccluded
        // only if all four saw a nearer surface and it moved against what shows now. A twig or a leaf thinner than a
        // pixel leaves the 3 x 3 in the Frames whose jitter misses it, though nothing moved; restarting there would make
        // it blink (#320).
        int2 corner = int2(floor(at - 0.5));
        float farthest = 0.0;
        float apart = 0.0;
        [unroll]
        for (int j = 0; j < 2; j++)
        {
            [unroll]
            for (int i = 0; i < 2; i++)
            {
                float3 seen = historyInfo.Load(int3(clampedToArea(corner + int2(i, j)), 0)).xyz;
                float2 off = (motion - seen.xy) * float2(size);
                farthest = max(farthest, seen.z);
                apart = max(apart, dot(off, off));
            }
        }

        bool disoccluded = farthest < (away * NearerShare) - projection.w && apart >= jitter.w * jitter.w;
        float had = history.Load(int3(texel, 0)).a;
        if (!disoccluded && had > 0.0)
        {
            // The last Frame's history at this Frame's exposure.
            float3 old = toYCoCg(tonemapped(sanitised(historyAt(at) * previous.z)));
            float3 mean = sum / shares;
            float3 deviation = sqrt(max((squares / shares) - (mean * mean), float3(0.0)));
            float2 pixels = motion * float2(size);
            float moving = min(sqrt(dot(pixels, pixels)), 1.0);
            uint surface = (materialTarget.Load(int3(picked, 0)).y >> 2) & 7u;

            // By the front-most surface, as the motion is: a twig against the sea keeps its history.
            uint frontMaterial = materialTarget.Load(int3(front, 0)).y;
            if (((frontMaterial >> 2) & 7u) == SurfaceWater && (frontMaterial & 3u) != PresetAnime)
            {
                moving = 1.0;
            }

#ifdef FLEETING
            float gone = goneOf(info.w, fleeting);
            had = max(had * (1.0 - gone), LeastSamples);
            moving = max(moving, max(fleeting, info.w));
            float missed = max(fleeting, gone) * (1.0 - near);
            if (missed > 0.0)
            {
                current += (smoothAt(centre + jitter.xy) - current) * missed;
            }
#endif

            float gamma = StillGamma + ((Gamma - StillGamma) * moving);
            float3 boxLow = mean - (deviation * gamma);
            float3 boxHigh = mean + (deviation * gamma);
            boxLow = boxLow + ((max(boxLow, low) - boxLow) * moving);
            boxHigh = boxHigh + ((min(boxHigh, high) - boxHigh) * moving);
            old = clipped(old, min(boxLow, boxHigh), max(boxLow, boxHigh));

            samples = min(had + near, MostSamples + ((MovingSamples - MostSamples) * moving));
            float weight = near / samples;
            float2 change = (motion - info.xy) * float2(size);
            weight += max(sqrt(dot(change, change)) - MotionSlack, 0.0) * MotionWeight;
            if (surface == SurfaceOutline)
            {
                weight = max(weight, ReactiveWeight);
            }

#ifdef FLEETING
            weight = max(weight, max(ReactiveWeight * fleeting, gone));
#endif
            weight = min(weight, 1.0);
#ifdef FLEETING
            keeps = info.w + ((fleeting - info.w) * weight);
#endif
            result = fromYCoCg(old + ((toYCoCg(current) - old) * weight));
        }
    }

    float3 colour = sanitised(untonemapped(max(result, float3(0.0))));
    float coverage = own.a >= 0.0 ? min(own.a, 1.0) : 0.0;
    scene[uint2(p)] = float4(colour, coverage);
    historyOut[uint2(p)] = float4(colour, samples);
    historyInfoOut[uint2(p)] = float4(motion, away, keeps);
}

// Karis's reversible tonemap by the largest channel, which keeps every channel in [0, 1) as RCAS needs.
float3 bounded(float3 c)
{
    return c / (1.0 + max(c.r, max(c.g, c.b)));
}

float3 unbounded(float3 t)
{
    return t / max(1.0 - max(t.r, max(t.g, t.b)), 1.0 / (1.0 + Brightest));
}

float3 historyTap(int2 q)
{
    return bounded(sanitised(historyOut[uint2(clampedToArea(q))].rgb));
}

// RCAS, the robust contrast-adaptive sharpening of FSR 1 (docs/research/nature-render-scale.md): per View, each pixel of
// the history the resolve just wrote, with its four neighbours in a cross, into the Post Target. The negative lobe is
// as large as keeps the result inside the cross's range, at most SharpenLimit, times the strength, and halved where the
// cross looks like noise. In the bounded tonemapped space; only add, multiply, divide, min and max.
[shader("compute")]
[numthreads(8, 8, 1)]
void sharpenMain(uint3 id : SV_DispatchThreadID)
{
    if (any(int2(id.xy) >= size))
    {
        return;
    }

    int2 p = offset + int2(id.xy);
    float3 b = historyTap(p + int2(0, -1));
    float3 d = historyTap(p + int2(-1, 0));
    float3 e = historyTap(p);
    float3 f = historyTap(p + int2(1, 0));
    float3 h = historyTap(p + int2(0, 1));
    float3 low = min(min(b, d), min(f, h));
    float3 high = max(max(b, d), max(f, h));
    float3 hitLow = min(low, e) / max(4.0 * high, float3(1e-6));
    float3 hitHigh = (1.0 - max(high, e)) / min((4.0 * low) - 4.0, float3(-1e-6));
    float3 lobes = max(-hitLow, hitHigh);
    float lobe = max(-SharpenLimit, min(max(lobes.r, max(lobes.g, lobes.b)), 0.0)) * jitter.z;

    // Noise: the centre far from its cross's mean, against the cross's range, in a luma of green and half red and blue.
    float lb = b.g + (0.5 * (b.r + b.b));
    float ld = d.g + (0.5 * (d.r + d.b));
    float le = e.g + (0.5 * (e.r + e.b));
    float lf = f.g + (0.5 * (f.r + f.b));
    float lh = h.g + (0.5 * (h.r + h.b));
    float range = max(max(max(lb, ld), max(lf, lh)), le) - min(min(min(lb, ld), min(lf, lh)), le);
    float noise = range > 0.0 ? min(abs((0.25 * (lb + ld + lf + lh)) - le) / range, 1.0) : 0.0;
    lobe *= 1.0 - (0.5 * noise);

    float3 sharpened = ((lobe * (b + d + f + h)) + e) / ((4.0 * lobe) + 1.0);
    float4 kept = scene[uint2(p)];
    scene[uint2(p)] = float4(sanitised(unbounded(max(sharpened, float3(0.0)))), kept.a);
}

// The resolve at a Render Scale of exactly 50%, the one Low draws at: resolveMain's result, for a View whose area is twice
// its input's each way. There the 2 x 2 output pixels of a block pick the same texel, so a thread takes a block:
// the 3 x 3's moments, its front-most surface, the motion and the clip box are worked out once instead of four times,
// and the four pixels' filters share 5 x 5 history texels, where alone each loads 16. On an integrated GPU the moments'
// arithmetic was over half of the pass (docs/design/temporal-aa.md). Only roundings differ: the block's pixels share one
// fraction of a texel, and the sky's motion is taken at the block's centre.
[shader("compute")]
[numthreads(8, 8, 1)]
void resolveHalfMain(uint3 id : SV_DispatchThreadID)
{
    // Pixel x picks texel floor((x + 0.5) / 2 + jitter), which is floor((x + shift) / 2) with a shift of -1, 0 or 1 by
    // the jitter. So a block starts at an odd pixel in the Frames with a shift, one block more covers the area, and the
    // outer ones hang over its edge. In the two phases with a jitter of exactly a quarter, two texels lie equally near, a
    // pixel off at a weight of 0: here every GPU takes the same one, where resolveMain's follows its division's rounding.
    int2 shift = int2(floor(0.25 + jitter.xy)) + int2(floor(0.75 + jitter.xy));
    int2 block = int2(id.xy) + min(shift, int2(0));
    int2 first = (block * 2) - shift;
    if (any(first >= size))
    {
        return;
    }

    int2 texel = clamp(block, int2(0), input.zw - 1);
    int2 picked = input.xy + texel;
    float4 own = source.Load(int3(picked, 0));
    float3 current = tonemapped(sanitised(own.rgb));
    float3 sum = float3(0.0);
    float3 squares = float3(0.0);
    float3 low = float3(1e30);
    float3 high = float3(-1e30);
    float nearest = 0.0;
    int2 front = picked;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            int2 q = clampedToInput(picked + int2(x, y));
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

    float2 extent = float2(size);
    float2 motion = nearest > 0.0 ? motionTarget.Load(int3(front, 0)) : skyMotion((((float2(first) + 1.0) / extent) * 2.0) - 1.0);
    float away = nearest > 0.0 ? min(projection.z / nearest, FarDistance) : FarDistance;
    float2 pixels = motion * extent;

    // The block's own sample lies nearest every pixel of it, and the texels beside it at least a pixel off, past Reach:
    // each pixel takes the one sample, at its own weight.
    float2 sampled = (float2(texel) + 0.5 - jitter.xy) * 2.0;

    // By row and column of the block: the filtered history, its samples, the farthest surface and the most relative motion
    // it saw in the 2 x 2 around the point, and the motion's change against the texel that holds the point.
    float3 filtered[4] = { float3(0.0), float3(0.0), float3(0.0), float3(0.0) };
    float had[4] = { 0.0, 0.0, 0.0, 0.0 };
    float farthest[4] = { 0.0, 0.0, 0.0, 0.0 };
    float apart[4] = { 0.0, 0.0, 0.0, 0.0 };
    float changed[4] = { 0.0, 0.0, 0.0, 0.0 };
#ifdef FLEETING
    // How much of what the texel that holds the point kept is fleeting.
    float kept[4] = { 0.0, 0.0, 0.0, 0.0 };
    float fleeting = fleetingAt(picked);
#endif
    float3 boxLow = float3(0.0);
    float3 boxHigh = float3(0.0);
    float moving = 0.0;
    bool outline = false;
    if (previous.w == 0.0)
    {
        // The first pixel's point in the history, in pixels of the targets from its texels' centres; the others lie one on.
        float2 at = float2(offset + first) + pixels;
        float2 base = floor(at);
        float2 f = at - base;
        int2 corner = int2(base);

        // Whether the texel that holds the point is the second of the two around it.
        int2 upper = int2(f.x >= 0.5 ? 1 : 0, f.y >= 0.5 ? 1 : 0);
        float4 wx = catmullRom(f.x);
        float4 wy = catmullRom(f.y);
        [unroll]
        for (int j = 0; j < 5; j++)
        {
            float4 h0 = history.Load(int3(clampedToArea(corner + int2(-1, j - 1)), 0));
            float4 h1 = history.Load(int3(clampedToArea(corner + int2(0, j - 1)), 0));
            float4 h2 = history.Load(int3(clampedToArea(corner + int2(1, j - 1)), 0));
            float4 h3 = history.Load(int3(clampedToArea(corner + int2(2, j - 1)), 0));
            float4 h4 = history.Load(int3(clampedToArea(corner + int2(3, j - 1)), 0));
            float3 left = (h0.rgb * wx.x) + (h1.rgb * wx.y) + (h2.rgb * wx.z) + (h3.rgb * wx.w);
            float3 right = (h1.rgb * wx.x) + (h2.rgb * wx.y) + (h3.rgb * wx.z) + (h4.rgb * wx.w);
            if (j < 4)
            {
                filtered[0] += left * wy[j];
                filtered[1] += right * wy[j];
            }

            if (j > 0)
            {
                filtered[2] += left * wy[j - 1];
                filtered[3] += right * wy[j - 1];
            }

            float hadLeft = upper.x != 0 ? h2.a : h1.a;
            float hadRight = upper.x != 0 ? h3.a : h2.a;
            if (j == 1 + upper.y)
            {
                had[0] = hadLeft;
                had[1] = hadRight;
            }

            if (j == 2 + upper.y)
            {
                had[2] = hadLeft;
                had[3] = hadRight;
            }
        }

        [unroll]
        for (int j = 0; j < 3; j++)
        {
            [unroll]
            for (int i = 0; i < 3; i++)
            {
#ifdef FLEETING
                float4 info = historyInfo.Load(int3(clampedToArea(corner + int2(i, j)), 0));
                float3 seen = info.xyz;
#else
                float3 seen = historyInfo.Load(int3(clampedToArea(corner + int2(i, j)), 0)).xyz;
#endif
                float2 off = (motion - seen.xy) * extent;
                float squared = dot(off, off);
                [unroll]
                for (int n = 0; n < 4; n++)
                {
                    int2 from = int2(i, j) - int2(n & 1, n >> 1);
                    if (all(from >= 0) && all(from <= 1))
                    {
                        farthest[n] = max(farthest[n], seen.z);
                        apart[n] = max(apart[n], squared);
                        changed[n] = all(from == upper) ? squared : changed[n];
#ifdef FLEETING
                        kept[n] = all(from == upper) ? info.w : kept[n];
#endif
                    }
                }
            }
        }

        moving = min(sqrt(dot(pixels, pixels)), 1.0);
        uint frontMaterial = materialTarget.Load(int3(front, 0)).y;
        if (((frontMaterial >> 2) & 7u) == SurfaceWater && (frontMaterial & 3u) != PresetAnime)
        {
            moving = 1.0;
        }

#ifdef FLEETING
        moving = max(moving, max(fleeting, max(max(kept[0], kept[1]), max(kept[2], kept[3]))));
#endif
        outline = ((materialTarget.Load(int3(picked, 0)).y >> 2) & 7u) == SurfaceOutline;
        float3 mean = sum / 9.0;
        float3 deviation = sqrt(max((squares / 9.0) - (mean * mean), float3(0.0)));
        float gamma = StillGamma + ((Gamma - StillGamma) * moving);
        float3 wideLow = mean - (deviation * gamma);
        float3 wideHigh = mean + (deviation * gamma);
        wideLow = wideLow + ((max(wideLow, low) - wideLow) * moving);
        wideHigh = wideHigh + ((min(wideHigh, high) - wideHigh) * moving);
        boxLow = min(wideLow, wideHigh);
        boxHigh = max(wideLow, wideHigh);
    }

    float coverage = own.a >= 0.0 ? min(own.a, 1.0) : 0.0;
    float3 now = toYCoCg(current);
    [unroll]
    for (int n = 0; n < 4; n++)
    {
        int2 pixel = first + int2(n & 1, n >> 1);
        if (any(pixel < 0) || any(pixel >= size))
        {
            continue;
        }

        float2 centre = float2(pixel) + 0.5;
        float2 distance = abs(sampled - centre);
        float near = clamp((Reach - max(distance.x, distance.y)) / (Reach - 0.5), 0.0, 1.0);
        float3 result = current;
        float samples = max(near, LeastSamples);
        float keeps = 0.0;
#ifdef FLEETING
        keeps = fleeting;
#endif
        float2 before = (centre / extent) + motion;
        bool disoccluded = farthest[n] < (away * NearerShare) - projection.w && apart[n] >= jitter.w * jitter.w;
        if (all(before >= 0.0) && all(before <= 1.0) && !disoccluded && had[n] > 0.0)
        {
            float3 old = toYCoCg(tonemapped(sanitised(max(filtered[n], float3(0.0)) * previous.z)));
            old = clipped(old, boxLow, boxHigh);
            float3 taken = now;
            float counted = had[n];
#ifdef FLEETING
            float gone = goneOf(kept[n], fleeting);
            counted = max(counted * (1.0 - gone), LeastSamples);
            float missed = max(fleeting, gone) * (1.0 - near);
            if (missed > 0.0)
            {
                taken += (toYCoCg(smoothAt((centre * 0.5) + jitter.xy)) - taken) * missed;
            }
#endif
            samples = min(counted + near, MostSamples + ((MovingSamples - MostSamples) * moving));
            float weight = near / samples;
            weight += max(sqrt(changed[n]) - MotionSlack, 0.0) * MotionWeight;
            weight = outline ? max(weight, ReactiveWeight) : weight;
#ifdef FLEETING
            weight = max(weight, max(ReactiveWeight * fleeting, gone));
#endif
            weight = min(weight, 1.0);
#ifdef FLEETING
            keeps = kept[n] + ((fleeting - kept[n]) * weight);
#endif
            result = fromYCoCg(old + ((taken - old) * weight));
        }

        float3 colour = sanitised(untonemapped(max(result, float3(0.0))));
        uint2 p = uint2(offset + pixel);
        scene[p] = float4(colour, coverage);
        historyOut[p] = float4(colour, samples);
        historyInfoOut[p] = float4(motion, away, keeps);
    }
}
