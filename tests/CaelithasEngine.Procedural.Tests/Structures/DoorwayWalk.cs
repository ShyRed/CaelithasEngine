using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Structures;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Procedural.Tests.Structures;

/// <summary>Somebody of a grown person's size walks through a building's door, in the building's own axes: on its ground, among its real colliders.</summary>
internal static class DoorwayWalk
{
    /// <summary>Walks in from outside and out again, in the door's middle and along both its sides.</summary>
    /// <returns>Where they were stopped, or null when they came through each time.</returns>
    public static string? Blocked(StoneBuildingRecipe recipe, StoneBuildingBundle building, StoneOpening door)
    {
        using var scene = new PhysicsScene(At(default), Gravity.Uniform(new double3(0, -9.81, 0)));
        Ground(scene, recipe);
        foreach (var panel in building.Panels)
        {
            scene.AddStatic(panel.Mesh.Physics, At(panel.Origin));
        }

        var (start, end) = (recipe.Corners[door.Wall].Position, recipe.Corners[(door.Wall + 1) % recipe.Corners.Length].Position);
        var forward = Vector2.Normalize(end - start);

        // Into the building, whichever way round its corners go.
        var inward = new Vector2(-forward.Y, forward.X);
        inward *= Vector2.Dot(recipe.Corners[(door.Wall + 2) % recipe.Corners.Length].Position - start, inward) > 0 ? 1 : -1;
        var settings = new CharacterSettings();
        var aside = (door.Width * 0.5f) - settings.Radius - 0.05f;
        var walker = scene.AddCharacter(At(default), settings);
        foreach (var side in (float[])[0, -aside, aside])
        {
            foreach (var isIn in (bool[])[true, false])
            {
                // From 2 m before the wall to 1.5 m behind it, and the same way back.
                var (from, to) = isIn ? (-2f, recipe.Thickness + 1.5f) : (recipe.Thickness + 1.5f, -2f);
                var at = start + (forward * (door.Along + side)) + (inward * from);
                walker.Teleport(At(new Vector3(at.X, 1.2f, at.Y)));
                var way = inward * (isIn ? 1 : -1);
                var depth = from;

                // Down to the ground first, then up to three seconds at a run, which would take a free one twice as far.
                for (var step = 0; step < 230 && (isIn ? depth < to : depth > to); step++)
                {
                    walker.Input = new CharacterInput { Move = step < 50 ? default : new double3(way.X, 0, way.Y), Run = true };
                    scene.Step();
                    depth = Vector2.Dot(new Vector2((float)walker.Position.Offset.X, (float)walker.Position.Offset.Z) - start, inward);
                }

                if (isIn ? depth < to : depth > to)
                {
                    return $"The door in wall {door.Wall}, {(isIn ? "going in" : "coming out")} {side} m beside its middle: stopped {depth} m behind the wall's face, feet at {walker.Position.Offset.Y} m.";
                }
            }
        }

        return null;
    }

    // The Recipe's ground as prisms, two for each cell of its grid, or a floor.
    private static void Ground(PhysicsScene scene, StoneBuildingRecipe recipe)
    {
        if (recipe.Ground is not { } ground)
        {
            scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, -1, 0), Quaternion.Identity, new Vector3(50, 1, 50))]), At(default));
            return;
        }

        var side = (int)MathF.Round(MathF.Sqrt(ground.Heights.Length));
        var prisms = new List<HullCollider>();
        for (var i = 0; i < (side - 1) * (side - 1); i++)
        {
            var (x, z) = (i % (side - 1), i / (side - 1));
            var (a, b, c, d) = (Point(x, z), Point(x + 1, z), Point(x, z + 1), Point(x + 1, z + 1));
            prisms.Add(Prism(a, b, c));
            prisms.Add(Prism(b, c, d));
        }

        scene.AddStatic(new PhysicsDescription(0, default, hulls: [.. prisms]), At(default));

        Vector3 Point(int x, int z) => new((x - ((side - 1) * 0.5f)) * ground.Step, ground.Heights[(z * side) + x], (z - ((side - 1) * 0.5f)) * ground.Step);

        static HullCollider Prism(Vector3 a, Vector3 b, Vector3 c) => new([a, b, c, a - Vector3.UnitY, b - Vector3.UnitY, c - Vector3.UnitY]);
    }

    private static UniversePosition At(Vector3 place) => new(default, new double3(place.X, place.Y, place.Z));
}
