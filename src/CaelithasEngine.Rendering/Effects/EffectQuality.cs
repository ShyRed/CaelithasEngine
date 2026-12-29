namespace CaelithasEngine.Rendering;

/// <summary>
/// How many of an Effect's particles draw and how finely (<see cref="RenderingSettings.Effects"/>): docs/design/effects.md gives the
/// reasons. A lower one leaves particles out of the same picture and makes the rest denser.
/// </summary>
public enum EffectQuality
{
    /// <summary>For an integrated GPU: 40% of the particles, plain puffs, at most one screen of them laid over one another.</summary>
    Low,

    /// <summary>70% of the particles, at most two screens.</summary>
    Medium,

    /// <summary>What the Recipe says, at most four screens.</summary>
    High,

    /// <summary>The same with finer puffs.</summary>
    Ultra,
}
