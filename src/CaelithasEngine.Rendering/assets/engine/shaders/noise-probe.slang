// The noise parity probe (CaelithasEngine.Rendering.Noise.GpuNoiseProbe; the CPU half is Procedural's NoiseProbe, which
// documents the setup and output layouts). One thread per point writes 32 words: the hashes, each noise kind's value and
// gradient as float bits, and the noise version. The CPU compares them with the float twin and the double path; the
// GPU never compares. Compiled with ShaderFloats.Precise.
//
// timeMain is for measuring cost only: thread i samples one kind at a point made from its index and writes the value's
// bits, so the work is not optimised away.

#include "noise.slang"

static const uint WordsPerPoint = 32;
static const uint ProbeOctaves = 4;

[[vk::push_constant]] cbuffer Push
{
    uint count;     // points
    uint kind;      // timeMain only: 0 gradient, 1 fbm, 2 ridged, 3 warp, 4 worley
};

[[vk::binding(0, 0)]] StructuredBuffer<uint> setup;
[[vk::binding(1, 0)]] StructuredBuffer<float4> points;
[[vk::binding(2, 0)]] RWStructuredBuffer<uint> results;

uint3 setupKey(uint at)
{
    return uint3(setup[at], setup[at + 1], setup[at + 2]);
}

void readOctaves(uint first, uint n, out NoiseOctave octaves[MaxOctaves])
{
    for (uint k = 0; k < MaxOctaves; k++)
    {
        uint at = first + (k * 9u);
        NoiseOctave o;
        o.key = k < n ? setupKey(at) : uint3(0u, 0u, 0u);
        o.offset = k < n ? float3(asfloat(setup[at + 3]), asfloat(setup[at + 4]), asfloat(setup[at + 5])) : float3(0.0, 0.0, 0.0);
        o.frequency = k < n ? asfloat(setup[at + 6]) : 0.0;
        o.amplitude = k < n ? asfloat(setup[at + 7]) : 0.0;
        o.period = k < n ? setup[at + 8] : 0u;
        octaves[k] = o;
    }
}

void put(uint at, float value, float3 gradient)
{
    results[at] = asuint(value);
    results[at + 1] = asuint(gradient.x);
    results[at + 2] = asuint(gradient.y);
    results[at + 3] = asuint(gradient.z);
}

[shader("compute")]
[numthreads(64, 1, 1)]
void probeMain(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= count)
    {
        return;
    }

    uint3 key = setupKey(0);
    uint3 period = setupKey(3);
    NoiseOctave fbm[MaxOctaves];
    NoiseOctave ridged[MaxOctaves];
    readOctaves(21u, setup[19], fbm);
    readOctaves(21u + (ProbeOctaves * 9u), setup[20], ridged);

    float3 p = points[i].xyz;
    uint at = i * WordsPerPoint;
    uint3 cell = uint3(int3(floor(p)));
    uint3 h3 = pcg3d(cell ^ key);
    uint4 h4 = pcg4d(uint4(cell, i));
    results[at] = h3.x;
    results[at + 1] = h3.y;
    results[at + 2] = h3.z;
    results[at + 3] = h4.x;
    results[at + 4] = h4.y;
    results[at + 5] = h4.z;
    results[at + 6] = h4.w;

    float3 g;
    float v = gradientNoise(key, p, g);
    put(at + 7, v, g);
    v = gradientNoisePeriodic(key, p, period, g);
    put(at + 11, v, g);
    v = fbmNoise(fbm, setup[19], p, g);
    put(at + 15, v, g);
    v = ridgedNoise(ridged, setup[20], p, g);
    put(at + 19, v, g);
    v = warpNoise(setupKey(6), setupKey(9), setupKey(12), setupKey(15), asfloat(setup[18]), p, g);
    put(at + 23, v, g);
    float2 f = worleyNoise(key, p);
    results[at + 27] = asuint(f.x);
    results[at + 28] = asuint(f.y);
    f = worleyNoisePeriodic(key, p, period);
    results[at + 29] = asuint(f.x);
    results[at + 30] = asuint(f.y);
    results[at + 31] = NoiseVersion;
}

[shader("compute")]
[numthreads(64, 1, 1)]
void timeMain(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= count)
    {
        return;
    }

    // A grid of 1,024 x 1,024 points a sixteenth of a cell apart: exact in float.
    float3 p = float3(float(i & 1023u) * 0.0625, float(i >> 10) * 0.0625, 0.5);
    uint3 key = setupKey(0);
    NoiseOctave fbm[MaxOctaves];
    readOctaves(21u, setup[19], fbm);
    float3 g;
    float v;
    if (kind == 0u)
    {
        v = gradientNoise(key, p, g);
    }
    else if (kind == 1u)
    {
        v = fbmNoise(fbm, setup[19], p, g);
    }
    else if (kind == 2u)
    {
        v = ridgedNoise(fbm, setup[19], p, g);
    }
    else if (kind == 3u)
    {
        v = warpNoise(setupKey(6), setupKey(9), setupKey(12), setupKey(15), asfloat(setup[18]), p, g);
    }
    else
    {
        float2 f = worleyNoise(key, p);
        v = f.x;
        g = float3(f.y, 0.0, 0.0);
    }

    results[i] = asuint(v) ^ asuint(g.x);
}
