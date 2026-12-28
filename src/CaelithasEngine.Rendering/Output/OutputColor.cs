using Brutal.Numerics;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Output;

/// <summary>How the final pass maps scene light into the display's range.</summary>
public enum Tonemapper
{
    /// <summary>AgX, adapted to the display's peak: grey stays grey, highlights roll off to the peak and desaturate.</summary>
    AgX,

    /// <summary>No curve: scene light is shown as it is and clipped at the peak. For checking the encode, not for games.</summary>
    Clip,

    /// <summary>The Anime Shading Preset's curve: no bend up to 0.8 of the peak, a shoulder on the brightest channel above that keeps hue and saturation, then saturation × 1.1 on every colour; only greys come out as they went in.</summary>
    Anime,
}

/// <summary>What the final pass needs to encode a Frame: the swapchain's encoding, paper white, peak and tonemapper.</summary>
/// <param name="Encoding">What the swapchain expects.</param>
/// <param name="PaperWhiteNits">The brightness of SDR white and of the UI, in nits.</param>
/// <param name="PeakNits">The display's peak, in nits; ignored in SDR.</param>
/// <param name="Tonemapper">The curve from scene light to display light.</param>
public readonly record struct OutputSettings(OutputEncoding Encoding, float PaperWhiteNits, float PeakNits, Tonemapper Tonemapper = Tonemapper.AgX)
{
    /// <summary>How far above paper white the display reaches: peak / paper white in HDR, at least 1; 1 in SDR.</summary>
    public float Headroom => Encoding is OutputEncoding.Pq or OutputEncoding.ScRgb
        ? MathF.Max(1f, PeakNits / MathF.Max(PaperWhiteNits, 1f))
        : 1f;
}

/// <summary>The final pass's colour maths on the CPU: the tonemapper, the UI composite and each encoding.</summary>
/// <remarks>
/// <para>
/// The shader <c>engine/shaders/output.slang</c> does the same in the same order, and tests compare the two. Units: the
/// scene target holds linear Rec. 709 light where 1.0 is paper white and 0.18 is middle grey. The tonemapper maps it into
/// [0, <see cref="OutputSettings.Headroom"/>], still in paper-white units. The UI, sRGB-encoded with premultiplied
/// alpha, composites over that in linear light at 1.0, so it is never tonemapped and its white is paper white. Then
/// one encode: the sRGB curve for SDR, nits / 80 for scRGB, or Rec. 2020 nits through PQ for HDR10.
/// </para>
/// <para>
/// AgX here is the Godot 4 structure: Rec. 709 to Rec. 2020, Sobotka's inset matrix, a per-channel curve, the clip at
/// the headroom and the outset matrix, back to Rec. 709. The matrices are three.js's (MIT). The curve is Allen
/// Pestaluky's (published under MIT, 2025): a toe <c>x^c / (x^c + a)</c> that keeps 0.18 at 0.18, joined at 0.18
/// to a shoulder that reaches the headroom at 16.29 × headroom, so the midtones are the same at every peak. Written
/// from the published description; Blender's code (GPL) was not used. MIT notices: Copyright (c) 2025 Allen Pestaluky;
/// Copyright (c) 2010-2025 three.js authors; Copyright (c) 2014-present Godot Engine contributors.
/// </para>
/// </remarks>
public static class OutputColor
{
    /// <summary>The curve's contrast: the power of its toe.</summary>
    public const float Contrast = 1.25f;

    /// <summary>Middle grey, where toe and shoulder meet and which the curve leaves unchanged.</summary>
    public const float MiddleGrey = 0.18f;

    /// <summary>The scene value that reaches the peak, per unit of headroom: Blender's AgX white, 2^4.026.</summary>
    public const float WhitePerHeadroom = 16.29f;

    /// <summary>Where the Anime curve's shoulder starts, as a share of the peak.</summary>
    public const float AnimeShoulder = 0.8f;

    /// <summary>The Anime curve's saturation after the shoulder.</summary>
    public const float AnimeSaturation = 1.1f;

