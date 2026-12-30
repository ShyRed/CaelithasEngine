using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Structures;
using CaelithasEngine.Procedural.Vessels;

namespace CaelithasKingdoms.Tests;

public sealed class HomeTowerTests
{
    // The tower's pinned place keeps the rules it was chosen by: gentle ground, and no tree, shrub or rock at its walls or
    // its mound. What stands there is what was approved: 11 m at the highest corner, and from the start one sees the
    // campfire's place through the door. The jug by the fire stands free, touched by no wall and no fallen stone.
    [Fact]
    public void Sample_StandsClearOfTheForest_ElevenMetresHigh_WithItsFireInSight()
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

        var jug = new VesselGenerator().Generate(HomeTowerPlace.Vessel, new GenContext(new GenScratch(16 << 20))).Physics.Hulls[0];
        var foot = Local(place.Jug);
        foreach (var panel in building.Panels)
        {
            foreach (var box in panel.Mesh.Physics.Boxes)
            {
                foreach (var point in jug.Points)
                {
                    var from = Vector3.Abs(Vector3.Transform(foot + point - panel.Origin - box.Centre, Quaternion.Conjugate(box.Rotation)));
                    Assert.False(point.Y > 0.03f && from.X <= box.HalfExtents.X && from.Y <= box.HalfExtents.Y && from.Z <= box.HalfExtents.Z, $"the jug at {foot} stands in a stone at {panel.Origin + box.Centre}");
                }
            }
        }

        double Height(double x, double z) => double3.Dot(site.Ground(world.Ground, x, z) - site.Origin, site.Y);

        Vector3 Local(double3 point)
        {
            var from = point - site.Origin;
            return new Vector3((float)double3.Dot(from, site.X), (float)double3.Dot(from, site.Y), (float)double3.Dot(from, site.Z));
        }
    }
}
