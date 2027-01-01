using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation.Tests;

/// <summary>What hangs: how it swings, what a game does to it, and that it stays what it is.</summary>
public sealed class SwingingChainsTests
{
    private const double Gravity = 9.81;
    private const int Bones = 12;

    private static readonly double3 Down = new(0, -Gravity, 0);

    // A rope of 1 m swings once in 2π ÷ 1.2024 × √(length ÷ gravity) = 1.668 s, a hanging chain's slowest way (Bessel). With 100 times its
    // weight in its last twelfth it is a pendulum: 2π × √(Σ m·l² ÷ (g × Σ m·l)). At any rate of Frames, and it never gets longer.
    [Theory]
    [InlineData(30, 1, 1.668)]
    [InlineData(60, 1, 1.668)]
    [InlineData(240, 1, 1.668)]
    [InlineData(60, 1200, 1.966)]
    public void Apply_ARope_SwingsAsLongAsARealOne(int rate, float end, double seconds)
    {
        var joint = new ChainJoint { Drag = 0, Air = 0 };
        var (skeleton, names, chain) = Rope(new Vector3(MathF.Sin(0.08f), -MathF.Cos(0.08f), 0));
        var plan = new ChainPlan { Chains = [chain with { Joints = [.. Enumerable.Repeat(joint, Bones - 1), joint with { Mass = end }] }] };
        var chains = new SwingingChains(skeleton, names, plan);
        var pose = new Pose(skeleton);
        var crossings = new List<double>();
        var last = 0.0;
        for (var frame = 0; frame < rate * 10; frame++)
        {
            chains.Apply(pose, Down, default, 1.0 / rate);
            AssertLengths(skeleton, pose);
            var side = End(pose, chain).X;
            if (last > 0 && side <= 0)
            {
                crossings.Add((frame - (side / (side - last))) / rate);
            }

            last = side;
        }

        Assert.True(crossings.Count >= 4, $"It swung {crossings.Count} times in 10 s.");
        Assert.InRange((crossings[^1] - crossings[0]) / (crossings.Count - 1), seconds * 0.95, seconds * 1.05);
    }

    // A rope that hangs on something that moves, as the game's Frames come: evenly, far too long, none while paused, somewhere else at once.
    // What it hangs on is thousands of kilometres from the body's centre.
    [Fact]
    public void Apply_WhateverTheFrames_StaysWhole()
    {
        var (skeleton, names, chain) = Rope(-Vector3.UnitY);
        var chains = new SwingingChains(skeleton, names, new ChainPlan { Chains = [chain] });
        var pose = new Pose(skeleton);
        var place = new double3(0, 6_371_000, 0);
        Next(new double3(0, 0, 0), 1.0 / 60);
        for (var i = 0; i < 120; i++)
        {
            Next(new double3(0.05, 0, 0), 1.0 / 60);
        }

        // At a run of 3 m/s it trails behind what it hangs on.
        Assert.InRange(End(pose, chain).X, -1, -0.01);

        // Paused, nothing moves.
        var before = pose.Bones.ToArray();
        Next(default, 0);
        Assert.Equal(before, pose.Bones.ToArray());

        // Two seconds in one Frame: it goes on from there, no farther than it could in 8 steps.
        Next(new double3(1.5, 0, 0), 2);
        Assert.True(Vector3.Distance(before[^1].Position, pose.Bones[^1].Position) < 1.9f);

        // A jump takes it along as it was; a turn by half takes it round.
        before = pose.Bones.ToArray();
        Next(new double3(500, 20, 0), 1.0 / 60);
        Assert.All(before.Zip(pose.Bones.ToArray()), pair => Assert.True(Vector3.Distance(pair.First.Position, pair.Second.Position) < 1e-4f));
        pose.Axes = new doubleQuat(0, 1, 0, 0);
        Next(default, 1.0 / 60);
        Assert.All(before.Zip(pose.Bones.ToArray()), pair => Assert.True(Vector3.Distance(pair.First.Position, pair.Second.Position) < 1e-3f));

        void Next(double3 way, double seconds)
        {
            place += way;
            pose.Origin = place;
            chains.Apply(pose, Down, default, seconds);
            AssertLengths(skeleton, pose);
        }
    }

