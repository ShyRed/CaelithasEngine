// Ground-truth ambient occlusion at half resolution (CaelithasEngine.Rendering.Views.AmbientOcclusion), between a
// View's depth pre-pass and its shading, which reads it in the same Frame (ambient.slang): a port of Intel's XeGTAO (MIT,
// (c) 2016-2021 Intel Corporation; notices/XeGTAO-LICENSE.txt), the algorithm of Jimenez et al. 2016, with its default
// constants, bent normals and the pre-pass's normals. Without TAA its noise is spatial only; under TAA it is XeGTAO's
// spatio-temporal noise, stepped by the View's jitter phase, with fewer slices and a smaller blur, and TAA's history
// accumulates it with the shaded colour. docs/design/sky-ambient.md gives the reasons.
//
// XeGTAO's view space is left-handed (z into the screen); ours looks down -z. The passes work in XeGTAO's, G = (x, y,
// -z) of ours, and turn the bent normal back.

// Each View's draws as one dispatch per pass, over its area at half resolution.
[[vk::push_constant]] cbuffer Gtao
{
    float4 projection;   // x, y: the View's projection scales, f / aspect and f; z: its near plane in metres; w: unused
    int4 area;           // its area in half-resolution texels: offset xy, size zw
    int4 full;           // its area in the depth target's pixels: offset xy, size zw
    float4 params;       // x: the effect radius in metres; y: the falloff range, a share of it; z: the final value's
                         // power; w: the depth MIP sampling offset
    uint4 quality;       // x: slices; y: steps per side; zw: the half-resolution images' size
    uint4 temporal;      // x: the noise's phase, the View's TAA jitter phase, 0 without TAA; y: the blur's reach in
                         // texels on each side; z: 1 while the history of what each texel showed is kept (gtaoSeen);
                         // w: 1 when it holds the last Frame of this View and area
    uint4 fresh;         // for a texel whose surface was just uncovered: y its slices, fading to the rest's by x Frames; z: how
                         // many texels may take all of them at once, in 64ths (counted); w: unused
    float4 turn;         // the last camera's z axis in this camera's axes, and how far this camera lies along it from the last
};

[[vk::binding(0, 0)]] Sampler2D<float> depthTarget;                       // reversed-Z, 0 at infinity; nearest
[[vk::binding(1, 0)]] [format("r32f")] RWTexture2D<float> depthOut[4];    // view depth in metres, a mip each
[[vk::binding(2, 0)]] Sampler2D<float> depthMips;                         // the same, every mip; nearest, clamped
[[vk::binding(3, 0)]] [format("r32ui")] RWTexture2D<uint> working;        // the main pass's packed result
[[vk::binding(4, 0)]] [format("r32ui")] RWTexture2D<uint> result;         // the denoised result the shading reads
[[vk::binding(5, 0)]] [format("rg16ui")] Texture2D<uint2> normals;         // the pre-pass's normal target (ThinGBuffer): R16G16_UINT

[[vk::binding(6, 0)]] Texture2D<float2> motionTarget;                     // the pre-pass's motion (ThinGBuffer)
[[vk::binding(7, 0)]] Texture2D<float4> lastSeen;                         // the last Frame's seen
[[vk::binding(8, 0)]] [format("rgba16f")] RWTexture2D<float4> seen;        // what a texel shows: its motion, its view
                                                                          // depth, and seenPacked

[[vk::binding(9, 0)]] [format("r32ui")] RWTexture2D<uint> counted;         // one texel: how much of this View is new, in
                                                                          // 64ths of a texel
[[vk::binding(10, 0)]] [format("rg8ui")] Texture2D<uint2> materials;      // the pre-pass's material target (ThinGBuffer)

static const float Pi = 3.14159265358979;
static const float HalfPi = 1.57079632679490;
static const uint DepthMips = 4;

// The view depth sky and the far ground clamp to: far past any effect radius.
static const float FarDepth = 1.0e6;

// XeGTAO's constants: a sample closer than this many pixels to the centre is pushed out to it; below it in screen
// radius there is nothing to sample.
static const float PixelTooCloseThreshold = 1.3;

// How far a neighbour's depth may differ in the denoiser, as a share of the centre's.
static const float DenoiseDepthShare = 0.03;

// What a texel showed in the last Frame is another surface if its depth lies farther than this share from where this
// one was, and it moved otherwise by this many pixels or more. Either alone is no sign: the jitter swaps a twig and what
// is behind it though nothing moved (TemporalAa.CalmMotion), and a limb that gathers speed changes its motion.
static const float SameDepthShare = 0.003;
static const float CalmMotion = 0.1;

// Half precision's largest: nothing drew there.
static const float FarSeen = 65504.0;

// The most Frames counted: a half float holds their sum with a fraction's 64ths.
static const float MostSeen = 15.0;

