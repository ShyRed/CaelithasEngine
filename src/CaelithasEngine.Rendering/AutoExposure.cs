namespace CaelithasEngine.Rendering;

/// <summary>How <see cref="Renderer.Exposure"/> follows the scene: metered from a luminance histogram, adapted over time, clamped per scene.</summary>
/// <remarks>
/// <para>
/// Each Frame the <c>exposure</c> pass counts the Scene Target's pixels by log2 luminance. Two Frames later, when the
/// frame slot's fence has signalled, the meter takes the mean of log luminance between <see cref="LowPercentile"/> and
/// <see cref="HighPercentile"/>, so a sun disc or a black corner does not move it, and asks for the EV100 that puts that
/// mean at Middle Grey (0.18), less <see cref="Compensation"/>, within <see cref="MinEv100"/> to <see cref="MaxEv100"/>.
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
/// </code>
/// </example>
public sealed record AutoExposure
{
    /// <summary>The darkest exposure, as the most light it lets in: keeps nights dark. -6 by default, darker than a full moon's -3.</summary>
    public double MinEv100 { get; init; } = -6;

    /// <summary>The brightest exposure: 17 by default, a stop past full sun on snow.</summary>
    public double MaxEv100 { get; init; } = 17;

    /// <summary>Stops brighter than metered: +1 lets in twice the light. 0 by default.</summary>
    public double Compensation { get; init; }

    /// <summary>How fast the exposure follows a brighter scene, in EV per second: 3 by default.</summary>
    public double LightAdaptationSpeed { get; init; } = 3;

    /// <summary>How fast the exposure follows a darker scene, in EV per second: 1 by default, slower, as an eye adapts to dark.</summary>
    public double DarkAdaptationSpeed { get; init; } = 1;

    /// <summary>The darkest share of pixels the meter ignores, from 0 to 1: 0.6 by default, so the meter exposes for the bright 40%, the sky and the lit ground, not the shadows.</summary>
    public double LowPercentile { get; init; } = 0.6;

    /// <summary>The share of pixels below the brightest the meter ignores: 0.95 by default, so the brightest 5% (a sun, a lamp) don't count.</summary>
    public double HighPercentile { get; init; } = 0.95;

    /// <summary>Throws if a value is out of range.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is not finite, the clamp is reversed, a speed is not positive, or the percentiles are not 0 ≤ low &lt; high ≤ 1.</exception>
    public void Validate()
    {
        if (!double.IsFinite(MinEv100) || !double.IsFinite(MaxEv100) || MinEv100 > MaxEv100)
        {
            throw new ArgumentOutOfRangeException(nameof(MinEv100), MinEv100, $"The clamp needs finite EV100s with MinEv100 ≤ MaxEv100; MaxEv100 is {MaxEv100}.");
        }

        if (!double.IsFinite(Compensation))
        {
            throw new ArgumentOutOfRangeException(nameof(Compensation), Compensation, "Compensation is a finite number of stops, such as 0.");
        }

        if (!(LightAdaptationSpeed > 0) || !(DarkAdaptationSpeed > 0) || !double.IsFinite(LightAdaptationSpeed) || !double.IsFinite(DarkAdaptationSpeed))
        {
            throw new ArgumentOutOfRangeException(
                nameof(LightAdaptationSpeed), LightAdaptationSpeed, $"Adaptation speeds are positive EV per second, such as 3 and 1; DarkAdaptationSpeed is {DarkAdaptationSpeed}. For a fixed exposure, set Renderer.AutoExposure to null.");
        }

        if (!(LowPercentile >= 0) || !(HighPercentile <= 1) || !(LowPercentile < HighPercentile))
        {
            throw new ArgumentOutOfRangeException(
                nameof(LowPercentile), LowPercentile, $"The percentiles are shares of pixels with 0 ≤ LowPercentile < HighPercentile ≤ 1, such as 0.6 and 0.95; HighPercentile is {HighPercentile}.");
        }
    }
}
