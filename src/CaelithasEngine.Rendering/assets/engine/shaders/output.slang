// The final pass: mixes in the bloom, applies local exposure and night vision, tonemaps the scene, composites the UI at
// paper white and encodes for the swapchain. Same maths, in the same order, as CaelithasEngine.Rendering.Post.BloomChain.Mix
// and CaelithasEngine.Rendering.Output.OutputColor, which document the units and sources.
// AgX: Godot 4's structure (MIT, Copyright (c) 2014-present Godot Engine contributors); matrices from three.js (MIT,
// Copyright (c) 2010-2025 three.js authors); curve after Allen Pestaluky's description (MIT, Copyright (c) 2025 Allen
// Pestaluky, https://allenwp.com/blog/2025/05/29/allenwp-tonemapping-curve/). Credits: docs/research/hdr-ui-and-agx.md.

[[vk::push_constant]] cbuffer Output
{
    uint encoding;        // OutputEncoding: 0 sRGB curve, 1 sRGB by format, 2 PQ, 3 scRGB
    uint tonemapper;      // Tonemapper: 0 AgX, 1 clip, 2 Anime
    uint hasUi;           // 1 when a pass wrote the UI target
    float headroom;       // peak / paper white, at least 1
    float paperWhiteNits;
    uint hasPattern;      // 1 to draw the calibration pattern over everything
    float outerNits;      // the pattern's levels, absolute nits
    float innerNits;
    float4 outer;         // its blocks as (left, top, right, bottom) in uv
    float4 inner;
    float exposureScale;  // Scene Target units per cd/m², for night vision
    float nightVision;    // 0 to 1
    float bloomKeep;      // what the scene keeps of itself: 1 - strength, or 1 with a threshold
    uint hasBloom;        // 1 when the bloom pass wrote the Bloom Target
    float3 bloomTint;     // the tint times the strength
    float lightVeil;      // what local lights scatter inside the eye, in cd/m², for night vision
    float4 localExposure; // highlights' and shadows' contrast, detail; w 1 when the Grid Atlas was drawn
    float4 night;         // x: the power on the rods' answer to a colour (PostEffects.WarmLightAtNight); y: where local
                          // light began to hold its colour (hold-color.slang), 0 without one; zw unused
};

[[vk::binding(0, 0)]] Sampler2D scene;   // linear Rec. 709, 1.0 = paper white
[[vk::binding(1, 0)]] Sampler2D ui;      // sRGB-encoded, premultiplied alpha
[[vk::binding(2, 0)]] Sampler2D bloom;   // the Bloom Target: half size, linear
[[vk::binding(3, 0)]] Sampler2D grid;    // local exposure's Grid Atlas: (sum, weight) pairs, linear

// Local exposure's grid (local-exposure.slang).
static const float GridY = 32.0;
static const float GridBins = 64.0;
static const float GridMinLog2 = -14.0;
static const float GridMaxLog2 = 6.0;

// Night vision's tint: chromaticity (0.3, 0.3), Durand and Dorsey's scotopic white, in Rec. 709 at luminance 1.
static const float3 NightTint = float3(1.039, 0.962, 1.261);
static const float3 Luma = float3(0.2126, 0.7152, 0.0722);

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

// The Anime curve (OutputColor.AnimeCurve): no bend below the shoulder, PBR Neutral's shoulder on the brightest
// channel above it with hue and saturation kept, then saturation x 1.1 on every colour (greys pass unchanged) and a
// per-channel clamp to the peak, which can shift a saturated colour's hue there.
static const float AnimeShoulder = 0.8;
static const float AnimeSaturation = 1.1;

float3 animeCurve(float3 x, float peak)
{
    float start = AnimeShoulder * peak;
    float brightest = max(x.r, max(x.g, x.b));
    float3 c = x;
    if (brightest > start)
    {
        float bent = peak - ((peak - start) * (peak - start) / (brightest + peak - (2.0 * start)));
        c = x * (bent / brightest);
    }

    float luma = dot(c, Luma);
    return clamp(float3(luma) + ((c - float3(luma)) * AnimeSaturation), float3(0.0), float3(peak));
}

