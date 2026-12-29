using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>One corner of a building's ground plan.</summary>
/// <param name="Position">Its place in the building's own axes, in metres: X, and Z as the vector's Y.</param>
public readonly record struct BuildingCorner(Vector2 Position);

/// <summary>The top of one wall where it isn't level, such as a gable's.</summary>
/// <param name="Wall">The wall, from the corner of this number to the next.</param>
/// <param name="Points">Points of the line, the distance from the wall's first corner in X and the height in Y, in metres, in order; level beyond the first and the last. Where two walls meet, their tops are as high as each other.</param>
public readonly record struct WallTop(int Wall, ImmutableArray<Vector2> Points);

/// <summary>A hole in a wall: a door, a window, a loop, or with a <see cref="Depth"/> a fireplace or a cupboard.</summary>
/// <remarks>Openings of one wall may not overlap. One that no wall is left over, as in a tower made lower, is left out.</remarks>
/// <param name="Wall">The wall, from the corner of this number to the next.</param>
/// <param name="Along">The distance of its middle from the wall's first corner, along the outside, in metres. With its splay it keeps the walls' thickness from both corners.</param>
/// <param name="Sill">The height of its lower edge in metres; 0 for a door.</param>
/// <param name="Width">Its width outside, or inside for a niche, in metres.</param>
/// <param name="Height">Its height in metres.</param>
public readonly record struct StoneOpening(int Wall, float Along, float Sill, float Width, float Height)
{
    /// <summary>How much wider it is on the inside, on each side, in metres: what lets light in and an archer aim.</summary>
    public float Splay { get; init; }

    /// <summary>How deep it reaches into the wall from the inside, in metres; 0 for right through.</summary>
    public float Depth { get; init; }
}

/// <summary>A floor above the ground's: a ledge its boards lay on, and holes for its beams. The timber itself is not made.</summary>
/// <remarks>One at or above the walls' top is left out.</remarks>
/// <param name="Height">The height of the ledge in metres.</param>
/// <param name="Ledge">How much thinner the walls are above it, in metres, 0 to 0.5.</param>
/// <param name="Beams">The distance from beam to beam in metres, or 0 for no holes. Beams run the short way.</param>
public readonly record struct StoneFloor(float Height, float Ledge = 0.2f, float Beams = 0.9f);

/// <summary>Heights of the ground around a building, on a square grid in its own axes.</summary>
/// <param name="Step">The distance between two samples in metres.</param>
/// <param name="Heights">The heights in metres from the building's origin, row after row along X, as many rows as columns, the grid's middle at the origin.</param>
public readonly record struct BuildingGround(float Step, ImmutableArray<float> Heights);

