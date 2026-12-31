using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Structures;

namespace CaelithasKingdoms.Tests;

public sealed class HomeGuardTests
{
    // The guard stands before the tower, on its ground and not in it: a body's width off every wall, fallen stone, tree and rock, beside the way from the start through the door to the fire and
    // not on it, with the wall behind them and the start before them. Both boots lie on the sloping ground. The hat lies on the bench, on its brim, clear of jug and wall.
    [Fact]
    public void They_stand_beside_the_door_in_nobodys_way()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var start = world.Point * (1 / world.Point.Length());
        var tower = HomeTower.Sample.On(world.Ground, start);
        var guard = HomeGuard.On(world.Ground, tower);
        var site = tower.Site;
        HomeWallTests.AssertClear(world, [guard.Feet], 1, "guard");

        var begins = start * (world.Ground.Radius + world.Ground.Sample(start).Height);
        var (feet, eye, fire, hat) = (Local(guard.Feet), Local(begins), Local(tower.Fire), Local(guard.HatAt.Origin));
        var building = new StoneBuildingGenerator().Generate(tower.Recipe, new GenContext(new GenScratch(16 << 20)));
        foreach (var panel in building.Panels)
        {
            foreach (var box in panel.Mesh.Physics.Boxes)
            {
                for (var height = 0.4f; height < 2; height += 0.4f)
                {
                    Assert.True(Off(feet + new Vector3(0, height, 0)) > 0.45f, $"a stone is nearer than half a body at {height} m");
                }

                Assert.True(Off(hat) > 0.22f, "the hat touches the wall");

                float Off(Vector3 at)
                {
                    var from = Vector3.Abs(Vector3.Transform(at - panel.Origin - box.Centre, Quaternion.Conjugate(box.Rotation)));
                    return Vector3.Max(from - box.HalfExtents, Vector3.Zero).Length();
                }
            }
        }

        // How far from the way to the fire, seen from above.
        var (way, to) = (new Vector2(fire.X - eye.X, fire.Z - eye.Z), new Vector2(feet.X - eye.X, feet.Z - eye.Z));
        Assert.InRange(MathF.Abs((way.X * to.Y) - (way.Y * to.X)) / way.Length(), 0.7f, 3);
        Assert.True(double3.Dot(guard.Heading, begins - guard.Feet) > 0.8 * (begins - guard.Feet).Length(), "the guard looks elsewhere than to who comes");

        var bench = tower.Bench;
        var off = guard.HatAt.Origin - bench.SeatAt.Origin;
        Assert.InRange(Math.Abs(double3.Dot(off, bench.SeatAt.X)), 0, (0.5 * bench.Seat.Length) - 0.15);
        Assert.Equal((bench.Seat.Thickness / 2) + HomeGuard.Hat.Foot, double3.Dot(off, bench.SeatAt.Y), 0.005);
        Assert.True((guard.HatAt.Origin - tower.Jug).Length() > 0.45, "the hat is on the jug");

        var human = new HumanGenerator().Generate(HomeGuard.Person, new GenContext(new GenScratch(0)));
        var driver = new GaitDriver(human.Skeleton, human.Gait);
        driver.Advance(world.Ground, new CreatureMotion(guard.Feet, guard.Heading, 0), 0);
        foreach (var leg in human.Skeleton.Legs)
        {
            var sole = driver.Pose.Place(leg.Foot, leg.Sole - human.Skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position;
            Assert.Equal(world.Ground.Radius + world.Ground.Sample(sole / sole.Length()).Height, sole.Length(), 0.005);
        }

        Assert.True(HomeGuard.Look(human).Helm is { Closed: 1 }, "the guard's face shows");

        Vector3 Local(double3 point)
        {
            var from = point - site.Origin;
            return new Vector3((float)double3.Dot(from, site.X), (float)double3.Dot(from, site.Y), (float)double3.Dot(from, site.Z));
        }
    }
}