float3 tonemap(float3 light, float peak)
{
    float3 x = max(light, float3(0.0));
    if (tonemapper == 1)
    {
        return min(x, float3(peak));
    }

    if (tonemapper == 2)
    {
        return animeCurve(x, peak);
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

float mesopicWeight(float luminance)
{
    return saturate(0.3334 * log10(max(luminance, 1e-30)) + 0.767);
}

// How strongly the rods answer a colour, against moonlight of the same luminance, 0 to 1: Larson, Rushmeier and Piatko
// 1997's scotopic luminance over the photopic one, over moonlight's 1.85. Rods hardly see red, so firelight gets 0.4.
float rodResponse(float3 c)
{
    float x = dot(c, float3(0.4124, 0.3576, 0.1805));
    float yz = dot(c, float3(0.2319, 0.8344, 1.0227));
    return saturate(((1.33 * (1.0 + (yz / max(x, 1e-12)))) - 1.68) / 1.85);
}

// The eye's cones see next to nothing under some 0.001 cd/m²: from ConesFrom on, in cd/m², warm light keeps more colour than
// the published fit gives it, fully from ConesFull on. Without it the night's horizon glowed red like an endless sunset.
static const float ConesFrom = 0.0005;
static const float ConesFull = 0.003;

float3 applyNightVision(float3 c)
{
    float luminance = max(dot(c, Luma), 0.0);
    float adapted = max(max(MiddleGrey, luminance) / max(exposureScale, 1e-30), lightVeil);
    float response = rodResponse(c);

    // What a fire lights was drawn darker to hold its colour. The eye goes by what it was: warm light past that start is
    // taken back to about its own brightness, the warmer the more, so the moon and the stars stay as they are.
    if (night.y > 0.0)
    {
        float over = luminance / night.y;
        adapted = max(adapted, luminance * lerp(pow(1.0 + (over * over), 1.5), 1.0, response) / max(exposureScale, 1e-30));
    }

    float cones = mesopicWeight(adapted);
    float seen = saturate(log2(max(luminance / max(exposureScale, 1e-30), 1e-30) / ConesFrom) / log2(ConesFull / ConesFrom));
    float answer = (1.0 - cones) * pow(response, lerp(min(night.x, 1.0), night.x, seen));
    float rods = nightVision * (answer / max(answer + cones, 1e-6));
    float3 night = NightTint * (luminance / dot(NightTint, Luma));
    return c + (night - c) * rods;
}

// The (sum, weight) pair of a slab of the Grid Atlas at uv, bilinear within the slab.
float2 slab(float2 uv, float z)
{
    float2 size;
    grid.GetDimensions(size.x, size.y);
    float y = clamp(uv.y * GridY, 0.5, GridY - 0.5) + z * GridY;
    return grid.SampleLevel(float2(uv.x, y / size.y), 0.0).rg;
}

float3 applyLocalExposure(float3 c, float2 uv)
{
    float l = log2(max(dot(c, Luma), 1e-20));
    float z = clamp((l - GridMinLog2) / (GridMaxLog2 - GridMinLog2) * GridBins - 0.5, 0.0, GridBins - 1.0);
    float z0 = floor(z);
    float2 b = lerp(slab(uv, z0), slab(uv, min(z0 + 1.0, GridBins - 1.0)), z - z0);
    float2 g = slab(uv, GridBins);
    float bilateral = b.y > 1e-4 ? GridMinLog2 + b.x / b.y : l;
    float gaussian = g.y > 1e-4 ? GridMinLog2 + g.x / g.y : l;
    float base = lerp(gaussian, bilateral, 0.4);
    float middle = log2(MiddleGrey);
    float contrast = base > middle ? localExposure.x : localExposure.y;
    return c * exp2((contrast - 1.0) * (base - middle) + (localExposure.z - 1.0) * (l - base));
}

// The bloom at uv: a 3 x 3 tent of the Bloom Target, one of its texels apart, as BloomChain's last tent.
float3 bloomAt(float2 uv)
{
    float2 size;
    bloom.GetDimensions(size.x, size.y);
    float2 texel = 1.0 / size;
    float3 sum = float3(0.0);
    for (int j = -1; j <= 1; j++)
    {
        for (int i = -1; i <= 1; i++)
        {
            sum += bloom.SampleLevel(uv + float2(i, j) * texel, 0.0).rgb * (float((2 - abs(i)) * (2 - abs(j))) / 16.0);
        }
    }

    return sum;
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
    float3 light = scene.SampleLevel(input.uv, 0.0).rgb;
    if (hasBloom != 0)
    {
        light = light * bloomKeep + bloomAt(input.uv) * bloomTint.rgb;
    }

    if (localExposure.w > 0.0)
    {
        light = applyLocalExposure(light, input.uv);
    }

    if (nightVision > 0.0)
    {
        light = applyNightVision(light);
    }

    float3 display = tonemap(light, peak);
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
