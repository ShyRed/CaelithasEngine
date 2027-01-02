using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasKingdoms;

/// <summary>The bodies of the home's two horses, which their rules and their pictures share. Both without what makes one differ from the next: they are themselves.</summary>
public static class HomeHorse
{
    /// <summary>The one that waits saddled by the tower: sturdy, as the maintainer chose it from the stills (2027-01-01).</summary>
    public static AnimalRecipe Ridden { get; } = AnimalRecipe.From(AnimalPlan.BlackForestHorse, height: 1.5f, Seed.From(5)) with { Variety = 0, GirthVariety = 0 };

    /// <summary>The one that grazes in the meadow: a little smaller.</summary>
    public static AnimalRecipe Grazing { get; } = AnimalRecipe.From(AnimalPlan.BlackForestHorse, height: 1.46f, Seed.From(9)) with { Variety = 0, GirthVariety = 0 };
}
