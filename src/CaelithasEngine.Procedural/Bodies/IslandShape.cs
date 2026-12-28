using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What the islands of a body's archipelagos are like (<see cref="Landforms.Islands"/>): how much land, how high, how far apart, and
/// how they are spread.</summary>
/// <remarks>
/// <para>
/// An archipelago is drowned hill country: hills whose floor lies under the sea. So inlets, shoals and rocks come along with the islands, and
/// sizes follow the law Earth's do. <see cref="Land"/> alone decides how much stands above the water, whatever the other values are.
/// </para>
/// <para>
/// They change the ground alone and no map: another shape bakes nothing again. Lengths and heights shrink with a body smaller than Earth.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var skerries = new Landforms { Archipelagos = 2, Islands = IslandShape.Skerries };
/// var own = new Landforms { Archipelagos = 1, Islands = IslandShape.HighAmongLow with { Land = 0.4, Spacing = 2 } };
/// </code>
/// </example>
public readonly record struct IslandShape : IRecipe
{
    /// <summary>Creates the usual drowned hills in clumps; change them with <c>with</c>.</summary>
    public IslandShape()
    {
    }

    /// <summary>Steep hills in clumps, with open water between: the usual.</summary>
    public static IslandShape Clumps { get; } = new();

    /// <summary>The same hills everywhere alike, and islands of much one size.</summary>
    public static IslandShape Even { get; } = new() { Clumping = 0, SizeSpread = 0 };

    /// <summary>Single mountains among low, flat islands, as off northern Norway.</summary>
    public static IslandShape HighAmongLow { get; } = new() { Clumping = 0.5, SizeSpread = 0.7, Unevenness = 1 };

    /// <summary>Low, flat rocks and islands by the thousand, as in the Baltic Sea.</summary>
    public static IslandShape Skerries { get; } = new() { Height = 0.12, Spacing = 0.7, Clumping = 0.7, Cliffs = 0.5 };

    /// <summary>The share of an archipelago's heart that is land, 0.02 to 0.7: a fifth, unless set. Towards its edges islands get fewer.</summary>
    public double Land { get; init; } = 0.2;

    /// <summary>How high the islands are, 0.05 to 3 times the usual, whose highest tops stand some 350 m over the sea. Hills close together
    /// get no steeper than rubble lies.</summary>
    public double Height { get; init; } = 1;

    /// <summary>How far apart the hills stand, 0.3 to 4 times the usual 4 km: less gives more and smaller islands on the same area.</summary>
    public double Spacing { get; init; } = 1;

    /// <summary>How far islands draw together, 0 to 2: at 0 they are spread evenly, from 1 on they lie in groups some 10 km wide with open
    /// water between.</summary>
    public double Clumping { get; init; } = 1;

    /// <summary>How unlike islands are in size, 0 to 1.5: at 0 none is much larger than a hill is wide, at 0.7 few are some 50 km across and ever more
    /// are smaller, much as on Earth.</summary>
    public double SizeSpread { get; init; } = 0.5;

    /// <summary>How unlike their heights are from one stretch of some 5 km to the next, 0 to 1: at 1 a few mountains stand among flat
    /// islands.</summary>
    public double Unevenness { get; init; }

    /// <summary>How high cliffs stand along the shores, 0 to 2 times the usual: at 1 up to 50 m, more on high islands and less on flat ones.
    /// They come and go every few kilometres, with gentle shores between.</summary>
    public double Cliffs { get; init; } = 1;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Land);
        writer.Write(Height);
        writer.Write(Spacing);
        writer.Write(Clumping);
        writer.Write(SizeSpread);
        writer.Write(Unevenness);
        writer.Write(Cliffs);
    }

    internal IslandShape Nearest(string name) => new()
    {
        Land = BodyRecipe.Within(name, nameof(Land), Land, 0.02, 0.7),
        Height = BodyRecipe.Within(name, nameof(Height), Height, 0.05, 3),
        Spacing = BodyRecipe.Within(name, nameof(Spacing), Spacing, 0.3, 4),
        Clumping = BodyRecipe.Within(name, nameof(Clumping), Clumping, 0, 2),
        SizeSpread = BodyRecipe.Within(name, nameof(SizeSpread), SizeSpread, 0, 1.5),
        Unevenness = BodyRecipe.Within(name, nameof(Unevenness), Unevenness, 0, 1),
        Cliffs = BodyRecipe.Within(name, nameof(Cliffs), Cliffs, 0, 2),
    };
}
