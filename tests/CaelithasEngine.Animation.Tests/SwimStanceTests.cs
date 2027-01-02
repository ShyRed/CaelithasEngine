using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Animation.Tests;

/// <summary>How bodies hold themselves while they float: a person by clips, and a hind that has none and paddles by her own gait.</summary>
public sealed class SwimStanceTests
{
    private const double Radius = 6_371_000;
    private const double Frame = 1.0 / 60;
    private const double Falls = 15;
    private static readonly double s_tangent = Math.Tan(Falls * Math.PI / 180);

    // A body walks into water over a bed that falls away, floats once that is deep enough, swims on, stays for some seconds, turns and comes out again. A person lies level while they swim, is upright while they stay and before they
    // stand, and makes a stroke every metre and a half; in tar they never lie, hang higher in it and take three times as long. A hind stays upright, her nose up, and her legs go on paddling. Nobody's head goes under, no sole goes into the bed, and nothing jumps.
    [Theory]
    [InlineData("person", 1.27)]
    [InlineData("person in tar", 1.27)]
    [InlineData("hind", 0.85)]
    public void Apply_IntoWaterAndOut_LiesAsItSwimsAndNeverJumps(string what, double floats)
    {
        var (skeleton, names, gait, plan) = Body(what);
        var (bed, driver, swim) = (new SlopeSurface(Radius, Falls, 100), what == "hind" ? new GaitDriver(skeleton, gait) : new GaitDriver(skeleton, new StrideClips(skeleton, names).Add(1.4f, StrideClipsTests.Clip("walk"))), new SwimStance(skeleton, names, plan));
        var states = new BodyStates<bool>(skeleton, names);
        var (goes, swims) = (states.Add("goes"), states.AddPosed("swims"));
        goes.To(swims, static (in bool isAfloat) => isAfloat, 0.5);
        swims.To(goes, static (in bool isAfloat) => !isAfloat, 0.45);

        // A hind paddles as if she walked on a level floor, half a metre over where her feet may come down on the bed.
        var floor = new RaisedGround(bed);
        const double Surface = -0.5;
        var limbs = skeleton.Legs.Average(leg => Reach(leg.Upper, leg.Lower) + (leg.Cannon < 0 ? Reach(leg.Lower, leg.Foot) : Reach(leg.Lower, leg.Cannon) + Reach(leg.Cannon, leg.Foot)));
        float Reach(int one, int other) => Vector3.Distance(skeleton.Bones[one].Position, skeleton.Bones[other].Position);
        var (along, speed, side, turned, changed, seen) = (0.0, 0.0, 1.0, 0.0, 0.0, new List<string>());
        var (hips, went, jump, lowest, deepest, knees, swam) = (default(double3), default(double3), (Most: 0.0, At: 0.0), (Over: 10.0, At: 0.0), 0.0, new List<(double Time, float Bend)>(), 0.0);
        for (var frame = 0; frame < 33 / Frame; frame++)
        {
            var time = frame * Frame;
            side = time < 17 ? 1 : -1;
            turned = Math.Clamp((time - 15) * 1.6, 0, Math.PI);
            speed += Math.Clamp((time is > 11 and < 17 or > 31 ? 0 : 1) - speed, -4 * Frame, 4 * Frame);
            along += side * speed * Frame;
            var up = new double3(0, Radius, along);
            up /= up.Length();
            var heading = new double3(Math.Sin(turned), 0, Math.Cos(turned));
            var ground = -Math.Max(along, 0) * s_tangent;
            var isAfloat = Surface - ground > (states.Now == swims ? 0.88 : 1) * floats;
            var place = up * (Radius + Math.Max(ground, isAfloat ? Surface - floats : ground));
            var state = states.Advance(isAfloat, Frame);
            var pose = driver.Pose;
            var motion = new CreatureMotion(up, heading, speed, time > 15 && turned < Math.PI ? 1.6 : 0);
            if (state == goes)
            {
                if (states.HasChanged)
                {
                    driver.GoOnFrom(pose);
                }

                driver.Advance(bed, motion, Frame);
            }
            else
            {
                if (states.HasChanged)
                {
                    swim.Begin();
                }

                if (plan.Treads is null)
                {
                    driver.Advance(floor.Under(new FootPlace(place + (up * 0.5), up, true), Frame), motion, Frame);
                }
                else
                {
                    pose.PutAt(place, heading);
                }

                swim.Apply(pose, Surface - (pose.Origin.Length() - Radius), heading * speed, Frame, bed);
            }

            states.Apply(pose, bed);
            if (seen.Count == 0 || seen[^1] != state.Name)
            {
                seen.Add(state.Name);
                changed = time;
            }

            var now = pose.Place(0, default, Quaternion.Identity).Position;
            var step = (now - hips) / Frame;
            jump = time > 1 && (step - went).Length() > jump.Most ? ((step - went).Length(), time) : jump;
            (hips, went) = (now, step);
            if (state != swims)
            {
                continue;
            }

            foreach (var leg in skeleton.Legs)
            {
                var bearing = leg.Hoof < 0 ? leg.Foot : leg.Hoof;
                var sole = pose.Place(bearing, leg.Sole - skeleton.Bones[bearing].Position, Quaternion.Identity).Position;
                // On the way from the walk into the paddling a foot may go through it for a moment.
                deepest = time < changed + 0.5 ? deepest : Math.Max(deepest, Radius + bed.Sample(sole / sole.Length()).Height - sole.Length());
            }

            var over = pose.Place(skeleton.Head, default, Quaternion.Identity).Position.Length() - Radius - Surface;
            lowest = over < lowest.Over ? (over, time) : lowest;
            var upright = double3.Dot(pose.Place(0, Vector3.UnitY, Quaternion.Identity).Position - now, up);
            if (time is > 9.5 and < 11)
            {
                Assert.True(what == "person" ? upright < 0.3 : upright > 0.9, $"{time:F2} s: as it swims its trunk is upright by {upright:F2}.");
            }

            Assert.True(time is not (> 13 and < 17) || upright > 0.9, $"{time:F2} s: as it stays its trunk is upright by {upright:F2}.");

            // At rest the hips are as deep as the plan says, however deep the physics floats the body.
            var joints = what == "hind" ? skeleton.Legs.Average(leg => pose.Place(leg.Upper, default, Quaternion.Identity).Position.Length()) : now.Length();
            Assert.True(time is not (> 13 and < 15) || Math.Abs(Surface - (joints - Radius) - (plan.Upright * limbs)) < 0.05, $"{time:F2} s: the hips are {Surface - joints + Radius:F2} m deep, and should be {plan.Upright * limbs:F2}.");
            Assert.True(
                what != "hind" || time is not (> 9 and < 17) || double3.Dot(pose.Place(0, Vector3.UnitZ, Quaternion.Identity).Position - now, up) > 0.1, $"{time:F2} s: her nose isn't up.");

            // A knee bends and straightens once a stroke, or a stride.
            knees.Add((time, (Quaternion.Conjugate(pose.Bones[skeleton.Legs[0].Upper].Rotation) * pose.Bones[skeleton.Legs[0].Lower].Rotation).X));
            swam += time is > 8 and < 11 ? speed * Frame : 0;
        }

        Assert.Equal(["goes", "swims", "goes"], seen);
        Assert.True(lowest.Over > 0, $"The head is {lowest.Over * 100:F0} cm over the surface at {lowest.At:F2} s.");
        Assert.True(deepest < 0.02, $"A sole is {deepest * 100:F1} cm in the bed.");
        Assert.True(jump.Most < 1, $"The hips change by {jump.Most:F2} m/s at once at {jump.At:F2} s.");
        var (ahead, still) = (Bends(8, 11), Bends(11.5, 17));
        switch (what)
        {
            case "person":
                Assert.InRange(ahead, (int)(swam / plan.StrokeWay) - 1, (int)(swam / plan.StrokeWay) + 1);
                Assert.InRange(still, 2, 4);
                break;
            case "person in tar":
                // One in six seconds.
                Assert.InRange(ahead + still, 1, 2);
                break;
            default:
                Assert.InRange(ahead, 2, 5);
                break;
        }

        // How often a knee bends past the middle of its way in a stretch of time.
        int Bends(double from, double to)
        {
            var bends = knees.Where(knee => knee.Time > from && knee.Time < to).Select(static knee => knee.Bend).ToArray();
            var all = knees.Where(static knee => knee.Time is > 8 and < 17).Select(static knee => knee.Bend).ToArray();
            var middle = (what == "person in tar" ? all.Min() + all.Max() : bends.Min() + bends.Max()) / 2;
            return Enumerable.Range(1, bends.Length - 1).Count(i => bends[i - 1] < middle && bends[i] >= middle);
        }
    }