    // Row-major 3x3 matrices. Rec. 709 to Rec. 2020 and back from ITU-R BT.2087; AgX inset and outset from three.js.
    internal static ReadOnlySpan<float> Rec709To2020 =>
    [
        0.6274039f, 0.3292830f, 0.0433131f,
        0.0690973f, 0.9195404f, 0.0113623f,
        0.0163914f, 0.0880133f, 0.8955953f,
    ];

    private static ReadOnlySpan<float> Rec2020To709 =>
    [
        1.6604910f, -0.5876411f, -0.0728499f,
        -0.1245505f, 1.1328999f, -0.0083494f,
        -0.0181508f, -0.1005789f, 1.1187297f,
    ];

    private static ReadOnlySpan<float> AgXInset =>
    [
        0.856627153315983f, 0.0951212405381588f, 0.0482516061458583f,
        0.137318972929847f, 0.761241990602591f, 0.101439036467562f,
        0.11189821299995f, 0.0767994186031903f, 0.811302368396859f,
    ];

    private static ReadOnlySpan<float> AgXOutset =>
    [
        1.1271005818144368f, -0.11060664309660323f, -0.016493938717834573f,
        -0.1413297634984383f, 1.157823702216272f, -0.016493938717834257f,
        -0.14132976349843826f, -0.11060664309660294f, 1.2519364065950405f,
    ];

    /// <summary>The AgX curve for one channel: 0.18 stays 0.18, and 16.29 × <paramref name="headroom"/> reaches the headroom.</summary>
    /// <param name="x">A channel of scene light, in paper-white units; negative counts as 0.</param>
    /// <param name="headroom">Peak / paper white, at least 1.</param>
    public static float AgXCurve(float x, float headroom)
    {
        x = MathF.Max(x, 0f);
        const float c = Contrast;
        const float x0 = MiddleGrey;
        var a = (1f / x0 - 1f) * MathF.Pow(x0, c);
        if (x < x0)
        {
            var p = MathF.Pow(x, c);
            return p / (p + a);
        }

        var peak = MathF.Max(headroom, 1f);
        var top = peak - x0;
        var white = (WhitePerHeadroom * peak) - x0;
        var x0c = MathF.Pow(x0, c);
        var slope = c * MathF.Pow(x0, c - 1f) * a / ((x0c + a) * (x0c + a));
        var w = white * white / top * slope;
        var u = x - x0;
        var y = slope * u * (1f + u / w) / (1f + slope * u / top) + x0;
        return MathF.Min(y, peak);
    }

    /// <summary>Maps scene light to display light, both linear Rec. 709 in paper-white units, within [0, headroom].</summary>
    /// <param name="scene">Scene light; negative channels count as 0.</param>
    /// <param name="tonemapper">The curve.</param>
    /// <param name="headroom">Peak / paper white, at least 1.</param>
    public static float3 Tonemap(float3 scene, Tonemapper tonemapper, float headroom)
    {
        headroom = MathF.Max(headroom, 1f);
        var x = new float3(MathF.Max(scene.X, 0f), MathF.Max(scene.Y, 0f), MathF.Max(scene.Z, 0f));
        if (tonemapper == Tonemapper.Clip)
        {
            return new float3(MathF.Min(x.X, headroom), MathF.Min(x.Y, headroom), MathF.Min(x.Z, headroom));
        }

        if (tonemapper == Tonemapper.Anime)
        {
            return AnimeCurve(x, headroom);
        }

        var inset = Multiply(AgXInset, Multiply(Rec709To2020, x));
        var curved = new float3(AgXCurve(inset.X, headroom), AgXCurve(inset.Y, headroom), AgXCurve(inset.Z, headroom));
        return Multiply(Rec2020To709, Multiply(AgXOutset, curved));
    }

