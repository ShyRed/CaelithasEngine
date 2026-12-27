using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.UI.Bodies;

/// <summary>A planet that can be picked in the <see cref="BodyScreen"/>: a game's example, or what the player made of one.</summary>
/// <param name="Name">What the player reads.</param>
/// <param name="Recipe">What it is made from, its Seed included.</param>
/// <example>
/// <code>
/// var islands = new BodyChoice("Thousand Islands", BodyRecipe.Temperate with { Seed = Seed.From(11), OceanShare = 0.88 });
/// </code>
/// </example>
public sealed record BodyChoice(string Name, BodyRecipe Recipe)
{
    /// <summary>One line on what is special about it; empty for what its <see cref="BodyRecipe.Check"/> says.</summary>
    public string About { get; init; } = "";

    /// <summary>What the game wants to keep with it, such as where to land. A planet the player makes from it has it too.</summary>
    public object? Tag { get; init; }

    /// <summary>The engine's starting points as they are, each with the Seed 1.</summary>
    public static IReadOnlyList<BodyChoice> StartingPoints { get; } =
    [
        new("Temperate world", BodyRecipe.Temperate with { Seed = Seed.From(1) }),
        new("Desert world", BodyRecipe.Desert with { Seed = Seed.From(1) }),
        new("Ocean world", BodyRecipe.Ocean with { Seed = Seed.From(1) }),
        new("Frozen world", BodyRecipe.Frozen with { Seed = Seed.From(1) }),
        new("Rocky world", BodyRecipe.Rocky with { Seed = Seed.From(1) }),
    ];
}
