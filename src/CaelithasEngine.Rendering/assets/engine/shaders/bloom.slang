// Bloom (CaelithasEngine.Rendering.Post.BloomPass): Call of Duty: Advanced Warfare's chain (Jimenez, SIGGRAPH 2014),
// down a chain of half-size levels with 13 taps and back up with a 3 x 3 tent. The maths of
// CaelithasEngine.Rendering.Post.BloomChain, which documents the taps, boxes and weights, with fewer taps for them; the
// final pass mixes the result.

[[vk::push_constant]] cbuffer Push
{
    uint2 size;        // the level written, in texels
    float2 texel;      // one texel of the level read, in uv
    uint first;        // down: 1 on level 0 (Karis averaging, the threshold, broken pixels zeroed); up: 1 when there is a coarser level
    float threshold;   // 0 for none
    float knee;
    float share;       // up: each level's share of the bloom, 1 / the level count
};

[[vk::binding(0, 0)]] Sampler2D<float4> source;                         // the level read: linear, clamped to the edge
[[vk::binding(1, 0)]] [format("rgba16f")] RWTexture2D<float4> target;   // the level written
[[vk::binding(2, 0)]] [format("rgba16f")] RWTexture2D<float4> down;     // up: this level's down texels

static const int2 Taps[13] = {
    int2(0, 0),
    int2(-1, -1), int2(1, -1), int2(-1, 1), int2(1, 1),
    int2(-2, -2), int2(0, -2), int2(2, -2),
    int2(-2, 0), int2(2, 0),
    int2(-2, 2), int2(0, 2), int2(2, 2),
};

// Each box's four taps: the four corner boxes, then the inner one.
static const uint4 Boxes[5] = { uint4(5, 6, 8, 0), uint4(6, 7, 0, 9), uint4(8, 0, 10, 11), uint4(0, 9, 11, 12), uint4(1, 2, 3, 4) };

float luminance(float3 c)
{
    return dot(c, float3(0.2126, 0.7152, 0.0722));
}

// Level 0's taps: black for NaN, infinity or a negative channel (mesh and terrain do not zero NaN, and one would
// spread over the whole image), then the soft threshold on the brightest channel.
float3 prefilter(float3 c)
{
    if (!(all(c >= 0.0) && all(c <= 65504.0)))
    {
        return float3(0.0);
    }

    if (!(threshold > 0.0))
    {
        return c;
    }

    float brightest = max(c.r, max(c.g, c.b));
    float k = max(knee, 1e-4);
    float soft = clamp(brightest - threshold + k, 0.0, 2.0 * k);
    soft = soft * soft / (4.0 * k);
    return c * (max(soft, brightest - threshold) / max(brightest, 1e-4));
}

float3 tapAt(float2 uv)
{
    float3 c = source.SampleLevel(uv, 0.0).rgb;
    return first != 0 ? prefilter(c) : c;
}

// The 13 taps as five boxes, weighed on level 0 by Karis's average as well.
float3 combine(float3 taps[13])
{
    float3 sum = float3(0.0);
    float weights = 0.0;
    for (uint b = 0; b < 5; b++)
    {
        uint4 i = Boxes[b];
        float3 box = (taps[i.x] + taps[i.y] + taps[i.z] + taps[i.w]) * 0.25;
        float weight = (b == 4 ? 0.5 : 0.125) / (first != 0 ? 1.0 + luminance(box) : 1.0);
        sum += box * weight;
        weights += weight;
    }

    return sum / weights;
}

[shader("compute")]
[numthreads(8, 8, 1)]
void downMain(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= size))
    {
        return;
    }

    float2 uv = (float2(id.xy) + 0.5) / float2(size);
    float3 taps[13];
    for (uint t = 0; t < 13; t++)
    {
        taps[t] = tapAt(uv + (float2(Taps[t]) * texel));
    }

    target[id.xy] = float4(combine(taps), 1.0);
}

