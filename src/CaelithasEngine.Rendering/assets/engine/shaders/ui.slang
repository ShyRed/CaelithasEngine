// The UI pass: draws UI triangles (Dear ImGui's draw lists) into the UI target. Colours stay sRGB-encoded and blend in
// sRGB space, premultiplied, as stock ImGui backends blend on an sRGB-encoded target; the final pass (output.slang)
// linearises the result and scales it by paper white once. Reasons: docs/research/imgui-backends.md section 7.

[[vk::push_constant]] cbuffer Ui
{
    float2 scale;       // 2 / display size
    float2 translate;   // -1 - display position * scale
    uint texture;       // bindless index into textures
};

// The sampled-image table: one update-after-bind, partially bound array. Index 0 is never bound.
[[vk::binding(0, 0)]] Sampler2D textures[];

struct VertexIn
{
    [[vk::location(0)]] float2 position : POSITION;
    [[vk::location(1)]] float2 uv : TEXCOORD0;
    [[vk::location(2)]] float4 color : COLOR0;     // R8G8B8A8_UNORM: sRGB-encoded, straight alpha
};

struct VertexOut
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    float4 color : COLOR0;
};

[shader("vertex")]
VertexOut vertexMain(VertexIn input)
{
    VertexOut output;
    output.position = float4(input.position * scale + translate, 0.0, 1.0);
    output.uv = input.uv;
    output.color = input.color;
    return output;
}

[shader("fragment")]
float4 fragmentMain(VertexOut input) : SV_Target
{
    float4 color = input.color * textures[texture].Sample(input.uv);
    return float4(color.rgb * color.a, color.a);
}
