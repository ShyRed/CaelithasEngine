using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>One point of the line a wall follows over the ground.</summary>
/// <param name="Position">The ground's point under the wall's middle, in metres in the wall's own axes, +Y up.</param>
/// <param name="Across">How much the ground rises per metre to the left of the line, seen along it.</param>
/// <param name="Standing">The share of the wall that still stands here, 0 to 1: 1 is whole, 0 a gap.</param>
public readonly record struct WallPoint(Vector3 Position, float Across = 0, float Standing = 1);

/// <summary>
/// The input of the <see cref="WallGenerator"/>: a dry stone field wall along a line on the ground
/// (docs/research/structure-generators.md, "Dry stone field wall").
/// </summary>
/// <remarks>
/// The line carries the ground's heights, so the output depends on the Recipe alone; a game samples them from its
/// Surface. Points stand 0.2 to 2 m apart, at least 1 m in all, and the line turns less than 120 degrees at any of them.
/// Between two of them everything is interpolated.
/// </remarks>
/// <example>
/// <code>
/// var line = ImmutableArray.CreateBuilder&lt;WallPoint>();
/// for (var i = 0; i &lt;= 40; i++)
/// {
///     line.Add(new WallPoint(new Vector3(i, GroundAt(i), 0)));
/// }
///
/// WallBundle wall = new WallGenerator().Generate(new WallRecipe(Seed.From(3), line.ToImmutable()), context);
/// </code>
/// </example>
/// <param name="Seed">Picks the stones, their sizes and their places.</param>
/// <param name="Line">The line, from one end of the wall to the other: at least two points.</param>
public readonly record struct WallRecipe(Seed Seed, ImmutableArray<WallPoint> Line) : IRecipe
{
    /// <summary>The height without the cope, in metres, 0.4 to 2.5.</summary>
    public float Height { get; init; } = 1.0f;

    /// <summary>The height of the cope, the row of stones on edge along the top, in metres, 0.1 to 0.4.</summary>
    public float Cope { get; init; } = 0.24f;

    /// <summary>The width at the ground, in metres, 0.4 to 2.</summary>
    public float BaseWidth { get; init; } = 0.66f;

    /// <summary>The width under the cope, in metres, 0.25 to <see cref="BaseWidth"/>.</summary>
    public float TopWidth { get; init; } = 0.38f;

    /// <summary>The height of the lowest stones in metres, 0.12 to 0.4; upwards they grow half as tall.</summary>
    public float StoneHeight { get; init; } = 0.23f;

    /// <summary>How far the lowest stones reach into the ground, in metres, 0 to 1.</summary>
    public float Footing { get; init; } = 0.3f;

    /// <summary>The longest a stretch, which has a mesh of its own, may be, in metres, 2 to 8.</summary>
    public float Stretch { get; init; } = 4;

    /// <summary>The Detail Levels' budgets for one stretch, each at least 100 triangles a metre. A stretch with more stones than a
    /// level can show gets simpler ones.</summary>
    public DetailBudgets Details { get; init; } = new(40_000, 14_000, 5_000, 1_600);

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Line.IsDefault ? 0 : Line.Length);
        foreach (var point in Line.IsDefault ? [] : Line)
        {
            writer.Write(point.Position.X);
            writer.Write(point.Position.Y);
            writer.Write(point.Position.Z);
            writer.Write(point.Across);
            writer.Write(point.Standing);
        }

        writer.Write(Height);
        writer.Write(Cope);
        writer.Write(BaseWidth);
        writer.Write(TopWidth);
        writer.Write(StoneHeight);
        writer.Write(Footing);
        writer.Write(Stretch);
        writer.Write(Details);
    }
}
