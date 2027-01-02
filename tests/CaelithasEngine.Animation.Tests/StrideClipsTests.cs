using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Bodies that go by recorded strides (Assets/strides, see its README): as they were recorded, on ground and at speeds they weren't recorded on.</summary>
public sealed partial class StrideClipsTests
{
    private const double Radius = 6_371_000;
    private const double Frame = 1.0 / 120;

    // On level ground, at a clip's own pace, unlike people move as they were recorded: hips as high and pushed no harder, a leg that turns no more abruptly, a knee as straight as it lands, palms that face the same way. These are what a
    // first try got wrong while its feet were perfect: it bobbed and jerked.
    [Theory]
    [InlineData("person", "walk")]
    [InlineData("person", "run")]
    [InlineData("short", "walk")]
    [InlineData("short", "run")]
    [InlineData("tall", "walk")]
    [InlineData("tall", "run")]
    [InlineData("broad", "walk")]
    [InlineData("broad", "run")]
    [InlineData("person", "run", HumanoidBones.LeftUpperArm)]
    public void Advance_AtAStridesOwnPace_MovesTheBodyAsRecorded(string body, string clip, string? lacks = null)
    {
        var (skeleton, names) = Body(body);

        // Each body has a pace of its own for a clip: at the speed of whoever was recorded, short legs would have to go faster than theirs did.
        var stridden = new StrideClip(Clip(clip), skeleton, names);
        // One row runs by the second of two clips whose first says nothing of an arm: the second's arm swings all the same.
        var strides = new StrideClips(skeleton, names);
        strides = (lacks is null ? strides : strides.Add(1.4f, Without(Clip("walk"), lacks))).Add(stridden.Speed, Clip(clip));
        var played = Walk(new GaitDriver(skeleton, strides), new Slope(0), stridden.Speed, seconds: 9).Skip((int)(5 / Frame)).ToArray();
        var recorded = Recorded(skeleton, stridden);
        var (from, to) = Stride(played);
        var stride = played[from..to];

        // Speeds are taken from what follows and never across the seam: a stride is no whole number of Frames.
        var further = played[from..(to + 8)];

        // Heights over a stride, about their middle.
        var (hips, own) = (stride.Select(static frame => frame.Bones[0].Position.Y).ToArray(), recorded.Select(static pose => pose[0].Y).ToArray());
        var (middle, ownMiddle) = (hips.Average(), own.Average());
        var apart = hips.Select((y, i) => MathF.Abs(y - middle - (At(own, i / (float)hips.Length) - ownMiddle))).Max();
        Assert.True(apart < 0.01f, $"The hips are {apart * 100:F1} cm from where they were recorded.");

        // Pushes, evened out over 0.02 s, as a recording is only so sharp.
        var (push, ownPush) = (Push(hips, Frame), Push(own, stride.Length * Frame / own.Length));
        Assert.True(push.Up < 1.5f * ownPush.Up && push.Down < 1.5f * ownPush.Down, $"The hips are pushed by {push.Up:F2} g up and {push.Down:F2} g down, recorded were {ownPush.Up:F2} and {ownPush.Down:F2}.");

        foreach (var leg in skeleton.Legs)
        {
            var (thigh, ownThigh) = (Jerk([.. further.Select(frame => Lean(frame.Bones[leg.Upper].Position, frame.Bones[leg.Lower].Position))], Frame), Jerk([.. recorded.Concat(recorded[..20]).Select(pose => Lean(pose[leg.Upper], pose[leg.Lower]))], stride.Length * Frame / recorded.Length));
            Assert.True(thigh.Most < 1.5f * ownThigh.Most, $"The thigh of leg {skeleton.Legs.IndexOf(leg)} changes its speed by {thigh.Most:F0} degrees a second within 33 ms, {(double)thigh.At / stride.Length:F2} of a stride after the first foot landed; recorded was {ownThigh.Most:F0}.");
        }

        // An arm swings as far as it did, to within 3 degrees.
        var (upper, lower) = (names.IndexOf(HumanoidBones.LeftUpperArm), names.IndexOf(HumanoidBones.LeftLowerArm));
        var (arm, ownArm) = (stride.Select(frame => Lean(frame.Bones[upper].Position, frame.Bones[lower].Position)).ToArray(), recorded.Select(pose => Lean(pose[upper], pose[lower])).ToArray());
        Assert.Equal(ownArm.Max() - ownArm.Min(), arm.Max() - arm.Min(), 3f);

        // The palms face where they did, by the joints of wrist and knuckles, and that is where the markers on wrist and hand had them: this far ahead on average in the very takes the strides are from.
        // A first try had them 40 to 54 degrees too far ahead as they walked, half of it in the cooked clip.
        var file = Clip(clip);
        var lands = file.Contacts.First(contact => file.Bones[contact.Bone] == HumanoidBones.LeftFoot).Lands / file.Seconds;
        foreach (var (side, s, markers) in ((string, int, float)[])[("left", 1, clip == "walk" ? -0.46f : -0.27f), ("right", -1, clip == "walk" ? -0.32f : -0.29f)])
        {
            var faced = Enumerable.Range(0, file.Keys - 1).Select(key => Vector3.Transform(-Vector3.UnitY, file.Turn(file.Bones.IndexOf(side + "Hand"), key))).ToArray();
            Assert.Equal(markers, faced.Average(static palm => palm.Z), 0.1f);
            for (var i = 0; i < stride.Length; i++)
            {
                Vector3 On(string bone) => stride[i].Bones[names.IndexOf(side + bone)].Position;
                var palm = s * Vector3.Normalize(Vector3.Cross(On("MiddleProximal") - On("Hand"), On("IndexProximal") - On("MiddleProximal")));
                var at = (lands + (i / (float)stride.Length)) % 1 * faced.Length;
                var then = Vector3.Normalize(Vector3.Lerp(faced[(int)at % faced.Length], faced[((int)at + 1) % faced.Length], at - (int)at));
                var degrees = MathF.Acos(Math.Clamp(Vector3.Dot(palm, then), -1, 1)) * 180 / MathF.PI;
                Assert.True(degrees < 6, $"The {side} palm faces {palm}, {degrees:F0} degrees from where it was recorded, {i / (float)stride.Length:F2} of a stride after the first foot landed.");
            }
        }

        // The stride begins as the first leg lands.
        var first = skeleton.Legs[0];
        var (knee, ownKnee) = (Knee(stride[0].Bones[first.Upper].Position, stride[0].Bones[first.Lower].Position, stride[0].Bones[first.Foot].Position), Knee(recorded[0][first.Upper], recorded[0][first.Lower], recorded[0][first.Foot]));
        Assert.True(MathF.Abs(knee - ownKnee) < 10, $"The knee lands bent by {knee:F0} degrees, recorded was {ownKnee:F0}.");
    }