// Where something moves past a surface, its occlusion changes, and what TAA has of it is void too though it showed all along
// (Mattausch et al. 2010). So many points within so many metres look for it, and it counts by how far it went in a Frame against
// how far away it is: StirredGain times that less StirredCalm, so slow things and parallax count for nothing.
static const uint StirredTaps = 8;
static const float StirredRadius = 0.3;
static const float StirredGain = 4.0;
static const float StirredCalm = 0.1;

// The material byte's bit of what sways in the wind (shading.slang).
static const uint SwaysBit = 1u << 5;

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

// How new a surface is that showed for so many Frames before this one: 1 for the first half of fresh.x, then less each Frame.
float newness(float frames)
{
    return temporal.z != 0 ? saturate((float(fresh.x) - frames) / max(0.5 * float(fresh.x), 1.0)) : 0.0;
}

// What seen keeps of a texel: for how many Frames its surface showed before this one, and how much its occlusion changes.
float seenPacked(float frames, float stirred)
{
    return min(frames, MostSeen) + (min(stirred, 1.0) * (60.0 / 64.0));
}

float strengthOf(float kept)
{
    return max(newness(floor(kept)), saturate(frac(kept) * (64.0 / 60.0)));
}

// How much something that moves past changes the occlusion of a surface: see StirredGain. p is its point in view axes.
float stirredAt(int2 texel, int2 pixel, float3 p, float2 motion)
{
    float z = -p.z;
    float pixelsPerMetre = 0.5 * projection.y * float(full.w) / z;
    float reach = StirredRadius * pixelsPerMetre;
    if (reach < 2.0)
    {
        return 0.0;
    }

    float noiseIndex = float(hilbertIndex(uint(texel.x) & 63u, uint(texel.y) & 63u) + (288u * (temporal.x & 63u)));
    float turned = frac(0.5 + (noiseIndex * 0.75487766624669276005));
    float along = frac(0.5 + (noiseIndex * 0.5698402909980532659114));
    float most = 0.0;
    for (uint i = 0; i < StirredTaps; i++)
    {
        // Spread by the golden angle.
        float angle = (turned * 2.0 * Pi) + (float(i) * 2.39996323);
        float away = reach * ((float(i) + along) / float(StirredTaps));
        int2 at = pixel + int2(round(float2(cos(angle), sin(angle)) * away));
        if (any(at < full.xy) || any(at >= full.xy + full.zw))
        {
            continue;
        }

        float nearer = z - viewDepthOf(depthTarget.Load(int3(at, 0)));
        if (nearer > SameDepthShare * z && nearer < params.x)
        {
            float2 apart = (motionTarget.Load(int3(at, 0)) - motion) * float2(full.zw);
            float metres = max(length(float2(away / pixelsPerMetre, nearer)), 0.01);
            most = max(most, length(apart) / (pixelsPerMetre * metres));
        }
    }

    return saturate((StirredGain * most) - StirredCalm);
}

groupshared uint groupNew;

// How new a texel is to TAA. First, for how many Frames before this one its surface has shown, by the pre-pass's motion: 0 where something has just
// moved off it, where it has turned into view and where it came in over the View's edge. TAA has no history of its
// occlusion there to average, or one of something else, so gtaoMain takes more slices for it (fresh). The motion is
// the screen's, so what stands still is uncovered too where the camera passes something nearer. Second, how much something changes its occlusion (stirredAt). What sways in the wind
// counts as seen long ago: nobody sees grain on a blade of grass, and a meadow would take all there is to share.
float strengthAt(int2 place)
{
    int2 texel = area.xy + place;
    int2 pixel = clamp(texel * 2, full.xy, full.xy + full.zw - 1);
    float raw = depthTarget.Load(int3(pixel, 0));
    if (raw <= 0.0 || temporal.w == 0)
    {
        // The sky has no occlusion, and a View that starts anew takes the full preset everywhere (AmbientOcclusion).
        seen[texel] = float4(0.0, 0.0, raw > 0.0 ? min(viewDepthOf(raw), FarSeen) : FarSeen, MostSeen);
        return 0.0;
    }

    float z = viewDepthOf(raw);
    float2 motion = motionTarget.Load(int3(pixel, 0));
    float2 ndc = ((((float2(pixel - full.xy) + 0.5) / float2(full.zw)) * 2.0) - 1.0);
    float3 p = float3(ndc.x / projection.x, -ndc.y / projection.y, -1.0) * z;
    if ((materials.Load(int3(pixel, 0)).y & SwaysBit) != 0)
    {
        seen[texel] = float4(motion, min(z, FarSeen), MostSeen);
        return 0.0;
    }

    float before = -(dot(turn.xyz, p) + turn.w);
    float2 at = float2(place) + (motion * float2(full.zw) * 0.5);
    float frames = 0.0;
    if (all(at > -0.5) && all(at < float2(area.zw) - 0.5))
    {
        float2 base = floor(at);
        float2 f = at - base;
        float most = 0.0;
        for (uint i = 0; i < 4; i++)
        {
            float w = ((i & 1u) != 0 ? f.x : 1.0 - f.x) * ((i >> 1) != 0 ? f.y : 1.0 - f.y);
            if (w <= most)
            {
                continue;
            }

            int2 t = clamp(int2(base) + int2(int(i & 1u), int(i >> 1)), int2(0), area.zw - 1);
            float4 had = lastSeen.Load(int3(area.xy + t, 0));
            float2 apart = (motion - had.xy) * float2(full.zw);
            if (had.z >= FarSeen || abs(had.z - before) <= SameDepthShare * before || dot(apart, apart) < CalmMotion * CalmMotion)
            {
                most = w;
                frames = floor(had.w) + 1.0;
            }
        }
    }

    float kept = seenPacked(frames, stirredAt(texel, pixel, p, motion));
    seen[texel] = float4(motion, min(z, FarSeen), kept);
    return strengthOf(kept);
}

