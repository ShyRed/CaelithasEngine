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

    /// <summary>
    /// Its pace for its size, as Froude's number, from 0.02 to 0.1: the square of its speed over gravity and the hips' height.
    /// 0.06 is heavy and slow, 0.1 as brisk as its legs reach.
    /// </summary>
    public double Pace { get; init; }

    /// <summary>What its round stones are like: hips, chest and limbs.</summary>
    public StoneLook Boulders { get; init; }

    /// <summary>What its flat stones are like: back, head and feet.</summary>
    public StoneLook Slabs { get; init; }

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
        Pace = 0.06,
        Boulders = new StoneLook(Roundness: 0.55f, Roughness: 0.3f, Fractures: 4),
        Slabs = new StoneLook(Roundness: 0.35f, Roughness: 0.25f, Fractures: 4),
    };

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Legs);
        writer.Write(HipHeight);
        writer.Write(Gravity);
        writer.Write(Pace);
        Boulders.Write(ref writer);
        Slabs.Write(ref writer);
    }
}

/// <summary>What a <see cref="StoneWalkerRecipe"/>'s stones are like, within limits that keep its joints closed.</summary>
/// <param name="Roundness">From 0.2, blocks with worn edges, to 0.7, cobbles.</param>
/// <param name="Roughness">How lumpy they are, from 0 to 0.4.</param>
/// <param name="Fractures">How many flat faces are broken off, from 0 to 5.</param>
public readonly record struct StoneLook(float Roundness, float Roughness, int Fractures)
{
    internal bool IsInRange => Roundness is >= 0.2f and <= 0.7f && Roughness is >= 0 and <= 0.4f && Fractures is >= 0 and <= 5;

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Roundness);
        writer.Write(Roughness);
        writer.Write(Fractures);
    }
}
