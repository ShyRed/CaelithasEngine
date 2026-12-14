using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>The input of a <see cref="BushGenerator"/>: a Seed, its stems, crown, leaves, budgets and materials.</summary>
/// <remarks>
/// Lengths are in metres. The defaults make a rounded 1.4 m shrub; <see cref="BushSpecies"/> holds the sample's bushes.
/// </remarks>
/// <example>
/// <code>
/// var hazel = BushSpecies.Shrub(Seed.From(4)) with { Height = 2.5f };
/// TreeBundle bush = new BushGenerator().Generate(hazel, context);
/// </code>
/// </example>
public readonly record struct BushRecipe : IRecipe
{
    /// <summary>Creates the default Recipe: a rounded shrub of seven stems, 1.4 m tall.</summary>
    public BushRecipe()
    {
    }

    /// <summary>Picks the bush: its stems, crown points and leaf placement.</summary>
    public Seed Seed { get; init; }

    /// <summary>The height of the bush, in metres.</summary>
    public float Height { get; init; } = 1.4f;

    /// <summary>The crown's radius, as a share of the height.</summary>
    public float Spread { get; init; } = 0.5f;

    /// <summary>How many stems rise from the root, 2 to 32.</summary>
    public int Stems { get; init; } = 7;

    /// <summary>A stem's radius where it leaves the root, in metres.</summary>
    public float StemRadius { get; init; } = 0.015f;

    /// <summary>How far the crown's points keep out of its core, as a share of its radius, 0 to 0.9: higher makes a hollow shell of leaves.</summary>
    public float ShellBias { get; init; } = 0.35f;

    /// <summary>Attraction points in the crown; more give finer twigs.</summary>
    public int AttractionPoints { get; init; } = 600;

    /// <summary>The length of one growth step, in metres.</summary>
    public float SegmentLength { get; init; } = 0.07f;

    /// <summary>One-sided leaf area over the crown's ground area; both Detail Levels keep the same total.</summary>
    public float LeafAreaIndex { get; init; } = 3.5f;

    /// <summary>How stiff the bush is in the wind: 1 is a tree's default, 0 does not move. Passed to the renderer.</summary>
    public float WindStiffness { get; init; } = 1.5f;

    /// <summary>Whether it gets one capsule around its stems that stops movement; otherwise it is mass only.</summary>
    public bool Blocks { get; init; } = true;

    /// <summary>
    /// The triangle budgets: Level 0 is the near mesh, and one far mesh serves Levels 1 to 3 within the smallest of
    /// their budgets, before the Impostor.
    /// </summary>
    public DetailBudgets Details { get; init; } = DetailBudgets.Bush;

    /// <summary>The bark material, drawn on material slot <see cref="TreeGenerator.BarkSlot"/>.</summary>
    public MaterialRecipe Bark { get; init; } = MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(31), 512);

    /// <summary>The leaf material, a 2 × 2 atlas drawn on slot <see cref="TreeGenerator.LeafSlot"/>.</summary>
    public MaterialRecipe Leaves { get; init; } = MaterialRecipe.From(MaterialTemplate.Leaf, Seed.From(32), 1024);

    /// <inheritdoc />
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Height);
        writer.Write(Spread);
        writer.Write(Stems);
        writer.Write(StemRadius);
        writer.Write(ShellBias);
        writer.Write(AttractionPoints);
        writer.Write(SegmentLength);
        writer.Write(LeafAreaIndex);
        writer.Write(WindStiffness);
        writer.Write(Blocks);
        writer.Write(Details);
        writer.Write(Bark);
        writer.Write(Leaves);
    }
}

/// <summary>The sample's bushes, each a <see cref="BushRecipe"/> written in C#.</summary>
public static class BushSpecies
{
    /// <summary>A rounded broadleaf shrub of seven stems, about 1.4 m tall.</summary>
    /// <param name="seed">Picks the individual.</param>
    /// <returns>The Recipe.</returns>
    public static BushRecipe Shrub(Seed seed) => new() { Seed = seed };
}