    // Up and down 12 degrees, round a curve, and at every speed from standing to running and back, on people, a stone on two legs and a body with bones behind its own: feet that stand stay where they are, no bone
    // jumps, and the hips are pushed no harder than half as much again as the hardest recording's.
    [Theory]
    [InlineData("person", 0)]
    [InlineData("person", 12)]
    [InlineData("person", -12)]
    [InlineData("person", 15)]
    [InlineData("person", -15)]
    [InlineData("person", 0, 1.2)]
    [InlineData("person", 0, 0, 0.7)]
    [InlineData("person", 0, 0, 2.2)]
    [InlineData("person", 0, 0, 3.5)]
    [InlineData("short", 12)]
    [InlineData("tall", -12)]
    [InlineData("broad", -12)]
    [InlineData("stone", 0)]
    [InlineData("stone", 12)]
    [InlineData("more bones", 0)]
    [InlineData("person", 12, 0, 0, "crest")]
    [InlineData("person", -12, 0, 0, "crest")]
    [InlineData("person", 0, 0, 1.4, "rough")]
    [InlineData("person", 0, 0, 3, "rough")]
    public void Advance_AtAnySpeedOnAnyGround_KeepsItsFeetAndNeverJumps(string body, double degrees, double turns = 0, double speed = 0, string shape = "even")
    {
        // A crest is where a slope turns down again, or up after a hollow; rough is a meadow of bumps some centimetres high.
        var (skeleton, names) = Body(body);
        var ground = new Slope(degrees, turnsAt: shape == "crest" ? 10 : null, isRough: shape == "rough");

        // A stone twice as tall goes faster by the same walk, and never runs.
        var isStone = body == "stone";
        var walk = isStone ? new StrideClip(Clip("walk"), skeleton, names).Speed : 1.4f;
        var strides = isStone ? new StrideClips(skeleton, names).Add(walk, Clip("walk")) : Strides(skeleton, names);
        var frames = Walk(new GaitDriver(skeleton, strides), ground, speed, seconds: 13, walk, isStone ? walk : 3, turns);
        KeepsFeetAndBones(skeleton, names, frames, slides: isStone ? 0.02f : Math.Abs(degrees) > 12 ? 0.015f : 0.011f, turns: 0.35f, atFirst: isStone && degrees > 0 ? 0.025f : null, shape == "even" ? ground : null, hangs: isStone ? 0.03f : degrees > 12 ? 0.025f : 0.02f);
        if (speed == 0 && shape == "even")
        {
            // Gone steadily no foot that stands hangs over the ground by a centimetre. In the first step and as the gait changes it may for a moment. A stone's legs are too short for the walk.
            foreach (var (from, to) in ((double, double)[])[(2.2, 4), (5.5, 8), (9.8, 11)])
            {
                KeepsFeetAndBones(skeleton, names, frames[(int)(from / Frame)..(int)(to / Frame)], slides: 0.02f, turns: 0.35f, ground: ground, hangs: isStone ? 0.03f : 0.01f);
            }
        }

        TakesTurns(frames, speed == 0 ? [(1.6, 4), (4.8, 8), (8.8, 11)] : [(3, 13)]);

        var push = Push([.. frames.Select(static frame => frame.Over + frame.Ground)], Frame, isLoop: false);
        TestContext.Current.TestOutputHelper?.WriteLine($"{body} at {degrees} degrees, {shape}: pushed by {push.Up:F2} g up and {push.Down:F2} g down");
        Assert.True(push is { Up: < 1.71f, Down: < 1.6f }, $"The hips are pushed by {push.Up:F2} g up and {push.Down:F2} g down.");
    }

