// GPU noise: the shader copy of CaelithasEngine.Procedural.Noise, written in the same order of operations as its float
// twin (FloatNoise), so the two match bit for bit on a device that rounds as IEEE says. Compile with ShaderFloats.Precise
// (-fp-mode precise): every float add, subtract, multiply and negate then carries NoContraction and no driver may fuse a
// multiply into an add. A test audits the SPIR-V for that.
//
// Rules (docs/research/gpu-noise.md): unsigned 32-bit integer hashes only, no signed shift or signed %; float code
// uses only + - *, comparisons and floor. No division, sqrt, min, max, lerp or dot: their GPU results are not correctly
// rounded. Parentheses are explicit everywhere: they are the twin's order. Points within ±2^23 keep each cell's local
// coordinate exact.
//
// The hashes are Jarzynski and Olano's pcg3d and pcg4d (MIT, Copyright 2020 Mark Jarzynski & Marc Olano), restated;
// the notice ships with CaelithasEngine.Procedural.

#include "noise-constants.slang"

uint3 pcg3d(uint3 v)
{
    v = (v * PcgMultiplier) + PcgIncrement;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v ^= v >> PcgShift;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    return v;
}

uint4 pcg4d(uint4 v)
{
    v = (v * PcgMultiplier) + PcgIncrement;
    v.x += v.y * v.w;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v.w += v.y * v.z;
    v ^= v >> PcgShift;
    v.x += v.y * v.w;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v.w += v.y * v.z;
    return v;
}

// A hash word as a fraction in [0, 1): exact in float.
float noiseUnit(uint word)
{
    return float(word >> UnitShift) * UnitScale;
}

// A cell wrapped into [0, period) as a floor modulo, with unsigned remainders only.
uint noiseWrap(int cell, uint period)
{
    return cell >= 0 ? (uint(cell) % period) : ((period - 1u) - (uint(-(cell + 1)) % period));
}

uint noiseNext(uint wrapped, uint period)
{
    return (wrapped + 1u) == period ? 0u : (wrapped + 1u);
}

uint noiseLcg(uint value)
{
    return (value * PcgMultiplier) + PcgIncrement;
}

// The rest of pcg3d after its first step: the gradient slot from the top bits of its first word.
int noiseSlot(uint x, uint y, uint z)
{
    x += y * z;
    y += z * x;
    z += x * y;
    x ^= x >> PcgShift;
    y ^= y >> PcgShift;
    z ^= z >> PcgShift;
    x += y * z;
    return int(x >> GradientSlotShift) * 3;
}

float noiseRamp(uint x, uint y, uint z, float dx, float dy, float dz, out float3 gradient)
{
    int slot = noiseSlot(x, y, z);
    gradient = float3(float(Gradients[slot]), float(Gradients[slot + 1]), float(Gradients[slot + 2]));
    return ((gradient.x * dx) + (gradient.y * dy)) + (gradient.z * dz);
}

float noiseBlend(float a000, float a100, float a010, float a110, float a001, float a101, float a011, float a111, float u, float v, float w)
{
    float x00 = a000 + (u * (a100 - a000));
    float x10 = a010 + (u * (a110 - a010));
    float x01 = a001 + (u * (a101 - a001));
    float x11 = a011 + (u * (a111 - a011));
    float y0 = x00 + (v * (x10 - x00));
    float y1 = x01 + (v * (x11 - x01));
    return y0 + (w * (y1 - y0));
}

float noiseFade(float t)
{
    return ((t * t) * t) * ((t * ((t * FadeA) - FadeB)) + FadeC);
}

float noiseFadeSlope(float t)
{
    float s = t * (t - 1.0);
    return (FadeSlope * s) * s;
}

