// The auto exposure histogram (CaelithasEngine.Rendering.Exposures.ExposurePass, docs/design/exposure.md): counts the
// pre-exposed Scene Target's pixels by log2 luminance into the frame slot's buffer, which the CPU meters two Frames
// later (ExposureMeter, which documents the bins and the split of each pixel's Weight). It meters one pixel of each
// 2 x 2, as Unreal meters a downsampled scene: each group counts a 32 x 32 tile in shared memory, then adds its non-empty
// bins to the buffer, 128 global atomics a group at most. After the bins, the buffer carries the open light the first
// View's sky ambient names, which the compensation curve compares the scene with.

static const uint Bins = 128;
static const float MinLog2 = -14.0;
static const float MaxLog2 = 6.0;

[[vk::push_constant]] cbuffer Push
{
    uint2 size;          // the Scene Target's size in pixels
    float4* openLight;   // the first View's AmbientLight.sh[0], whose w is the luminance a white surface on open level
                         // ground shows, pre-exposed (sky-light.slang); read only while hasOpen is 1
    uint hasOpen;
    uint skyWeight;      // what a sky pixel, one no surface covers, counts, of Weight; Weight without a depth to tell them by
};

[[vk::binding(0, 0)]] Sampler2D<float4> sceneTarget;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint> histogram;
[[vk::binding(2, 0)]] Sampler2D<float> depthTarget;    // nearest, reversed-Z, at the Render Scale: 0 is the sky

static const uint Weight = 256;

groupshared uint bins[Bins];

// Splits a pixel's weight, Weight or the sky's share of it, between the two bins whose centres its log2 luminance lies
// between: bin i's centre is MinLog2 + (i - 0.5) of a bin. Black, NaN and infinity go to bin 0, which is never metered,
// and what is outside the range to the end bins. It guards and clamps explicitly, since fast-math may assume no NaN and
// the mesh and terrain passes do not zero it.
void count(float luminance, uint weight)
{
    uint ignored;
    if (isnan(luminance) || isinf(luminance) || !(luminance > 0.0))
    {
        InterlockedAdd(bins[0], weight, ignored);
        return;
    }

    float x = ((log2(luminance) - MinLog2) * (float(Bins - 1) / (MaxLog2 - MinLog2))) + 0.5;
    if (x <= 1.0)
    {
        InterlockedAdd(bins[1], weight, ignored);
        return;
    }

    if (x >= float(Bins - 1))
    {
        InterlockedAdd(bins[Bins - 1], weight, ignored);
        return;
    }

    uint bin = min(uint(floor(x)), Bins - 2);
    uint upper = min(uint(round((x - float(bin)) * float(weight))), weight);
    InterlockedAdd(bins[bin], weight - upper, ignored);
    InterlockedAdd(bins[bin + 1], upper, ignored);
}

[shader("compute")]
[numthreads(16, 16, 1)]
void histogramMain(uint3 id : SV_DispatchThreadID, uint index : SV_GroupIndex)
{
    if (index < Bins)
    {
        bins[index] = 0;
    }

    // One thread writes the open light after the bins, as float bits: 0 without an Atmosphere.
    if (all(id == uint3(0, 0, 0)))
    {
        histogram[Bins] = asuint(hasOpen == 1 ? max(openLight->w, 0.0) : 0.0);
    }

    GroupMemoryBarrierWithGroupSync();
    uint2 pixel = id.xy * 2;
    if (all(pixel < size))
    {
        float3 colour = sceneTarget.Load(int3(int2(pixel), 0)).rgb;
        uint weight = Weight;
        if (skyWeight != Weight && depthTarget.SampleLevel((float2(pixel) + 0.5) / float2(size), 0.0) == 0.0)
        {
            weight = skyWeight;
        }

        count(dot(colour, float3(0.2126, 0.7152, 0.0722)), weight);
    }

    GroupMemoryBarrierWithGroupSync();
    if (index < Bins && bins[index] != 0)
    {
        uint ignored;
        InterlockedAdd(histogram[index], bins[index], ignored);
    }
}