[shader("compute")]
[numthreads(8, 8, 1)]
void gtaoSeen(uint3 id : SV_DispatchThreadID, uint thread : SV_GroupIndex)
{
    if (thread == 0)
    {
        groupNew = 0;
    }

    GroupMemoryBarrierWithGroupSync();
    float strength = 0.0;
    if (all(int2(id.xy) < area.zw))
    {
        strength = strengthAt(int2(id.xy));
    }

    InterlockedAdd(groupNew, uint(round(64.0 * strength)));
    GroupMemoryBarrierWithGroupSync();
    if (thread == 0 && groupNew > 0)
    {
        InterlockedAdd(counted[uint2(0, 0)], groupNew);
    }
}

// How new a texel is to TAA (gtaoSeen), 0 for all without it.
float newnessAt(int2 texel)
{
    return temporal.z != 0 ? strengthOf(seen[texel].w) : 0.0;
}

// The share of the additional slices that each new texel takes: all of them while few are new. In a fast turn or a walk
// through grass much of the View is, so they share what fresh.z texels would take, and the pass never costs more than that.
float shared()
{
    return min(1.0, float(fresh.z) / max(float(counted[uint2(0, 0)]), 1.0));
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
        // Mip 0, which the receivers match their depth against, only over the View's own area: the group grid
        // reaches up to 7 texels past it, over a View drawn earlier.
        depthOut[0][texel] = z;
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

// The pre-pass's normal at a half-resolution texel, from the pixel its depth mip 0 took (the top-left of its 2 x 2), in
// XeGTAO's axes: shading.slang's octahedral pair, each half a unorm16. Where the target holds no surface, as at a
// multisampled edge whose sample 0 saw only sky while the depth resolved to a surface's, it faces the camera.
float3 normalAt(int2 texel, float3 viewVec)
{
    int2 pixel = clamp(texel * 2, full.xy, full.xy + full.zw - 1);
    uint2 packed = normals.Load(int3(pixel, 0));
    if (all(packed == 0))
    {
        return viewVec;
    }

    float2 e = (float2(packed) * (2.0 / 65535.0)) - 1.0;
    float3 n = float3(e, 1.0 - abs(e.x) - abs(e.y));
    if (n.z < 0.0)
    {
        n.xy = (1.0 - abs(n.yx)) * float2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
    }

    n = normalize(n);
    return float3(n.x, n.y, -n.z);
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
    float3 normal = normalAt(texel, viewVec);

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
        // XeGTAO_SpatioTemporalNoise: each phase moves the Hilbert index by 288 along the R2 sequence.
        float noiseIndex = float(hilbertIndex(uint(texel.x) & 63u, uint(texel.y) & 63u) + (288u * (temporal.x & 63u)));
        float noiseSlice = frac(0.5 + (noiseIndex * 0.75487766624669276005));
        float noiseSample = frac(0.5 + (noiseIndex * 0.5698402909980532659114));
        uint slices = quality.x;
        float isNew = newnessAt(texel);
        if (isNew > 0.0)
        {
            // Rounded down, so the share holds.
            slices += uint((float(fresh.y) - float(quality.x)) * isNew * shared());
        }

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

// A small depth-aware blur in place of XeGTAO's denoiser: the 5 x 5 texels around without TAA, 3 x 3 under it, whose
// history does the rest, each counted only while its depth is the centre's surface, bent normals averaged and
// renormalised. A new surface gets no other blur: it would look unlike what it turns into.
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
    if (all(id.xy == 0) && temporal.z != 0)
    {
        // gtaoMain is done with the count: the next View starts at 0.
        counted[uint2(0, 0)] = 0;
    }

    int radius = int(temporal.y);
    for (int y = -radius; y <= radius; y++)
    {
        for (int x = -radius; x <= radius; x++)
        {
            int2 t = clamp(texel + int2(x, y), area.xy, area.xy + area.zw - 1);
            float w = saturate(1.0 - (abs(depthAt(t) - z) / (DenoiseDepthShare * z)));
            float4 o = unpackOcclusion(working[t]);
            sum += w * float4((o.xyz * 2.0) - 1.0, o.w);
            weights += w;
        }
    }

    float4 o = sum / max(weights, 1e-4);
    result[texel] = packOcclusion(normalize(o.xyz + float3(0.0, 0.0, 1e-6)), o.w);
}