float noiseGradientCell(uint x0, uint x1, uint y0, uint y1, uint z0, uint z1, float dx, float dy, float dz, out float3 gradient)
{
    float3 g000, g100, g010, g110, g001, g101, g011, g111;
    float a000 = noiseRamp(x0, y0, z0, dx, dy, dz, g000);
    float a100 = noiseRamp(x1, y0, z0, dx - 1.0, dy, dz, g100);
    float a010 = noiseRamp(x0, y1, z0, dx, dy - 1.0, dz, g010);
    float a110 = noiseRamp(x1, y1, z0, dx - 1.0, dy - 1.0, dz, g110);
    float a001 = noiseRamp(x0, y0, z1, dx, dy, dz - 1.0, g001);
    float a101 = noiseRamp(x1, y0, z1, dx - 1.0, dy, dz - 1.0, g101);
    float a011 = noiseRamp(x0, y1, z1, dx, dy - 1.0, dz - 1.0, g011);
    float a111 = noiseRamp(x1, y1, z1, dx - 1.0, dy - 1.0, dz - 1.0, g111);

    float u = noiseFade(dx);
    float v = noiseFade(dy);
    float w = noiseFade(dz);
    float value = noiseBlend(a000, a100, a010, a110, a001, a101, a011, a111, u, v, w);
    float k1 = a100 - a000;
    float k2 = a010 - a000;
    float k3 = a001 - a000;
    float k4 = ((a000 - a100) - a010) + a110;
    float k5 = ((a000 - a010) - a001) + a011;
    float k6 = ((a000 - a100) - a001) + a101;
    float k7 = ((((((-a000 + a100) + a010) - a110) + a001) - a101) - a011) + a111;
    gradient = float3(
        noiseBlend(g000.x, g100.x, g010.x, g110.x, g001.x, g101.x, g011.x, g111.x, u, v, w)
            + (noiseFadeSlope(dx) * (((k1 + (k4 * v)) + (k6 * w)) + ((k7 * v) * w))),
        noiseBlend(g000.y, g100.y, g010.y, g110.y, g001.y, g101.y, g011.y, g111.y, u, v, w)
            + (noiseFadeSlope(dy) * (((k2 + (k4 * u)) + (k5 * w)) + ((k7 * u) * w))),
        noiseBlend(g000.z, g100.z, g010.z, g110.z, g001.z, g101.z, g011.z, g111.z, u, v, w)
            + (noiseFadeSlope(dz) * (((k3 + (k5 * v)) + (k6 * u)) + ((k7 * u) * v))));
    return value;
}

// Gradient noise at a point, in lattice cells, and its gradient: Perlin's improved noise, counter-based (GradientNoise).
float gradientNoise(uint3 key, float3 p, out float3 gradient)
{
    float3 c = floor(p);
    uint3 i = uint3(int3(c));
    return noiseGradientCell(
        noiseLcg(i.x ^ key.x), noiseLcg((i.x + 1u) ^ key.x),
        noiseLcg(i.y ^ key.y), noiseLcg((i.y + 1u) ^ key.y),
        noiseLcg(i.z ^ key.z), noiseLcg((i.z + 1u) ^ key.z),
        p.x - c.x, p.y - c.y, p.z - c.z, gradient);
}

// Periodic gradient noise: the lattice repeats every period cells per axis, each at least 1.
float gradientNoisePeriodic(uint3 key, float3 p, uint3 period, out float3 gradient)
{
    float3 c = floor(p);
    int3 i = int3(c);
    uint wx = noiseWrap(i.x, period.x);
    uint wy = noiseWrap(i.y, period.y);
    uint wz = noiseWrap(i.z, period.z);
    return noiseGradientCell(
        noiseLcg(wx ^ key.x), noiseLcg(noiseNext(wx, period.x) ^ key.x),
        noiseLcg(wy ^ key.y), noiseLcg(noiseNext(wy, period.y) ^ key.y),
        noiseLcg(wz ^ key.z), noiseLcg(noiseNext(wz, period.z) ^ key.z),
        p.x - c.x, p.y - c.y, p.z - c.z, gradient);
}

// One fBm octave (NoiseOctave): its field, offset, frequency, amplitude and repeat (0 for none).
struct NoiseOctave
{
    uint3 key;
    float3 offset;
    float frequency;
    float amplitude;
    uint period;
};

float noiseOctave(NoiseOctave octave, float3 p, out float3 gradient)
{
    float3 at = float3(
        (p.x * octave.frequency) + octave.offset.x,
        (p.y * octave.frequency) + octave.offset.y,
        (p.z * octave.frequency) + octave.offset.z);
    if (octave.period == 0u)
    {
        return gradientNoise(octave.key, at, gradient);
    }

    return gradientNoisePeriodic(octave.key, at, uint3(octave.period, octave.period, octave.period), gradient);
}