    // Steered by keys as a game does it, with corners of 90 and 180 degrees: the body changes its way within a quarter of a second and faces it a moment later. It never drops into a crouch for the feet it leaves
    // behind, which a first try did, nor do its feet slide far or its legs jump.
    [Theory]
    [InlineData("person", 1.4)]
    [InlineData("person", 3)]
    [InlineData("tall", 3)]
    public void Advance_RoundSharpCorners_StaysUpright(string body, double speed)
    {
        var (skeleton, names) = Body(body);
        var driver = new GaitDriver(skeleton, Strides(skeleton, names));
        var (level, moments) = (new Slope(0), new List<Moment>());
        var (east, ahead, vx, vz, facing, turning) = (0.0, 0.0, 0.0, 0.0, 0.0, 0.0);
        for (var frame = 0; frame < 18 / Frame; frame++)
        {
            // Another way every 1.7 s: a corner to the left, straight back, a corner to the right.
            var wanted = (int)(frame * Frame / 1.7) switch { 0 or 1 => 0.0, 2 => Math.PI / 2, 3 => -Math.PI / 2, 4 or 5 => Math.PI, 6 => 0, _ => Math.PI / 2 };
            var (dx, dz) = ((Math.Sin(wanted) * speed) - vx, (Math.Cos(wanted) * speed) - vz);
            var pull = Math.Min(1, 12 * Frame / Math.Max(1e-9, Math.Sqrt((dx * dx) + (dz * dz))));
            (vx, vz) = (vx + (dx * pull), vz + (dz * pull));
            (east, ahead) = (east + (vx * Frame), ahead + (vz * Frame));

            // It turns to where it goes by a spring.
            var left = Math.Sqrt((vx * vx) + (vz * vz)) > 0.1 ? Math.IEEERemainder(Math.Atan2(vx, vz) - facing, 2 * Math.PI) : 0;
            turning += ((100 * left) - (20 * turning)) * Frame;
            facing += turning * Frame;
            var up = new double3(east / Radius, 1, ahead / Radius);
            up /= up.Length();
            var heading = new double3(Math.Sin(facing), 0, Math.Cos(facing));
            heading -= up * double3.Dot(heading, up);
            heading /= heading.Length();
            driver.Advance(level, new CreatureMotion(up, heading, (vx * Math.Sin(facing)) + (vz * Math.Cos(facing)), turning), Frame);
            var pose = driver.Pose;
            moments.Add(new Moment(pose.Bones.ToArray(), [.. driver.Feet.ToArray().Select(static foot => foot.IsDown)], pose.Origin, pose.Axes, pose.Bones[0].Position.Y + (float)(pose.Origin.Length() - Radius)));
        }

        // As it goes straight on, from 1.7 to 3.4 s, and all along.
        var straight = moments.Skip((int)(1.7 / Frame)).Take((int)(1.6 / Frame)).Min(static moment => moment.Over);
        var lowest = moments.Skip(60).MinBy(static moment => moment.Over)!;
        Assert.True(straight - lowest.Over < 0.08f, $"The hips are {(straight - lowest.Over) * 100:F0} cm lower than ever on the way straight on, {moments.IndexOf(lowest) * Frame:F2} s after it began.");
        KeepsFeetAndBones(skeleton, names, moments, slides: 0.025f, turns: 0.6f);

        // Two strides after a turn at the latest its feet take turns again. A first try limped on for good.
        var settled = 2 * new StrideClip(Clip(speed < 2 ? "walk" : "run"), skeleton, names).Seconds;
        TakesTurns(moments, [(1.7, 3.3), (6.8 + settled, 10.1), (11.9 + settled, 17.9)]);
    }

