using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasKingdoms;

/// <summary>The home's horse: a sturdy chestnut with a light mane, as the maintainer chose it from the stills (2027-01-01), without what makes one differ from the next.</summary>
public static class HomeHorse
{
    /// <summary>How high it is at the withers, in metres.</summary>
    public const float Height = 1.5f;

    /// <summary>Its body, which its rules and its picture share.</summary>
    public static AnimalRecipe Recipe { get; } = AnimalRecipe.From(AnimalPlan.BlackForestHorse, Height, Seed.From(5)) with { Variety = 0, GirthVariety = 0 };
}
