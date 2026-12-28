// The light grid (CaelithasEngine.Rendering.Lights.LocalLights): per View, which of its lights reach each cell, a bit for
// each light. A cell is a tile of the View and a slice of its depth; the test is the light's sphere against the box around
// the cell, so a cell may name a light that just misses it and never misses one that reaches it.

#include "local-light.slang"

[[vk::push_constant]] cbuffer Grid
{
    float4 projection;   // x, y: the View's projection scales
    uint first;          // its first cell and its first light in the buffers
    uint firstLight;
    uint count;
    uint unused;
};

[[vk::binding(0, 0)]] StructuredBuffer<LocalLight> lights;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint2> cells;

[shader("compute")]
[numthreads(64, 1, 1)]
void lightGrid(uint3 id : SV_DispatchThreadID)
{
    uint index = id.x;
    if (index >= CellsPerView)
    {
        return;
    }

    uint3 c = uint3(index % GridCells.x, (index / GridCells.x) % GridCells.y, index / (GridCells.x * GridCells.y));
    float2 low = ((float2(c.xy) / float2(GridCells.xy)) * 2.0) - 1.0;
    float2 high = ((float2(c.xy + 1) / float2(GridCells.xy)) * 2.0) - 1.0;

    // The first slice starts at the eye and the last has no end: what lies past the grid reads it.
    float near = c.z == 0 ? 0.0 : gridDepth(float(c.z));
    float far = c.z + 1 == GridCells.z ? 10.0 * GridFar : gridDepth(float(c.z) + 1.0);
    float2 a = float2(low.x, -high.y) / projection.xy;
    float2 b = float2(high.x, -low.y) / projection.xy;
    float3 from = float3(min(a * near, a * far), -far);
    float3 to = float3(max(b * near, b * far), -near);
    uint2 mask = uint2(0, 0);
    for (uint i = 0; i < count; i++)
    {
        LocalLight light = lights[firstLight + i];
        float3 away = light.place.xyz - clamp(light.place.xyz, from, to);
        if (dot(away, away) * light.place.w < 1.0)
        {
            mask[i >> 5] |= 1u << (i & 31u);
        }
    }

    cells[first + index] = mask;
}