    [Fact]
    public void Advance_ByClips_AllocatesNothing()
    {
        var (skeleton, names) = Body("person");
        var (ground, driver) = (new Slope(5), new GaitDriver(skeleton, Strides(skeleton, names)));
        var frame = 0;

        Allocations.AssertNone(() => driver.Advance(ground, Along(frame++ * 2.2 * Frame, 2.2), Frame), runs: 1_000);
    }

    // What can't be gone by is refused when it is listed, not while somebody walks.
    [Fact]
    public void Add_WhatIsNoStrideForThisBody_IsRefused()
    {
        var (skeleton, names) = Body("person");
        var (walk, run) = (Clip("walk"), Clip("run"));

        Assert.Throws<ArgumentOutOfRangeException>("speed", () => new StrideClips(skeleton, names).Add(3, run).Add(1.4f, walk));
        Assert.Throws<ArgumentException>("clip", () => new StrideClips(skeleton, names).Add(1.4f, new ClipFile(walk.Bones, [.. Enumerable.Range(0, walk.Bones.Length * 2).Select(static _ => Quaternion.Identity)], [default, default], 1, isLoop: true, 0.9f, walk.Contacts, [])));
        Assert.Throws<ArgumentException>("clip", () => new StrideClips(GaitDriverTests.Walker(4, 3).Skeleton, GaitDriverTests.Walker(4, 3).Names).Add(1.4f, walk));
        Assert.Throws<ArgumentException>("strides", () => new GaitDriver(Body("tall").Skeleton, Strides(skeleton, names)));
    }

    // Feet that stand stay where they are, but for so many metres (atFirst: at the first steps from standing), and no bone turns by more than so much in a sixtieth of a second.
    // Given the ground, none of them hangs over it either, by more than so much.
    private static void KeepsFeetAndBones(Skeleton skeleton, BoneNames names, List<Moment> frames, float slides, float turns, float? atFirst = null, Slope? ground = null, float hangs = 0.02f)
    {
        var toes = skeleton.Legs.Select(leg => Enumerable.Range(0, skeleton.Bones.Length).FirstOrDefault(i => skeleton.Bones[i].Parent == leg.Foot, -1)).ToArray();
        var slid = new float[skeleton.Legs.Length];
        var (slide, hang) = ((Most: 0f, At: 0.0, Leg: 0), (Most: 0.0, At: 0.0, Leg: 0));
        for (var i = 1; i < frames.Count; i++)
        {
            var (before, now) = (frames[i - 1], frames[i]);
            for (var bone = 0; bone < skeleton.Bones.Length; bone++)
            {
                // Toes that push off are short, and have to turn as fast as the ankle rises.
                var turned = 2 * MathF.Acos(Math.Min(1, MathF.Abs(Quaternion.Dot(before.Bones[bone].Rotation, now.Bones[bone].Rotation))));
                Assert.True(turned < (toes.Contains(bone) ? MathF.Max(0.5f, turns) : turns) * 60 * Frame, $"{i * Frame:F2} s: '{names.All[bone]}' turns by {turned:F2} rad in a Frame.");
            }

            for (var leg = 0; leg < slid.Length; leg++)
            {
                if (ground is not null && now.Down[leg])
                {
                    var over = Sole(skeleton, now, leg).Min(at => at.Length() - Radius - ground.Sample(at / at.Length()).Height);
                    hang = over > hang.Most ? (over, i * Frame, leg) : hang;
                }

                // It rolls from its heel over its ball to its tip, so of the three that one stands which moves least.
                slid[leg] = before.Down[leg] && now.Down[leg] ? slid[leg] + Sole(skeleton, before, leg).Zip(Sole(skeleton, now, leg), static (a, b) => Along(b - a, b)).Min() : 0;
                slide = slid[leg] > slide.Most && !(i * Frame < 2.6 && slid[leg] < atFirst) ? (slid[leg], i * Frame, leg) : slide;
            }
        }

        // The worst of the whole run, not the first that is too much.
        Assert.True(slide.Most < slides, $"{slide.At:F2} s: foot {slide.Leg} stands and slides, {slide.Most * 100:F1} cm since it landed.");
        Assert.True(hang.Most < hangs, $"{hang.At:F2} s: foot {hang.Leg} stands {hang.Most * 100:F1} cm over the ground.");
    }