// fBm over count octaves, and its gradient (Fbm).
float fbmNoise(NoiseOctave octaves[MaxOctaves], uint count, float3 p, out float3 gradient)
{
    float sum = 0.0;
    gradient = float3(0.0, 0.0, 0.0);
    for (uint k = 0; k < count; k++)
    {
        float3 g;
        float n = noiseOctave(octaves[k], p, g);
        sum = sum + (octaves[k].amplitude * n);
        float scale = octaves[k].amplitude * octaves[k].frequency;
        gradient = float3(gradient.x + (g.x * scale), gradient.y + (g.y * scale), gradient.z + (g.z * scale));
    }

    return sum;
}

// Ridged fBm: the sum of amplitude · (1 - |noise|), and its gradient (Fbm.Ridged).
float ridgedNoise(NoiseOctave octaves[MaxOctaves], uint count, float3 p, out float3 gradient)
{
    float sum = 0.0;
    gradient = float3(0.0, 0.0, 0.0);
    for (uint k = 0; k < count; k++)
    {
        float3 g;
        float n = noiseOctave(octaves[k], p, g);
        bool negative = n < 0.0;
        sum = sum + (octaves[k].amplitude * (1.0 - (negative ? -n : n)));
        float scale = (negative ? -1.0 : 1.0) * (octaves[k].amplitude * octaves[k].frequency);
        gradient = float3(gradient.x - (g.x * scale), gradient.y - (g.y * scale), gradient.z - (g.z * scale));
    }

    return sum;
}

// Domain-warped gradient noise: three fields push the point, a fourth is read there (DomainWarp).
float warpNoise(uint3 warpX, uint3 warpY, uint3 warpZ, uint3 target, float strength, float3 p, out float3 gradient)
{
    float s = strength;
    float3 gx, gy, gz, g;
    float nx = gradientNoise(warpX, p, gx);
    float ny = gradientNoise(warpY, p, gy);
    float nz = gradientNoise(warpZ, p, gz);
    float3 warped = float3(p.x + (s * nx), p.y + (s * ny), p.z + (s * nz));
    float value = gradientNoise(target, warped, g);
    gradient = float3(
        g.x + (s * (((g.x * gx.x) + (g.y * gy.x)) + (g.z * gz.x))),
        g.y + (s * (((g.x * gx.y) + (g.y * gy.y)) + (g.z * gz.y))),
        g.z + (s * (((g.x * gx.z) + (g.y * gy.z)) + (g.z * gz.z))));
    return value;
}

float2 worleyScan(uint3 key, float3 p, uint3 period, bool periodic)
{
    float3 c = floor(p);
    float fx = p.x - c.x;
    float fy = p.y - c.y;
    float fz = p.z - c.z;
    int3 i = int3(c);
    float f1 = WorleyFar;
    float f2 = f1;
    for (int oz = -1; oz <= 1; oz++)
    {
        for (int oy = -1; oy <= 1; oy++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                uint3 cell = periodic
                    ? uint3(noiseWrap(i.x + ox, period.x), noiseWrap(i.y + oy, period.y), noiseWrap(i.z + oz, period.z))
                    : uint3(int3(i.x + ox, i.y + oy, i.z + oz));
                uint3 jitter = pcg3d(cell ^ key);
                float dx = (float(ox) + noiseUnit(jitter.x)) - fx;
                float dy = (float(oy) + noiseUnit(jitter.y)) - fy;
                float dz = (float(oz) + noiseUnit(jitter.z)) - fz;
                float d = ((dx * dx) + (dy * dy)) + (dz * dz);
                if (d < f1)
                {
                    f2 = f1;
                    f1 = d;
                }
                else if (d < f2)
                {
                    f2 = d;
                }
            }
        }
    }

    return float2(f1, f2);
}

// Worley noise's squared distances to the nearest and second-nearest feature points (WorleyNoise).
float2 worleyNoise(uint3 key, float3 p)
{
    return worleyScan(key, p, uint3(1u, 1u, 1u), false);
}

// Periodic Worley noise: the feature points repeat every period cells per axis, each at least 1.
float2 worleyNoisePeriodic(uint3 key, float3 p, uint3 period)
{
    return worleyScan(key, p, period, true);
}
