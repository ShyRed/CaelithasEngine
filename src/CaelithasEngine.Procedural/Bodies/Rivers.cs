using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How a body's rivers look beside their course and their water, which come from its ground and its rain.</summary>
/// <example>
/// <code>
/// var earth = new Rivers();                         // they swell and narrow as on Earth
/// var canals = new Rivers { Unevenness = 0 };       // one width from spring to mouth, with even banks
/// var wild = new Rivers { Unevenness = 2 };
/// </code>
/// </example>
public readonly record struct Rivers : IRecipe
{
    /// <summary>Creates the default, rivers as on Earth; change it with <c>with</c>.</summary>
    public Rivers()
    {
    }

    /// <summary>How much their width changes along the way and their banks stray, 0 to 3: at 1 by a fifth of the width in the middle, as on Earth, more on some
    /// stretches and less on others. Where a river is wide it is shallow, so it has fords. 0 for even banks.</summary>
    public double Unevenness { get; init; } = 1;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer) => writer.Write(Unevenness);

    internal Rivers Nearest(string name) => this with { Unevenness = BodyRecipe.Within(name, nameof(Unevenness), Unevenness, 0, 3) };
}
