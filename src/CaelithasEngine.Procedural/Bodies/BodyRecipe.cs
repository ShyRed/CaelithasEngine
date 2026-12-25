using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What a rocky Orbital Body is made from, for a <see cref="BodyBakes"/>. A Seed alone is enough.</summary>
/// <remarks>Later stages bring their own parameters. Each has a default, so a Recipe written today keeps working.</remarks>
/// <example>
/// <code>
/// var home = new BodyRecipe { Seed = Seed.From(42) };
/// var moon = new BodyRecipe { Seed = Seed.From(9), Radius = 1_737_000 };
/// var wet = new BodyRecipe { Seed = Seed.From(42), OceanShare = 0.9, Tectonics = new Tectonics { Plates = 12 } };
/// </code>
/// </example>
public readonly record struct BodyRecipe : IRecipe
{
    /// <summary>The smallest radius, in metres: heights are cut down on small bodies, as a Surface
    /// needs them to stay below half the radius, and here to about half of Earth's.</summary>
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

    /// <summary>How much of the surface lies below the sea, 0 to 1: 0 for no sea at all, 1 for no land. Null for 0.7, about
    /// Earth's, until a body's Climate gives it. It moves no plate.</summary>
    public double? OceanShare { get; init; }

    /// <summary>The body's plates.</summary>
    public Tectonics Tectonics { get; init; } = new();

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Radius);
        writer.Write(OceanShare);
        Tectonics.Write(ref writer);
    }

    internal void Check(string name)
    {
        if (!(Radius >= MinRadius))
        {
            throw new ArgumentOutOfRangeException(name, Radius, $"Expected a radius of at least {MinRadius} m: heights must stay below half the radius, which on smaller bodies would leave little of them.");
        }

        if (!(Radius <= MaxRadius))
        {
            throw new ArgumentOutOfRangeException(name, Radius, $"Expected a radius of at most {MaxRadius} m: on larger bodies the noise can't resolve ground of a few metres.");
        }

        CheckRange(name, nameof(OceanShare), OceanShare ?? 0, 1);
        Tectonics.Check(name);
    }

    // Written so that a NaN fails too.
    internal static void CheckRange(string name, string value, double given, double most)
    {
        if (!(given >= 0 && given <= most))
        {
            throw new ArgumentOutOfRangeException(name, given, $"Expected {value} from 0 to {most}.");
        }
    }
}
