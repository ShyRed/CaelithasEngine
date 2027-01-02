// Screen-space sun contact shadows (CaelithasEngine.Rendering.Views.ContactShadows), between a View's depth pre-pass
// and its shading, which reads them in the same Frame (ambient.slang's contactAt): from each pixel a short march
// towards the light over this Frame's depth, its start jittered by interleaved gradient noise that steps with the
// View's TAA jitter phase, so TAA's history averages it, as Unreal's default contact shadows do.
// docs/design/contact-shadows.md gives the reasons; ContactShadows.March is this file's maths on the CPU,
// which the tests drive, so a change here changes it there.

// One dispatch per View, over its area at the Scene Target's resolution.
[[vk::push_constant]] cbuffer Contact
{
    float4 projection;   // x, y: the View's projection scales, f / aspect and f; z: its near plane in metres; w: unused
    int4 area;           // its area in pixels: offset xy, size zw
    float4 toLight;      // xyz: unit, towards the light that casts the shadows, in view axes; w: unused
    float4 jitter;       // xy: this Frame's TAA jitter in NDC units, which the depth was drawn with; z: the noise's
                         // phase, the TAA jitter phase while the history follows, else 0; w: steps
};

[[vk::binding(0, 0)]] Sampler2D<float> depthTarget;                       // reversed-Z, 0 at infinity; nearest
[[vk::binding(1, 0)]] [format("rg16ui")] Texture2D<uint2> normals;         // the pre-pass's normal target (ThinGBuffer)
[[vk::binding(2, 0)]] [format("r32f")] RWTexture2D<float> result;          // 1 lit, 0 in full contact shadow
[[vk::binding(3, 0)]] [format("rg8ui")] Texture2D<uint2> materials;        // the pre-pass's material target; y: the byte, bit 7 where the surface is thin

// ContactShadows' numbers: see there.
static const float ReachPixels = 96.0;
static const float Shortest = 0.25;
static const float Longest = 2.5;
static const float ThicknessBase = 0.3;
static const float ThicknessPerMetre = 0.02;
static const float ThicknessSteps = 1.5;
static const float ThinBase = 0.03;
static const float ThinShade = 0.35;
static const uint ThinSurfaceBit = 1u << 7;
static const uint SwaysBit = 1u << 5;
static const float NormalOffset = 1.5;
static const float Bias = 0.001;
static const float FarHit = 0.8;
static const float SolidBase = 0.1;
static const float ReachFade = 0.3;
static const float FadeStart = 35.0;
static const float FadeEnd = 50.0;

// shading.slang's octahedral pair, each half a unorm16, as gtao.slang's normalAt; none where the target holds no
// surface (sample 0 of a multisampled edge that saw sky), which then faces the camera.
float3 normalAt(int2 pixel, float3 toEye)
{
    uint2 packed = normals.Load(int3(pixel, 0));
    if (all(packed == 0))
    {
        return toEye;
    }

    float2 e = (float2(packed) * (2.0 / 65535.0)) - 1.0;
    float3 n = float3(e, 1.0 - abs(e.x) - abs(e.y));
    if (n.z < 0.0)
    {
        n.xy = (1.0 - abs(n.yx)) * float2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
    }

    return normalize(n);
}

// ContactShadows.Noise: interleaved gradient noise of the pixel, moved on by the golden ratio each phase.
float noiseAt(int2 pixel, float phase)
{
    float2 at = float2(pixel) + (5.588238 * phase);
    float ign = frac(52.982918 * frac(dot(at, float2(0.06711056, 0.00583715))));
    return frac(ign + (0.618034 * phase));
}

// ContactShadows.March over the View's area. The depth target is read with Load, so the View's own pixels are the
// only ones a ray reads; a ray leaving the area, or passing the near plane, ends lit, and so does a surface facing
// away from the light, whose foliage transmission keeps its glow.
float march(int2 pixel)
{
    float z = depthTarget.Load(int3(pixel, 0));
    uint steps = uint(jitter.w);
    if (z <= 0.0 || steps == 0)
    {
        return 1.0;
    }

    float near = projection.z;
    float d = near / z;
    if (d >= FadeEnd)
    {
        return 1.0;
    }

    float2 size = float2(area.zw);
    float2 local = float2(pixel - area.xy);
    float2 ndc = (((local + 0.5) / size) * 2.0) - 1.0 - jitter.xy;
    float3 p = float3(ndc.x * d / projection.x, -ndc.y * d / projection.y, -d);
    float footprint = d * 2.0 / (size.y * projection.y);
    float3 toEye = -p / d;
    float3 normal = normalAt(pixel, toEye);
    if (dot(normal, toLight.xyz) <= 0.0)
    {
        return 1.0;
    }

    float facing = max(dot(normal, toEye), 0.25);
    float3 start = p + (normal * (NormalOffset * footprint / facing));
    float noise = noiseAt(pixel, jitter.z);
    float reach = clamp(ReachPixels * footprint, Shortest, Longest);
    float stepDepth = ThicknessSteps * abs(toLight.z) * reach / float(steps);
    float light = 1.0;
    for (uint i = 0; i < steps; i++)
    {
        float t = (float(i) + noise) / float(steps) * reach;
        float3 r = start + (toLight.xyz * t);
        float dr = -r.z;
        if (dr <= near)
        {
            return light;
        }

        int2 s = int2(floor((((float2(r.x * projection.x, -r.y * projection.y) / dr) + jitter.xy) * 0.5 + 0.5) * size));
        if (any(s < 0) || any(s >= area.zw))
        {
            return light;
        }

        float sz = depthTarget.Load(int3(s + area.xy, 0));
        if (sz <= 0.0)
        {
            continue;
        }

        float ds = near / sz;
        float behind = dr - ds;
        float thickness = max(ThicknessBase + (ThicknessPerMetre * ds), stepDepth);
        if (behind > Bias * ds && behind < thickness)
        {
            float occlusion = 1.0 - ((1.0 - FarHit) * float(i) / float(steps));
            float fade = saturate((FadeEnd - d) / (FadeEnd - FadeStart));
            uint hit = materials.Load(int3(s + area.xy, 0)).y;
            if ((hit & ThinSurfaceBit) == 0)
            {
                // In grass the blades that shade a blade or the ground hide behind nearer ones, which stand in for them at their
                // full thickness.
                if (((hit | materials.Load(int3(pixel, 0)).y) & SwaysBit) != 0)
                {
                    return min(light, 1.0 - (occlusion * fade));
                }

                // Elsewhere a thing is surely as thick as SolidBase, and ever less surely more, and the shade fades towards
                // the march's end. The ray goes on: something nearer before it may follow.
                float solid = max(SolidBase, stepDepth);
                float sure = thickness > solid ? 1.0 - saturate((behind - solid) / (thickness - solid)) : 1.0;
                float last = 1.0 - saturate((((float(i) + noise) / float(steps)) - (1.0 - ReachFade)) / ReachFade);
                light = min(light, 1.0 - (occlusion * fade * sure * last));
                continue;
            }

            // A thin thing shades a part of what is close behind it, and the ray goes on: something solid may follow.
            if (behind < max(ThinBase + (ThicknessPerMetre * ds), stepDepth))
            {
                light = min(light, 1.0 - (occlusion * fade * ThinShade));
            }
        }
    }

    return light;
}

[shader("compute")]
[numthreads(8, 8, 1)]
void contactShadows(uint3 id : SV_DispatchThreadID)
{
    if (any(int2(id.xy) >= area.zw))
    {
        return;
    }

    int2 pixel = area.xy + int2(id.xy);
    result[pixel] = march(pixel);
}
