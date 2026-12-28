using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>The Starting Recipes of stone buildings: whole and clean; change them with <c>with</c>.</summary>
/// <remarks>Their sizes are measured ones of many buildings (docs/research/structure-generators.md), no one maker's or place's design.</remarks>
/// <example>
/// <code>
/// var tower = StoneBuildings.Watchtower(Seed.From(3)) with { Height = 12 };
/// StoneBuildingBundle building = new StoneBuildingGenerator().Generate(tower, context);
/// </code>
/// </example>
public static class StoneBuildings
{
    /// <summary>
    /// A small watchtower of three storeys, 8.5 x 6.5 m outside and 10.5 m high, with walls of 1.5 m: a door near a corner,
    /// loops below, windows and a fireplace above.
    /// </summary>
    /// <param name="seed">Picks its stones.</param>
    /// <returns>The whole tower.</returns>
    public static StoneBuildingRecipe Watchtower(Seed seed) => new(seed, Rectangle(8.5f, 6.5f))
    {
        Height = 10.5f,
        Thickness = 1.5f,
        Footing = 0.6f,
        Floors = [new StoneFloor(3.3f, 0.25f), new StoneFloor(6.5f, 0.2f)],
        Openings =
        [
            new StoneOpening(0, 2.4f, 0, 1, 1.9f) { Splay = 0.1f },
            new StoneOpening(1, 3.25f, 1.1f, 0.16f, 0.9f) { Splay = 0.35f },
            new StoneOpening(2, 4.25f, 1.1f, 0.16f, 0.9f) { Splay = 0.35f },
            new StoneOpening(2, 5.4f, 4.2f, 0.7f, 1.1f) { Splay = 0.25f },
            new StoneOpening(0, 5.6f, 4.2f, 0.7f, 1.1f) { Splay = 0.25f },
            new StoneOpening(3, 3.25f, 3.3f, 1.5f, 1.3f) { Depth = 0.6f },
            new StoneOpening(1, 3.25f, 7.4f, 0.6f, 0.9f) { Splay = 0.2f },
            new StoneOpening(2, 3.2f, 7.4f, 0.6f, 0.9f) { Splay = 0.2f },
        ],
    };

    /// <summary>
    /// A one-room cottage, 8 x 5 m outside, with walls of 0.7 m, 2.3 m high to the eaves and 4.6 m at the two gables: a door
    /// between two windows, and a hearth in one gable.
    /// </summary>
    /// <param name="seed">Picks its stones.</param>
    /// <returns>The whole cottage, without its roof.</returns>
    public static StoneBuildingRecipe Cottage(Seed seed) => new(seed, Rectangle(8, 5))
    {
        Height = 2.3f,
        Thickness = 0.7f,
        Stonework = new Stonework { LowCourse = 0.26f, HighCourse = 0.13f, Corner = 0.5f },
        Tops = [Gable(1, 5, 2.3f, 4.6f), Gable(3, 5, 2.3f, 4.6f)],
        Openings =
        [
            new StoneOpening(0, 4, 0, 0.95f, 1.85f) { Splay = 0.08f },
            new StoneOpening(0, 1.9f, 0.85f, 0.7f, 0.9f) { Splay = 0.15f },
            new StoneOpening(0, 6.1f, 0.85f, 0.7f, 0.9f) { Splay = 0.15f },
            new StoneOpening(3, 2.5f, 0, 1.2f, 1.1f) { Depth = 0.35f },
        ],
    };

    /// <summary>Four corners about the origin, wall 0 along +X on the -Z side.</summary>
    /// <param name="length">The size along X in metres.</param>
    /// <param name="width">The size along Z.</param>
    /// <returns>The corners.</returns>
    public static ImmutableArray<BuildingCorner> Rectangle(float length, float width)
    {
        var (x, z) = (length * 0.5f, width * 0.5f);
        return [new(new Vector2(-x, -z)), new(new Vector2(x, -z)), new(new Vector2(x, z)), new(new Vector2(-x, z))];
    }

    /// <summary>A gable: a wall's top that rises to its middle.</summary>
    /// <param name="wall">The wall.</param>
    /// <param name="length">Its length in metres.</param>
    /// <param name="eaves">The height at its corners.</param>
    /// <param name="ridge">The height in its middle.</param>
    /// <returns>The top.</returns>
    public static WallTop Gable(int wall, float length, float eaves, float ridge) =>
        new(wall, [new Vector2(0, eaves), new Vector2(length * 0.5f, ridge), new Vector2(length, eaves)]);
}
