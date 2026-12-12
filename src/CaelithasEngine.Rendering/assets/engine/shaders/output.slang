// The final pass: tonemaps the scene, composites the UI at paper white and encodes for the swapchain.
// Same maths, in the same order, as CaelithasEngine.Rendering.Output.OutputColor, which documents the units and sources.
// AgX: Godot 4's structure (MIT, Copyright (c) 2014-present Godot Engine contributors); matrices from three.js (MIT,
// Copyright (c) 2010-2025 three.js authors); curve after Allen Pestaluky's description (MIT, Copyright (c) 2025 Allen
// Pestaluky, https://allenwp.com/blog/2025/05/29/allenwp-tonemapping-curve/). Credits: docs/research/hdr-ui-and-agx.md.

[[vk::push_constant]] cbuffer Output
{
    uint encoding;        // OutputEncoding: 0 sRGB curve, 1 sRGB by format, 2 PQ, 3 scRGB
    uint tonemapper;      // Tonemapper: 0 AgX, 1 clip
    uint hasUi;           // 1 when a pass wrote the UI target
    float headroom;       // peak / paper white, at least 1
    float paperWhiteNits;
    uint hasPattern;      // 1 to draw the calibration pattern over everything
    float outerNits;      // the pattern's levels, absolute nits
    float innerNits;
    float4 outer;         // its blocks as (left, top, right, bottom) in uv
    float4 inner;
};

[[vk::binding(0, 0)]] Sampler2D scene;   // linear Rec. 709, 1.0 = paper white
[[vk::binding(1, 0)]] Sampler2D ui;      // sRGB-encoded, premultiplied alpha

static const float3x3 Rec709To2020 = float3x3(
    0.6274039, 0.3292830, 0.0433131,
    0.0690973, 0.9195404, 0.0113623,
    0.0163914, 0.0880133, 0.8955953);

static const float3x3 Rec2020To709 = float3x3(
    1.6604910, -0.5876411, -0.0728499,
    -0.1245505, 1.1328999, -0.0083494,
    -0.0181508, -0.1005789, 1.1187297);

static const float3x3 AgXInset = float3x3(
    0.856627153315983, 0.0951212405381588, 0.0482516061458583,
    0.137318972929847, 0.761241990602591, 0.101439036467562,
    0.11189821299995, 0.0767994186031903, 0.811302368396859);

static const float3x3 AgXOutset = float3x3(
    1.1271005818144368, -0.11060664309660323, -0.016493938717834573,
    -0.1413297634984383, 1.157823702216272, -0.016493938717834257,
    -0.14132976349843826, -0.11060664309660294, 1.2519364065950405);

static const float Contrast = 1.25;
static const float MiddleGrey = 0.18;
static const float WhitePerHeadroom = 16.29;

float agxCurve(float x, float peak)
{
    x = max(x, 0.0);
    float a = (1.0 / MiddleGrey - 1.0) * pow(MiddleGrey, Contrast);
    if (x < MiddleGrey)
    {
        float p = pow(x, Contrast);
        return p / (p + a);
    }

    float top = peak - MiddleGrey;
    float white = WhitePerHeadroom * peak - MiddleGrey;
    float x0c = pow(MiddleGrey, Contrast);
    float slope = Contrast * pow(MiddleGrey, Contrast - 1.0) * a / ((x0c + a) * (x0c + a));
    float w = white * white / top * slope;
    float u = x - MiddleGrey;
    float y = slope * u * (1.0 + u / w) / (1.0 + slope * u / top) + MiddleGrey;
    return min(y, peak);
}

float3 tonemap(float3 light, float peak)
{
    float3 x = max(light, float3(0.0));
    if (tonemapper == 1)
    {
        return min(x, float3(peak));
    }

    float3 inset = mul(AgXInset, mul(Rec709To2020, x));
    float3 curved = float3(agxCurve(inset.x, peak), agxCurve(inset.y, peak), agxCurve(inset.z, peak));
    return mul(Rec2020To709, mul(AgXOutset, curved));
}

float srgbEncode(float linear)
{
    float l = clamp(linear, 0.0, 1.0);
    return l <= 0.0031308 ? 12.92 * l : 1.055 * pow(l, 1.0 / 2.4) - 0.055;
}

float srgbDecode(float encoded)
{
    float e = clamp(encoded, 0.0, 1.0);
    return e <= 0.04045 ? e / 12.92 : pow((e + 0.055) / 1.055, 2.4);
}

float pqEncode(float nits)
{
    const float m1 = 2610.0 / 16384.0;
    const float m2 = 2523.0 / 4096.0 * 128.0;
    const float c1 = 3424.0 / 4096.0;
    const float c2 = 2413.0 / 4096.0 * 32.0;
    const float c3 = 2392.0 / 4096.0 * 32.0;
    float p = pow(clamp(nits / 10000.0, 0.0, 1.0), m1);
    return pow((c1 + c2 * p) / (1.0 + c3 * p), m2);
}

struct VertexOut
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
};

// One triangle that covers the screen.
[shader("vertex")]
VertexOut vertexMain(uint id : SV_VertexID)
{
    float2 uv = float2(float((id << 1) & 2), float(id & 2));
    VertexOut output;
    output.position = float4(uv * 2.0 - 1.0, 0.0, 1.0);
    output.uv = uv;
    return output;
}

[shader("fragment")]
float4 fragmentMain(VertexOut input) : SV_Target
{
    float peak = max(headroom, 1.0);
    float3 display = tonemap(scene.SampleLevel(input.uv, 0.0).rgb, peak);
    if (hasUi != 0)
    {
        float4 layer = ui.SampleLevel(input.uv, 0.0);
        if (layer.a > 0.0)
        {
            float3 straight = layer.rgb / layer.a;
            float3 linear = float3(srgbDecode(straight.r), srgbDecode(straight.g), srgbDecode(straight.b));
            display = display * (1.0 - layer.a) + linear * layer.a;
        }
    }

    // The calibration pattern: absolute nits outside the tonemapper, over the scene and the UI (OutputColor.EncodeNits).
    if (hasPattern != 0)
    {
        float2 p = input.uv;
        float paper = max(paperWhiteNits, 1.0);
        if (all(p >= outer.xy) && all(p < outer.zw))
        {
            display = float3(max(outerNits, 0.0) / paper);
        }

        if (all(p >= inner.xy) && all(p < inner.zw))
        {
            display = float3(max(innerNits, 0.0) / paper);
        }
    }

    if (encoding == 2)
    {
        float3 nits = mul(Rec709To2020, display) * paperWhiteNits;
        return float4(pqEncode(nits.r), pqEncode(nits.g), pqEncode(nits.b), 1.0);
    }

    if (encoding == 3)
    {
        return float4(display * (paperWhiteNits / 80.0), 1.0);
    }

    if (encoding == 1)
    {
        return float4(clamp(display, 0.0, 1.0), 1.0);
    }

    return float4(srgbEncode(display.r), srgbEncode(display.g), srgbEncode(display.b), 1.0);
}
