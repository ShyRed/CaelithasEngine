using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Structures;
using CaelithasKingdoms.Game;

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

        // The spear stands on the ground too, by their right boot and not on it.
        var hand = new StaffHand(human, StaffHand.RadiusOf(HomeGuard.Spear, human));
        hand.Stand(driver.Pose, guard.Heading, world.Ground);
        var spear = hand.Staff.Foot;
        Assert.Equal(world.Ground.Radius + world.Ground.Sample(spear / spear.Length()).Height, spear.Length(), 0.005);
        Assert.All(human.Skeleton.Legs, leg => Assert.InRange((driver.Pose.Place(leg.Foot, leg.Sole - human.Skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position - spear).Length(), 0.2, 0.9));

        Assert.True(HomeGuard.Look(human).Helm is { Closed: 1 }, "the guard's face shows");

        Vector3 Local(double3 point)
        {
            var from = point - site.Origin;
            return new Vector3((float)double3.Dot(from, site.X), (float)double3.Dot(from, site.Y), (float)double3.Dot(from, site.Z));
        }
    }

    // The glove closes round the spear: the skin of palm, fingertips and thumb lies on the wood, nothing goes deeper into it than leather gives way, and the thumb closes over it to the index finger. Bones alone
    // can't tell: with a grip made for them the glove went 18 mm into the shaft.
    [Fact]
    [Trait("Category", "Slow")]
    public void Their_glove_lies_on_the_spear_and_not_in_it()
    {
        var human = new HumanGenerator().Generate(HomeGuard.Person, new GenContext(new GenScratch(0)));
        var level = new HumanMeshGenerator().Generate(new HumanMeshRecipe(HomeGuard.Person, HomeGuard.Look(human)), new GenContext(new GenScratch(64 << 20))).Levels[0];
        var radius = StaffHand.RadiusOf(HomeGuard.Spear, human);
        var hand = new StaffHand(human, radius);
        var layers = new PoseLayers(human.Skeleton, human.Names);
        layers.Add(HumanoidBones.RightUpperArm).Play(hand.Arm, fade: 0);
        var pose = new Pose(human.Skeleton);
        layers.Apply(pose, 0);
        var wrist = pose.Bones[human.Names.IndexOf(HumanoidBones.RightHand)];
        var (middle, way) = (wrist.Position + Vector3.Transform(hand.Grip, wrist.Rotation), Vector3.Transform(hand.Stick, wrist.Rotation));
        var tips = new Dictionary<string, List<Vector3>> { ["rightIndexDistal"] = [], ["rightMiddleDistal"] = [], ["rightThumbDistal"] = [] };
        foreach (var part in (string[])[HumanoidBones.RightHand, "rightIndexProximal", "rightIndexIntermediate", "rightIndexDistal", "rightMiddleProximal", "rightMiddleIntermediate", "rightMiddleDistal", "rightThumbProximal", "rightThumbDistal"])
        {
            var (bone, nearest) = (human.Names.IndexOf(part), float.MaxValue);
            for (var v = 0; v < level.Vertices.Length; v++)
            {
                var (weights, at, most) = (level.Weights[v], Vector3.Zero, (Bone: -1, Share: 0));
                for (var i = 0; i < BoneWeights.MaxBones; i++)
                {
                    var (on, share) = weights[i];
                    most = share > most.Share ? (on, share) : most;
                    at += share / 255f * (pose.Bones[on].Position + Vector3.Transform(level.Vertices[v].Position - human.Skeleton.Bones[on].Position, pose.Bones[on].Rotation));
                }

                if (most.Bone == bone)
                {
                    tips.GetValueOrDefault(part)?.Add(at);
                    var from = at - middle;
                    nearest = Math.Min(nearest, (from - (way * Vector3.Dot(from, way))).Length() - radius);
                }
            }

            // The roots of thumb and index finger arch over it.
            Assert.InRange(nearest, -0.004f, part is "rightIndexProximal" or "rightThumbProximal" ? 0.009f : 0.004f);
        }

        // The fingers go round it one way and the thumb comes over it the other: no shaft between index and middle finger, no thumb behind it. From the first of these joints to the tip, in radians.
        Assert.InRange(Round("Index", "Proximal", "Intermediate", "Distal"), 1.6f, MathF.PI);
        Assert.InRange(Round("Middle", "Proximal", "Intermediate", "Distal"), 1.6f, MathF.PI);
        Assert.InRange(Round("Thumb", "Proximal", "Distal"), -MathF.PI, -1);

        float Round(string finger, params string[] joints)
        {
            var tip = tips[$"right{finger}Distal"];
            var chain = (Vector3[])[.. joints.Select(joint => Off(pose.Bones[human.Names.IndexOf($"right{finger}{joint}")].Position)), Off(tip.Aggregate(Vector3.Add) / tip.Count)];
            var round = 0f;
            for (var i = 1; i < chain.Length; i++)
            {
                round += MathF.Atan2(Vector3.Dot(Vector3.Cross(chain[i - 1], chain[i]), way), Vector3.Dot(chain[i - 1], chain[i]));
            }

            return round;
        }

        Vector3 Off(Vector3 at) => at - middle - (way * Vector3.Dot(at - middle, way));
    }

    // Cloth at the throat faces outwards in every Detail Level, or a fire before the guard leaves a black patch on it: a coarse level stands further off than the hollow under a chin is wide.
    [Fact]
    [Trait("Category", "Slow")]
    public void Their_collar_faces_outwards_at_the_throat_in_every_level()
    {
        var human = new HumanGenerator().Generate(HomeGuard.Person, new GenContext(new GenScratch(0)));
        var neck = human.Skeleton.Bones[human.Names.IndexOf(HumanoidBones.Neck)].Position;
        var mesh = new HumanMeshGenerator().Generate(new HumanMeshRecipe(HomeGuard.Person, HomeGuard.Look(human)), new GenContext(new GenScratch(64 << 20)));
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            var (all, away) = (0f, 0f);
            var level = mesh.Levels[n];
            for (var i = 0; i < level.Indices.Length; i += 3)
            {
                var (a, b, c) = (level.Vertices[(int)level.Indices[i]], level.Vertices[(int)level.Indices[i + 1]], level.Vertices[(int)level.Indices[i + 2]]);
                var middle = ((a.Position + b.Position + c.Position) / 3) - neck;
                if (MathF.Abs(middle.X) < 0.15f && middle.Y is > -0.18f and < 0.02f && middle.Z > 0.03f)
                {
                    var face = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
                    var area = face.Length();
                    all += area;
                    away += Math.Min(Vector3.Dot(face, a.Normal), Math.Min(Vector3.Dot(face, b.Normal), Vector3.Dot(face, c.Normal))) < -0.1f * area ? area : 0;
                }
            }

            Assert.True(all > 0 && away < 0.1f * all, $"level {n}: {away / all:P0} of the cloth at the throat looks inwards");
        }
    }
}
