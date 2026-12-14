// The Hi-Z pyramid (CaelithasEngine.Rendering.Views.ViewPass): one dispatch per level reduces the level before it, or
// the View's area of the depth target, 2 x 2 to 1. Reversed Z puts the farthest depth at the smallest value, so each
// texel keeps the MIN. Each level is its parent halved and rounded up; the second row and column are clamped to the
// parent's last, so a texel never reads past the View's area and odd sizes lose nothing. HiZ.Build is the CPU mirror.
// docs/research/two-pass-hi-z.md gives the reasons.

[[vk::binding(0, 0)]] Texture2D<float> parent;
[[vk::binding(1, 0)]] [format("r32f")] RWTexture2D<float> level;

[[vk::push_constant]] cbuffer Reduce
{
    int2 offset;     // the parent's first texel: the View's corner in the depth target, or 0
    int2 parentSize;
    int2 size;
};

[shader("compute")]
[numthreads(8, 8, 1)]
void reduce(uint3 id : SV_DispatchThreadID)
{
    int2 texel = int2(id.xy);
    if (texel.x >= size.x || texel.y >= size.y)
    {
        return;
    }

    int2 p = texel * 2;
    int2 q = min(p + 1, parentSize - 1);
    float farthest = min(
        min(parent.Load(int3(offset + p, 0)), parent.Load(int3(offset.x + q.x, offset.y + p.y, 0))),
        min(parent.Load(int3(offset.x + p.x, offset.y + q.y, 0)), parent.Load(int3(offset + q, 0))));
    level[texel] = farthest;
}
