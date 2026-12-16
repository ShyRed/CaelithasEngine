// Ground-truth ambient occlusion at half resolution (CaelithasEngine.Rendering.Views.AmbientOcclusion), after the
// Views pass, for the next Frame's ambient (ambient.slang): a port of Intel's XeGTAO (MIT, (c) 2016-2021 Intel
// Corporation; notices/XeGTAO-LICENSE.txt), the algorithm of Jimenez et al. 2016, with its default constants, bent
// normals, normals from depth and spatial noise only, as there is no TAA. docs/design/sky-ambient.md gives the reasons.
//
// XeGTAO's view space is left-handed (z into the screen); ours looks down -z. The passes work in XeGTAO's, G = (x, y,
// -z) of ours, and turn the bent normal back.

// Each View's draws as one dispatch per pass, over its area at half resolution.
[[vk::push_constant]] cbuffer Gtao
{
    float4 projection;   // x, y: the View's projection scales, f / aspect and f; z: its near plane in metres; w: its index
    int4 area;           // its area in half-resolution texels: offset xy, size zw
    int4 full;           // its area in the depth target's pixels: offset xy, size zw
    float4 params;       // x: the effect radius in metres; y: the falloff range, a share of it; z: the final value's
                         // power; w: the depth MIP sampling offset
    uint4 quality;       // x: slices; y: steps per side; zw: the half-resolution images' size
};

[[vk::binding(0, 0)]] Sampler2D<float> depthTarget;                       // reversed-Z, 0 at infinity; nearest
[[vk::binding(1, 0)]] [format("r32f")] RWTexture2D<float> depthOut[4];    // view depth in metres, a mip each
[[vk::binding(2, 0)]] Sampler2D<float> depthMips;                         // the same, every mip; nearest, clamped
[[vk::binding(3, 0)]] [format("r32ui")] RWTexture2D<uint> working;        // the main pass's packed result
[[vk::binding(4, 0)]] [format("r32ui")] RWTexture2D<uint> history;        // the denoised result the next Frame reads

static const float Pi = 3.14159265358979;
static const float HalfPi = 1.57079632679490;
static const uint DepthMips = 4;

// The view depth sky and the far ground clamp to: far past any effect radius.
static const float FarDepth = 1.0e6;

// XeGTAO's constants: a sample closer than this many pixels to the centre is pushed out to it; below it in screen
// radius there is nothing to sample.
static const float PixelTooCloseThreshold = 1.3;

// The denoiser's reach in texels on each side, and how far a neighbour's depth may differ, as a share of the centre's.
static const int DenoiseRadius = 2;
static const float DenoiseDepthShare = 0.03;

float viewDepthOf(float raw)
{
    return raw > 0.0 ? min(projection.z / raw, FarDepth) : FarDepth;
}

// XeGTAO_DepthMIPFilter: the farthest of four weighs the others by the falloff, so a thin near edge does not pull a
// coarse texel towards the camera.
float depthMipFilter(float d0, float d1, float d2, float d3)
{
    float maxDepth = max(max(d0, d1), max(d2, d3));
    float effectRadius = 0.75 * params.x;
    float falloffRange = params.y * effectRadius;
    float falloffFrom = effectRadius * (1.0 - params.y);
    float falloffMul = -1.0 / falloffRange;
    float falloffAdd = (falloffFrom / falloffRange) + 1.0;
    float w0 = saturate(((maxDepth - d0) * falloffMul) + falloffAdd);
    float w1 = saturate(((maxDepth - d1) * falloffMul) + falloffAdd);
    float w2 = saturate(((maxDepth - d2) * falloffMul) + falloffAdd);
    float w3 = saturate(((maxDepth - d3) * falloffMul) + falloffAdd);
    return ((w0 * d0) + (w1 * d1) + (w2 * d2) + (w3 * d3)) / (w0 + w1 + w2 + w3);
}

groupshared float depthTile[8][8];

