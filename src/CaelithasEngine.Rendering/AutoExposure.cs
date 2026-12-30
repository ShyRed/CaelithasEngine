using System.Collections.Immutable;

namespace CaelithasEngine.Rendering;

/// <summary>How <see cref="Renderer.Exposure"/> follows the scene: metered from a luminance histogram, adapted over time, clamped per scene.</summary>
/// <remarks>
/// <para>
/// Each Frame the <c>exposure</c> pass counts the Scene Target's pixels by log2 luminance. Two Frames later, when the
/// frame slot's fence has signalled, the meter takes the mean of log luminance between <see cref="LowPercentile"/> and
/// <see cref="HighPercentile"/>, so a sun disc or a black corner does not move it, with a pixel of sky counting only
/// <see cref="SkyWeight"/>, and asks for the EV100 that puts that mean at Middle Grey (0.18), less
/// <see cref="Compensation"/> and the <see cref="CompensationCurve"/> at the scene's level against the open light,
/// within <see cref="MinEv100"/> to <see cref="MaxEv100"/>.
/// The exposure moves towards it at a steady speed, then exponentially within 1.5 EV, faster towards light than towards
/// dark, as an eye adapts (docs/design/exposure.md).
/// </para>
/// <para>
/// Only light in physical units follows exposure: the Atmosphere, the sun on meshes and terrain, and Sky Objects.
/// Values already in Scene Target units (<see cref="Renderer.ClearColor"/>, <see cref="Views.View.SkyColor"/>, a
/// <see cref="Views.DirectionalLight"/> without an Atmosphere) don't, so metering a scene of them runs to a clamp.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // A dawn: dark enough at night to keep the stars, never brighter than a sunny day.
/// renderer.AutoExposure = new AutoExposure { MinEv100 = -4, MaxEv100 = 15 };
///
/// // A forest in daylight: the exposure holds at open ground's while the scene darkens up to 2 EV below it, so shade stays shade.
/// renderer.AutoExposure = new AutoExposure { CompensationCurve = [new(-2, -2), new(0, 0)] };
/// </code>
/// </example>
public sealed record AutoExposure
{
    /// <summary>For open land under an Atmosphere, from night through sunrise to noon and into a forest: set the clamp for the scene, as in the example.</summary>
    /// <remarks>
    /// The defaults with a <see cref="CompensationCurve"/> and a <see cref="LowSunCurve"/>. Open ground meters at Middle
    /// Grey, in the sun or in a cloud's shadow. By day ground as bright as salt or snow shows up to a stop over it, as a
    /// photographer opens up for snow. A forest's shade stays darker, up to 1.5 stops where the scene is 5 EV under the
    /// open light. At a low sun, when the sky is brighter than the light on the
    /// ground, the exposure goes up to 1.75 stops darker, so the sky's colours hold and only the sun is white.
    /// </remarks>
    /// <example>
    /// <code>
    /// renderer.AutoExposure = AutoExposure.Landscape with { MinEv100 = -4, MaxEv100 = 15 };
    /// </code>
    /// </example>
    public static AutoExposure Landscape { get; } = new()
    {
        CompensationCurve = [new(-5, -1.5), new(-1, 0), new(0.5, 0), new(2, 1)],
        LowSunCurve = [new(-5, -1.5), new(-1, 0), new(0, 0), new(2, -1.75)],
    };

    /// <summary>The darkest exposure, as the most light it lets in: keeps nights dark. -6 by default, darker than a full moon's -3.</summary>
    public double MinEv100 { get; init; } = -6;

    /// <summary>The brightest exposure: 17 by default, a stop past full sun on snow.</summary>
    public double MaxEv100 { get; init; } = 17;

    /// <summary>Stops brighter than metered: +1 lets in twice the light. 0 by default.</summary>
    public double Compensation { get; init; }

    /// <summary>
    /// Stops brighter than metered by how dark the scene is against the open light, after Unreal's exposure compensation
    /// curve: points of <see cref="ExposureCompensation.RelativeEv"/>, in rising order, joined by straight lines and
    /// flat past the ends. Empty by default, which leaves every scene at Middle Grey.
    /// </summary>
    /// <remarks>
    /// A meter puts any scene at Middle Grey, so a forest's shade looks as bright as the open ground outside it. The
    /// open light is what a white surface on open level ground shows under the first View's sky and sun, from its
    /// Atmosphere's sky ambient: a meadow sits near 0 at noon or at dawn alike, a forest a few EV below. A curve with a
    /// slope of 1 below 0 holds the exposure at the open ground's while the scene darkens. Without an Atmosphere there
    /// is no open light, and the curve gives nothing. Its slopes lie within ±1 stop per EV, so a brighter scene never
    /// meters darker and the meter's own small lean with the exposure cannot make it hunt (docs/design/exposure.md).
    /// </remarks>
    public ImmutableArray<ExposureCompensation> CompensationCurve { get; init; } = [];