/// <summary>
/// The input of the <see cref="StoneBuildingGenerator"/>: a stone building without its roof and timber, as built, and
/// what has become of it since. <see cref="StoneBuildings"/> has the Starting Recipes.
/// </summary>
/// <remarks>
/// <para>
/// The building stands level with its floor at height 0; the ground may slope about it. A plain Recipe gives a whole,
/// clean building: <see cref="Ruin"/> and <see cref="Growth"/> are for the game to add. A part that is left out writes
/// nothing into the Recipe's key.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var cottage = StoneBuildings.Cottage(Seed.From(4));
/// var ruin = cottage with
/// {
///     Ruin = new StoneRuin([new StoneBreach(Wall: 1, Along: 2, Width: 5, Left: 0.6f)]),
///     Growth = new StoneGrowth(Lichen: 0.4f, Moss: 0.3f, Turf: 0.7f),
/// };
/// StoneBuildingBundle building = new StoneBuildingGenerator().Generate(ruin, context);
/// </code>
/// </example>
/// <param name="Seed">Picks the stones, their sizes and their places.</param>
/// <param name="Corners">The outside of the walls: four corners or more, round the building either way, each a right angle; no two walls cross or touch elsewhere. The other way round gives the mirror image. Wall n runs from corner n to the next.</param>
public readonly record struct StoneBuildingRecipe(Seed Seed, ImmutableArray<BuildingCorner> Corners) : IRecipe
{
    /// <summary>The height of the walls in metres, 0.5 to 20, where <see cref="Tops"/> says nothing else.</summary>
    public float Height { get; init; } = 2.4f;

    /// <summary>The thickness of the walls at the ground in metres, 0.4 to 3.</summary>
    public float Thickness { get; init; } = 0.7f;

    /// <summary>How far the walls reach into the ground below the floor, in metres, 0 to 3: as deep as the ground falls away, and some more.</summary>
    public float Footing { get; init; } = 0.4f;

    /// <summary>Walls whose tops aren't level.</summary>
    public ImmutableArray<WallTop> Tops { get; init; } = [];

    /// <summary>Doors, windows, loops and niches.</summary>
    public ImmutableArray<StoneOpening> Openings { get; init; } = [];

    /// <summary>Floors above the ground's, from below.</summary>
    public ImmutableArray<StoneFloor> Floors { get; init; } = [];

    /// <summary>How the walls are laid.</summary>
    public Stonework Stonework { get; init; } = new();

    /// <summary>The ground about the building, or null for level ground at its floor.</summary>
    public BuildingGround? Ground { get; init; }

    /// <summary>What time has done to it, or null for a whole building.</summary>
    public StoneRuin? Ruin { get; init; }

    /// <summary>What grows on it, or null for clean stone.</summary>
    public StoneGrowth? Growth { get; init; }

    /// <summary>The longest and highest a panel, which has a mesh of its own, may be, in metres, 2 to 8; the lowest ones reach down through the <see cref="Footing"/> as well.</summary>
    public float Panel { get; init; } = 4;

    /// <summary>The Detail Levels' budgets for one panel. One with more stones than a level can show gets simpler ones.</summary>
    public DetailBudgets Details { get; init; } = new(40_000, 14_000, 5_000, 1_600);

    // Writes each part that is left out as nothing at all, and each that is there after a letter of its own, so parts can
    // join later without a change to any key of today.
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Corners.IsDefault ? 0 : Corners.Length);
        foreach (var corner in Corners.IsDefault ? [] : Corners)
        {
            writer.Write(corner.Position.X);
            writer.Write(corner.Position.Y);
        }

        writer.Write(Height);
        writer.Write(Thickness);
        writer.Write(Footing);
        writer.Write(Stonework);
        writer.Write(Panel);
        writer.Write(Details);
        foreach (var top in Tops.IsDefault ? [] : Tops)
        {
            writer.Write((byte)'t');
            writer.Write(top.Wall);
            writer.Write(top.Points.IsDefault ? 0 : top.Points.Length);
            foreach (var point in top.Points.IsDefault ? [] : top.Points)
            {
                writer.Write(point.X);
                writer.Write(point.Y);
            }
        }

        foreach (var opening in Openings.IsDefault ? [] : Openings)
        {
            writer.Write((byte)'o');
            writer.Write(opening.Wall);
            writer.Write(opening.Along);
            writer.Write(opening.Sill);
            writer.Write(opening.Width);
            writer.Write(opening.Height);
            writer.Write(opening.Splay);
            writer.Write(opening.Depth);
        }

        foreach (var floor in Floors.IsDefault ? [] : Floors)
        {
            writer.Write((byte)'f');
            writer.Write(floor.Height);
            writer.Write(floor.Ledge);
            writer.Write(floor.Beams);
        }

        if (Ground is { } ground)
        {
            writer.Write((byte)'g');
            writer.Write(ground.Step);
            writer.Write(ground.Heights.IsDefault ? 0 : ground.Heights.Length);
            foreach (var height in ground.Heights.IsDefault ? [] : ground.Heights)
            {
                writer.Write(height);
            }
        }

        if (Ruin is { } ruin)
        {
            writer.Write((byte)'r');
            writer.Write(ruin);
        }

        if (Growth is { } growth)
        {
            writer.Write((byte)'l');
            writer.Write(growth);
        }
    }
}
