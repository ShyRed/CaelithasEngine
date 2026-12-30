using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What a body's craters are like (<see cref="Landforms.Craters"/>), besides how old its ground is
/// (<see cref="Landforms.ResurfacingAge"/>), which says how many there are and how worn.</summary>
/// <remarks>They change the ground alone and no map: another shape bakes nothing again, except on a body so small that its hills have to make room
/// for its largest craters.</remarks>
/// <example>
/// <code>
/// // The Moon's highlands, and a small old world whose air has worn everything soft:
/// var moon = new Landforms { ResurfacingAge = 4_000 };
/// var soft = new Landforms { ResurfacingAge = 3_900, Craters = new CraterShape { Wear = 3, Smallest = 200 } };
/// </code>
/// </example>
public readonly record struct CraterShape : IRecipe
{
    /// <summary>The least <see cref="Smallest"/>, in metres: what the grid that things stand on can hold.</summary>
    public const double LeastSmallest = 25;

    /// <summary>Creates the usual ones; change them with <c>with</c>.</summary>
    public CraterShape()
    {
    }

    /// <summary>How many there are, 0 to 3 times what fell on the Moon in that time. More only add.</summary>
    public double Amount { get; init; } = 1;

    /// <summary>How fast they wear down, 0 to 3 times the usual, which goes by the body's air and water. At 0 all are as fresh as on their first
    /// day.</summary>
    public double Wear { get; init; } = 1;

    /// <summary>How broken the walls, the peaks and the floor of large craters are, 0 to 2 times the Moon's: slumped blocks and hummocks from some
    /// kilometres down to 100 m. They wear with age, the small ones first, so an old crater is smooth by itself. At 0 all are.</summary>
    public double Roughness { get; init; } = 1;

    /// <summary>The widest, from rim to rim in metres, up to 0.3 of the body's radius; null for that.</summary>
    public double? Largest { get; init; }

    /// <summary>The narrowest, from rim to rim in metres, from <see cref="LeastSmallest"/> on; null for that, or for what the body's air lets
    /// through. Every halving costs a little time wherever there are craters.</summary>
    public double? Smallest { get; init; }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Amount);
        writer.Write(Wear);
        writer.Write(Largest);
        writer.Write(Smallest);
        writer.Write(Roughness);
    }

    internal CraterShape Nearest(string name, double radius)
    {
        var most = CraterField.MostShare * radius;
        var smallest = BodyRecipe.Within(name, nameof(Smallest), Smallest, LeastSmallest, most);
        return this with
        {
            Amount = BodyRecipe.Within(name, nameof(Amount), Amount, 0, 3),
            Wear = BodyRecipe.Within(name, nameof(Wear), Wear, 0, 3),
            Roughness = BodyRecipe.Within(name, nameof(Roughness), Roughness, 0, 2),
            Largest = BodyRecipe.Within(name, nameof(Largest), Largest, smallest ?? LeastSmallest, most),
            Smallest = smallest,
        };
    }
}
