// The Hi-Z pyramid (CaelithasEngine.Rendering.Views.ViewPass): one dispatch per level reduces the level before it, or
// the View's area of the depth target, 2 x 2 to 1. Reversed Z puts the farthest depth at the smallest value, so each
// texel keeps the MIN. Each level is its parent halved and rounded up; the second row and column are clamped to the
// parent's last, so a texel never reads past the View's area and odd sizes lose nothing. HiZ.Build is the CPU mirror.
// docs/research/two-pass-hi-z.md gives the reasons. Under MSAA the first level reduces the Views' multisampled depth
// instead, every sample of the 2 x 2 pixels, so the pyramid stays conservative whatever the depth target resolved to.

[[vk::binding(0, 0)]] Texture2D<float> parent;
[[vk::binding(1, 0)]] [format("r32f")] RWTexture2D<float> level;
[[vk::binding(2, 0)]] Texture2DMS<float> samples;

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

// The farthest of a pixel's samples.
float farthestSample(int2 pixel, uint count)
{
    float farthest = samples.Load(pixel, 0);
    for (uint i = 1; i < count; i++)
    {
        farthest = min(farthest, samples.Load(pixel, int(i)));
    }

    return farthest;
}

[shader("compute")]
[numthreads(8, 8, 1)]
void reduceSamples(uint3 id : SV_DispatchThreadID)
{
    int2 texel = int2(id.xy);
    if (texel.x >= size.x || texel.y >= size.y)
    {
        return;
    }

    uint width;
    uint height;
    uint count;
    samples.GetDimensions(width, height, count);
    int2 p = texel * 2;
    int2 q = min(p + 1, parentSize - 1);
    level[texel] = min(
        min(farthestSample(offset + p, count), farthestSample(int2(offset.x + q.x, offset.y + p.y), count)),
        min(farthestSample(int2(offset.x + p.x, offset.y + q.y), count), farthestSample(offset + q, count)));
}
