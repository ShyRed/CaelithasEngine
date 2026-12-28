using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>The input of the <see cref="StoneWalkerGenerator"/>: a creature made of loose stones, on two, four or six legs.</summary>
/// <remarks>Start from <see cref="From"/>, which picks a height that suits the legs, and change it with <c>with</c>.</remarks>
/// <example>
/// <code>
/// var recipe = StoneWalkerRecipe.From(legs: 4, Seed.From(3));
/// StoneWalker walker = new StoneWalkerGenerator().Generate(recipe, context);
/// </code>
/// </example>
/// <param name="Seed">Picks the stones and the proportions.</param>
/// <param name="Legs">2, 4 or 6.</param>
public readonly record struct StoneWalkerRecipe(Seed Seed, int Legs) : IRecipe
{
    /// <summary>How high its hips are above the ground, in metres, from 0.2 to 10.</summary>
    public float HipHeight { get; init; }

    /// <summary>Gravity where it walks, in m/s²: under less of it a creature walks slower.</summary>
    public float Gravity { get; init; }

    /// <summary>A walker of a height that suits its legs: 1.7 m to the hips on two, 1.5 m on four, 1.6 m on six.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="legs"/> is not 2, 4 or 6.</exception>
    public static StoneWalkerRecipe From(int legs, Seed seed) => new(seed, legs)
    {
        HipHeight = legs switch
        {
            2 => 1.7f,
            4 => 1.5f,
            6 => 1.6f,
            _ => throw new ArgumentOutOfRangeException(nameof(legs), legs, "A stone walker has 2, 4 or 6 legs."),
        },
        Gravity = 9.81f,
    };

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Legs);
        writer.Write(HipHeight);
        writer.Write(Gravity);
    }
}
