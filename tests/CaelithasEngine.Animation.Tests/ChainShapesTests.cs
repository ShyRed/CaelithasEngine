using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Animation.Tests;

/// <summary>What chains bump against: the body they hang on.</summary>
public sealed class ChainShapesTests
{
    private const double Radius = 6_371_000;
    private const int Strips = 5;
    private const int Bones = 5;

    // The deepest a chain's middle line may get into a shape for a moment, in metres.
    private const float Inside = 0.005f;

    private static readonly double3 Down = new(0, -9.81, 0);
    private static readonly Lazy<Human> Person = new(static () => new HumanGenerator().Generate(HumanRecipe.From(height: 1.74f, Seed.From(7)), new GenContext(new GenScratch(64 << 20))));

    // Two unlike things on somebody who runs, turns at once by a quarter or right about, or has the wind behind, running or standing: a cloak of linked chains to the knee,
    // and a lantern on a belt, heavy and thick. Without shapes both go deep into the legs, so these are the cases that tell.
    [Theory]
    [InlineData("cloak", "wind from behind", 60, false)]
    [InlineData("cloak", "wind from behind", 60, true)]
    [InlineData("cloak", "wind from behind", 30, true)]
    [InlineData("cloak", "quarter turns", 60, true)]
    [InlineData("cloak", "standing in wind", 60, true)]
    [InlineData("cloak", "right about", 60, true)]
    [InlineData("lantern", "quarter turns", 60, false)]
    [InlineData("lantern", "quarter turns", 60, true)]
    public void Apply_OnAPersonWhoMoves_StaysOutOfThem(string what, string move, int rate, bool hasShapes)
    {
        var person = Person.Value;
        var (skeleton, names, plan) = what == "cloak" ? Cloak(person) : Lantern(person);
        var swinging = new SwingingChains(skeleton, names, hasShapes ? plan : plan with { Shapes = [] });
        var driver = new GaitDriver(skeleton, new StrideClips(skeleton, names).Add(1.4f, StrideClipsTests.Clip("walk")).Add(3, StrideClipsTests.Clip("run")));
        var ground = new HillySurface(Radius, height: 0.02, length: 22);
        var (up, heading, velocity, turning) = (new double3(0, 1, 0), new double3(0, 0, 1), default(double3), 0.0);
        var (deepest, longest, seconds) = (float.MinValue, 0f, 1.0 / rate);
        var (shakes, ends, went) = (0f, new Vector3[Strips * Bones], new Vector3[Strips * Bones]);
        for (var frame = 0; frame < 7 * rate; frame++)
        {
            var t = frame * seconds;
            var (speed, way) = move switch
            {
                "quarter turns" => (3.0, Math.Floor(t / 1.5) * Math.PI / 2),
                "right about" => (t % 2 < 0.3 ? 1.4 : 0, Math.Floor(t / 2) * Math.PI),
                "standing in wind" => (0, 0),
                _ => (3.0, 0),
            };

            // As the sample's player: 12 m/s2, and a spring that turns the body to where it goes.
            var change = (new double3(Math.Sin(way), 0, Math.Cos(way)) * speed) - velocity;
            velocity += change * Math.Min(1, 12 * seconds / Math.Max(change.Length(), 1e-9));
            velocity -= up * double3.Dot(velocity, up);
            var goes = velocity.Length() > 0.1 ? velocity : heading;
            turning += ((100 * Math.Atan2(double3.Dot(double3.Cross(heading, goes), up), double3.Dot(heading, goes))) - (20 * turning)) * seconds;
            up = Unit(up + (velocity * (seconds / Radius)));
            heading = (heading * Math.Cos(turning * seconds)) + (double3.Cross(up, heading) * Math.Sin(turning * seconds));
            heading = Unit(heading - (up * double3.Dot(heading, up)));
            driver.Advance(ground, new CreatureMotion(up, heading, double3.Dot(velocity, heading), turning), seconds);
            swinging.Apply(driver.Pose, up * -9.81, move is "wind from behind" or "standing in wind" ? new double3(0, 0, 7) : default, seconds);
            if (t < 1)
            {
                continue;
            }

            var bones = driver.Pose.Bones;
            for (var c = 0; c < plan.Chains.Length; c++)
            {
                for (var i = 0; i < plan.Chains[c].Bones.Length; i++)
                {
                    var (begin, end) = (bones[names.IndexOf(plan.Chains[c].Bones[i])].Position, End(plan.Chains[c], i, bones, names));
                    for (var k = 1; k <= 4; k++)
                    {
                        deepest = MathF.Max(deepest, Depth(Vector3.Lerp(begin, end, k / 4f), bones, plan.Shapes, names));
                    }

                    // How much its way changes from Frame to Frame.
                    var joint = (c * Bones) + i;
                    shakes += t > 2 ? Vector3.Distance(end - ends[joint], went[joint]) / (5 * rate * plan.Chains.Length * plan.Chains[c].Bones.Length) : 0;
                    (ends[joint], went[joint]) = (end, end - ends[joint]);
                    if (c > 0 && plan.IsLinked)
                    {
                        var rest = Vector3.Distance(CloakAt(person, c, i + 1), CloakAt(person, c - 1, i + 1));
                        longest = MathF.Max(longest, Vector3.Distance(end, End(plan.Chains[c - 1], i, bones, names)) / rest);
                    }
                }
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{what}, {move}, {rate}, {hasShapes}: {deepest * 100:F1} cm inside, threads up to {longest:F2}, shakes {shakes * 1000:F2} mm");
        Assert.True(hasShapes ? deepest < Inside : deepest > 0.05f, $"It gets {deepest * 100:F1} cm into the body.");
        Assert.True(move != "standing in wind" || shakes < 0.001f, $"Its joints tremble by {shakes * 1000:F1} mm a Frame.");
        Assert.True(!hasShapes || longest < 1.1f, $"Its chains get {longest:F2} times as far from each other as at rest.");
    }

    // A rope that lies aslant on a ball comes to rest there, stays at rest while the body creeps, and falls once the ball is taken away.
    [Fact]
    public void Apply_OnAShapeThatIsTakenAway_RestsAndThenFalls()
    {
        ImmutableArray<string> rope = [.. Enumerable.Range(0, 10).Select(static i => $"rope{i}")];
        var skeleton = new Skeleton([new Bone(-1, Vector3.Zero), new Bone(0, new Vector3(0.05f, -0.6f, 0)), .. Enumerable.Range(0, 10).Select(static i => new Bone(i == 0 ? 0 : i + 1, new Vector3(0, i * -0.1f, 0)))], []);
        var plan = new ChainPlan { Chains = [new Chain(rope)], Joint = new ChainJoint { Drag = 1 }, Shapes = [new ChainShape("ball", Vector3.Zero, Vector3.Zero, 0.2f, 0.2f)] };
        var chains = new SwingingChains(skeleton, new BoneNames(["hook", "ball", .. rope]), plan);
        var pose = new Pose(skeleton);
        for (var frame = 0; frame < 60 * 30 && !chains.IsAtRest; frame++)
        {
            chains.Apply(pose, Down, default, 1.0 / 60);
        }

        Assert.True(chains.IsAtRest);
        var still = pose.Bones.ToArray();
        Assert.InRange(still.Skip(2).Min(bone => Vector3.Distance(bone.Position, still[1].Position)), 0.195f, 0.23f);

        // The body creeps by 8 cm, too slowly to wake it: the same bits, and a breath of wind afterwards doesn't throw it by all that way.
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

        Assert.True(Vector3.Distance(still[^1].Position, pose.Bones[^1].Position) < 0.002f, $"Woken by a breath of wind it is at {pose.Bones[^1].Position}, after {still[^1].Position}.");

        for (var frame = 0; frame < 60 * 30 && (frame < 60 || !chains.IsAtRest); frame++)
        {
            pose.Writable[1] = pose.Bones[1] with { Position = new Vector3(1, -0.6f, 0) };
            chains.Apply(pose, Down, default, 1.0 / 60);
        }

        Assert.True(MathF.Abs(pose.Bones[^1].Position.X) < 0.01f, $"Its end hangs at {pose.Bones[^1].Position}.");
    }

    // From the shoulders to the knee, round the back, wider below; the shapes are those of somebody in a tunic.
    private static (Skeleton Skeleton, BoneNames Names, ChainPlan Plan) Cloak(Human person)
    {
        var cloth = new ChainJoint { Air = 1.2f, Drag = 0.8f, Flutter = 0.15f, Radius = 0.03f };
        var bones = ImmutableArray.CreateBuilder<Bone>();
        var chains = ImmutableArray.CreateBuilder<Chain>();
        for (var c = 0; c < Strips; c++)
        {
            for (var i = 0; i < Bones; i++)
            {
                bones.Add(new Bone(i == 0 ? person.Names.IndexOf("upperChest") : person.Skeleton.Bones.Length + bones.Count - 1, CloakAt(person, c, i)));
            }

            chains.Add(new Chain([.. Enumerable.Range(0, Bones).Select(i => $"cloak{c}.{i}")], CloakAt(person, c, Bones) - CloakAt(person, c, Bones - 1),
                [cloth with { PullBack = 3, Drag = 3 }, .. Enumerable.Repeat(cloth, Bones - 1)]));
        }

        var (hips, spine) = (At(person, "hips"), At(person, "spine"));
        var lift = new Vector3(0, 0.02f, 0);
        ImmutableArray<ChainShape> shapes =
        [
            new("spine", Vector3.Zero, At(person, "upperChest") - spine + new Vector3(0, 0.08f, 0), 0.14f, 0.14f),
            new("hips", At(person, "leftUpperLeg") - hips + lift, At(person, "rightUpperLeg") - hips + lift, 0.13f, 0.13f),
            .. Legs(person, thigh: 0.155f, calf: 0.065f, hem: 0.57f),
        ];
        return Wearing(person, bones, new ChainPlan { Chains = chains.ToImmutable(), IsLinked = true, Slack = 0.2f, Shapes = shapes });
    }

    // On a strap in front of the left hip, against bare legs. The belt is above the thighs even when a sharp turn throws one up to level: what hangs
    // from inside a leg can't be kept out of it.
    private static (Skeleton Skeleton, BoneNames Names, ChainPlan Plan) Lantern(Human person)
    {
        var belt = At(person, "leftUpperLeg") + new Vector3(0, 0.12f, 0.15f);
        var strap = new Vector3(0, -0.15f, 0);
        var bones = ImmutableArray.CreateBuilder<Bone>();
        bones.Add(new Bone(person.Names.IndexOf("hips"), belt));
        bones.Add(new Bone(person.Skeleton.Bones.Length, belt + strap));
        var chain = new Chain(["strap", "lantern"], new Vector3(0, -0.2f, 0), [new ChainJoint(), new ChainJoint { Mass = 50, Radius = 0.06f, Drag = 0.5f }]);
        return Wearing(person, bones, new ChainPlan { Chains = [chain], Shapes = [.. Legs(person, thigh: 0.08f, calf: 0.06f, hem: At(person, "leftLowerLeg").Y)] });
    }

    private static IEnumerable<ChainShape> Legs(Human person, float thigh, float calf, float hem)
    {
        foreach (var side in (string[])["left", "right"])
        {
            var (hip, knee, foot) = (At(person, side + "UpperLeg"), At(person, side + "LowerLeg"), At(person, side + "Foot"));
            yield return new(side + "UpperLeg", new Vector3(0, 0, 0.02f), ((knee - hip) * ((hip.Y - hem) / (hip.Y - knee.Y))) + new Vector3(0, 0, 0.02f), thigh, thigh);
            yield return new(side + "LowerLeg", Vector3.Zero, foot - knee, calf, calf);
        }
    }

    private static (Skeleton Skeleton, BoneNames Names, ChainPlan Plan) Wearing(Human person, IEnumerable<Bone> bones, ChainPlan plan) =>
        (new Skeleton([.. person.Skeleton.Bones, .. bones], person.Skeleton.Legs, person.Skeleton.Head), new BoneNames([.. person.Names.All, .. plan.Chains.SelectMany(static chain => chain.Bones)]), plan);

    private static Vector3 CloakAt(Human person, int strip, int joint)
    {
        var along = joint / (float)Bones;
        var (sin, cos) = MathF.SinCos(1.25f * ((2f * strip / (Strips - 1)) - 1));
        var height = float.Lerp(At(person, "leftUpperArm").Y + 0.05f, At(person, "leftLowerLeg").Y, along);
        return new Vector3(sin * (0.17f + (0.16f * along)), height, At(person, "upperChest").Z - (cos * (0.17f + (0.15f * along))) + 0.02f);
    }

    private static Vector3 At(Human person, string bone) => person.Skeleton.Bones[person.Names.IndexOf(bone)].Position;

    private static Vector3 End(Chain chain, int joint, ReadOnlySpan<BoneTransform> bones, BoneNames names)
    {
        ref readonly var bone = ref bones[names.IndexOf(chain.Bones[Math.Min(joint + 1, chain.Bones.Length - 1)])];
        return joint + 1 < chain.Bones.Length ? bone.Position : bone.Position + Vector3.Transform(chain.Tip, bone.Rotation);
    }

    private static float Depth(Vector3 at, ReadOnlySpan<BoneTransform> bones, ImmutableArray<ChainShape> shapes, BoneNames names)
    {
        var deepest = float.MinValue;
        foreach (var shape in shapes)
        {
            ref readonly var on = ref bones[names.IndexOf(shape.Bone)];
            var (from, to) = (on.Position + Vector3.Transform(shape.From, on.Rotation), on.Position + Vector3.Transform(shape.To, on.Rotation));
            var share = Math.Clamp(Vector3.Dot(at - from, to - from) / (to - from).LengthSquared(), 0, 1);
            deepest = MathF.Max(deepest, float.Lerp(shape.FromRadius, shape.ToRadius, share) - Vector3.Distance(at, Vector3.Lerp(from, to, share)));
        }

        return deepest;
    }

    private static double3 Unit(double3 v) => v / v.Length();
}
