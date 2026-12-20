// The clouds' noise volumes (CaelithasEngine.Rendering.Atmospheres.AtmospherePass.Clouds.cs), baked once per Seed from the GPU
// noise (noise.slang, ADR 0029): Visual Output, so a change here bumps AtmospherePass.CloudsLookRevision. Every volume tiles.
// - shape, 128³ R8 over 4.8 km: Perlin-Worley, gradient fBm from 7 cells remapped by Worley fBm from 14 cells, billows of
//   about 340, 170 and 85 m (Schneider 2015).
// - detail, 32³ R8 over 0.4 km: three Worley octaves.
// - weather, 256² RG8 over 38.4 km: r, the coverage noise, near uniform on 0 to 1 so a coverage c covers about c of
//   the ground; g, the type noise.
// Compiled with ShaderFloats.Precise, as noise.slang asks.

#include "atmosphere-common.slang"
#include "noise.slang"

[[vk::binding(2, 1)]] [format("r8")] RWTexture3D<float> shapeOut;
[[vk::binding(3, 1)]] [format("r8")] RWTexture3D<float> detailOut;
[[vk::binding(4, 1)]] [format("rg8")] RWTexture2D<float2> weatherOut;

static const uint ShapeSize = 128;
static const uint DetailSize = 32;
static const uint WeatherSize = 256;

// The Seed's 64 bits as the noise's field keys, one per use.
uint3 keyOf(uint salt)
{
    // The bake pushes the Seed's low and high words in mip and pad.
    return pcg3d(uint3(mip, pad, salt));
}

float remap(float v, float low, float high, float toLow, float toHigh)
{
    return toLow + ((saturate((v - low) / max(high - low, 1e-5))) * (toHigh - toLow));
}

static const float WorleyShare = 0.35;  // S3 prototype (N10c); 0 for N10a

// Worley fBm on 0 to 1, 1 at the feature points: three octaves of 1 - F1, cells per tile `cells`, doubling.
float worleyFbm(uint3 key, float3 unit, uint cells)
{
    float sum = 0.0;
    float amplitude = 0.625;
    for (uint o = 0; o < 3; o++)
    {
        uint n = cells << o;
        float f1 = worleyNoisePeriodic(key + uint3(o, 0, 0), unit * float(n), uint3(n, n, n)).x;
        sum += amplitude * (1.0 - saturate(sqrt(f1)));
        amplitude = o == 0 ? 0.25 : 0.125;
    }

    return sum;
}

// Gradient fBm on about -1 to 1, cells per tile `cells`, doubling, `count` octaves.
float gradientFbm(uint3 key, float3 unit, uint cells, uint count)
{
    float sum = 0.0;
    float amplitude = 0.5;
    float total = 0.0;
    for (uint o = 0; o < count; o++)
    {
        uint n = cells << o;
        float3 g;
        sum += amplitude * gradientNoisePeriodic(key + uint3(0, o, 0), unit * float(n), uint3(n, n, n), g);
        total += amplitude;
        amplitude *= 0.5;
    }

    return sum / total;
}

[shader("compute")]
[numthreads(4, 4, 4)]
void shapeMain(uint3 id : SV_DispatchThreadID)
{
    float3 unit = (float3(id) + 0.5) / float(ShapeSize);
    float perlin = saturate((gradientFbm(keyOf(1), unit, 7, 4) * 1.4) + 0.5);
    float worley = worleyFbm(keyOf(2), unit, 14);
    // Perlin-Worley: the billows of Worley over the connected blobs of Perlin.
    // S3 (N10c prototype): part of the shape is the Worley cells alone, so they read as discrete billows.
    shapeOut[id] = lerp(remap(perlin, worley - 1.0, 1.0, 0.0, 1.0), worley, WorleyShare);
}

[shader("compute")]
[numthreads(4, 4, 4)]
void detailMain(uint3 id : SV_DispatchThreadID)
{
    float3 unit = (float3(id) + 0.5) / float(DetailSize);
    detailOut[id] = worleyFbm(keyOf(3), unit, 2);
}

[shader("compute")]
[numthreads(8, 8, 1)]
void weatherMain(uint3 id : SV_DispatchThreadID)
{
    float3 unit = float3((float2(id.xy) + 0.5) / float(WeatherSize), 0.0);
    // Gradient fBm is about normal with a deviation near 0.2: tanh stretches it to about uniform on 0 to 1.
    // Patches of about 1.6 km, a cumulus field's spacing (the Reference Set: widths near the base's height).
    float n = gradientFbm(keyOf(4), unit, 24, 3);
    float coverage = 0.5 + (0.5 * tanh(n * 4.5));
    float type = 0.5 + (0.5 * tanh(gradientFbm(keyOf(5), unit, 3, 3) * 4.0));
    weatherOut[id.xy] = float2(coverage, type);
}
