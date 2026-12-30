using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>Where long pieces lie in a pile: logs of a campfire, a stack of firewood, or anything else with a length and a thickness.</summary>
/// <remarks>
/// It only gives places, for meshes that lie along X with their middle on the origin, as <see cref="WoodGenerator"/>'s do: the pile
/// stands on level ground at height 0 with its middle on the origin, Y up. Each piece is turned about its own length by chance. Nothing
/// falls: where pieces of unlike thickness should rest on one another, a game lets its physics settle them.
/// </remarks>
/// <example>
/// <code>
/// foreach (var place in WoodPile.Star(Seed.From(5), count: 5, length: 0.5, thickness: 0.12))
/// {
///     var log = renderer.AddMesh(mesh, fire + place.Translation);
///     log.Rotation = place.Rotation;
/// }
/// </code>
/// </example>
[GameplayOutput]
[Deterministic]
public static class WoodPile
{
    private const double Lean = 55 * Math.PI / 180;

    /// <summary>Pieces on the ground around a fire, each with its -X end at the middle, every second one in the flames: the fire's light passes over them.</summary>
    /// <param name="seed">Picks how each is turned.</param>
    /// <param name="count">How many, 2 to 64.</param>
    /// <param name="length">How long a piece is, in metres.</param>
    /// <param name="thickness">How thick, in metres.</param>
    public static ImmutableArray<MeshTransform> Star(Seed seed, int count, double length, double thickness)
    {
        Check(count, length, thickness);
        var places = ImmutableArray.CreateBuilder<MeshTransform>(count);
        var hole = Hole(count, thickness);
        for (var i = 0; i < count; i++)
        {
            var (way, own) = (WayOf(seed, i, count), seed.At((ulong)i));

            // Every second one reaches into the fire; the others end where they would touch it.
            var isInside = i % 2 == 0 && i + 1 < count;
            var out_ = (hole * (isInside ? 0.62 : 1.05)) + (length * (0.5 + (isInside ? 0 : 0.06 * own.At(2).ToUnitDouble())));
            places.Add(new MeshTransform(
                new Vector3((float)(DetMath.Cos(way) * out_), (float)(0.5 * thickness), (float)(DetMath.Sin(way) * out_)),
                Turned(way, 0, 2 * Math.PI * own.At(1).ToUnitDouble()), 1));
        }

        return places.MoveToImmutable();
    }

    /// <summary>Pieces that lean against one another over a fire, their -X ends at the top.</summary>
    /// <remarks>They stand all around the fire: a light under <see cref="TentHeight"/> leaves most of what is around them dark, with hard shadows.</remarks>
    /// <param name="seed">Picks how each is turned.</param>
    /// <param name="count">How many, 3 to 64.</param>
    /// <param name="length">How long a piece is, in metres.</param>
    /// <param name="thickness">How thick, in metres.</param>
    public static ImmutableArray<MeshTransform> Tent(Seed seed, int count, double length, double thickness)
    {
        Check(count, length, thickness);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 3);
        var places = ImmutableArray.CreateBuilder<MeshTransform>(count);
        var (sin, cos) = (DetMath.Sin(Lean), DetMath.Cos(Lean));
        var out_ = Hole(count, thickness) + (0.5 * length * cos);
        for (var i = 0; i < count; i++)
        {
            var (way, own) = (WayOf(seed, i, count), seed.At((ulong)i));
            places.Add(new MeshTransform(
                new Vector3((float)(DetMath.Cos(way) * out_), (float)((0.5 * length * sin) + (0.5 * thickness * cos)), (float)(DetMath.Sin(way) * out_)),
                Turned(way, -Lean, 2 * Math.PI * own.At(1).ToUnitDouble()), 1));
        }

        return places.MoveToImmutable();
    }

    /// <summary>How high a <see cref="Tent"/> of such pieces stands, in metres.</summary>
    /// <param name="length">How long a piece is, in metres.</param>
    /// <param name="thickness">How thick, in metres.</param>
    public static double TentHeight(double length, double thickness) => (length * DetMath.Sin(Lean)) + (thickness * DetMath.Cos(Lean));

    /// <summary>Pieces side by side along X in rows, each row in the hollows of the one below and so one piece shorter in turn: a stack of firewood.</summary>
    /// <param name="seed">Picks how each is turned and how far it sticks out.</param>
    /// <param name="columns">How many lie in the lowest row, 2 to 1,024.</param>
    /// <param name="rows">How many rows, 1 to 64.</param>
    /// <param name="length">How long a piece is, in metres.</param>
    /// <param name="thickness">How thick, in metres.</param>
    public static ImmutableArray<MeshTransform> Stack(Seed seed, int columns, int rows, double length, double thickness)
    {
        Check(2, length, thickness);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, 1_024);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, 64);
        var places = ImmutableArray.CreateBuilder<MeshTransform>((columns * rows) - (rows / 2));
        for (var row = 0; row < rows; row++)
        {
            var across = columns - (row % 2);
            for (var column = 0; column < across; column++)
            {
                var own = seed.At((ulong)((row * columns) + column));
                places.Add(new MeshTransform(
                    new Vector3(
                        (float)(length * Out(own.At(2).ToUnitDouble())),
                        (float)(thickness * (0.5 + (row * 0.866))),
                        (float)(thickness * (column - (0.5 * (across - 1))))),
                    Turned(0, 0, 2 * Math.PI * own.At(1).ToUnitDouble()), 1));
            }
        }

        return places.MoveToImmutable();
    }

    // Most are nearly flush, and a few stick out by up to a seventh of their length.
    private static double Out(double chance)
    {
        var side = (2 * chance) - 1;
        return (0.03 * side) + (0.11 * side * side * side * side * side);
    }

    // So far from the middle do the inner ends of so many pieces just touch.
    private static double Hole(int count, double thickness) => 0.5 * thickness / DetMath.Sin(Math.PI / count);

    private static double WayOf(Seed seed, int i, int count) => 2 * Math.PI * (i + (0.1 * (seed.At((ulong)i).At(0).ToUnitDouble() - 0.5))) / count;

    // About its own length first, then up, then round.
    private static Quaternion Turned(double way, double up, double about)
    {
        var (sy, cy) = (DetMath.Sin(-0.5 * way), DetMath.Cos(-0.5 * way));
        var (sz, cz) = (DetMath.Sin(0.5 * up), DetMath.Cos(0.5 * up));
        var (sx, cx) = (DetMath.Sin(0.5 * about), DetMath.Cos(0.5 * about));

        // (0, sy, 0, cy) · (0, 0, sz, cz), and that · (sx, 0, 0, cx).
        var (x, y, z, w) = (sy * sz, sy * cz, cy * sz, cy * cz);
        return new Quaternion((float)((x * cx) + (w * sx)), (float)((y * cx) + (z * sx)), (float)((z * cx) - (y * sx)), (float)((w * cx) - (x * sx)));
    }

    private static void Check(int count, double length, double thickness)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 64);
        if (!(thickness > 0 && length >= thickness && length <= 100))
        {
            throw new ArgumentOutOfRangeException(nameof(length), length, $"A piece in a pile is longer than thick and at most 100 m long, not {length} by {thickness} m.");
        }
    }
}