    /// <summary>The <see cref="CompensationCurve"/> while the sun is low, in the same form: null by default, which keeps that one all day.</summary>
    /// <remarks>
    /// <para>
    /// At a low sun the sky outshines the ground, and a picture of dark land is as far above the open light as one of
    /// salt or snow at noon. Its brightness can't tell the two apart, but the sun's altitude can: up to
    /// <see cref="LowSunAltitude"/> this curve alone counts, from <see cref="HighSunAltitude"/> on the other, and in
    /// between a straight blend of both, so nothing jumps while the sun rises.
    /// </para>
    /// <para>
    /// The sun is the first View's, from where its camera is, as for the open light. So a flight down from orbit changes the
    /// exposure as smoothly as the light, and by night this curve counts. Without an Atmosphere neither curve does.
    /// Bright ground under a sun that never climbs, as snow in a polar winter, stays darker with a curve like
    /// <see cref="Landscape"/>'s: lower the two altitudes there.
    /// </para>
    /// </remarks>
    public ImmutableArray<ExposureCompensation>? LowSunCurve { get; init; }

    /// <summary>The sun's altitude over the horizon, in radians, up to which only <see cref="LowSunCurve"/> counts: 8° by default, some 45 minutes after sunrise at 40° north.</summary>
    public double LowSunAltitude { get; init; } = 8 * Math.PI / 180;

    /// <summary>The sun's altitude over the horizon, in radians, from which only <see cref="CompensationCurve"/> counts: 16° by default.</summary>
    public double HighSunAltitude { get; init; } = 16 * Math.PI / 180;

    /// <summary>How bright a night's part lit by local lights shows, in stops against Middle Grey: -1 by default, so a fire's circle still looks like night.</summary>
    /// <remarks>
    /// Counts only with a <see cref="LocalLight"/> in the scene, an Atmosphere and no more open light than twilight's:
    /// the brightest quarter of the picture then never shows brighter than this, however black the rest is.
    /// </remarks>
    public double LocalLightStops { get; init; } = -1;

    /// <summary>How bright a small part of a night lit by local lights may show, in stops over Middle Grey: 2 by default, so the walls round a fire keep their colour. Lower shows them darker, and the night around them too; <see cref="double.PositiveInfinity"/> lets them run to white.</summary>
    /// <remarks>
    /// <see cref="LocalLightStops"/> takes hold where the light reaches a quarter of the picture. A smaller part counts by its
    /// size, without a threshold: not at all under a 250th of the picture, such as a spark or a lamp far off, and in full from a
    /// sixteenth, such as a room seen through its door. In between the exposure goes down by that share of what would bring the part's
    /// mean here. Counts under the same conditions as <see cref="LocalLightStops"/>.
    /// </remarks>
    public double LocalLightMostStops { get; init; } = 2;

    /// <summary>How fast the exposure follows a brighter scene, in EV per second: 3 by default.</summary>
    public double LightAdaptationSpeed { get; init; } = 3;

    /// <summary>How fast the exposure follows a darker scene, in EV per second: 1 by default, slower, as an eye adapts to dark.</summary>
    public double DarkAdaptationSpeed { get; init; } = 1;

    /// <summary>How fast at most the exposure follows a far darker scene, in EV per second: null by default, which is <see cref="DarkAdaptationSpeed"/>. With 3 the night is back some 4 s after a look into a fire, instead of 8.</summary>
    /// <remarks>
    /// The farther the scene is, the faster it goes, up to this: with 3 and a <see cref="DarkAdaptationSpeed"/> of 1, from 4.5 EV on.
    /// The last 1.5 EV take as long as without it, so a cloud's shadow or a wood by day comes as slowly as before.
    /// </remarks>
    public double? DarkAdaptationTopSpeed { get; init; }

    /// <summary>The darkest share of the picture the meter ignores, from 0 to 1: 0.1 by default. Raise it to expose for the brighter part, such as 0.6 for the bright 40%.</summary>
    /// <remarks>
    /// The middle 80% exposes for the whole picture. 0.6 with a <see cref="HighPercentile"/> of 0.95 and a
    /// <see cref="SkyWeight"/> of 1 exposes for the highlights: land under a bright, cloudy sky then falls 2 to 3 stops
    /// under grey.
    /// </remarks>
    public double LowPercentile { get; init; } = 0.1;

    /// <summary>The share of the picture below the brightest the meter ignores: 0.9 by default, so the brightest 10% (a sun, a lamp, a sunlit cloud's top) don't count.</summary>
    public double HighPercentile { get; init; } = 0.9;

    /// <summary>What a pixel of sky counts against one of a surface, from 0 to 1: 0.1 by default, so a bright sky does not darken the land under it.</summary>
    /// <remarks>
    /// The sky, clouds included, is every pixel no surface covers. 1 counts it as any other pixel, for a scene that is
    /// about the sky; 0 leaves it out, so a picture of nothing but sky keeps the exposure it had. Without a View every
    /// pixel counts alike.
    /// </remarks>
    public double SkyWeight { get; init; } = 0.1;

