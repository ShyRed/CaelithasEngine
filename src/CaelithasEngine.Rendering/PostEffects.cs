using Brutal.Numerics;
using CaelithasEngine.Rendering.Output;

namespace CaelithasEngine.Rendering;

/// <summary>What a Shading Preset does to the Scene Target before and in the tonemap: bloom, the sun's glare, local exposure, night vision and the tone curve.</summary>
/// <remarks>
/// <para>
/// The renderer runs them in this order (docs/design/hdr-output.md, "Post passes"): after the <c>exposure</c> pass has
/// metered the scene, the <c>glare</c> pass adds a point-spread function around the sun, the <c>bloom</c> pass blurs
/// the scene down a mip chain, and the final pass mixes the bloom in, applies local exposure and night vision, then
/// tonemaps. Each has a player setting in <see cref="RenderingSettings"/> that turns it off.
/// </para>
/// <para>
/// <see cref="Photoreal"/> keeps energy, apart from the Karis average on the chain's first level, which dims a lone hot
/// pixel so it cannot flicker: the bloom is mixed as <c>scene · (1 − s) + bloom · s</c> with no threshold, so only light
/// far above the rest shows a glow. <see cref="Anime"/> blooms only what passes a threshold, and adds it.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// renderer.PostEffects = PostEffects.Anime;
/// renderer.PostEffects = PostEffects.Photoreal with { LocalExposureHighlights = 0.8f };   // tame a sunlit canopy
/// </code>
/// </example>
public sealed record PostEffects
{
    /// <summary>The physically based effects: energy-kept bloom at 0.04, the sun's glare, no local exposure, full night vision.</summary>
    public static PostEffects Photoreal { get; } = new();

    /// <summary>The Anime Shading Preset's effects: bloom past paper white with a 0.5 knee at 0.15, no glare, colour kept at night, the Anime tone curve.</summary>
    public static PostEffects Anime { get; } = new() { BloomStrength = 0.15f, BloomThreshold = 1f, GlareStrength = 0f, NightVision = 0f, HoldColorStops = 16f, Tonemapper = Tonemapper.Anime };

    /// <summary>No post-processing: the scene goes to the tonemap as drawn.</summary>
    public static PostEffects None { get; } = new() { BloomStrength = 0f, GlareStrength = 0f, NightVision = 0f };

    /// <summary>How much of the image is bloom, from 0 (none) to 1: 0.04 by default.</summary>
    public float BloomStrength { get; init; } = 0.04f;

    /// <summary>The brightest channel, in Scene Target units (1.0 = paper white), below which nothing blooms; 0 (the default) for none.</summary>
    /// <remarks>Without a threshold the bloom replaces part of the scene, so energy is kept; with one it is added.</remarks>
    public float BloomThreshold { get; init; }

    /// <summary>How softly bloom starts below <see cref="BloomThreshold"/>, in the same units: 0.5 by default.</summary>
    public float BloomKnee { get; init; } = 0.5f;

    /// <summary>A colour the bloom is multiplied by: white by default.</summary>
    public float3 BloomTint { get; init; } = new(1f, 1f, 1f);

    /// <summary>The share of the sun's light its glare spreads around it, from 0 (none) to 1: 0.05 by default.</summary>
    public float GlareStrength { get; init; } = 0.05f;

    /// <summary>Local exposure's contrast where the scene's base is brighter than Middle Grey: below 1 darkens bright areas. 1 by default.</summary>
    public float LocalExposureHighlights { get; init; } = 1f;

    /// <summary>Local exposure's contrast where the base is darker than Middle Grey: below 1 lifts dark areas. 1 by default.</summary>
    public float LocalExposureShadows { get; init; } = 1f;

    /// <summary>Local exposure's scale of detail against the base: above 1 sharpens local contrast. 1 by default.</summary>
    public float LocalExposureDetail { get; init; } = 1f;

    /// <summary>How far colour fades into scotopic blue in the dark, from 0 (never) to 1 (as an eye does): 1 by default.</summary>
    public float NightVision { get; init; } = 1f;

