using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What a rocky Orbital Body is made from, for a <see cref="BodyBakes"/>. A Seed alone is enough.</summary>
/// <remarks>Later stages bring their own parameters. Each has a default, so a Recipe written today keeps working.</remarks>
/// <example>
/// <code>
/// var home = new BodyRecipe { Seed = Seed.From(42) };
/// var moon = new BodyRecipe { Seed = Seed.From(9), Radius = 1_737_000 };
/// </code>
/// </example>
public readonly record struct BodyRecipe : IRecipe
{
    /// <summary>The smallest radius, in metres: today's ground may rise or sink by up to 9 km, and a Surface needs that to
    /// stay below half the radius.</summary>
    public const double MinRadius = 20_000;

    /// <summary>The largest radius, in metres, as for <see cref="TerrainGenerator.MaxRadius"/>: a few times beyond it, noise
    /// with cells of 3 m would run out of digits.</summary>
    public const double MaxRadius = TerrainGenerator.MaxRadius;

    /// <summary>Creates the default Recipe, an Earth-sized body; change it with <c>with</c>.</summary>
    public BodyRecipe()
    {
    }

    /// <summary>Picks everything the other values leave open.</summary>
    public Seed Seed { get; init; }

    /// <summary>The body's reference radius, the zero of every height, in metres: <see cref="MinRadius"/> to
    /// <see cref="MaxRadius"/>.</summary>
    public double Radius { get; init; } = 6_371_000;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Radius);
    }

    internal void Check(string name)
    {
        if (!(Radius >= MinRadius))
        {
            throw new ArgumentOutOfRangeException(name, Radius, $"Expected a radius of at least {MinRadius} m: the ground's heights reach up to 9 km, which must stay below half the radius.");
        }

        if (!(Radius <= MaxRadius))
        {
            throw new ArgumentOutOfRangeException(name, Radius, $"Expected a radius of at most {MaxRadius} m: on larger bodies the noise can't resolve ground of a few metres.");
        }
    }
}
