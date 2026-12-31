using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>The input of the <see cref="AnimalGenerator"/>, and with a coat of the <see cref="AnimalMeshGenerator"/>: one animal of a kind.</summary>
/// <example>
/// <code>
/// var recipe = AnimalRecipe.From(AnimalPlan.RedDeerHind, height: 1.05f, Seed.From(3));
/// Animal hind = new AnimalGenerator().Generate(recipe, context);
/// MeshBundle mesh = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe, AnimalCoat.RedDeerSummer), context);
/// </code>
/// </example>
/// <param name="Seed">Picks how this one differs from others of its kind, within <see cref="Variety"/>.</param>
/// <param name="Plan">What its kind is built like.</param>
[GameplayOutput]
public readonly record struct AnimalRecipe(Seed Seed, AnimalPlan Plan) : IRecipe
{
    /// <summary>How high its kind is at the shoulder, in metres, from 0.1 to 10.</summary>
    public float Height { get; init; }

    /// <summary>How fat its kind is, as a factor on the trunk's width, from 0.7 to 1.4.</summary>
    public float Girth { get; init; }

    /// <summary>How far a single one may be from that height, as a share, from 0 to 0.2.</summary>
    public float Variety { get; init; }

    /// <summary>How far a single one may be from that girth, as a share, from 0 to 0.3: animals of a kind differ more in how fat they are than in how high.</summary>
    public float GirthVariety { get; init; }

    /// <summary>Gravity where it walks, in m/s²: under less of it an animal walks slower.</summary>
    public float Gravity { get; init; }

    /// <summary>An animal of a plan at a height, 6% more or less, and 14% in girth: what a herd differs by (docs/design/creatures.md).</summary>
    public static AnimalRecipe From(AnimalPlan plan, float height, Seed seed) => new(seed, plan) { Height = height, Girth = 1, Variety = 0.06f, GirthVariety = 0.14f, Gravity = 9.81f };

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        Plan.Write(ref writer);
        writer.Write(Height);
        writer.Write(Girth);
        writer.Write(Variety);
        writer.Write(GirthVariety);
        writer.Write(Gravity);
    }

    // This one's height and girth.
    internal (double Height, double Girth) Own()
    {
        ArgumentNullException.ThrowIfNull(Plan);
        if (!(Height is >= 0.1f and <= 10) || !(Girth is >= 0.7f and <= 1.4f) || !(Variety is >= 0 and <= 0.2f) || !(GirthVariety is >= 0 and <= 0.3f) || !(Gravity is > 0 and <= 100))
        {
            throw new ArgumentOutOfRangeException(nameof(Height), $"An animal is 0.1 to 10 m high, its Girth 0.7 to 1.4, its Variety 0 to 0.2, its GirthVariety 0 to 0.3 and Gravity above 0 and at most 100 m/s², not {Height}, {Girth}, {Variety}, {GirthVariety} and {Gravity}. Start from AnimalRecipe.From.");
        }

        var own = Seed.Derive("build");
        return (Height * (1 + (Variety * Spread(own.At(0)))), Girth * (1 + (GirthVariety * Spread(own.At(1)))));
    }

    private static double Spread(Seed own) => (2 * own.ToUnitDouble()) - 1;
}
