using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Meshes;

/// <summary>
/// The most triangles each Detail Level of a mesh Generator's output may have: part of its Recipe
/// (docs/design/procedural.md, "Detail Levels and Impostors").
/// </summary>
/// <remarks>
/// <see cref="MeshBundle.Create"/> refuses a bundle whose levels go over these. <see cref="LowPoly"/> asks for the
/// low-poly variant: each level gets the next level's budget, Level 3 a quarter of its own, and the Generator
/// flat-shades.
/// </remarks>
/// <example>
/// <code>
/// var stylised = new TreeRecipe { Seed = Seed.From(5), Details = DetailBudgets.Tree with { LowPoly = true } };
/// </code>
/// </example>
/// <param name="Level0">Level 0, the hero mesh seen close up.</param>
/// <param name="Level1">Level 1, the mid mesh.</param>
/// <param name="Level2">Level 2, the far mesh.</param>
/// <param name="Level3">Level 3, the shadow caster and last mesh before the Impostor.</param>
public readonly record struct DetailBudgets(int Level0, int Level1, int Level2, int Level3) : IRecipe
{
    /// <summary>A tree's defaults: 20,000, 6,000, 1,500 and 300 triangles.</summary>
    public static DetailBudgets Tree => new(20_000, 6_000, 1_500, 300);

    /// <summary>A boulder's defaults, about 1 m across: 8,000, 2,400, 600 and 120 triangles.</summary>
    public static DetailBudgets Rock => new(8_000, 2_400, 600, 120);

    /// <summary>A bush's defaults: 2,400 triangles near, then 700 for its one far mesh, which serves Levels 1 to 3.</summary>
    public static DetailBudgets Bush => new(2_400, 700, 700, 700);

    /// <summary>A grass clump's defaults: 96, 64, 32 and 12 triangles, enough for 16 blades or a few flowers.</summary>
    public static DetailBudgets Grass => new(96, 64, 32, 12);

    /// <summary>Asks for the low-poly variant: budgets one level down, and flat shading.</summary>
    public bool LowPoly { get; init; }

    /// <summary>The budget a level gets, with <see cref="LowPoly"/> applied.</summary>
    /// <param name="level">0 to 3.</param>
    /// <returns>The most triangles the level may have.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is not 0 to 3.</exception>
    public int Of(int level) => (level, LowPoly) switch
    {
        (0, false) => Level0,
        (1, false) => Level1,
        (2, false) => Level2,
        (3, false) => Level3,
        (0, true) => Level1,
        (1, true) => Level2,
        (2, true) => Level3,
        (3, true) => Level3 / 4,
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Detail Levels are 0 to 3."),
    };

    /// <inheritdoc />
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Level0);
        writer.Write(Level1);
        writer.Write(Level2);
        writer.Write(Level3);
        writer.Write(LowPoly);
    }
}
