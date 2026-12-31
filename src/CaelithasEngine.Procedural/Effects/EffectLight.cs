using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Effects;

/// <summary>A light an Effect gives, as a local light at its place. An Effect of many flames names one for all of them.</summary>
/// <param name="Candela">How bright it is: 1 for a candle, 3 to 10 for a torch, some hundreds for a large fire.</param>
/// <param name="Reach">The distance its light ends at, in metres.</param>
/// <example>
/// <code>
/// Lights = [new(Candela: 150, Reach: 40) { Kelvin = 1_850, Height = 0.25f, Flicker = Flicker.Fire(0.5) }]
/// </code>
/// </example>
[VisualOutput]
public sealed record EffectLight(float Candela, float Reach)
{
    /// <summary>The temperature of what glows, in kelvin: 1,850, a wood fire, by default.</summary>
    public float Kelvin { get; init; } = 1_850;

    /// <summary>How far it stands above the Effect's place, in metres.</summary>
    public float Height { get; init; }

    /// <summary>The radius of what glows, in metres: 0.05 by default. Nearer than this its light grows no stronger.</summary>
    public float SourceRadius { get; init; } = 0.05f;

    /// <summary>Half the angle about the Effect's up that it shines in, in radians, 0 to 1.57: 0, all around, by default. What lies flat, such as coals, shines upwards alone, and less the lower: it fades from the middle to that angle.</summary>
    public float Cone { get; init; }

    /// <summary>Whether it may cast shadows: true by default.</summary>
    public bool CastsShadows { get; init; } = true;

    /// <summary>How it wavers: not at all by default. Flames of the Effect waver with it.</summary>
    public Flicker Flicker { get; init; }

    /// <summary>Throws if a value is out of its range.</summary>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public void Validate()
    {
        if (!(Candela >= 0 && Reach > 0 && SourceRadius > 0 && Kelvin is >= 1_000 and <= 40_000 && Cone is >= 0 and <= 1.57f) || !float.IsFinite(Candela + Reach + SourceRadius + Height))
        {
            throw new ArgumentException($"An effect's light needs a Candela of 0 or more, a Reach and a SourceRadius above 0, 1,000 to 40,000 Kelvin, a Cone of 0 to 1.57 and a finite Height, not {this}.");
        }
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Candela);
        writer.Write(Reach);
        writer.Write(Kelvin);
        writer.Write(Height);
        writer.Write(SourceRadius);
        writer.Write(Cone);
        writer.Write(CastsShadows);
        writer.Write(Flicker.Rate);
        writer.Write(Flicker.Depth);
        writer.Write(Flicker.Shift);
    }
}