    // While somebody goes at one speed the second foot lands about half way between two landings of the first. Down a slope a first try hopped along on both at once, and every other number was fine.
    private static void TakesTurns(List<Moment> frames, (double From, double To)[] spans)
    {
        var strides = 0;
        foreach (var (from, to) in spans)
        {
            var (first, second) = (Lands(0), Lands(1));
            strides += Math.Max(0, first.Length - 1);
            for (var i = 1; i < first.Length; i++)
            {
                var between = second.Where(at => at > first[i - 1] && at <= first[i]).Select(at => (at - first[i - 1]) / (double)(first[i] - first[i - 1])).ToArray();
                Assert.True(between is [> 0.35 and < 0.65], $"Between {first[i - 1] * Frame:F2} and {first[i] * Frame:F2} s the other foot lands at {string.Join(" and ", between.Select(static share => share.ToString("F2", null)))} of the stride.");
            }

            int[] Lands(int leg) => [.. Enumerable.Range((int)(from / Frame), (int)((to - from) / Frame) - 1).Where(i => frames[i].Down[leg] && !frames[i - 1].Down[leg])];
        }

        Assert.True(strides > 2, $"Only {strides} strides to look at.");
    }

    private sealed record Moment(BoneTransform[] Bones, bool[] Down, double3 Origin, doubleQuat Axes, float Over, float Ground = 0);

    private static List<Moment> Walk(GaitDriver driver, Slope ground, double speed, double seconds, double walk = 1.4, double run = 3, double turns = 0, Func<double, double>? goes = null)
    {
        var (moments, way, now) = (new List<Moment>(), 0.0, 0.0);
        var (up, ahead) = (new double3(0, 1, 0), new double3(0, 0, 1));
        for (var frame = 0; frame < seconds / Frame; frame++)
        {
            if (goes is not null)
            {
                now = goes(frame * Frame);
            }
            else if (speed == 0)
            {
                // Stands, walks, runs, walks and stands again, and goes over from one to the next by 12 m/s in a second as a game's body does.
                var wish = (frame * Frame) switch { < 1 => 0, < 4 => walk, < 8 => run, < 11 => walk, _ => 0.0 };
                now += Math.Clamp(wish - now, -12 * Frame, 12 * Frame);
            }
            else
            {
                // As a game's body does it from standing.
                now = Math.Min(speed, now + (12 * Frame));
            }

            way += now * Frame;
            var turn = now > 0 || goes is not null ? turns * Frame : 0;
            var left = double3.Cross(up, ahead);
            ahead = (ahead * Math.Cos(turn)) + (left * Math.Sin(turn));
            up += ahead * (now * Frame / Radius);
            up /= up.Length();
            ahead -= up * double3.Dot(ahead, up);
            ahead /= ahead.Length();
            driver.Advance(ground, new CreatureMotion(up, ahead, now, turn / Frame), Frame);
            var pose = driver.Pose;
            moments.Add(new Moment(pose.Bones.ToArray(), [.. driver.Feet.ToArray().Select(static foot => foot.IsDown)], pose.Origin, pose.Axes, pose.Bones[0].Position.Y + (float)(pose.Origin.Length() - Radius - (turns == 0 ? ground.At(way) : 0)), (float)(turns == 0 ? ground.At(way) : 0)));
        }

        return moments;
    }

    private static CreatureMotion Along(double way, double speed)
    {
        var angle = way / Radius;
        return new CreatureMotion(new double3(0, Math.Cos(angle), Math.Sin(angle)), new double3(0, -Math.Sin(angle), Math.Cos(angle)), speed, 0);
    }