// The depth MIPs: mip 0 is the top-left pixel of each 2 x 2 block of the depth target, as view depth; mips 1 to 3
// filter it in the group's 8 x 8 tile. Groups sit on the image's grid of 8, so a mip's texel is always one group's.
[shader("compute")]
[numthreads(8, 8, 1)]
void gtaoDepth(uint3 group : SV_GroupID, uint3 thread : SV_GroupThreadID)
{
    int2 texel = ((area.xy / 8) * 8) + (int2(group.xy) * 8) + int2(thread.xy);
    int2 pixel = clamp(texel * 2, full.xy, full.xy + full.zw - 1);
    float z = viewDepthOf(depthTarget.Load(int3(pixel, 0)));
    int2 size = int2(quality.zw);
    if (all(texel >= area.xy) && all(texel < area.xy + area.zw))
    {
        // Mip 0 is what the receivers match history by: the View's index in its three lowest bits, so a View never
        // takes a texel another View wrote over its area (a relative change of 1e-6 at most). Only the View's own
        // area: the group grid reaches up to 7 texels past it, over a View drawn earlier.
        depthOut[0][texel] = asfloat((asuint(z) & ~7u) | (uint(projection.w) & 7u));
    }

    depthTile[thread.x][thread.y] = z;
    GroupMemoryBarrierWithGroupSync();
    for (uint mip = 1; mip < DepthMips; mip++)
    {
        uint step = 1u << mip;
        uint half = step >> 1;
        bool writes = (thread.x % step) == 0 && (thread.y % step) == 0;
        float d = 0.0;
        if (writes)
        {
            d = depthMipFilter(
                depthTile[thread.x][thread.y], depthTile[thread.x + half][thread.y],
                depthTile[thread.x][thread.y + half], depthTile[thread.x + half][thread.y + half]);
            int2 at = texel >> int(mip);
            if (all(at < max(size >> int(mip), int2(1))))
            {
                depthOut[mip][at] = d;
            }
        }

        GroupMemoryBarrierWithGroupSync();
        if (writes)
        {
            depthTile[thread.x][thread.y] = d;
        }

        GroupMemoryBarrierWithGroupSync();
    }
}

float fastAcos(float x)
{
    float r = (-0.156583 * abs(x)) + HalfPi;
    r *= sqrt(1.0 - abs(x));
    return x >= 0.0 ? r : Pi - r;
}

// XeGTAO's Hilbert curve index over 64 x 64, for its spatial noise.
uint hilbertIndex(uint x, uint y)
{
    uint index = 0;
    for (uint level = 32; level > 0; level /= 2)
    {
        uint rx = (x & level) > 0 ? 1u : 0u;
        uint ry = (y & level) > 0 ? 1u : 0u;
        index += level * level * ((3u * rx) ^ ry);
        if (ry == 0)
        {
            if (rx == 1)
            {
                x = 63u - x;
                y = 63u - y;
            }

            uint t = x;
            x = y;
            y = t;
        }
    }

    return index;
}

// A half-resolution texel's point in XeGTAO's view space from its place across the View, 0 to 1, and its depth.
float3 viewPoint(float2 uv, float z)
{
    return float3((((2.0 * uv.x) - 1.0) / projection.x) * z, ((1.0 - (2.0 * uv.y)) / projection.y) * z, z);
}

float depthAt(int2 texel)
{
    return depthMips.Load(int3(clamp(texel, area.xy, area.xy + area.zw - 1), 0));
}

float depthSampled(float2 uv, float mip)
{
    float2 at = (float2(area.xy) + (saturate(uv) * float2(area.zw))) / float2(quality.zw);
    return depthMips.SampleLevel(at, mip);
}

// XeGTAO_CalculateEdges: how much each neighbour lies on the centre's surface, 1 for flat, 0 across a step.
float4 edgesOf(float z, float left, float right, float top, float bottom)
{
    float4 e = float4(left, right, top, bottom) - z;
    float slopeLr = (e.y - e.x) * 0.5;
    float slopeTb = (e.w - e.z) * 0.5;
    float4 adjusted = e + float4(slopeLr, -slopeLr, slopeTb, -slopeTb);
    e = min(abs(e), abs(adjusted));
    return saturate(1.25 - (e / (z * 0.011)));
}

// The rotation that takes from to to (Möller and Hughes), applied to v: XeGTAO_RotFromToMatrix.
float3 rotateFromTo(float3 from, float3 to, float3 v)
{
    float e = dot(from, to);
    float3 c = cross(from, to);
    float h = 1.0 / (1.0 + e);
    float hvx = h * c.x;
    float hvz = h * c.z;
    float hvxy = hvx * c.y;
    float hvxz = hvx * c.z;
    float hvyz = hvz * c.y;
    float3 r0 = float3(e + (hvx * c.x), hvxy - c.z, hvxz + c.y);
    float3 r1 = float3(hvxy + c.z, e + (h * c.y * c.y), hvyz - c.x);
    float3 r2 = float3(hvxz - c.y, hvyz + c.x, e + (hvz * c.z));
    return float3(dot(r0, v), dot(r1, v), dot(r2, v));
}

