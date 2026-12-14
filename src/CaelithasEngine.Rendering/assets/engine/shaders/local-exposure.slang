// Local exposure's bilateral grid (CaelithasEngine.Rendering.Post.LocalExposurePass), after Sucker Punch's (Patry,
// SIGGRAPH 2021 Advances): log2 luminance binned by place and level. gridMain counts one pixel of each 2 x 2 into
// GridX x GridY x Bins cells (a count and a fixed-point sum of log2 luminance above MinLog2); blurMain blurs them with a
// 3 x 3 x 3 tent and writes the Grid Atlas: slab z (rows z * GridY to z * GridY + GridY - 1) holds bin z as
// (sum, weight), and one more slab holds the spatial blur over all bins, the Gaussian layer. Homogeneous pairs, so the
// final pass interpolates before it divides and empty cells weigh nothing. Units: log2 of pre-exposed luminance.

static const uint GridX = 64;
static const uint GridY = 32;
static const uint Bins = 64;
static const float MinLog2 = -14.0;
static const float MaxLog2 = 6.0;
static const float Fixed = 256.0;   // fixed-point steps per stop in the sums

[[vk::push_constant]] cbuffer Push
{
    uint2 size;        // the Scene Target's size in pixels
    float normalise;   // 1 / the pixels a cell counts on average, to keep the atlas's numbers near 1
    uint unused;
};

[[vk::binding(0, 0)]] Sampler2D<float4> sceneTarget;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint> cells;                    // per cell: count, then sum
[[vk::binding(2, 0)]] [format("rgba16f")] RWTexture2D<float4> atlas;   // (sum, weight) in red and green

uint cellOf(uint3 c)
{
    return ((c.z * GridY + c.y) * GridX + c.x) * 2;
}

[shader("compute")]
[numthreads(16, 16, 1)]
void gridMain(uint3 id : SV_DispatchThreadID)
{
    uint2 pixel = id.xy * 2;
    if (any(pixel >= size))
    {
        return;
    }

    float luminance = dot(sceneTarget.Load(int3(int2(pixel), 0)).rgb, float3(0.2126, 0.7152, 0.0722));
    if (!(luminance > 0.0 && luminance <= 65504.0))
    {
        return;
    }

    float level = clamp(log2(luminance), MinLog2, MaxLog2) - MinLog2;
    uint3 cell = uint3(
        min(pixel.x * GridX / size.x, GridX - 1),
        min(pixel.y * GridY / size.y, GridY - 1),
        min(uint(level * (float(Bins) / (MaxLog2 - MinLog2))), Bins - 1));
    uint index = cellOf(cell);
    uint ignored;
    InterlockedAdd(cells[index], 1, ignored);
    InterlockedAdd(cells[index + 1], uint(level * Fixed + 0.5), ignored);
}

float2 cellAt(int3 c)
{
    uint index = cellOf(uint3(clamp(c, int3(0), int3(GridX - 1, GridY - 1, Bins - 1))));
    return float2(float(cells[index + 1]) / Fixed, float(cells[index]));
}

// One thread per cell and bin, plus one slab more for the Gaussian layer.
[shader("compute")]
[numthreads(8, 8, 1)]
void blurMain(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= GridX || id.y >= GridY * (Bins + 1))
    {
        return;
    }

    int z = int(id.y / GridY);
    int3 c = int3(int(id.x), int(id.y % GridY), z);
    float2 sum = float2(0.0);
    if (z < int(Bins))
    {
        for (int k = -1; k <= 1; k++)
        {
            for (int j = -1; j <= 1; j++)
            {
                for (int i = -1; i <= 1; i++)
                {
                    float weight = float((2 - abs(i)) * (2 - abs(j)) * (2 - abs(k)));
                    sum += cellAt(c + int3(i, j, k)) * weight;
                }
            }
        }

        sum /= 64.0;
    }
    else
    {
        // The Gaussian layer: a 5 x 5 tent over every bin.
        for (int j = -2; j <= 2; j++)
        {
            for (int i = -2; i <= 2; i++)
            {
                float weight = float((3 - abs(i)) * (3 - abs(j)));
                for (int b = 0; b < int(Bins); b++)
                {
                    sum += cellAt(int3(c.x + i, c.y + j, b)) * weight;
                }
            }
        }

        sum /= 81.0;
    }

    atlas[id.xy] = float4(sum * normalise, 0.0, 0.0);
}
