using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Structures;
using CaelithasEngine.Procedural.Tests.Structures;
using CaelithasEngine.Procedural.Vessels;
using CaelithasEngine.Procedural.Wood;

namespace CaelithasKingdoms.Tests;

public sealed class HomeTowerTests
{
    // The tower's pinned place keeps the rules it was chosen by: gentle ground, and no tree, shrub or rock at its walls or
    // its mound. What stands there is what was approved: 11 m at the highest corner, and from the start one sees the
    // campfire's place through the door. The jug and the bench by the fire stand free, touched by no wall and
    // no fallen stone, and the bench's plank lies on both its logs. One walks in and out through the door.
    [Fact]
    public void Sample_StandsClearOfTheForest_ElevenMetresHigh_WithItsFireInSightAndItsDoorOpen()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var start = world.Point * (1 / world.Point.Length());
        var place = HomeTower.Sample.On(world.Ground, start);
        var site = place.Site;

        var points = Enumerable.Range(0, 13 * 11).Select(i => site.Ground(world.Ground, (i % 13) - 6, (i / 13) - 5)).ToArray();
        HomeWallTests.AssertClear(world, points, HomeTower.Clear, "tower");
        for (var i = -4; i <= 4; i++)
        {
            Assert.InRange(Math.Abs(Height(4, i * 0.8) - Height(-4, i * 0.8)) / 8, 0, HomeTower.Steepest);
            Assert.InRange(Math.Abs(Height(i, 3.2) - Height(i, -3.2)) / 6.4, 0, HomeTower.Steepest);
        }

        var building = new StoneBuildingGenerator().Generate(place.Recipe, new GenContext(new GenScratch(16 << 20)));
        Assert.InRange(building.Stones.Where(s => s.Kind == BuildingStoneKind.Corner && s.Side == 1).Max(s => s.Top), 10.6f, 11.4f);
        Assert.Null(DoorwayWalk.Blocked(place.Recipe, building, place.Recipe.Openings[0]));

        var eye = Local(start * (world.Ground.Radius + world.Ground.Sample(start).Height + 1.7));
        var fire = Local(place.Fire) + new Vector3(0, 0.6f, 0);
        for (var t = 0.8f; t < 1; t += 0.0005f)
        {
            var at = Vector3.Lerp(eye, fire, t);
            Assert.DoesNotContain(building.Panels, p => p.Mesh.Physics.Boxes.ToArray().Any(b =>
            {
                var from = Vector3.Abs(Vector3.Transform(at - p.Origin - b.Centre, Quaternion.Conjugate(b.Rotation)));
                return from.X <= b.HalfExtents.X && from.Y <= b.HalfExtents.Y && from.Z <= b.HalfExtents.Z;
            }));
        }

        var stands = new List<(string What, Vector3 At)>();
        foreach (var point in new VesselGenerator().Generate(HomeTowerPlace.Vessel, new GenContext(new GenScratch(16 << 20))).Physics.Hulls[0].Points)
        {
            stands.Add(("jug", Local(place.Jug + (site.X * point.X) + (site.Y * point.Y) + (site.Z * point.Z))));
        }

        var bench = place.Bench;
        var seat = BoardGenerator.PhysicsOf(bench.Seat).Boxes[0];
        for (var i = 0; i < 9 * 4; i++)
        {
            stands.Add(("bench's seat", Local(On(bench.SeatAt, seat.Centre + (seat.HalfExtents * new Vector3(((i % 9) / 4f) - 1, i / 9 % 2 == 0 ? 1 : -1, i / 18 == 0 ? 1 : -1))))));
        }

        foreach (var (log, at) in bench.Logs)
        {
            var top = float.MinValue;
            foreach (var point in WoodGenerator.PhysicsOf(log).Hulls[0].Points)
            {
                stands.Add(("bench's log", Local(On(at, point))));
                top = Math.Max(top, stands[^1].At.Y);
            }

            // Where the log carries it, the plank hangs less than in its middle.
            var share = double3.Dot(at.Origin - bench.SeatAt.Origin, bench.SeatAt.X) / (0.5 * bench.Seat.Length);
            var under = Local(On(bench.SeatAt, new Vector3((float)(share * 0.5 * bench.Seat.Length), (float)((bench.Seat.Sag * ((share * share) - (1.0 / 3))) - (0.5 * bench.Seat.Thickness)), 0))).Y;
            Assert.InRange(top - under, 0, 0.03f);
        }

        foreach (var panel in building.Panels)
        {
            foreach (var box in panel.Mesh.Physics.Boxes)
            {
                foreach (var (what, at) in stands)
                {
                    var from = Vector3.Abs(Vector3.Transform(at - panel.Origin - box.Centre, Quaternion.Conjugate(box.Rotation)));
                    Assert.False(at.Y > 0.05f && from.X <= box.HalfExtents.X && from.Y <= box.HalfExtents.Y && from.Z <= box.HalfExtents.Z, $"the {what} at {at} is in a stone at {panel.Origin + box.Centre}");
                }
            }
        }

        static double3 On(HomeSite at, Vector3 point) => at.Origin + (at.X * point.X) + (at.Y * point.Y) + (at.Z * point.Z);

        double Height(double x, double z) => double3.Dot(site.Ground(world.Ground, x, z) - site.Origin, site.Y);

        Vector3 Local(double3 point)
        {
            var from = point - site.Origin;
            return new Vector3((float)double3.Dot(from, site.X), (float)double3.Dot(from, site.Y), (float)double3.Dot(from, site.Z));
        }
    }
}