    /// <summary>The Anime curve: below <see cref="AnimeShoulder"/> × peak the curve does not bend, so flat colours stay flat; above, the brightest channel bends towards the peak and the others keep their ratio to it. Saturation × <see cref="AnimeSaturation"/> then applies to every colour, so only greys pass unchanged.</summary>
    /// <remarks>
    /// Khronos PBR Neutral's shoulder <c>p' = P − (P − K)² / (p + P − 2K)</c>, with K the shoulder's start and P the peak,
    /// without Neutral's toe or its desaturation, so hue and saturation are kept; continuous in value and slope at K.
    /// Then saturation × <see cref="AnimeSaturation"/> about Rec. 709 luminance, clamped per channel to [0, peak]: a
    /// saturated colour at the peak can clip there and shift its hue slightly (docs/research/shading-presets.md section 2).
    /// </remarks>
    /// <param name="scene">Scene light, non-negative.</param>
    /// <param name="headroom">Peak / paper white, at least 1.</param>
    public static float3 AnimeCurve(float3 scene, float headroom)
    {
        var peak = MathF.Max(headroom, 1f);
        var start = AnimeShoulder * peak;
        var brightest = MathF.Max(scene.X, MathF.Max(scene.Y, scene.Z));
        var c = scene;
        if (brightest > start)
        {
            var bent = peak - ((peak - start) * (peak - start) / (brightest + peak - (2f * start)));
            c = scene * (bent / brightest);
        }

        var luma = Luminance(c);
        c = new float3(luma, luma, luma) + ((c - new float3(luma, luma, luma)) * AnimeSaturation);
        return new float3(Math.Clamp(c.X, 0f, peak), Math.Clamp(c.Y, 0f, peak), Math.Clamp(c.Z, 0f, peak));
    }

    /// <summary>What the final pass writes for one pixel: tonemapped scene, UI composited at paper white, then encoded.</summary>
    /// <param name="scene">The scene target's pixel: linear Rec. 709, 1.0 = paper white.</param>
    /// <param name="ui">The UI target's pixel: sRGB-encoded, premultiplied alpha; transparent black for none.</param>
    /// <param name="settings">The encoding, paper white, peak and tonemapper.</param>
    /// <returns>The swapchain's channels before quantising: sRGB-encoded, linear, scRGB or PQ; alpha 1.</returns>
    public static float4 Encode(float3 scene, float4 ui, in OutputSettings settings)
    {
        var display = Tonemap(scene, settings.Tonemapper, settings.Headroom);
        if (ui.W > 0f)
        {
            var straight = new float3(ui.X / ui.W, ui.Y / ui.W, ui.Z / ui.W);
            var linear = new float3(SrgbDecode(straight.X), SrgbDecode(straight.Y), SrgbDecode(straight.Z));
            display = (display * (1f - ui.W)) + (linear * ui.W);
        }

        return EncodeDisplay(display, settings);
    }

    /// <summary>What the final pass writes for a pixel of a <see cref="CalibrationPattern"/>: grey at <paramref name="nits"/>, encoded without the tonemapper.</summary>
    /// <param name="nits">Absolute luminance; PQ clips at 10,000 and SDR at paper white.</param>
    /// <param name="settings">The encoding and paper white; peak and tonemapper play no part.</param>
    /// <returns>The swapchain's channels before quantising; alpha 1.</returns>
    public static float4 EncodeNits(float nits, in OutputSettings settings)
    {
        var level = MathF.Max(nits, 0f) / MathF.Max(settings.PaperWhiteNits, 1f);
        return EncodeDisplay(new float3(level, level, level), settings);
    }

    // The one encode, from display light in paper-white units.
    private static float4 EncodeDisplay(float3 display, in OutputSettings settings)
    {
        switch (settings.Encoding)
        {
            case OutputEncoding.Pq:
                var nits = Multiply(Rec709To2020, display) * settings.PaperWhiteNits;
                return new float4(PqEncode(nits.X), PqEncode(nits.Y), PqEncode(nits.Z), 1f);
            case OutputEncoding.ScRgb:
                return new float4(display * (settings.PaperWhiteNits / 80f), 1f);
            case OutputEncoding.SrgbByFormat:
                return new float4(Math.Clamp(display.X, 0f, 1f), Math.Clamp(display.Y, 0f, 1f), Math.Clamp(display.Z, 0f, 1f), 1f);
            default:
                return new float4(SrgbEncode(display.X), SrgbEncode(display.Y), SrgbEncode(display.Z), 1f);
        }
    }

    /// <summary>CIE 191's mesopic weight: the cones' share of vision at an adaptation luminance, 0 at 0.005 cd/m² and below, 1 at 5 and above.</summary>
    /// <param name="luminance">The adaptation luminance, in cd/m².</param>
    /// <returns><c>0.3334 log10(L) + 0.767</c>, clamped to [0, 1].</returns>
    public static float MesopicWeight(float luminance) =>
        Math.Clamp((0.3334f * MathF.Log10(MathF.Max(luminance, 1e-30f))) + 0.767f, 0f, 1f);

