// The sun's glare (CaelithasEngine.Rendering.Post.GlarePass): per View, visibleMain counts 16 depth taps over the sun's
// disc and eases the View's visible fraction towards them, then one quad adds the glare's point-spread function
// (CaelithasEngine.Procedural.Glare.GlareGenerator, density per steradian) around the sun, times its pre-exposed
// illuminance, the strength and the eased fraction. Reversed-Z: depth 0 is the sky.

[[vk::push_constant]] cbuffer Push
{
    float4 area;       // the View's pixels: (left, top, right, bottom)
    float2 centre;     // the sun on screen: in pixels for visibleMain, in NDC for the quad
    float2 extent;     // the disc's radius in pixels for visibleMain, the quad's half size in NDC for the draw
    float4 colour;     // rgb: illuminance times strength, pre-exposed; a: visibleMain's easing, 1 to jump
    uint view;
    uint unused0;
    float* sunThrough; // per View, the clouds' transmittance towards the sun (AtmospherePass.SunThroughAddress)
};

[[vk::binding(0, 0)]] Sampler2D<float> depthTarget;    // nearest
[[vk::binding(1, 0)]] RWStructuredBuffer<float> visible;   // per View, eased
[[vk::binding(2, 0)]] Sampler2D<float4> psf;               // linear, clamped to the edge
[[vk::binding(3, 0)]] StructuredBuffer<float> visibleRead; // the same buffer, read-only for the vertex stage

groupshared uint seen;

// Largest pre-exposed value the glare adds: what FP16's 65,504 leaves above the sky's 32,768 cap, so the blend onto a
// capped sun disc stays finite (32,768 more would round 65,536 to infinity).
static const float Largest = 65504.0 - 32768.0;

[shader("compute")]
[numthreads(16, 1, 1)]
void visibleMain(uint index : SV_GroupIndex)
{
    if (index == 0)
    {
        seen = 0;
    }

    GroupMemoryBarrierWithGroupSync();

    // A 4 x 4 grid over the disc's square, clamped into the View.
    float2 at = float2(float(index % 4), float(index / 4)) + 0.5;
    float2 pixel = clamp(centre + ((at / 2.0) - 1.0) * extent, area.xy, area.zw - 1.0);
    if (depthTarget.Load(int3(int2(pixel), 0)) == 0.0)
    {
        InterlockedAdd(seen, 1);
    }

    GroupMemoryBarrierWithGroupSync();
    if (index == 0)
    {
        float fraction = (float(seen) / 16.0) * saturate(sunThrough[view]);
        visible[view] = lerp(visible[view], fraction, saturate(colour.a));
    }
}

struct VertexOut
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    float3 colour : COLOR0;
};

[shader("vertex")]
VertexOut glareVertex(uint id : SV_VertexID)
{
    // Two triangles: corners 0 1 2, 2 1 3.
    uint corner = id == 3 ? 2 : (id == 4 ? 1 : (id == 5 ? 3 : id));
    float2 uv = float2(float(corner & 1), float(corner >> 1));
    VertexOut output;
    output.position = float4(centre + (uv * 2.0 - 1.0) * extent, 0.0, 1.0);
    output.uv = uv;
    output.colour = colour.rgb * visibleRead[view];
    return output;
}

[shader("fragment")]
float4 glareFragment(VertexOut input) : SV_Target
{
    float3 light = input.colour * psf.SampleLevel(input.uv, 0.0).rgb;
    return float4(min(light, float3(Largest)), 0.0);
}