    // A walker's arm made to dangle: it follows the walk about its place in the pose, the bone it carries goes along, and the rest of the
    // body keeps every bit the gait gave it. Once the walker stands still, so does the arm, where the pose has it.
    [Fact]
    public void Apply_WithPullBack_ComesBackToThePose()
    {
        var walker = GaitDriverTests.Walker(2, 3);
        var (upper, lower) = (walker.Names.IndexOf(HumanoidBones.RightUpperArm), walker.Names.IndexOf(HumanoidBones.RightLowerArm));
        var plan = new ChainPlan
        {
            Chains = [new Chain([HumanoidBones.RightUpperArm], Tip: walker.Skeleton.Bones[lower].Position - walker.Skeleton.Bones[upper].Position), new Chain(["mane"])],
            Joint = new ChainJoint { PullBack = 2.5f, Drag = 3, Weight = 0 },
        };
        var chains = new SwingingChains(walker.Skeleton, walker.Names, plan);
        var (rest, pose) = (new Pose(walker.Skeleton), new Pose(walker.Skeleton));
        var most = 0f;
        for (var frame = 0; frame < 400; frame++)
        {
            pose = new Pose(walker.Skeleton) { Origin = new double3(0, 0, frame is > 10 and < 60 ? (frame - 10) * 0.03 : frame < 60 ? 0 : 1.5) };
            chains.Apply(pose, Down, default, 1.0 / 60);
            for (var i = 0; i < pose.Bones.Length; i++)
            {
                Assert.True(i == upper || i == lower || pose.Bones[i] == rest.Bones[i], $"Frame {frame}: bone {i} moved.");
            }

            most = MathF.Max(most, Vector3.Distance(pose.Bones[lower].Position, rest.Bones[lower].Position));
        }

        Assert.InRange(most, 0.02f, 1);
        Assert.True(Vector3.Distance(pose.Bones[lower].Position, rest.Bones[lower].Position) < 0.001f);
        Assert.True(chains.IsAtRest);
    }

    // The harder it blows the farther cloth leans, between hanging and level, and it flutters; in still air it comes to rest, and then every
    // Frame gives the same bits. Another Seed flutters otherwise.
    [Fact]
    public void Apply_InWind_LeansAndFluttersAndComesToRest()
    {
        var (skeleton, names, chain) = Rope(-Vector3.UnitY);
        var plan = new ChainPlan { Chains = [chain], Joint = new ChainJoint { Air = 2, Drag = 0.5f, Flutter = 0.25f } };
        var chains = new SwingingChains(skeleton, names, plan);
        var other = new SwingingChains(skeleton, names, plan, Seed.From(2));
        var (pose, second) = (new Pose(skeleton), new Pose(skeleton));
        var lean = 0f;
        foreach (var speed in (ReadOnlySpan<float>)[2, 5, 12])
        {
            var (sum, low, high) = (0f, float.MaxValue, float.MinValue);
            for (var frame = 0; frame < 900; frame++)
            {
                chains.Apply(pose, Down, new double3(speed, 0, 0), 1.0 / 60);
                other.Apply(second, Down, new double3(speed, 0, 0), 1.0 / 60);
                AssertLengths(skeleton, pose);
                if (frame >= 300)
                {
                    var end = End(pose, chain);
                    (sum, low, high) = (sum + end.X, MathF.Min(low, end.Z), MathF.Max(high, end.Z));
                }
            }

            Assert.True(sum / 600 > lean + 0.05f && sum / 600 < 1, $"At {speed} m/s it leans by {sum / 600:F2} m, after {lean:F2}.");
            Assert.True(high - low > 0.02f, $"At {speed} m/s its end moves by {high - low:F3} m to the side.");
            Assert.True(Vector3.Distance(End(pose, chain), End(second, chain)) > 0.005f);
            lean = sum / 600;
        }

        for (var frame = 0; frame < 60 * 30 && !chains.IsAtRest; frame++)
        {
            chains.Apply(pose, Down, default, 1.0 / 60);
        }

        Assert.True(chains.IsAtRest);
        var still = pose.Bones.ToArray();
        chains.Apply(pose, Down, default, 1.0 / 60);
        Assert.Equal(still, pose.Bones.ToArray());
        Assert.True(End(pose, chain).Y < -0.999f);

        // What it hangs on creeps by 8 cm in a minute and a half, too slowly to wake it: still the same bits, and the first breath of wind
        // afterwards moves it as gently as any, not by all the way it has crept.
        for (var frame = 0; frame < 10_000; frame++)
        {
            pose.Origin += new double3(8e-6, 0, 0);
            chains.Apply(pose, Down, default, 1.0 / 120);
        }

        Assert.True(chains.IsAtRest);
        Assert.Equal(still, pose.Bones.ToArray());
        for (var frame = 0; frame < 4; frame++)
        {
            chains.Apply(pose, Down, new double3(0.5, 0, 0), 1.0 / 120);
        }

        Assert.True(Vector3.Distance(End(pose, chain), -Vector3.UnitY) < 0.002f, $"Woken by a breath of wind it is at {End(pose, chain)}.");
    }

