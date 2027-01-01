using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Somebody who sits down, sits and gets up again, on unlike seats: what moves, what stays, and where they get off.</summary>
public sealed class SeatedTests
{
    private const double Radius = 6_371_000;
    private const double Step = 1.0 / 60;

    private static readonly ISurface Hills = new HillySurface(Radius, height: 0.4, length: 12);
    private static readonly ISurface Level = new HillySurface(Radius, height: 0, length: 20);

    // A bench of a third of a metre, a tall person on a lower one and a small one on a chair, whose feet stay where they stood; a small one on a bar stool, whose feet hang; and a Stone Walker on two legs, who has neither hands nor a back.
    [Theory]
    [InlineData(1.74f, 0.33, true)]
    [InlineData(1.95f, 0.28, true)]
    [InlineData(1.4f, 0.45, true)]
    [InlineData(1.4f, 0.8, false)]
    [InlineData(0, 0.5, true)]
    public void SitDownAndGetUp_OnASeatOfAnyHeight_BringsTheHipsThereAndBack(float height, double high, bool isOnFeet)
    {
        var (skeleton, names, gait) = Body(height);
        var seated = new Seated(skeleton, names, new Seat(new Vector3(0, 0.03f, 0)));
        var (axes, thing) = (Heading(0.7), new double3(0, Radius + high - 0.03, 0));
        var (at, heading) = seated.Stand(0, thing, axes, Level);
        var driver = new GaitDriver(skeleton, gait);
        var leg = skeleton.Legs[0].Lower;
        var shin = skeleton.Bones[leg].Position.Y;
        Vector3[] feet = [], last = [], speeds = [];
        var (fastest, hardest, head) = (0f, 0f, 0f);
        for (var frame = 0; frame < 480; frame++)
        {
            if (frame == 60)
            {
                Assert.True(seated.SitDown());
                Assert.False(seated.SitDown());
            }
            else if (frame == 240)
            {
                Assert.True(seated.IsSitting && seated.GetUp());
            }

            driver.Advance(Level, new CreatureMotion(Unit(at), heading, 0), Step);
            BoneTransform[] stood = [.. driver.Pose.Bones];
            seated.Apply(driver.Pose, thing, axes, Step, Level);
            if (!seated.IsActive)
            {
                Assert.True(driver.Pose.Bones.SequenceEqual(stood), $"Frame {frame}: a body that stands is changed.");
            }

            Vector3[] now = [HipsOf(driver.Pose), .. skeleton.Legs.Select(foot => driver.Pose.Bones[foot.Foot].Position)];
            feet = frame == 59 ? now : feet;
            if (frame >= 60)
            {
                for (var i = 1; i < now.Length && isOnFeet; i++)
                {
                    Assert.True((now[i] - feet[i]).Length() < 0.004f, $"Frame {frame}: a foot slides by {(now[i] - feet[i]).Length() * 1000:F0} mm.");
                }

                var speed = (now[0] - last[0]) / (float)Step;
                fastest = Math.Max(fastest, speed.Length());
                hardest = speeds.Length > 0 ? Math.Max(hardest, (speed - speeds[0]).Length() / (float)Step) : 0;
                speeds = [speed];
                head = Math.Max(head, skeleton.Head < 0 ? 0 : AngleOf(driver.Pose.Bones[skeleton.Head].Rotation));
            }

            // A belly and a chest have room over the thighs, however low the seat is and far the trunk leans.
            if (names.IndexOf(HumanoidBones.Neck) is >= 0 and var neck && seated.IsActive)
            {
                var (trunk, thigh) = (driver.Pose.Bones[neck].Position - now[0], driver.Pose.Bones[leg].Position - driver.Pose.Bones[skeleton.Legs[0].Upper].Position);
                Assert.InRange(MathF.Acos(Vector3.Dot(Vector3.Normalize(trunk), Vector3.Normalize(thigh))), 0.65f, MathF.PI);
            }

            if (frame is >= 180 and < 240)
            {
                // The hips are where the seat is; the shins stand, or hang beside it.
                var hips = driver.Pose.Origin.Length() - Radius + now[0].Y;
                Assert.InRange(hips - high - seated.Under, -0.01, 0.01);
                Assert.All(skeleton.Legs, foot => Assert.InRange(driver.Pose.Bones[foot.Foot].Position.Y - skeleton.Bones[foot.Foot].Position.Y, isOnFeet ? -0.005f : 0.01f, isOnFeet ? 0.005f : 0.6f));
                Assert.InRange(driver.Pose.Bones[leg].Position.Y, 0.8f * shin, isOnFeet ? shin + 0.35f : (float)high + 0.2f);
            }

            last = now;
        }

        Assert.False(seated.IsActive);
        var size = skeleton.Bones[skeleton.Legs[0].Upper].Position.Y / 0.92f;
        Assert.InRange(fastest, 0, 1.3f * size);
        Assert.InRange(hardest, 0, 9 * size);
        Assert.InRange(head, 0, 0.5f);
    }

