using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How a body's rivers look beside their course and their water, which come from its ground and its rain.</summary>
/// <example>
/// <code>
/// var earth = new Rivers();                         // they swell and narrow as on Earth
/// var canals = new Rivers { Unevenness = 0, Arms = 0 };  // one bed and one width from spring to mouth
/// var wild = new Rivers { Unevenness = 2, Arms = 3 };
/// var gravel = new Rivers { GrainSize = 20 };        // only steep and strong rivers split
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

    /// <summary>How readily large rivers split into two arms with an island between, 0 to 3: at 1 where their flow, the land's slope and
    /// <see cref="GrainSize"/> ask for it, as on Earth. 0 for never.</summary>
    public double Arms { get; init; } = 1;

    /// <summary>What they carry along their bed, by the size of its grains in millimetres, 0.05 to 200: sand of 0.3 unless set. The coarser it is the
    /// stronger a river has to be to split.</summary>
    public double GrainSize { get; init; } = 0.3;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Unevenness);
        writer.Write(Arms);
        writer.Write(GrainSize);
    }

    internal Rivers Nearest(string name) => this with
    {
        Unevenness = BodyRecipe.Within(name, nameof(Unevenness), Unevenness, 0, 3),
        Arms = BodyRecipe.Within(name, nameof(Arms), Arms, 0, 3),
        GrainSize = BodyRecipe.Within(name, nameof(GrainSize), GrainSize, 0.05, 200),
    };
}