    [Fact]
    public void Apply_AllocatesNothing()
    {
        var (skeleton, names, _, plan) = Body("person");
        var (bed, swim, pose) = (new SlopeSurface(Radius, Falls, 100), new SwimStance(skeleton, names, plan), new Pose(skeleton));
        var up = new double3(0, 1, 1e-6);
        pose.PutAt(up / up.Length() * (Radius - 1.7), new double3(0, 0, 1));
        Allocations.AssertNone(() => swim.Apply(pose, 1.2, new double3(0, 0, 1), Frame, bed), runs: 200);
    }

    private static (Skeleton Skeleton, BoneNames Names, Gait Gait, SwimPlan Plan) Body(string what)
    {
        var context = new GenContext(new GenScratch(0));
        if (what == "hind")
        {
            var hind = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From(5)), context);
            return (hind.Skeleton, hind.Names, hind.Gait, SwimPlan.Paddling);
        }

        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)), context);

        // On the belly, and a leg drawn up and stretched once a stroke; and upright, knees a little bent.
        var lies = new ClipDraft("strokes", 1.2, isLoop: true).Turn(HumanoidBones.Hips, 0, About(1.5f)).Turn(HumanoidBones.Neck, 0, About(-0.6f)).Turn(HumanoidBones.Head, 0, About(-0.6f));
        var treads = new ClipDraft("treads", 2, isLoop: true).Hips(0, new Vector3(0, -0.02f, 0)).Hips(1, new Vector3(0, 0.02f, 0));
        foreach (var (upper, lower) in ((string, string)[])[(HumanoidBones.LeftUpperLeg, HumanoidBones.LeftLowerLeg), (HumanoidBones.RightUpperLeg, HumanoidBones.RightLowerLeg)])
        {
            lies.Turn(upper, 0, About(0)).Turn(upper, 0.6, About(-0.9f)).Turn(lower, 0, About(0)).Turn(lower, 0.6, About(1.6f));
            treads.Turn(upper, 0, About(-0.1f)).Turn(upper, 1, About(-0.3f)).Turn(lower, 0, About(0.2f)).Turn(lower, 1, About(0.5f));
        }

        var plan = new SwimPlan { Strokes = lies.Build(), Treads = treads.Build() };
        return (human.Skeleton, human.Names, human.Gait, what == "person" ? plan : plan with { Strokes = null, Upright = 0.1f, Pace = 0.33, FloatDepth = 1.27f });

        static Quaternion About(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle);
    }
}