    /// <summary>Throws if a value is out of range.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is not finite, the clamp is reversed, a compensation curve's points do not rise or its slope passes ±1 stop per EV, the low sun's altitude is not under the high sun's, a speed is not positive, the top speed towards dark is under its speed, the sky's weight is not from 0 to 1, or the percentiles are not 0 ≤ low &lt; high ≤ 1.</exception>
    public void Validate()
    {
        if (!double.IsFinite(MinEv100) || !double.IsFinite(MaxEv100) || MinEv100 > MaxEv100)
        {
            throw new ArgumentOutOfRangeException(nameof(MinEv100), MinEv100, $"The clamp needs finite EV100s with MinEv100 ≤ MaxEv100; MaxEv100 is {MaxEv100}.");
        }

        if (!double.IsFinite(LocalLightStops))
        {
            throw new ArgumentOutOfRangeException(nameof(LocalLightStops), LocalLightStops, "How bright local lights show is in stops against Middle Grey, such as -1.");
        }

        if (!(LocalLightMostStops >= LocalLightStops))
        {
            throw new ArgumentOutOfRangeException(nameof(LocalLightMostStops), LocalLightMostStops, $"A small part lit by local lights may show as bright as a large one or brighter: {LocalLightStops} stops or more, such as 2.");
        }

        if (!double.IsFinite(Compensation))
        {
            throw new ArgumentOutOfRangeException(nameof(Compensation), Compensation, "Compensation is a finite number of stops, such as 0.");
        }

        ValidateCurve(CompensationCurve, nameof(CompensationCurve));
        ValidateCurve(LowSunCurve ?? [], nameof(LowSunCurve));
        if (!double.IsFinite(LowSunAltitude) || !double.IsFinite(HighSunAltitude) || !(LowSunAltitude < HighSunAltitude))
        {
            throw new ArgumentOutOfRangeException(
                nameof(LowSunAltitude), LowSunAltitude, $"The sun's altitudes are finite radians with LowSunAltitude < HighSunAltitude, such as 0.14 and 0.28; HighSunAltitude is {HighSunAltitude}.");
        }

        if (!(LightAdaptationSpeed > 0) || !(DarkAdaptationSpeed > 0) || !double.IsFinite(LightAdaptationSpeed) || !double.IsFinite(DarkAdaptationSpeed))
        {
            throw new ArgumentOutOfRangeException(
                nameof(LightAdaptationSpeed), LightAdaptationSpeed, $"Adaptation speeds are positive EV per second, such as 3 and 1; DarkAdaptationSpeed is {DarkAdaptationSpeed}. For a fixed exposure, set Renderer.AutoExposure to null.");
        }

        if (DarkAdaptationTopSpeed is { } top && !(top >= DarkAdaptationSpeed && double.IsFinite(top)))
        {
            throw new ArgumentOutOfRangeException(
                nameof(DarkAdaptationTopSpeed), top, $"The top speed towards dark is finite and at least DarkAdaptationSpeed, {DarkAdaptationSpeed} EV per second, such as 3; null is that speed.");
        }

        if (!(LowPercentile >= 0) || !(HighPercentile <= 1) || !(LowPercentile < HighPercentile))
        {
            throw new ArgumentOutOfRangeException(
                nameof(LowPercentile), LowPercentile, $"The percentiles are shares of pixels with 0 ≤ LowPercentile < HighPercentile ≤ 1, such as 0.1 and 0.9; HighPercentile is {HighPercentile}.");
        }

        if (!(SkyWeight >= 0) || !(SkyWeight <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(SkyWeight), SkyWeight, "SkyWeight is what a pixel of sky counts against one of a surface, from 0 to 1, such as 0.1.");
        }
    }

    private static void ValidateCurve(ImmutableArray<ExposureCompensation> points, string name)
    {
        var curve = points.IsDefault ? [] : points;
        for (var i = 0; i < curve.Length; i++)
        {
            var point = curve[i];
            if (!double.IsFinite(point.RelativeEv) || !double.IsFinite(point.Stops))
            {
                throw new ArgumentOutOfRangeException(name, point, $"Point {i} needs a finite relative EV and stops.");
            }

            if (i > 0 && !(point.RelativeEv > curve[i - 1].RelativeEv))
            {
                throw new ArgumentOutOfRangeException(name, point, $"A compensation curve's points need rising relative EVs; point {i} follows {curve[i - 1]}.");
            }

            if (i > 0 && Math.Abs(point.Stops - curve[i - 1].Stops) > point.RelativeEv - curve[i - 1].RelativeEv)
            {
                throw new ArgumentOutOfRangeException(name, point, $"A compensation curve's slope lies within ±1 stop per EV, or a brighter scene could meter darker or the exposure hunt; point {i} follows {curve[i - 1]}.");
            }
        }
    }
}

/// <summary>One point of <see cref="AutoExposure.CompensationCurve"/>: at a scene <paramref name="RelativeEv"/> against the open light, <paramref name="Stops"/> brighter than metered.</summary>
/// <param name="RelativeEv">The scene's metered mean against a grey card in the open light, in EV: 0 on open ground, about -3 in a forest's shade.</param>
/// <param name="Stops">Stops brighter than metered there; -2 lets in a quarter of the light.</param>
public readonly record struct ExposureCompensation(double RelativeEv, double Stops);
