// What a plug-in upscaler needs of the Views that TAA's own resolve works out for itself
// (CaelithasEngine.Rendering.Views.UpscalerInputs, docs/design/render-scale.md): per View, over its area of the Scene
// Target's pixels,
// - the sky's motion where nothing drew (depth 0), the camera's turn alone, as taa.slang's skyMotion reprojects it, so
//   FSR sees real motion everywhere: the pre-pass leaves 0 there;
// - the reactive mask: how far each pixel trusts this Frame over its history, ReactiveWeight on an Anime hull's line,
//   which has no motion of its own to follow, as taa.slang raises its current weight there, and 0 elsewhere. With FLEETING,
//   for a View that something fleeting shows in, also the Fleeting Mask's share, up to 0.9 as FSR asks.
// Only correctly rounded operations: compiled precise.

[[vk::push_constant]] cbuffer UpscalerInputs
{
    int2 offset;          // the View's area of the Scene Target and the pre-pass's targets: its top left corner
    int2 size;            //   and its size, in pixels
    float4 projection;    // this Frame's projection scales (f / aspect, f), unjittered; zw: unused
    float4 previous;      // the last Frame's projection scales; zw: unused
    float4 turn0;         // rows of the turn from this Frame's view axes into the last Frame's
    float4 turn1;
    float4 turn2;
};

[[vk::binding(0, 0)]] Texture2D<float> depthTarget;      // reversed-Z, 0 where nothing drew
[[vk::binding(1, 0)]] [format("rg8ui")] Texture2D<uint2> materialTarget;   // roughness and the material byte (ThinGBuffer): R8G8_UINT
[[vk::binding(2, 0)]] [format("rg16f")] RWTexture2D<float2> motionTarget; // the pre-pass's motion, unjittered
[[vk::binding(3, 0)]] [format("r8")] RWTexture2D<float> reactiveTarget;
#ifdef FLEETING
[[vk::binding(4, 0)]] Texture2D<float> fleetingMask;     // how much of each pixel is something fleeting (taa.slang)
#endif

// As taa.slang: the most motion the motion target keeps (shading.slang's MotionLargest), and the reactivity of an
// Anime hull's line.
static const float MotionLargest = 64.0;
static const float ReactiveWeight = 0.5;
#ifdef FLEETING
static const float MostReactive = 0.9;
#endif
static const uint SurfaceOutline = 5;

// taa.slang's skyMotion: the reprojection of a pixel where nothing drew, turned by the camera alone, in widths and
// heights of the View, +y down.
float2 skyMotion(float2 ndc)
{
    float3 ray = float3(ndc.x / projection.x, -ndc.y / projection.y, -1.0);
    float3 before = float3(dot(turn0.xyz, ray), dot(turn1.xyz, ray), dot(turn2.xyz, ray));
    if (!(before.z < 0.0))
    {
        return float2(MotionLargest, MotionLargest);
    }

    float2 last = float2(before.x * previous.x, -before.y * previous.y) / -before.z;
    return clamp((last - ndc) * 0.5, float2(-MotionLargest), float2(MotionLargest));
}

[shader("compute")]
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (any(int2(id.xy) >= size))
    {
        return;
    }

    int2 p = offset + int2(id.xy);
    if (depthTarget.Load(int3(p, 0)) == 0.0)
    {
        float2 uv = (float2(id.xy) + 0.5) / float2(size);
        motionTarget[uint2(p)] = skyMotion((uv * 2.0) - 1.0);
    }

    uint material = materialTarget.Load(int3(p, 0)).y;
#ifdef FLEETING
    float line = ((material >> 2) & 7u) == SurfaceOutline ? ReactiveWeight : 0.0;
    reactiveTarget[uint2(p)] = max(line, min(fleetingMask.Load(int3(p, 0)), MostReactive));
#else
    reactiveTarget[uint2(p)] = ((material >> 2) & 7u) == SurfaceOutline ? ReactiveWeight : 0.0;
#endif
}
