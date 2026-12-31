using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Animation.Tests;

/// <summary>What a whole body does, one state at a time: when it changes, and that no change jumps.</summary>
public sealed class BodyStatesTests
{
    private const double Radius = 6_371_000;
    private const double Frame = 1.0 / 60;
    private const int Leaps = 120;
    private const int Bows = 216;

    // What the game knows of the body: whether it is on the ground, and whether it wants to sit.
    private readonly record struct Knows(bool IsGrounded, bool Sits);

    // A body goes over hills, leaps, falls, lands, goes on, bows, stops, sits and goes on, on two legs and on four. It is in the state its rules say, no bone and no hip jumps on the way, no foot goes into the ground, one that
    // stands after a landing stays where it came down, and between changes the pose is the clip's or, to the bit, the gait's.
    [Theory]
    [InlineData("person")]
    [InlineData("stone")]
    [InlineData("hind")]
    public void Advance_FromStateToState_FollowsItsRulesAndNeverJumps(string body)
    {
        var (skeleton, names, gait) = Body(body);
        var height = skeleton.Legs.Average(leg => skeleton.Bones[leg.Upper].Position.Y);
        var driver = new GaitDriver(skeleton, gait);
        var ground = new HillySurface(Radius, height: 0.25, length: 24);
        var states = new BodyStates<Knows>(skeleton, names);
        var goes = states.Add("goes");
        var falls = states.Add("falls", Bent(skeleton, names, "fall", 1, isLoop: true, 0.5f, 0.7f, stands: false));
        var lands = states.Add("lands", Bent(skeleton, names, "land", 0.4, isLoop: false, 0.6f, 0.2f), standsOnGround: true);
        var sits = states.Add("sits", Bent(skeleton, names, "sit", 1, isLoop: true, 0.75f, 0.75f), standsOnGround: true);
        goes.To(falls, static (in Knows now) => !now.IsGrounded, 0.15).To(sits, static (in Knows now) => now.Sits, 0.35);
        falls.To(lands, static (in Knows now) => now.IsGrounded, 0.2);
        lands.To(goes);
        sits.To(goes, static (in Knows now) => !now.Sits, 0.35);
        var worst = new List<(string What, double Value, double Time, string State)>();
        var bow = Bent(skeleton, names, "bow", 0.5, isLoop: false, 0.2f, 0.3f);

        var (up, ahead) = (new double3(0, 1, 0), new double3(0, 0, 1));
        var (over, rises, speed, seen, changed) = (0.0, 0.0, 0.0, new List<string>(), -1000);
        var (turns, spun, hips, went, stood) = (new Quaternion[skeleton.Bones.Length], new Vector3[skeleton.Bones.Length], default(double3), default(double3), new double3[skeleton.Legs.Length]);
        for (var frame = 0; frame < 10 / Frame; frame++)
        {
            var time = frame * Frame;
            speed += Math.Clamp((time is < 5 or > 9 ? gait.Speed : 0) - speed, -8 * Frame, 8 * Frame);
            up += ahead * (speed * Frame / Radius);
            up /= up.Length();
            ahead -= up * double3.Dot(ahead, up);
            ahead /= ahead.Length();

            // It leaps after two seconds.
            var floor = Radius + ground.Sample(up).Height;
            rises = frame == Leaps ? 3 : rises - (9.81 * Frame);
            over = frame == Leaps ? floor + (rises * Frame) : over + (rises * Frame);
            var isGrounded = frame < Leaps || over <= floor;
            (over, rises) = isGrounded ? (floor, 0) : (over, rises);
            if (frame == Bows)
            {
                states.Play(bow);
            }

            var state = states.Advance(new Knows(isGrounded, time is > 6 and < 8), Frame);
            var pose = driver.Pose;
            if (states.TakesPose)
            {
                if (states.HasChanged)
                {
                    driver.GoOnFrom(pose);
                }

                driver.Advance(ground, new CreatureMotion(up, ahead, speed), Frame);
            }
            else
            {
                pose.PutAt(up * over, ahead);
            }

            var given = pose.Bones.ToArray();
            states.Apply(pose, ground);
            changed = states.HasChanged ? frame : changed;
            if (seen.Count == 0 || seen[^1] != state.Name)
            {
                seen.Add(state.Name);
            }

            // Once a change is over the pose is the gait's to the bit, or the clip's.
            var isSettled = (frame - changed) * Frame > 0.36;
            Assert.True(!isSettled || !states.TakesPose || pose.Bones.SequenceEqual(given), $"{time:F2} s: the pose isn't the gait's.");
            Assert.True(!isSettled || state != falls || Vector3.Distance(pose.Bones[0].Position, skeleton.Bones[0].Position) < 1e-3f, $"{time:F2} s: the hips aren't where the clip has them.");

            // How much faster or slower it gets from one Frame to the next: what a viewer sees as a jump. Its place seen from the way it goes along.
            var place = pose.Place(0, default, Quaternion.Identity).Position;
            var step = place - hips - (ahead * (speed * Frame));
            if (frame > 1)
            {
                Say("hips", (step - went).Length() / Frame, "hips");
            }

            (hips, went) = (place, step);
            for (var i = 0; i < turns.Length; i++)
            {
                var turn = skeleton.Bones[i].Parent is >= 0 and var parent ? Quaternion.Conjugate(pose.Bones[parent].Rotation) * pose.Bones[i].Rotation : pose.Bones[i].Rotation;
                var by = turn * Quaternion.Conjugate(turns[i]);
                var turned = 2 * new Vector3(by.X, by.Y, by.Z) * MathF.Sign(by.W);
                if (frame > 1)
                {
                    Say("turn", (turned - spun[i]).Length() / Frame, names.All[i]);
                }

                (turns[i], spun[i]) = (turn, turned);
            }

            for (var i = 0; i < stood.Length; i++)
            {
                var leg = skeleton.Legs[i];
                var sole = pose.Place(leg.Foot, leg.Sole - skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position;
                Say("under", Radius + ground.Sample(sole / sole.Length()).Height - sole.Length());
                if (states.HasChanged && states.TakesPose && driver.Feet[i].IsDown)
                {
                    // Where the gait has it from now on, and where it was.
                    var way = driver.Feet[i].Position - stood[i];
                    Say("apart", (way - (up * double3.Dot(way, up))).Length());
                }

                stood[i] = sole;
            }

            void Say(string what, double value, string bone = "") => worst.Add((what, value, time, $"{bone}, {frame - changed} after, {state.Name}{(states.TakesPose ? "" : " by clip")}"));
        }

        // In metres a second and radians a second from one Frame to the next: a landing takes 2.9 m/s from it over a few of them, and the leap, left out here, gives it 3 at once. Nothing turns more abruptly than half as much
        // again as a leg does in its walk. And in metres: how far a foot is under the ground, and from where it stood as a gait takes over.
        var walks = worst.Where(static at => at.What == "turn" && at.Time < 1.9).Max(static at => at.Value);
        foreach (var (what, most) in ((string, double)[])[("hips", 1.5), ("turn", 1.5 * walks), ("under", 0.02 * height), ("apart", 0.01)])
        {
            var at = worst.Where(at => at.What == what && !(what == "hips" && Math.Abs(at.Time - ((Leaps + 1) * Frame)) < 1.5 * Frame)).MaxBy(static at => at.Value);
            Assert.True(at.Value < most, FormattableString.Invariant($"{what} by {at.Value:F3} at {at.Time:F2} s ({at.State}), and {most:F3} is the most."));
        }

        Assert.Equal(["goes", "falls", "lands", "goes", "sits", "goes"], seen);
    }

    // A door has no legs: two states and rules. Turned back half way it goes back from there, no faster than it can, never past either end, and stands still in the end. A body that is put elsewhere doesn't glide there.
    [Fact]
    public void Advance_ADoorTurnedBackHalfWay_NeverJumpsNorSwingsPast()
    {
        var skeleton = new Skeleton([new Bone(-1, default), new Bone(0, new Vector3(0, 1, 0)), new Bone(1, new Vector3(0.9f, 1, 0))], []);
        var states = new BodyStates<bool>(skeleton, new BoneNames(["frame", "leaf", "handle"]));
        var (shut, open) = (states.Add("shut", Leaf(0)), states.Add("open", Leaf(1.5f)));
        shut.To(open, static (in bool pushed) => pushed, 1);
        open.To(shut, static (in bool pushed) => !pushed, 1);
        var (pose, last) = (new Pose(skeleton), 0.0);
        for (var frame = 0; frame < 400; frame++)
        {
            states.Advance(frame is (>= 20 and < 50) or (>= 60 and < 200), Frame);
            states.Apply(pose);
            var angle = Angle();
            Assert.InRange(angle, -0.001, 1.501);
            Assert.True(Math.Abs(angle - last) < 0.06, $"Frame {frame}: the door turns from {last:F2} to {angle:F2} rad at once.");
            Assert.True(frame is not (199 or 399) || Math.Abs(angle - (frame == 199 ? 1.5 : 0)) < 1e-4, $"Frame {frame}: the door stands at {angle:F3} rad.");
            last = angle;
        }

        double Angle() => 2 * Math.Atan2(pose.Bones[1].Rotation.Y, pose.Bones[1].Rotation.W);

        static Clip Leaf(float angle) => new ClipDraft("leaf", 0.1).Turn("leaf", 0, Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle)).Build();
    }