    /// <summary>What a local light lights, or what glows, with its colour held: past a start each stop counts a quarter, all channels alike.</summary>
    /// <remarks><c>c · (1 + (L / start)²)^−0.375</c>: 0.4 stops off at the start, next to nothing two stops below (<see cref="PostEffects.HoldColorStops"/>).</remarks>
    /// <param name="color">Linear Rec. 709, pre-exposed.</param>
    /// <param name="start">The luminance it starts at, pre-exposed.</param>
    public static float3 HoldColor(float3 color, float start)
    {
        var over = Luminance(color) / start;
        return color * MathF.Pow(1f + (over * over), -0.375f);
    }

    /// <summary>How strongly the eye's rods answer a colour, against moonlight of the same luminance: 0 (not at all) to 1.</summary>
    /// <remarks>
    /// Scotopic over photopic luminance, <c>1.33 (1 + (Y + Z) / X) − 1.68</c> (Larson, Rushmeier and Piatko 1997, eq. 13),
    /// over 1.85, moonlight's at 4,100 K. Rods hardly see red: a fire's light at 1,850 K gets 0.4.
    /// </remarks>
    /// <param name="scene">The colour: linear Rec. 709, at any scale.</param>
    public static float RodResponse(float3 scene)
    {
        var x = (0.4124f * scene.X) + (0.3576f * scene.Y) + (0.1805f * scene.Z);
        var yz = (0.2319f * scene.X) + (0.8344f * scene.Y) + (1.0227f * scene.Z);
        return Math.Clamp(((1.33f * (1f + (yz / MathF.Max(x, 1e-12f)))) - 1.68f) / 1.85f, 0f, 1f);
    }

    /// <summary>Night vision: as the eye's cones give way to its rods, colour fades into a blue tint of the same luminance.</summary>
    /// <remarks>
    /// The rods' share is <c>strength · a / (a + m)</c> with <c>m = MesopicWeight(L)</c> and <c>a = (1 − m) ·
    /// RodResponse</c>, so moonlight loses its colour and firelight as dim keeps most of its own. L is the larger of the adapted luminance
    /// (Middle Grey over <paramref name="exposureScale"/>, which auto exposure's dark adaptation moves) and the pixel's
    /// own, so a lamp in a dark scene keeps its colour and a shadow at noon never turns blue. The pixel moves that far
    /// towards <see cref="NightTint"/> at its own luminance, so luminance is kept for every colour.
    /// </remarks>
    /// <param name="scene">The pixel: linear Rec. 709, pre-exposed.</param>
    /// <param name="exposureScale">The Frame's <see cref="Exposure.Scale"/>: Scene Target units per cd/m².</param>
    /// <param name="strength">The Shading Preset's night vision, 0 (none) to 1.</param>
    /// <param name="lightVeil">What local lights scatter inside the eye, in cd/m²: a torch in the hand keeps the cones awake.</param>
    /// <param name="warmLight"><see cref="PostEffects.WarmLightAtNight"/>: the power on the rods' answer.</param>
    /// <param name="heldFrom">Where local light began to hold its colour (<see cref="HoldColor"/>), pre-exposed; 0 without a local light.</param>
    public static float3 NightVision(float3 scene, float exposureScale, float strength, float lightVeil = 0f, float warmLight = 1f, float heldFrom = 0f)
    {
        var luminance = MathF.Max(Luminance(scene), 0f);
        var adapted = MathF.Max(MathF.Max(MiddleGrey, luminance) / MathF.Max(exposureScale, 1e-30f), lightVeil);
        var response = RodResponse(scene);
        if (heldFrom > 0f)
        {
            // What a fire lights was drawn darker to hold its colour; the eye goes by about what it was.
            var over = luminance / heldFrom;
            adapted = MathF.Max(adapted, luminance * float.Lerp(MathF.Pow(1f + (over * over), 1.5f), 1f, response) / MathF.Max(exposureScale, 1e-30f));
        }

        var cones = MesopicWeight(adapted);
        var own = luminance / MathF.Max(exposureScale, 1e-30f);
        var seen = Math.Clamp(MathF.Log2(MathF.Max(own, 1e-30f) / ConesFrom) / MathF.Log2(ConesFull / ConesFrom), 0f, 1f);
        var answer = (1f - cones) * MathF.Pow(response, float.Lerp(MathF.Min(warmLight, 1f), warmLight, seen));
        var rods = strength * (answer / MathF.Max(answer + cones, 1e-6f));
        var tint = NightTint;
        var night = tint * (luminance / Luminance(tint));
        return scene + ((night - scene) * rods);
    }

