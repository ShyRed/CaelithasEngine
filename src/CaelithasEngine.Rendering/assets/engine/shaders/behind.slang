// What lies behind a View's see-through surfaces, copied before they draw (CaelithasEngine.Rendering.Views.SceneBehind): the light of all that was shaded
// and how far away it is, which water.slang reads at the place a bent ray goes to. A compute pass and not a copy command, as the depth target is no
// source of one and its stencil isn't wanted. docs/design/clear-water.md.

[[vk::push_constant]] cbuffer Copy
{
    int4 area;           // the View's area in pixels: offset xy, size zw
};

[[vk::binding(0, 0)]] Texture2D<float4> scene;
[[vk::binding(1, 0)]] Sampler2D<float> depthTarget;                // reversed-Z, 0 at infinity; nearest
[[vk::binding(2, 0)]] [format("rgba16f")] RWTexture2D<float4> colour;
[[vk::binding(3, 0)]] [format("r32f")] RWTexture2D<float> depth;

[shader("compute")]
[numthreads(8, 8, 1)]
void copyBehind(uint3 id : SV_DispatchThreadID)
{
    if (any(int2(id.xy) >= area.zw))
    {
        return;
    }

    int2 pixel = area.xy + int2(id.xy);
    colour[pixel] = scene.Load(int3(pixel, 0));
    depth[pixel] = depthTarget.Load(int3(pixel, 0));
}
