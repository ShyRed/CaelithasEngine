using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Rocks;

/// <summary>A rock's Shape Class: which signed distance field the <see cref="RockGenerator"/> starts from.</summary>
public enum RockShape
{
    /// <summary>A rounded, lumpy rock about 1 m across, chipped by a few fractures.</summary>
    Boulder,

    /// <summary>A flat, box-like rock with sharp chipped edges and bands of strata.</summary>
    Slab,

    /// <summary>A small, smooth stone a hand across, with small budgets.</summary>
    Pebble,

    /// <summary>A tall block about 4 m high, cut by many fractures and banded by tilted strata, with larger budgets.</summary>
    CliffChunk,
}

/// <summary>
/// The input of the <see cref="RockGenerator"/>: a Shape Class, its Seed and the parameters of its signed distance
/// field (docs/design/procedural-content.md, "Rocks").
/// </summary>
/// <remarks>
/// Start from <see cref="From"/>, which fills in the Shape Class's defaults, and change what you need with
/// <c>with</c>. The rock is centred on the origin, +Y up; its surface lies within <see cref="Size"/> plus the noise's
/// reach.
/// </remarks>
/// <example>
/// <code>
/// var recipe = RockRecipe.From(RockShape.Slab, Seed.From(12)) with { Strata = 6 };
/// MeshBundle rock = new RockGenerator().Generate(recipe, context);
/// </code>
/// </example>
/// <param name="Seed">Picks the noise, the fractures and the strata's direction.</param>
/// <param name="Shape">The Shape Class.</param>
public readonly record struct RockRecipe(Seed Seed, RockShape Shape) : IRecipe
{
    /// <summary>The density of granite, in kilograms per cubic metre: the default <see cref="Density"/>.</summary>
    public const float GraniteDensity = 2650f;

    /// <summary>The full extents along X, Y and Z, in metres, before noise; each from 0.01 to 64.</summary>
    public Vector3 Size { get; init; }

    /// <summary>0 for a box with slightly rounded edges, 1 for an ellipsoid.</summary>
    public float Roundness { get; init; }

    /// <summary>How far the noise moves the surface: 1 moves it up to about a third of the smallest half extent; 0 to 1.</summary>
    public float Roughness { get; init; }

    /// <summary>Planar cuts that chip the rock, 0 to 8.</summary>
    public int Fractures { get; init; }

    /// <summary>Bands of strata across the rock's height, 0 for none, at most 32.</summary>
    public int Strata { get; init; }

    /// <summary>The most the strata tilt from horizontal, in radians, 0 to 1.</summary>
    public float StrataTilt { get; init; }

    /// <summary>The strata's own Seed, so bands can change without changing the shape.</summary>
    public Seed StrataSeed { get; init; }

    /// <summary>Kilograms per cubic metre, for the mass.</summary>
    public float Density { get; init; }

    /// <summary>The Detail Levels' budgets. <see cref="DetailBudgets.LowPoly"/> flat-shades every level.</summary>
    public DetailBudgets Details { get; init; }

    /// <summary>A Shape Class's defaults.</summary>
    /// <param name="shape">The Shape Class.</param>
    /// <param name="seed">The Seed; the strata's Seed is its child.</param>
    /// <returns>The Recipe.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="shape"/> is not a <see cref="RockShape"/>.</exception>
    public static RockRecipe From(RockShape shape, Seed seed)
    {
        var recipe = new RockRecipe(seed, shape) { StrataSeed = seed.At(1), Density = GraniteDensity };
        return shape switch
        {
            RockShape.Boulder => recipe with
            {
                Size = new Vector3(1.0f, 0.75f, 0.85f), Roundness = 0.7f, Roughness = 0.35f, Fractures = 3, Details = DetailBudgets.Rock,
            },
            RockShape.Slab => recipe with
            {
                Size = new Vector3(1.4f, 0.35f, 1.0f), Roundness = 0.15f, Roughness = 0.2f, Fractures = 4, Strata = 4, StrataTilt = 0.15f,
                Details = DetailBudgets.Rock,
            },
            RockShape.Pebble => recipe with
            {
                Size = new Vector3(0.12f, 0.07f, 0.09f), Roundness = 0.95f, Roughness = 0.1f, Details = new DetailBudgets(400, 150, 50, 20),
            },
            RockShape.CliffChunk => recipe with
            {
                Size = new Vector3(3.0f, 4.0f, 2.5f), Roundness = 0.1f, Roughness = 0.3f, Fractures = 6, Strata = 7, StrataTilt = 0.3f,
                Details = new DetailBudgets(12_000, 3_600, 900, 180),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Expected Boulder, Slab, Pebble or CliffChunk."),
        };
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write((int)Shape);
        writer.Write(Size.X);
        writer.Write(Size.Y);
        writer.Write(Size.Z);
        writer.Write(Roundness);
        writer.Write(Roughness);
        writer.Write(Fractures);
        writer.Write(Strata);
        writer.Write(StrataTilt);
        writer.Write(StrataSeed);
        writer.Write(Density);
        writer.Write(Details);
    }
}
