using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>The input of the <see cref="EmberBedGenerator"/>: what lies under a fire, or is left of one: ash, and coals in it and on it.</summary>
/// <remarks>
/// How hot it is is no part of it: the same bed glows, dies down and lies cold, by its material (<see cref="EmberBedMaterials.GlowOf"/>).
/// </remarks>
/// <example>
/// <code>
/// var campfire = new EmberBedRecipe(Seed.From(3));
/// var hearth = new EmberBedRecipe(Seed.From(4)) { Width = 0.5, Core = 0.9, Coals = 12, Ash = 0.9 };
/// </code>
/// </example>
/// <param name="Seed">Picks where each coal lies, how it broke, and how ragged the rim is.</param>
public readonly record struct EmberBedRecipe(Seed Seed) : IRecipe
{
    /// <summary>How far across the ash lies, in metres, 0.1 to 5: 1.1 m by default, about twice as wide as the fire. The outer part is burnt ground.</summary>
    public double Width { get; init; } = 1.1;

    /// <summary>How high the ash lies in the middle, in metres, 0.005 to 1 and at most a third of the width: 5 cm by default.</summary>
    public double Height { get; init; } = 0.05;

    /// <summary>How many coals there are, 0 to 200: 70 by default.</summary>
    public int Coals { get; init; } = 70;

    /// <summary>How far out the coals lie and the bed glows, as a share of its width, 0.1 to 1: 0.55 by default, so within the fire.</summary>
    public double Core { get; init; } = 0.55;

    /// <summary>How thick a coal is on the mean, in metres, 0.01 to 0.5 and at most a third of the width: 4.5 cm by default. They are up to twice as long as thick.</summary>
    public double CoalSize { get; init; } = 0.045;

    /// <summary>How much ash lies on the coals and how deep they lie in it, 0 to 1: 0.5 by default. At 0 they are black.</summary>
    public double Ash { get; init; } = 0.5;

    /// <summary>How ragged the rim is, 0, a circle, to 1: 0.8 by default.</summary>
    public double Ragged { get; init; } = 0.8;

    /// <summary>Throws if a value is out of its range.</summary>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public void Validate()
    {
        if (!(Width is >= 0.1 and <= 5 && Height is >= 0.005 and <= 1 && Height <= Width / 3 && CoalSize is >= 0.01 and <= 0.5 && CoalSize <= Width / 3))
        {
            throw new ArgumentException($"An ember bed is 0.1 to 5 m wide, its ash 0.005 to 1 m high and its coals 0.01 to 0.5 m thick, both at most a third of the width, not {Width}, {Height} and {CoalSize} m.");
        }

        if (!(Coals is >= 0 and <= 200 && Core is >= 0.1 and <= 1 && Ash is >= 0 and <= 1 && Ragged is >= 0 and <= 1))
        {
            throw new ArgumentException($"An ember bed needs 0 to 200 Coals, a Core of 0.1 to 1 and an Ash and a Ragged of 0 to 1, not {this}.");
        }
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Width);
        writer.Write(Height);
        writer.Write(Coals);
        writer.Write(Core);
        writer.Write(CoalSize);
        writer.Write(Ash);
        writer.Write(Ragged);
    }
}