    [Fact]
    public void Advance_WhileStatesChange_AllocatesNothing()
    {
        var (skeleton, names, gait) = Body("person");
        var (driver, ground) = (new GaitDriver(skeleton, gait), new HillySurface(Radius, height: 0.25, length: 24));
        var states = new BodyStates<int>(skeleton, names);
        var (goes, falls, lands) = (states.Add("goes"), states.Add("falls", Bent(skeleton, names, "fall", 1, true, 0.5f, 0.7f, false)), states.Add("lands", Bent(skeleton, names, "land", 0.1, false, 0.5f, 0.1f), true));
        goes.To(falls, static (in int frame) => frame % 40 == 10);
        falls.To(lands, static (in int frame) => frame % 40 == 20);
        lands.To(goes);
        var (frame, up, ahead) = (0, new double3(0, 1, 0), new double3(0, 0, 1));
        Allocations.AssertNone(() =>
        {
            states.Advance(frame++, Frame);
            if (states.TakesPose)
            {
                if (states.HasChanged)
                {
                    driver.GoOnFrom(driver.Pose);
                }

                driver.Advance(ground, new CreatureMotion(up, ahead, 0), Frame);
            }

            states.Apply(driver.Pose, ground);
        }, runs: 200);
    }

    [Fact]
    public void To_WhatNeverComesAbout_IsRefused()
    {
        var (skeleton, names, _) = Body("stone");
        var (states, others) = (new BodyStates<bool>(skeleton, names), new BodyStates<bool>(skeleton, names));
        Assert.Throws<InvalidOperationException>(() => states.Advance(true, Frame));
        var (goes, falls) = (states.Add("goes"), states.Add("falls", Bent(skeleton, names, "fall", 1, true, 0.5f, 0.7f, false)));

        Assert.Throws<ArgumentException>("next", () => goes.To(goes, static (in bool now) => now));
        Assert.Throws<ArgumentException>("next", () => goes.To(others.Add("goes"), static (in bool now) => now));
        Assert.Throws<ArgumentException>("when", () => goes.To(falls));
        Assert.Throws<ArgumentException>("when", () => falls.To(goes));
        Assert.Throws<ArgumentException>("state", () => others.Go(goes));
        Assert.Throws<ArgumentException>("pose", () => states.Apply(new Pose(GaitDriverTests.Walker(4, 3).Skeleton)));
    }

