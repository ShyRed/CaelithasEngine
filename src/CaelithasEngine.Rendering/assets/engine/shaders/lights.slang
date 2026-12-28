// Local lights at a lit point (docs/design/local-lights.md): included by ambient.slang, so every lit draw adds them the
// same way. The lights and the cells are bound buffers read by an index, never through an address: AMD's compiler has
// worked out addresses wrongly where a shader reads a row through one inside a branch (docs/design/gpu-workarounds.md).

#include "local-light.slang"

[[vk::binding(9, 1)]] StructuredBuffer<uint2> lightCells;
[[vk::binding(10, 1)]] StructuredBuffer<LocalLight> localLights;

// The light of every local light that reaches a camera-relative point p in view axes, through model M.
float3 localLight<M : IShadingModel>(ViewConstants* view, SurfaceData s, float3 p)
{
    // x: how many lights this View has, 0 for none; y: its first cell; z: its first light.
    float4 info = view->localLights;
    float2 scales = view->projection.xy;
    float3 sum = float3(0.0);
    if (info.x > 0.0)
    {
        float depth = max(-p.z, 1e-3);
        float2 at = ((float2(p.x * scales.x, -p.y * scales.y) / depth) * 0.5) + 0.5;
        uint2 tile = uint2(clamp(int2(at * float2(GridCells.xy)), int2(0), int2(GridCells.xy) - 1));
        uint slice = min(uint(gridSlice(depth)), GridCells.z - 1);
        uint2 mask = lightCells[uint(info.y) + tile.x + (GridCells.x * (tile.y + (GridCells.y * slice)))];
        uint first = uint(info.z);
        for (uint word = 0; word < 2; word++)
        {
            uint bits = mask[word];
            while (bits != 0)
            {
                LocalLight light = localLights[first + (32 * word) + firstbitlow(bits)];
                bits &= bits - 1;
                float3 away = light.place.xyz - p;
                float square = dot(away, away);
                float window = saturate(1.0 - (square * light.place.w * square * light.place.w));
                LightSample sample;
                sample.toLight = away * rsqrt(max(square, 1e-8));
                float edge = saturate((-dot(sample.toLight, light.cone.xyz) * light.cone.w) + light.more.x);
                sample.color = light.color.rgb * (window * window * edge * edge / max(square, light.color.w));
                sample.visibility = 1.0;
                sample.strength = 1.0;
                sum += M.local(s, sample);
            }
        }
    }

    return sum;
}