// Bent normal in our view axes as n / 2 + 1 / 2 and visibility, four unorm8 (ambient.slang's unpackOcclusion).
uint packOcclusion(float3 bent, float visibility)
{
    uint4 q = uint4(round(saturate(float4((bent * 0.5) + 0.5, visibility)) * 255.0));
    return q.x | (q.y << 8) | (q.z << 16) | (q.w << 24);
}

float4 unpackOcclusion(uint v)
{
    return float4(float(v & 255u), float((v >> 8) & 255u), float((v >> 16) & 255u), float(v >> 24)) * (1.0 / 255.0);
}

// XeGTAO_MainPass for one half-resolution texel: slices of the hemisphere around the view direction, each searching
// both ways along the screen for the highest horizon within the effect radius, integrated against the cosine of the
// normal projected into the slice; and the bent normal from the same horizons.
[shader("compute")]
[numthreads(8, 8, 1)]
void gtaoMain(uint3 id : SV_DispatchThreadID)
{
    if (any(int2(id.xy) >= area.zw))
    {
        return;
    }

    int2 texel = area.xy + int2(id.xy);
    float2 pixelSize = 1.0 / float2(area.zw);
    float2 uv = (float2(id.xy) + 0.5) * pixelSize;
    float z = depthAt(texel);
    float3 centre = viewPoint(uv, z);
    float3 viewVec = normalize(-centre);

    // The normal from the four neighbours, each pair weighted by how surely both lie on the centre's surface.
    float4 edges = edgesOf(z, depthAt(texel - int2(1, 0)), depthAt(texel + int2(1, 0)), depthAt(texel - int2(0, 1)), depthAt(texel + int2(0, 1)));
    float3 left = viewPoint(uv - float2(pixelSize.x, 0.0), depthAt(texel - int2(1, 0))) - centre;
    float3 right = viewPoint(uv + float2(pixelSize.x, 0.0), depthAt(texel + int2(1, 0))) - centre;
    float3 top = viewPoint(uv - float2(0.0, pixelSize.y), depthAt(texel - int2(0, 1))) - centre;
    float3 bottom = viewPoint(uv + float2(0.0, pixelSize.y), depthAt(texel + int2(0, 1))) - centre;
    float4 accepted = saturate(float4(edges.x * edges.z, edges.z * edges.y, edges.y * edges.w, edges.w * edges.x) + 0.01);
    float3 normal = normalize(
        (accepted.x * cross(left, top)) + (accepted.y * cross(top, right)) + (accepted.z * cross(right, bottom)) + (accepted.w * cross(bottom, left)));

    float effectRadius = params.x;
    float falloffRange = params.y * effectRadius;
    float falloffFrom = effectRadius * (1.0 - params.y);
    float falloffMul = -1.0 / falloffRange;
    float falloffAdd = (falloffFrom / falloffRange) + 1.0;
    float2 viewSizePerDepth = float2(2.0 / projection.x, 2.0 / projection.y) * pixelSize;
    float screenRadius = effectRadius / (viewSizePerDepth.x * z);

    float visibility = 1.0;
    float3 bent = normal;
    if (z < FarDepth && screenRadius >= PixelTooCloseThreshold)
    {
        visibility = saturate((10.0 - screenRadius) / 100.0) * 0.5;
        bent = float3(0.0);
        float minS = PixelTooCloseThreshold / screenRadius;
        float noiseIndex = float(hilbertIndex(uint(texel.x) & 63u, uint(texel.y) & 63u));
        float noiseSlice = frac(0.5 + (noiseIndex * 0.75487766624669276005));
        float noiseSample = frac(0.5 + (noiseIndex * 0.5698402909980532659114));
        uint slices = quality.x;
        uint steps = quality.y;
        for (uint slice = 0; slice < slices; slice++)
        {
            float phi = ((float(slice) + noiseSlice) / float(slices)) * Pi;
            float cosPhi = cos(phi);
            float sinPhi = sin(phi);
            float2 omega = float2(cosPhi, -sinPhi) * screenRadius;
            float3 direction = float3(cosPhi, sinPhi, 0.0);
            float3 orthoDirection = direction - (dot(direction, viewVec) * viewVec);
            float3 axis = normalize(cross(orthoDirection, viewVec));
            float3 projectedNormal = normal - (axis * dot(normal, axis));
            float signNormal = sign(dot(orthoDirection, projectedNormal));
            float projectedLength = length(projectedNormal);
            float cosNormal = saturate(dot(projectedNormal, viewVec) / projectedLength);
            float n = signNormal * fastAcos(cosNormal);
            float lowCos0 = cos(n + HalfPi);
            float lowCos1 = cos(n - HalfPi);
            float horizonCos0 = lowCos0;
            float horizonCos1 = lowCos1;
            for (uint step = 0; step < steps; step++)
            {
                float stepNoise = frac(noiseSample + (float(slice + (step * steps)) * 0.6180339887498948482));
                float s = (float(step) + stepNoise) / float(steps);
                s = (s * s) + minS;
                float2 offset = s * omega;
                float mip = clamp(log2(length(offset)) - params.w, 0.0, float(DepthMips - 1));
                offset = round(offset) * pixelSize;
                float2 uv0 = uv + offset;
                float2 uv1 = uv - offset;
                float3 delta0 = viewPoint(uv0, depthSampled(uv0, mip)) - centre;
                float3 delta1 = viewPoint(uv1, depthSampled(uv1, mip)) - centre;
                float distance0 = length(delta0);
                float distance1 = length(delta1);
                float weight0 = saturate((distance0 * falloffMul) + falloffAdd);
                float weight1 = saturate((distance1 * falloffMul) + falloffAdd);
                float shc0 = lerp(lowCos0, dot(delta0 / distance0, viewVec), weight0);
                float shc1 = lerp(lowCos1, dot(delta1 / distance1, viewVec), weight1);
                horizonCos0 = max(horizonCos0, shc0);
                horizonCos1 = max(horizonCos1, shc1);
            }

            projectedLength = lerp(projectedLength, 1.0, 0.05);
            float h0 = -fastAcos(horizonCos1);
            float h1 = fastAcos(horizonCos0);
            h0 = n + clamp(h0 - n, -HalfPi, HalfPi);
            h1 = n + clamp(h1 - n, -HalfPi, HalfPi);
            float sinN = sin(n);
            float arc0 = (cosNormal + (2.0 * h0 * sinN) - cos((2.0 * h0) - n)) / 4.0;
            float arc1 = (cosNormal + (2.0 * h1 * sinN) - cos((2.0 * h1) - n)) / 4.0;
            visibility += projectedLength * (arc0 + arc1);

            float t0 = ((6.0 * sin(h0 - n)) - sin((3.0 * h0) - n) + (6.0 * sin(h1 - n)) - sin((3.0 * h1) - n) + (16.0 * sinN) - (3.0 * (sin(h0 + n) + sin(h1 + n)))) / 12.0;
            float t1 = (-cos((3.0 * h0) - n) - cos((3.0 * h1) - n) + (8.0 * cos(n)) - (3.0 * (cos(h0 + n) + cos(h1 + n)))) / 12.0;
            float3 local = float3(direction.x * t0, direction.y * t0, -t1);
            bent += rotateFromTo(float3(0.0, 0.0, -1.0), viewVec, local) * projectedLength;
        }

        visibility = max(0.03, pow(saturate(visibility / float(slices)), params.z));
        bent = normalize(bent + float3(0.0, 0.0, -1e-6));
    }

    working[texel] = packOcclusion(float3(bent.x, bent.y, -bent.z), visibility);
}

// A small depth-aware blur in place of XeGTAO's denoiser and TAA: the 5 x 5 texels around, each counted only while
// its depth is the centre's surface, bent normals averaged and renormalised.
[shader("compute")]
[numthreads(8, 8, 1)]
void gtaoDenoise(uint3 id : SV_DispatchThreadID)
{
    if (any(int2(id.xy) >= area.zw))
    {
        return;
    }

    int2 texel = area.xy + int2(id.xy);
    float z = depthAt(texel);
    float4 sum = float4(0.0);
    float weights = 0.0;
    for (int y = -DenoiseRadius; y <= DenoiseRadius; y++)
    {
        for (int x = -DenoiseRadius; x <= DenoiseRadius; x++)
        {
            int2 t = clamp(texel + int2(x, y), area.xy, area.xy + area.zw - 1);
            float w = saturate(1.0 - (abs(depthAt(t) - z) / (DenoiseDepthShare * z)));
            float4 o = unpackOcclusion(working[t]);
            sum += w * float4((o.xyz * 2.0) - 1.0, o.w);
            weights += w;
        }
    }

    float4 o = sum / max(weights, 1e-4);
    history[texel] = packOcclusion(normalize(o.xyz + float3(0.0, 0.0, 1e-6)), o.w);
}