    // Every leg bent at its hip and back at its knee, from one bend to another and, in a loop, back. Of somebody who stands the lowest sole is on the floor.
    private static Clip Bent(Skeleton skeleton, BoneNames names, string name, double seconds, bool isLoop, float first, float second, bool stands = true)
    {
        var draft = new ClipDraft(name, seconds, isLoop);
        foreach (var (at, bend) in ((double, float)[])[(0, first), (seconds / 2, second)])
        {
            var (floor, height) = (float.PositiveInfinity, skeleton.Legs.Average(leg => skeleton.Bones[leg.Upper].Position.Y));
            foreach (var leg in skeleton.Legs)
            {
                var across = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, leg.Pole));
                draft.Turn(names.All[leg.Upper], at, Quaternion.CreateFromAxisAngle(across, -bend)).Turn(names.All[leg.Lower], at, Quaternion.CreateFromAxisAngle(across, 2 * bend))
                    .Turn(names.All[leg.Foot], at, Quaternion.CreateFromAxisAngle(across, -bend));
                var (hip, knee, foot) = (skeleton.Bones[leg.Upper].Position, skeleton.Bones[leg.Lower].Position, skeleton.Bones[leg.Foot].Position);
                var ankle = hip + Vector3.Transform(knee - hip, Quaternion.CreateFromAxisAngle(across, -bend)) + Vector3.Transform(foot - knee, Quaternion.CreateFromAxisAngle(across, bend));
                floor = MathF.Min(floor, ankle.Y + leg.Sole.Y - foot.Y);
            }

            draft.Hips(at, new Vector3(0, stands ? -floor / height : 0, 0));
        }

        return draft.Build();
    }

    private static (Skeleton Skeleton, BoneNames Names, Gait Gait) Body(string body)
    {
        var context = new GenContext(new GenScratch(0));
        switch (body)
        {
            case "person":
                var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)), context);
                return (human.Skeleton, human.Names, human.Gait);
            case "hind":
                var hind = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From(5)), context);
                return (hind.Skeleton, hind.Names, hind.Gait);
            default:
                var walker = GaitDriverTests.Walker(2, 3);
                return (walker.Skeleton, walker.Names, walker.Gait);
        }
    }
}