    // A thwart that rolls, pitches, heaves and goes along under a rower with a footrest and two oars; and a hind's back under a small person, whose feet hang in stirrups, as she walks over hills.
    [Theory]
    [InlineData("boat")]
    [InlineData("hind")]
    public void Apply_OnASeatThatMovesAndTips_KeepsHipsHandsAndFeetOnItAndTheHeadUpright(string seat)
    {
        var (skeleton, names, _) = Body(seat == "boat" ? 1.74f : 1.4f);
        var hind = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From(5)), new GenContext(new GenScratch(0)));
        var (goes, bone) = (new GaitDriver(hind.Skeleton, hind.Gait), hind.Names.IndexOf("trunk"));
        var place = seat == "boat"
            ? new Seat(new Vector3(0, 0.3f, 0)) { Pelvis = 0, Feet = [new(0.12f, 0, 0.55f), new(-0.12f, 0, 0.55f)], Hands = [new(new(0.2f, 0.62f, 0.42f)), new(new(-0.2f, 0.62f, 0.42f))] }
            : new Seat("trunk", new Vector3(0, 0.16f, 0)) { Pelvis = 0, Feet = [new(0.24f, -0.33f, 0.1f), new(-0.24f, -0.33f, 0.1f)] };
        var seated = new Seated(skeleton, names, place);
        var pose = new Pose(skeleton);
        seated.Put();
        Assert.True(seated.IsActive);
        var (tipped, head, most) = (0f, 0f, 0f);
        for (var frame = 0; frame < 600; frame++)
        {
            var t = frame * Step;
            var axes = Rotation.Compose(Rotation.About(new double3(0, 0, 1), 0.25 * Math.Sin(2.1 * t)), Rotation.About(new double3(1, 0, 0), 0.15 * Math.Sin(1.7 * t)));
            var thing = new double3(0, Radius + (0.1 * Math.Sin(1.3 * t)), 0.8 * t);
            if (seat == "hind")
            {
                goes.Advance(Hills, new CreatureMotion(Unit(new double3(0, Radius, 1.1 * t)), new double3(0, 0, 1), 1.1), Step);
                (thing, axes) = goes.Pose.Place(bone, default, Quaternion.Identity);
            }

            pose = new Pose(skeleton);
            var (at, heading) = seated.Stand(0, thing, axes);
            pose.PutAt(at, heading);
            if (seat == "hind")
            {
                seated.Apply(pose, goes.Pose, bone, Step);
            }
            else
            {
                seated.Apply(pose, thing, axes, Step);
            }

            var up = new double3(0, 1, 0);
            var on = thing + Turned(axes, place.At + new Vector3(0, seated.Under, 0));
            Assert.InRange((Middle(pose) - on).Length(), 0, 0.01);
            for (var i = 0; i < 2; i++)
            {
                var leg = skeleton.Legs[i];
                Assert.InRange((pose.Place(leg.Foot, leg.Sole - skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position - thing - Turned(axes, place.Feet[i])).Length(), 0, 0.01);
                if (!place.Hands.IsEmpty)
                {
                    var hand = pose.Bones[names.IndexOf(i == 0 ? HumanoidBones.LeftHand : HumanoidBones.RightHand)].Position;
                    var wrist = pose.Origin + Turned(pose.Axes, hand);
                    Assert.InRange((wrist - thing - Turned(axes, place.Hands[i].At)).Length(), 0, 0.13);
                }
            }

            tipped = Math.Max(tipped, AngleOf(pose.Bones[0].Rotation));
            head = Math.Max(head, AngleOf(pose.Bones[skeleton.Head].Rotation));
            most = Math.Max(most, (float)Math.Acos(Math.Clamp(double3.Dot(Turned(axes, Vector3.UnitY), up), -1, 1)));
        }

        Assert.InRange(tipped, 0.4f * most, most);
        Assert.InRange(head, 0, 0.02f);
    }

    // By the wall somebody has come to stand before the bench meanwhile: off to the left, with steps, and a quarter turn. And with nobody's room left they stay.
    [Fact]
    public void GetUp_WithTheWayTheyCameTaken_GoesByAnotherExitOrStays()
    {
        var (skeleton, names, gait) = Body(1.74f);
        var seated = new Seated(skeleton, names, new Seat(default) { Exits = [SeatExit.Ahead, new SeatExit(new Vector3(-0.8f, 0, 0), -Vector3.UnitX), new SeatExit(new Vector3(0.8f, 0, 0), Vector3.UnitX)] });
        var (axes, thing) = (doubleQuat.Identity, new double3(0, Radius + 0.45, 0));
        var driver = new GaitDriver(skeleton, gait);
        var (at, heading) = seated.Stand(0, thing, axes, Level);
        double3[] last = [];
        seated.SitDown();
        for (var frame = 0; frame < 420; frame++)
        {
            if (frame == 150)
            {
                Assert.False(seated.GetUp(static (_, _) => false));
                Assert.True(seated.IsSitting);
                Assert.True(seated.GetUp(static (place, _) => place.X > 0.5));
                Assert.Equal(2, seated.Exit);
                (at, heading) = seated.Stand(2, thing, axes, Level);
                driver = new GaitDriver(skeleton, gait);
            }

            driver.Advance(Level, new CreatureMotion(Unit(at), heading, 0), Step);
            seated.Apply(driver.Pose, thing, axes, Step, Level);
            double3[] now = [.. Enumerable.Range(0, skeleton.Bones.Length).Select(bone => driver.Pose.Place(bone, default, Quaternion.Identity).Position)];
            for (var i = 0; i < last.Length; i++)
            {
                Assert.True((now[i] - last[i]).Length() < 0.075, $"Frame {frame}: '{names.All[i]}' jumps by {(now[i] - last[i]).Length() * 100:F0} cm.");
            }

            last = now;
        }

        Assert.False(seated.IsActive);
        Assert.True(Middle(driver.Pose).X > 0.6);
        Assert.False(seated.GetUp());
    }

    // Half way down they want up again, then down after all; or, sitting or half way, the seat is gone, and they stand, or fall from there. Each time hips and head go on as fast as they did, and it ends.
    [Theory]
    [InlineData(20, "back")]
    [InlineData(55, "back")]
    [InlineData(85, "back")]
    [InlineData(55, "gone")]
    [InlineData(150, "gone")]
    [InlineData(150, "falls")]
    public void AChangeOnTheWay_AtAnyMoment_NeverJumpsAndEnds(int at, string what)
    {
        var (skeleton, names, gait) = Body(1.74f);
        var seated = new Seated(skeleton, names, new Seat(default));
        var thing = new double3(0, Radius + 0.33, 0);
        var (place, heading) = seated.Stand(0, thing, doubleQuat.Identity, Level);
        var driver = new GaitDriver(skeleton, gait);
        double3[] last = [], speeds = [];
        var falls = 0.0;
        seated.SitDown();
        for (var frame = 0; frame < 400; frame++)
        {
            if (frame == at && what == "back")
            {
                Assert.True(seated.GetUp());
            }
            else if (frame == at)
            {
                seated.Release();
            }
            else if (frame == at + 25 && what == "back")
            {
                Assert.True(seated.SitDown());
            }
            else if (frame == 300)
            {
                Assert.Equal(what == "back", seated.IsSitting);
                Assert.Equal(what != "back", !seated.IsActive);
            }

            driver.Advance(Level, new CreatureMotion(Unit(place), heading, 0), Step);
            if (what == "falls" && frame >= at)
            {
                // Its hips fall from the seat's height on.
                falls = Math.Min(3, falls + (9.81 * Math.Pow((frame - at) * Step, 2) / 2) - falls);
                driver.Pose.PutAt(Unit(place) * (Radius - 0.5 - falls), heading);
            }

            seated.Apply(driver.Pose, thing, doubleQuat.Identity, Step, Level);
            double3[] now = [Middle(driver.Pose), driver.Pose.Place(skeleton.Head, default, Quaternion.Identity).Position];
            if (last.Length > 0)
            {
                double3[] speed = [(now[0] - last[0]) / Step, (now[1] - last[1]) / Step];
                for (var i = 0; i < speeds.Length && falls < 2.9; i++)
                {
                    Assert.True((speed[i] - speeds[i]).Length() / Step < 32, $"Frame {frame}: {(i == 0 ? "the hips" : "the head")} is pushed by {(speed[i] - speeds[i]).Length() / Step:F0} m/s².");
                }

                speeds = speed;
            }

            last = now;
        }
    }

    // A seat goes up and down as a horse's back does at a trot. With a back that gives the head goes along with less of it than without, the hips stay on the seat, and at 30 and 240 Frames a second it is the same ride.
    [Fact]
    public void Apply_OnASeatThatHeaves_KeepsTheHeadCalmerAtAnyRateOfFrames()
    {
        var (stiff, slow, fast) = (Ride(null, 120), Ride(new SeatGive(), 30), Ride(new SeatGive(), 240));
        Assert.InRange(stiff.Head, 0.055, 0.065);
        Assert.InRange(fast.Head, 0.02, 0.8 * stiff.Head);
        Assert.InRange(Math.Abs(fast.Head - slow.Head), 0, 0.006);
        Assert.InRange(Math.Max(fast.Off, slow.Off), 0, 0.01);
        Assert.InRange(Math.Abs(fast.Last - slow.Last), 0, 0.006);

        static (double Head, double Off, double Last) Ride(SeatGive? give, int rate)
        {
            var (skeleton, names, _) = Body(1.74f);
            var (seated, pose, stands) = (new Seated(skeleton, names, new Seat(default) { Give = give, Pelvis = 0, Chest = 0 }), new Pose(skeleton), new Pose(skeleton));
            var (low, high, off, last) = (double.MaxValue, 0.0, 0.0, 0.0);
            seated.Put();
            for (var frame = 0; frame <= 5 * rate; frame++)
            {
                var t = frame / (double)rate;
                var thing = new double3(0, Radius + 1.5 + (0.03 * Math.Sin(Math.Tau * 2.7 * t)), 0);
                pose.Follow(stands, stands.Bones.Length);
                pose.PutAt(seated.Stand(0, thing, doubleQuat.Identity).Place, new double3(0, 0, 1));
                seated.Apply(pose, thing, doubleQuat.Identity, 1.0 / rate);
                if (t > 3)
                {
                    last = pose.Place(skeleton.Head, default, Quaternion.Identity).Position.Y - Radius;
                    (low, high) = (Math.Min(low, last), Math.Max(high, last));
                    off = Math.Max(off, Math.Abs(Middle(pose).Y - thing.Y - seated.Under));
                }
            }

            return (high - low, off, last);
        }
    }

    [Fact]
    public void New_ASeatThatFitsNobody_SaysWhy()
    {
        var (skeleton, names, _) = Body(1.74f);
        Assert.Contains("exit", Assert.Throws<ArgumentException>("seat", () => new Seated(skeleton, names, new Seat(default) { Exits = [] })).Message, StringComparison.Ordinal);
        Assert.Contains("2 legs", Assert.Throws<ArgumentException>("seat", () => new Seated(skeleton, names, new Seat(default) { Feet = [default] })).Message, StringComparison.Ordinal);
        var astride = new SeatExit(Vector3.UnitX) { Over = new SeatOver(0.1f, 0.3f) };
        Assert.Contains("both feet", Assert.Throws<ArgumentException>("seat", () => new Seated(skeleton, names, new Seat(default) { Exits = [astride] })).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_WhileItSitsDown_AllocatesNothing(bool isAstride)
    {
        var (skeleton, names, _) = Body(1.74f);
        var seat = new Seat(default);
        seat = isAstride ? seat with { Feet = [new(0.35f, -0.67f, 0.07f), new(-0.35f, -0.67f, 0.07f)], Exits = [new SeatExit(new Vector3(0.68f, 0, 0), -Vector3.UnitX) { Over = new SeatOver(0.1f, 0.3f) { Holds = [new(new(0, 0, 0.3f)), new(new(0, 0, 0.1f))] } }] } : seat;
        var (seated, pose) = (new Seated(skeleton, names, seat), new Pose(skeleton));
        var thing = new double3(0, Radius + (isAstride ? 1.5 : 0.45), 0);
        pose.PutAt(seated.Stand(0, thing, doubleQuat.Identity, Level).Place, new double3(0, 0, 1));
        seated.SitDown();
        Allocations.AssertNone(() => seated.Apply(pose, thing, doubleQuat.Identity, 1e-2, Level), runs: 200);
    }

    // Of 0 m: a Stone Walker.
    private static (Skeleton Skeleton, BoneNames Names, Gait Gait) Body(float height)
    {
        if (height == 0)
        {
            var walker = GaitDriverTests.Walker(2, 3);
            return (walker.Skeleton, walker.Names, walker.Gait);
        }

        var human = new HumanGenerator().Generate(HumanRecipe.From(height, Seed.From(7)), new GenContext(new GenScratch(0)));
        return (human.Skeleton, human.Names, human.Gait);
    }

    private static Vector3 HipsOf(Pose pose)
    {
        var middle = default(Vector3);
        foreach (var leg in pose.Skeleton.Legs)
        {
            middle += pose.Bones[leg.Upper].Position / pose.Skeleton.Legs.Length;
        }

        return middle;
    }

    private static double3 Middle(Pose pose) => pose.Origin + Turned(pose.Axes, HipsOf(pose));

    private static float AngleOf(Quaternion turn) => 2 * MathF.Acos(Math.Min(1, MathF.Abs(turn.W)));

    private static doubleQuat Heading(double angle) => Rotation.About(new double3(0, 1, 0), angle);

    private static double3 Unit(double3 v) => v * (1 / v.Length());

    private static double3 Turned(doubleQuat q, Vector3 way)
    {
        var (axis, v) = (new double3(q.X, q.Y, q.Z), new double3(way.X, way.Y, way.Z));
        var twice = double3.Cross(axis, v) * 2;
        return v + (twice * q.W) + double3.Cross(axis, twice);
    }
}