    // A hind that walks, turns and stops: her tail and her ears lag behind the gait's pose and come back to it once she stands, and no other
    // bone moves. An animal whose plan lets nothing hang loose has no chains.
    [Fact]
    public void Apply_ToAHind_SwingsHerTailAndEarsAlone()
    {
        var hind = Animal(AnimalPlan.RedDeerHind);
        var plan = ChainPlan.Of(hind);
        Assert.NotNull(plan);
        Assert.Null(ChainPlan.Of(Animal(Procedural.Tests.Creatures.TestAnimals.Barrel)));
        int[] loose = [hind.Names.IndexOf("tail"), hind.Names.IndexOf("left ear"), hind.Names.IndexOf("right ear")];
        Assert.DoesNotContain(-1, loose);
        var chains = new SwingingChains(hind.Skeleton, hind.Names, plan);
        var (plain, swung) = (new GaitDriver(hind.Skeleton, hind.Gait), new GaitDriver(hind.Skeleton, hind.Gait));
        var ground = new HillySurface(6_371_000, height: 0.6, length: 22);
        var most = new double[loose.Length];
        double3 up = new(0, 1, 0), heading = new(0, 0, 1);
        var (speed, turn) = (0.0, 0.0);
        for (var frame = 0; frame < 900; frame++)
        {
            // As gently as the sample's hinds: they gain and lose 0.7 m/s a second, and turn by 0.5 rad/s at most, gained at 0.6 rad/s2.
            speed = frame < 500 ? Math.Min(speed + (0.7 / 60), hind.Gait.Speed) : Math.Max(speed - (0.7 / 60), 0);
            turn = frame is > 200 and < 320 ? Math.Min(turn + (0.6 / 60), 0.5) : Math.Max(turn - (0.6 / 60), 0);
            up += heading * (speed / 60 / 6_371_000);
            up *= 1 / up.Length();
            heading = (heading * Math.Cos(turn / 60)) + (double3.Cross(up, heading) * Math.Sin(turn / 60));
            heading -= up * double3.Dot(heading, up);
            heading *= 1 / heading.Length();
            var motion = new CreatureMotion(up, heading, speed, turn);
            plain.Advance(ground, motion, 1.0 / 60);
            swung.Advance(ground, motion, 1.0 / 60);
            chains.Apply(swung.Pose, default, default, 1.0 / 60);
            for (var i = 0; i < hind.Skeleton.Bones.Length; i++)
            {
                var part = Array.IndexOf(loose, i);
                Assert.True(part >= 0 || swung.Pose.Bones[i] == plain.Pose.Bones[i], $"Frame {frame}: {hind.Names.All[i]} moved.");
                if (part >= 0)
                {
                    var angle = 2 * Math.Acos(Math.Min(1, Math.Abs(Quaternion.Dot(swung.Pose.Bones[i].Rotation, plain.Pose.Bones[i].Rotation))));
                    most[part] = Math.Max(most[part], angle);
                    Assert.True(frame < 899 || angle < 0.005, $"{hind.Names.All[i]} is still {angle:F3} rad off its place.");
                }
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Tail and ears swing by up to {string.Join(", ", most.Select(static a => $"{a * 180 / Math.PI:F1}"))} degrees.");
        Assert.All(most, static angle => Assert.InRange(angle, 0.01, 0.9));

        static Animal Animal(AnimalPlan plan) =>
            new AnimalGenerator().Generate(AnimalRecipe.From(plan, plan == AnimalPlan.RedDeerHind ? 1.05f : 0.7f, Seed.From(1)), new GenContext(new GenScratch(0)));
    }

    // A stiff rope that nobody poses anew goes back to how it was made, not to where it was drawn last.
    [Fact]
    public void Apply_WithPullBackAndNoGait_ComesBackToRest()
    {
        var (skeleton, names, chain) = Rope(Vector3.UnitX);
        var chains = new SwingingChains(skeleton, names, new ChainPlan { Chains = [chain], Joint = new ChainJoint { PullBack = 3, Drag = 4, Weight = 0, Air = 2 } });
        var pose = new Pose(skeleton);
        for (var frame = 0; frame < 400; frame++)
        {
            chains.Apply(pose, Down, frame < 60 ? new double3(0, 0, 10) : default, 1.0 / 60);
            Assert.True(frame != 59 || End(pose, chain).Z > 0.05f, $"The wind moved it by {End(pose, chain).Z:F3} m.");
        }

        Assert.True(Vector3.Distance(End(pose, chain), Vector3.UnitX) < 0.002f, $"It ends at {End(pose, chain)}.");
    }

    // Cloth of four chains, from the front, from the side and aslant, in light air and in a storm: it stays one piece. The way from chain to
    // chain never gets longer than cloth gives, nor so short that they pass through each other. What blows squarely against it lifts it more
    // than what blows along it.
    [Theory]
    [InlineData(0.5f, 0.3f, 0.5f)]
    [InlineData(0.1f, 0.8f, 0.35f)]
    public void Apply_LinkedInWind_StaysOnePieceOfCloth(float slack, float closest, float most)
    {
        var (skeleton, names, chains) = Cloth(strips: 4, bones: 6);
        var plan = new ChainPlan { Chains = chains, IsLinked = true, Slack = slack, Joint = new ChainJoint { Air = 1.7f, Drag = 0.5f, Flutter = 0.25f } };
        var lifts = new List<float>();
        foreach (var (x, z) in (ReadOnlySpan<(double, double)>)[(0, 5), (5, 0), (3.5, 3.5), (0, 25), (25, 0)])
        {
            var swinging = new SwingingChains(skeleton, names, plan);
            var pose = new Pose(skeleton);
            var (shortest, longest, lift, aside, highest) = (1f, 1f, 0f, 0f, float.MinValue);
            for (var frame = 0; frame < 600; frame++)
            {
                swinging.Apply(pose, Down, new double3(x, 0, z), 1.0 / 60);
                AssertLengths(skeleton, pose, chained: true);
                for (var strip = 1; strip < 4; strip++)
                {
                    for (var i = 0; i < 6; i++)
                    {
                        var share = Vector3.Distance(pose.Bones[(strip * 6) + i + 1].Position, pose.Bones[((strip - 1) * 6) + i + 1].Position) / 0.3f;
                        (shortest, longest) = (MathF.Min(shortest, share), MathF.Max(longest, share));
                    }
                }

                lift += frame >= 200 ? (pose.Bones[6].Position.Y + 2) / 400 : 0;
                aside = MathF.Max(aside, MathF.Abs(((pose.Bones[6].Position.X + pose.Bones[24].Position.X) / 2) - 0.45f));
                highest = MathF.Max(highest, MathF.Max(pose.Bones[6].Position.Y, pose.Bones[24].Position.Y));
            }

            Assert.True(longest < 1.05f && shortest > closest, $"In a wind of {x}, {z} its chains are {shortest:F2} to {longest:F2} times as far from each other as at rest.");

            // What blows squarely against it doesn't push it to the side, as a rack of loose slats would go; and a breeze doesn't throw it up to its beam.
            Assert.True(x > 0 || aside < most, $"In a wind of {x}, {z} its hem goes {aside:F2} m to the side.");
            Assert.True(z != 5 || highest < -0.5f, $"In a wind of {x}, {z} its hem goes up to {highest:F2} m from the beam.");
            lifts.Add(lift);
        }

        Assert.True(lifts[0] > lifts[1] + 0.05f && lifts[3] > lifts[0], $"It is lifted by {string.Join(", ", lifts.Select(static lift => lift.ToString("F2", null)))} m.");
    }

    // A body that goes away from the camera in the wind: its chains go over to their pose without a jump, stay there, don't switch to and fro, and swing again when it is near.
    [Fact]
    public void Apply_ToABodyTooSmallToSee_GoesOverToItsPoseAndBack()
    {
        const double Frame = 1.0 / 60;
        var (skeleton, names, chain) = Rope(-Vector3.UnitY);
        var plan = new ChainPlan { Chains = [chain], SwitchScreenHeight = 0.05f, Joint = new ChainJoint { PullBack = 1.5f, Drag = 2, Weight = 0, Air = 1 } };
        var (chains, pose) = (new SwingingChains(skeleton, names, plan), new Pose(skeleton));
        var wind = new double3(9, 0, 0);
        var fastest = 0f;
        float Blows(float height, double seconds)
        {
            chains.ScreenHeight = height;
            for (var at = 0.0; at < seconds; at += Frame)
            {
                var before = End(pose, chain);
                chains.Apply(pose, default, wind, Frame);
                fastest = MathF.Max(fastest, Vector3.Distance(before, End(pose, chain)) / (float)Frame);
                AssertLengths(skeleton, pose);
            }

            return End(pose, chain).X;
        }

        var near = Blows(1, 6);
        Assert.True(near > 0.1f, $"Near by it leans by {near} m.");
        var (own, _) = (fastest, fastest = 0);
        Assert.True(Blows(0.049f, SwingingChains.FadeSeconds / 2) > 0.1f * near, "It jumped to its pose.");
        Assert.Equal(0, Blows(0.049f, SwingingChains.FadeSeconds), 1e-4f);
        Assert.True(chains.IsAtRest);
        Assert.Equal(0, Blows(0.06f, 2), 1e-4f);
        Assert.Equal(near, Blows(0.07f, 6), 0.15f * near);
        Assert.True(fastest <= 1.05f * own, $"Its end went at {fastest} m/s, and at {own} when the wind first took it.");

        // One that is far off from the first isn't seen going there.
        var far = new SwingingChains(skeleton, names, plan) { ScreenHeight = 0.01f };
        var still = new Pose(skeleton);
        var rest = still.Bones.ToArray();
        far.Apply(still, default, wind, Frame);
        Assert.Equal(rest, still.Bones.ToArray());
    }

    // A mane on a neck that goes down by 70 degrees: it goes on hanging downwards, near by and far off, where a stiff one goes along with the neck. Without a pull nothing is down.
    [Theory]
    [InlineData(1, 1, 9.81, 0)]
    [InlineData(1, 0.01f, 9.81, 0)]
    [InlineData(0, 1, 9.81, 70)]
    [InlineData(1, 1, 0, 70)]
    public void Apply_OnWhatTilts_HangsOrGoesAlong(float hangs, float height, double pull, double degrees)
    {
        var (skeleton, names, chain) = Rope(-Vector3.UnitY);
        var plan = new ChainPlan { Chains = [chain], SwitchScreenHeight = 0.05f, Joint = new ChainJoint { PullBack = 3, Drag = 4, Weight = 0, Air = 0.3f, Hangs = hangs } };
        var (chains, pose) = (new SwingingChains(skeleton, names, plan) { ScreenHeight = height }, new Pose(skeleton));
        for (var frame = 0; frame < 300; frame++)
        {
            var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.Min(frame / 120f, 1) * 70 * MathF.PI / 180);
            for (var bone = 0; bone < skeleton.Bones.Length; bone++)
            {
                pose.Writable[bone] = new BoneTransform(Vector3.Transform(skeleton.Bones[bone].Position, tilt), tilt);
            }

            chains.Apply(pose, new double3(0, -pull, 0), default, 1.0 / 60);
            AssertLengths(skeleton, pose);
        }

        var way = Vector3.Normalize(End(pose, chain) - pose.Bones[names.IndexOf(chain.Bones[0])].Position);
        Assert.Equal(degrees, Math.Acos(Math.Clamp(-way.Y, -1, 1)) * 180 / Math.PI, 1.0);
    }

    [Fact]
    public void Apply_InWindAndMotion_AllocatesNothing()
    {
        var (skeleton, names, chain) = Rope(-Vector3.UnitY);
        var plan = new ChainPlan { Chains = [chain], Joint = new ChainJoint { PullBack = 1, Air = 2, Flutter = 0.25f }, Shapes = [new ChainShape("hook", new Vector3(0.1f, -0.5f, 0), new Vector3(0.1f, -0.9f, 0), 0.15f, 0.1f)] };
        var chains = new SwingingChains(skeleton, names, plan);
        var pose = new Pose(skeleton);
        Allocations.AssertNone(() =>
        {
            pose.Origin += new double3(0.01, 0, 0);
            chains.Apply(pose, Down, new double3(4, 0, 1), 1.0 / 60);
        }, runs: 200);
    }

    // 1 m of rope from a hook at the origin, in a direction.
    private static (Skeleton Skeleton, BoneNames Names, Chain Chain) Rope(Vector3 way)
    {
        ImmutableArray<string> names = [.. Enumerable.Range(1, Bones).Select(static i => $"rope{i}")];
        var skeleton = new Skeleton([new Bone(-1, Vector3.Zero), .. Enumerable.Range(0, Bones).Select(i => new Bone(i, way * ((float)i / Bones)))], []);
        return (skeleton, new BoneNames(["hook", .. names]), new Chain(names));
    }

    // Chains 30 cm apart on a beam, with bones of 40 cm.
    private static (Skeleton Skeleton, BoneNames Names, ImmutableArray<Chain> Chains) Cloth(int strips, int bones)
    {
        var names = Enumerable.Range(0, strips).Select(strip => Enumerable.Range(0, bones).Select(i => $"{strip}.{i}").ToImmutableArray()).ToArray();
        var places = Enumerable.Range(0, strips * bones).Select(n => new Bone(n % bones == 0 ? 0 : n, new Vector3(n / bones * 0.3f, n % bones * -0.4f, 0)));
        return (new Skeleton([new Bone(-1, Vector3.Zero), .. places], []), new BoneNames(["beam", .. names.SelectMany(static strip => strip)]), [.. names.Select(static strip => new Chain(strip))]);
    }

    private static Vector3 End(Pose pose, Chain chain)
    {
        var bones = pose.Skeleton.Bones;
        var (last, before) = (bones.Length - 1, bones.Length - 2);
        Assert.Equal(chain.Bones.Length, last);
        return pose.Bones[last].Position + Vector3.Transform(bones[last].Position - bones[before].Position, pose.Bones[last].Rotation);
    }

    private static void AssertLengths(Skeleton skeleton, Pose pose, bool chained = false)
    {
        for (var i = 1; i < pose.Bones.Length; i++)
        {
            var parent = skeleton.Bones[i].Parent;
            if (chained && parent == 0)
            {
                continue;
            }

            var length = Vector3.Distance(skeleton.Bones[i].Position, skeleton.Bones[parent].Position);
            Assert.Equal(length, Vector3.Distance(pose.Bones[i].Position, pose.Bones[parent].Position), 1e-5f);
        }
    }
}
