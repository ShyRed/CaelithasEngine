namespace CaelithasEngine.Rendering;

/// <summary>A camera exposure, as an EV100: what every Scene pass multiplies physical light by as it writes the Scene Target.</summary>
/// <remarks>
/// <para>
/// The Scene Target is pre-exposed: a luminance of <c>L</c> cd/m² is written as <c>L × Scale</c>, so the final pass
/// applies no exposure and FP16 holds both a noon sky and starlight in range. <see cref="Scale"/> is
/// <c>1 / (1.2 × 2^Ev100)</c>, the saturation-based exposure Frostbite and Filament use: a white diffuse surface in the
/// light that EV100 meters for comes out near 1.0, Paper White (docs/design/hdr-output.md, "Exposure").
/// </para>
/// <para>
/// Values already in Scene Target units, such as <see cref="Renderer.ClearColor"/> and <see cref="Views.View.SkyColor"/>,
/// are not exposed again. Typical values: 15 in full sun, 12 at sunrise, about 9 in deep twilight, -3 under a full moon.
/// </para>
/// </remarks>
/// <param name="Ev100">The exposure value at ISO 100: each step up halves the Scene Target's values.</param>
/// <example>
/// <code>
/// renderer.Exposure = new Exposure(12);   // a sunrise
/// </code>
/// </example>
public readonly record struct Exposure(double Ev100)
{
    /// <summary>The exposure of a sunny day, EV100 15.</summary>
    public static Exposure Daylight => new(15);

    /// <summary>The Scene Target value per cd/m²: <c>1 / (1.2 × 2^Ev100)</c>.</summary>
    public double Scale => 1.0 / (1.2 * Math.Pow(2.0, Ev100));
}