    /// <summary>From how many stops over Middle Grey what a <see cref="LocalLight"/> lights and what glows by itself hold their colour: 1.5 by default. 16 is as good as never.</summary>
    /// <remarks>
    /// A fire far off in a dark night is bright beyond what the tone curve shows in colour: without this the ground beside
    /// it turns white. Past the start each stop counts a quarter, so it stays orange and near is still brighter than far.
    /// A flame and a <see cref="Materials.Material.Emissive"/> are held alike. What the sun or the moon lights stays as it is.
    /// </remarks>
    public float HoldColorStops { get; init; } = 1.5f;

    /// <summary>How well warm light, such as a torch's, keeps its colour in the dark: 3 by default, which keeps a torch's ground orange; 1 is what the published fit of the eye's rods gives, where it turns a pale pink; 0 lets every colour fade alike.</summary>
    /// <remarks>
    /// The power on <c>OutputColor.RodResponse</c>. 3 is a matter of taste, chosen from pictures; 1 is measured (Larson,
    /// Rushmeier and Piatko 1997). Light no warmer than the moon's fades alike whatever it is,
    /// and light under some 0.001 cd/m², such as a night's horizon, keeps no more than at 1: too dim for the eye's cones.
    /// </remarks>
    public float WarmLightAtNight { get; init; } = 3f;

    /// <summary>The curve from scene light to the display: <see cref="Tonemapper.AgX"/> by default.</summary>
    /// <remarks>A player's <see cref="RenderingSettings.Tonemapper"/>, when set, wins over it.</remarks>
    public Tonemapper Tonemapper { get; init; } = Tonemapper.AgX;

    /// <summary>Whether local exposure changes anything: a contrast or the detail is not 1.</summary>
    /// <remarks>Only then does the renderer build the bilateral grid; turning it on or off compiles the graph again.</remarks>
    public bool HasLocalExposure => LocalExposureHighlights != 1f || LocalExposureShadows != 1f || LocalExposureDetail != 1f;

    /// <summary>Throws if a value is out of range.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The tonemapper is not a named one, a strength is outside [0, 1], the threshold or knee is negative, a tint channel is negative, or a contrast or the detail is outside (0, 4].</exception>
    public void Validate()
    {
        if ((uint)Tonemapper > (uint)Tonemapper.Anime)
        {
            throw new ArgumentOutOfRangeException(nameof(Tonemapper), Tonemapper, $"{nameof(Tonemapper)} is one of the named curves, such as AgX.");
        }

        Check(BloomStrength, 0f, 1f, nameof(BloomStrength), "a share from 0 to 1, such as 0.04");
        Check(GlareStrength, 0f, 1f, nameof(GlareStrength), "a share from 0 to 1, such as 0.05");
        Check(HoldColorStops, -8f, 16f, nameof(HoldColorStops), "stops over Middle Grey from -8 to 16, such as 1.5");
        Check(WarmLightAtNight, 0f, 8f, nameof(WarmLightAtNight), "a power from 0 to 8, such as 1");
        Check(NightVision, 0f, 1f, nameof(NightVision), "a share from 0 to 1, such as 1");
        Check(BloomThreshold, 0f, 65504f, nameof(BloomThreshold), "0 for none, or a Scene Target value such as 1");
        Check(BloomKnee, 0f, 65504f, nameof(BloomKnee), "a Scene Target value of 0 or more, such as 0.5");
        Check(BloomTint.X, 0f, 65504f, nameof(BloomTint), "a colour with no negative channel");
        Check(BloomTint.Y, 0f, 65504f, nameof(BloomTint), "a colour with no negative channel");
        Check(BloomTint.Z, 0f, 65504f, nameof(BloomTint), "a colour with no negative channel");
        foreach (var (value, name) in (ReadOnlySpan<(float, string)>)[
            (LocalExposureHighlights, nameof(LocalExposureHighlights)), (LocalExposureShadows, nameof(LocalExposureShadows)), (LocalExposureDetail, nameof(LocalExposureDetail))])
        {
            if (!(value > 0f && value <= 4f))
            {
                throw new ArgumentOutOfRangeException(name, value, $"{name} is a factor above 0 and at most 4, such as 1 for none.");
            }
        }
    }

    private static void Check(float value, float min, float max, string name, string what)
    {
        if (!(value >= min && value <= max))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} is {what}.");
        }
    }
}
