// Bloom (CaelithasEngine.Rendering.Post.BloomPass): Call of Duty: Advanced Warfare's chain (Jimenez, SIGGRAPH 2014),
// down a chain of half-size levels with 13 taps and back up with a 3 x 3 tent. Same maths, in the same order, as
// CaelithasEngine.Rendering.Post.BloomChain, which documents the taps, boxes and weights; the final pass mixes the result.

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
        float3 c = source.SampleLevel(uv + (float2(Taps[t]) * texel), 0.0).rgb;
        taps[t] = first != 0 ? prefilter(c) : c;
    }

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

    target[id.xy] = float4(sum / weights, 1.0);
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
        for (int j = -1; j <= 1; j++)
        {
            for (int i = -1; i <= 1; i++)
            {
                float weight = float((2 - abs(i)) * (2 - abs(j))) / 16.0;
                sum += source.SampleLevel(uv + (float2(i, j) * texel), 0.0).rgb * weight;
            }
        }
    }

    target[id.xy] = float4(sum, 1.0);
}