    // The luminance, in cd/m², from which warm light keeps more colour than the published fit gives it, and from which it
    // does in full: the eye's cones see next to nothing under some 0.001.
    private const float ConesFrom = 0.0005f;
    private const float ConesFull = 0.003f;

    /// <summary>The colour scotopic vision fades towards, linear Rec. 709: chromaticity (0.3, 0.3), Durand and Dorsey 2000's scotopic white, at luminance 1.</summary>
    public static float3 NightTint => new(1.039f, 0.962f, 1.261f);

    /// <summary>Local exposure's factor on a pixel's RGB, from its log2 luminance and the bilateral grid's log2 base there.</summary>
    /// <remarks>
    /// After Sucker Punch (Patry 2021): the output log luminance is <c>c (B − M) + d (I − B) + M</c>, with I the pixel's,
    /// B the base, M Middle Grey, d <paramref name="detail"/> and c <paramref name="highlights"/> where the base is above
    /// Middle Grey, <paramref name="shadows"/> below. Written as a factor, <c>2^((c − 1)(B − M) + (d − 1)(I − B))</c>, so
    /// contrast 1 and detail 1 are exactly the identity. Applied to RGB alike, so hue is kept.
    /// </remarks>
    public static float LocalExposure(float pixelLog2, float baseLog2, float highlights, float shadows, float detail)
    {
        var middle = MathF.Log2(MiddleGrey);
        var contrast = baseLog2 > middle ? highlights : shadows;
        return MathF.Pow(2f, ((contrast - 1f) * (baseLog2 - middle)) + ((detail - 1f) * (pixelLog2 - baseLog2)));
    }

    /// <summary>A colour's luminance: Rec. 709's Y.</summary>
    internal static float Luminance(float3 c) => (0.2126f * c.X) + (0.7152f * c.Y) + (0.0722f * c.Z);

    /// <summary>The PQ curve (SMPTE ST 2084): absolute luminance in nits, 0 to 10000, to a signal in [0, 1].</summary>
    public static float PqEncode(float nits)
    {
        const float m1 = 2610f / 16384f;
        const float m2 = 2523f / 4096f * 128f;
        const float c1 = 3424f / 4096f;
        const float c2 = 2413f / 4096f * 32f;
        const float c3 = 2392f / 4096f * 32f;
        var p = MathF.Pow(Math.Clamp(nits / 10000f, 0f, 1f), m1);
        return MathF.Pow((c1 + (c2 * p)) / (1f + (c3 * p)), m2);
    }

    /// <summary>The sRGB curve: linear light in [0, 1] to the encoded signal; outside is clamped.</summary>
    public static float SrgbEncode(float linear)
    {
        var l = Math.Clamp(linear, 0f, 1f);
        return l <= 0.0031308f ? 12.92f * l : (1.055f * MathF.Pow(l, 1f / 2.4f)) - 0.055f;
    }

    /// <summary>The inverse sRGB curve: an encoded signal in [0, 1] to linear light.</summary>
    public static float SrgbDecode(float encoded)
    {
        var e = Math.Clamp(encoded, 0f, 1f);
        return e <= 0.04045f ? e / 12.92f : MathF.Pow((e + 0.055f) / 1.055f, 2.4f);
    }

    internal static float3 Multiply(ReadOnlySpan<float> m, float3 v) => new(
        (m[0] * v.X) + (m[1] * v.Y) + (m[2] * v.Z),
        (m[3] * v.X) + (m[4] * v.Y) + (m[5] * v.Z),
        (m[6] * v.X) + (m[7] * v.Y) + (m[8] * v.Z));
}