    // One stride of the first leg, from landing to landing.
    private static (int From, int To) Stride(Moment[] played)
    {
        var lands = Enumerable.Range(1, played.Length - 1).Where(i => played[i].Down[0] && !played[i - 1].Down[0]).Take(2).ToArray();
        return (lands[0], lands[1]);
    }

    // Where the clip alone has the bones, from the first leg's landing on.
    private static Vector3[][] Recorded(Skeleton skeleton, StrideClip clip)
    {
        var poses = new Vector3[240][];
        for (var key = 0; key < poses.Length; key++)
        {
            var (turns, places) = (new Quaternion[skeleton.Bones.Length], new Vector3[skeleton.Bones.Length]);
            for (var i = 0; i < places.Length; i++)
            {
                var (on, turn) = (skeleton.Bones[i].Parent, clip.Turn(i, key / (double)poses.Length));
                (turns[i], places[i]) = on < 0
                    ? (turn, skeleton.Bones[0].Position + clip.Hips(key / (double)poses.Length))
                    : (Quaternion.Normalize(turns[on] * turn), places[on] + Vector3.Transform(skeleton.Bones[i].Position - skeleton.Bones[on].Position, turns[on]));
            }

            poses[key] = places;
        }

        return poses;
    }

    // How far that goes over the ground: a sole that gives under the weight goes up and down.
    private static float Along(double3 way, double3 at) => (float)(way - (at * (double3.Dot(way, at) / double3.Dot(at, at)))).Length();

    // Heel, ball and tip of a foot, on the planet.
    private static double3[] Sole(Skeleton skeleton, Moment moment, int leg)
    {
        var plan = skeleton.Legs[leg];
        var toes = Enumerable.Range(0, skeleton.Bones.Length).FirstOrDefault(i => skeleton.Bones[i].Parent == plan.Foot, plan.Foot);
        var tip = plan.Sole + new Vector3(0, 0, plan.Toe);
        return [On(plan.Foot, plan.Sole - new Vector3(0, 0, plan.Heel)), On(plan.Foot, toes == plan.Foot ? tip : skeleton.Bones[toes].Position), On(toes, tip)];

        double3 On(int bone, Vector3 rest)
        {
            var place = moment.Bones[bone].Position + Vector3.Transform(rest - skeleton.Bones[bone].Position, moment.Bones[bone].Rotation);
            var (axis, v) = (new double3(moment.Axes.X, moment.Axes.Y, moment.Axes.Z), new double3(place.X, place.Y, place.Z));
            var twice = double3.Cross(axis, v) * 2;
            return moment.Origin + v + (twice * moment.Axes.W) + double3.Cross(axis, twice);
        }
    }

    // A value a share of the way round a loop.
    private static float At(float[] loop, float share)
    {
        var at = share * loop.Length;
        var key = (int)at;
        return float.Lerp(loop[key % loop.Length], loop[(key + 1) % loop.Length], at - key);
    }

    // The most a height is pushed up and down, in g, evened out over 0.02 s.
    private static (float Up, float Down) Push(float[] heights, double step, bool isLoop = true)
    {
        var (n, wide) = (heights.Length, (int)Math.Ceiling(0.08 / step));
        var weights = Enumerable.Range(-wide, (2 * wide) + 1).Select(i => Math.Exp(-0.5 * i * step * i * step / (0.02 * 0.02))).ToArray();
        var even = Enumerable.Range(0, n).Select(i => weights.Select((w, j) => w * heights[(i + j - wide + (n * 4)) % n]).Sum() / weights.Sum()).ToArray();
        var pushes = (isLoop ? Enumerable.Range(0, n) : Enumerable.Range(2 * wide, n - (4 * wide))).Select(i => (even[(i + 1) % n] - (2 * even[i]) + even[(i + n - 1) % n]) / (step * step * 9.81)).ToArray();
        return ((float)pushes.Max(), (float)-pushes.Min());
    }

    // The most a bone's speed of turning changes within 33 ms, in degrees a second.
    private static (float Most, int At) Jerk(float[] angles, double step)
    {
        var speeds = Enumerable.Range(1, angles.Length - 2).Select(i => (angles[i + 1] - angles[i - 1]) / (2 * step)).ToArray();
        var later = (int)Math.Round(0.033 / step);
        return Enumerable.Range(0, speeds.Length - later).Select(i => ((float)Math.Abs(speeds[i + later] - speeds[i]), i + 1)).MaxBy(static change => change.Item1);
    }