// The same, where the level read is exactly twice this one: then the taps at 0 and ±2 are a texel's own and its eight
// neighbours' middle taps, and those at ±1 lie at the texels' shared corners. So a group of 8 x 8 takes 10 x 10 middle
// taps and 9 x 9 corner taps once, 181 instead of 832.
static const uint Middles = 10;
static const uint Corners = 9;
static const uint SharedTaps = (Middles * Middles) + (Corners * Corners);
groupshared float3 sharedTaps[SharedTaps];

[shader("compute")]
[numthreads(8, 8, 1)]
void downSharedMain(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint3 local : SV_GroupThreadID, uint index : SV_GroupIndex)
{
    // In texels of the level read, whose corners between two pairs of texels are at even numbers.
    int2 origin = int2(group.xy) * 16;
    for (uint t = index; t < SharedTaps; t += 64)
    {
        uint corner = t - (Middles * Middles);
        int2 at = t < Middles * Middles
            ? (int2(t % Middles, t / Middles) * 2) - 1
            : int2(corner % Corners, corner / Corners) * 2;
        sharedTaps[t] = tapAt(float2(origin + at) * texel);
    }

    GroupMemoryBarrierWithGroupSync();
    if (any(id.xy >= size))
    {
        return;
    }

    uint middle = ((local.y + 1) * Middles) + local.x + 1;
    uint corner = (Middles * Middles) + (local.y * Corners) + local.x;
    float3 taps[13] = {
        sharedTaps[middle],
        sharedTaps[corner], sharedTaps[corner + 1], sharedTaps[corner + Corners], sharedTaps[corner + Corners + 1],
        sharedTaps[middle - Middles - 1], sharedTaps[middle - Middles], sharedTaps[middle - Middles + 1],
        sharedTaps[middle - 1], sharedTaps[middle + 1],
        sharedTaps[middle + Middles - 1], sharedTaps[middle + Middles], sharedTaps[middle + Middles + 1],
    };
    target[id.xy] = float4(combine(taps), 1.0);
}

// The 3 x 3 tent (1 2 1 / 2 4 2 / 1 2 1 over 16) of bilinear taps one texel apart, in four taps instead of nine. Along
// one axis its three taps read four texels in a row, with weights 1 - f, 2 - f, 1 + f and f over 4, where f is how far
// the point lies past the second one's centre. Each pair of texels is one bilinear tap between them, at the second's
// share of the pair: the same sum but for the sampler's rounding.
float3 tent(float2 uv)
{
    float2 at = (uv / texel) - 0.5;
    float2 f = frac(at);
    float2 centre = (floor(at) + 0.5) * texel;
    float2 near = 3.0 - (2.0 * f);
    float2 far = 1.0 + (2.0 * f);
    float2 low = centre + ((((2.0 - f) / near) - 1.0) * texel);
    float2 high = centre + (((f / far) + 1.0) * texel);
    float3 sum = source.SampleLevel(low, 0.0).rgb * (near.x * near.y);
    sum += source.SampleLevel(float2(high.x, low.y), 0.0).rgb * (far.x * near.y);
    sum += source.SampleLevel(float2(low.x, high.y), 0.0).rgb * (near.x * far.y);
    sum += source.SampleLevel(high, 0.0).rgb * (far.x * far.y);
    return sum / 16.0;
}

[shader("compute")]
[numthreads(8, 8, 1)]
void upMain(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= size))
    {
        return;
    }

    // Each level enters the sum already divided by the level count, so a stored sum never exceeds the brightest level:
    // the undivided sum of six levels of a sky at the 32,768 cap would overflow FP16's 65,504 to infinity.
    float3 sum = down[id.xy].rgb * share;
    if (first != 0)
    {
        float2 uv = (float2(id.xy) + 0.5) / float2(size);
        sum += tent(uv);
    }

    target[id.xy] = float4(sum, 1.0);
}