    private static float Lean(Vector3 from, Vector3 to) => MathF.Atan2(to.Z - from.Z, from.Y - to.Y) * 180 / MathF.PI;

    private static float Knee(Vector3 hip, Vector3 knee, Vector3 ankle) =>
        MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(knee - hip), Vector3.Normalize(ankle - knee)), -1, 1)) * 180 / MathF.PI;

    internal static StrideClips Strides(Skeleton skeleton, BoneNames names, float walk = 1.4f, float run = 3) => new StrideClips(skeleton, names).Add(walk, Clip("walk")).Add(run, Clip("run"));

    internal static ClipFile Clip(string name) =>
        ClipFile.TryRead(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "strides", name + ".clip")), out var clip, out var problem) ? clip : throw new InvalidDataException(problem);

    private static ClipFile Without(ClipFile clip, string bone)
    {
        var bones = clip.Bones.Remove(bone);
        return new ClipFile(
            bones, [.. Enumerable.Range(0, clip.Keys).SelectMany(key => bones.Select(name => clip.Turn(clip.Bones.IndexOf(name), key)))], clip.Roots, clip.Seconds, clip.IsLoop, clip.HipHeight,
            [.. clip.Contacts.Select(contact => contact with { Bone = bones.IndexOf(clip.Bones[contact.Bone]) })], clip.Tags);
    }

    private static (Skeleton Skeleton, BoneNames Names) Body(string body)
    {
        if (body == "stone")
        {
            return (GaitDriverTests.Walker(2, 3).Skeleton, GaitDriverTests.Walker(2, 3).Names);
        }

        var recipe = HumanRecipe.From(body switch { "short" => 1.52f, "tall" => 1.95f, _ => 1.74f }, Seed.From(7));
        recipe = body == "broad" ? recipe with { Male = 1, Muscle = 0.8f, Weight = 0.9f, Shoulders = 1.06f } : recipe with { Male = 0.8f, Legs = body == "tall" ? 1.05f : 1 };
        var human = new HumanGenerator().Generate(recipe, new GenContext(new GenScratch(0)));
        if (body != "more bones")
        {
            return (human.Skeleton, human.Names);
        }

        // As a cloak has them: behind the body's own, hung on its chest and on one another.
        var bones = human.Skeleton.Bones.ToBuilder();
        for (var i = 0; i < 6; i++)
        {
            bones.Add(new Bone(i == 0 ? human.Names.IndexOf(HumanoidBones.Chest) : bones.Count - 1, human.Skeleton.Bones[human.Names.IndexOf(HumanoidBones.Chest)].Position - new Vector3(0, i * 0.15f, 0.15f)));
        }

        return (new Skeleton(bones.ToImmutable(), human.Skeleton.Legs), new BoneNames([.. human.Names.All, .. Enumerable.Repeat("", 6)]));
    }

    // Ground that rises or falls evenly along the way.
    private sealed class Slope(double degrees, double? turnsAt = null, bool isRough = false) : ISurface
    {
        // How high it is so far along the way.
        public double At(double way) => isRough ? (0.05 * Math.Sin(way * 1.9)) + (0.035 * Math.Sin((way * 3.7) + 1)) + (0.02 * Math.Sin((way * 8.3) + 2)) : turnsAt is { } top ? Rise * (top - Math.Abs(way - top)) : Rise * way;

        public double Rise { get; } = Math.Tan(degrees * Math.PI / 180);

        public double Radius => StrideClipsTests.Radius;

        public bool IsForLookingOnly => false;

        public HeightRange Bounds(NodeId node) => new(-100, 100);

        public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

        public void Build(NodeId node, SurfaceChunk chunk) => throw new NotSupportedException();

        public SurfaceSample Sample(double3 direction)
        {
            var along = Math.Atan2(direction.Z, direction.Y);
            var (up, ahead) = (new double3(0, Math.Cos(along), Math.Sin(along)), new double3(0, -Math.Sin(along), Math.Cos(along)));
            var way = along * Radius;
            var rise = isRough || turnsAt is not null ? (At(way + 0.02) - At(way - 0.02)) / 0.04 : Rise;
            var normal = up - (ahead * rise);
            return new SurfaceSample(At(way), normal / normal.Length());
        }
    }
}
