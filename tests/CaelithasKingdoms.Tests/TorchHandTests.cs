using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Universe.Surfaces;
using CaelithasKingdoms.Game;

namespace CaelithasKingdoms.Tests;

public sealed class TorchHandTests
{
    private const double Radius = 6_371_000;

    // Whoever carries it, the torch stays in the fist through a walk, calculated or recorded (by), and through a run: upright, on the right and ahead, its flame above the hand and off the head. Fingertips and
    // thumb lie against the stick, not in it and not beside it. A trunk that runs leans ahead and turns with each step, and the torch with it.
    [Theory]
    [InlineData(1.55f, 0f)]
    [InlineData(1.85f, 1f)]
    [InlineData(1.55f, 0f, 1.4)]
    [InlineData(1.85f, 1f, 1.4)]
    [InlineData(1.55f, 0f, 3.5)]
    [InlineData(1.85f, 1f, 3.5)]
    public void A_torch_stands_in_the_fist_and_burns_off_the_head(float height, float build, double by = 0)
    {
        var human = new HumanGenerator().Generate(HumanRecipe.From(height, Seed.From(3)) with { Male = build, Muscle = build, Weight = build }, new GenContext(new GenScratch(0)));
        var hand = new TorchHand(human);
        var driver = by == 0 ? new GaitDriver(human.Skeleton, human.Gait) : new GaitDriver(human.Skeleton, new StrideClips(human.Skeleton, human.Names).Add(1.4f, Stride("walk")).Add(3, Stride("run")));
        var (speed, upright, aside) = by switch { 0 => (human.Gait.Speed, 0.93, 0.1), 3.5 => (by, 0.9, 0.07), _ => (by, 0.93, 0.1) };
        var layers = new PoseLayers(human.Skeleton, human.Names);
        layers.Add(HumanoidBones.RightUpperArm).Play(hand.Arm, fade: 0);
        var (up, ahead) = (new double3(0, 1, 0), new double3(0, 0, 1));
        var (sin, cos) = Math.SinCos(speed / 60 / Radius);
        for (var frame = 0; frame < 240; frame++)
        {
            (up, ahead) = ((up * cos) + (ahead * sin), (ahead * cos) - (up * sin));
            driver.Advance(new Flat(), new CreatureMotion(up, ahead, speed, 0), 1 / 60.0);
            layers.Apply(driver.Pose, 1 / 60.0);
            var (flame, way) = hand.Hold(driver.Pose);
            var (head, wrist) = (At(HumanoidBones.Head), At(HumanoidBones.RightHand));
            var right = double3.Cross(ahead, up);
            Assert.InRange(double3.Dot(way, up), upright, 1);
            Assert.True(double3.Dot(way, right) > 0, $"Frame {frame}: it leans to the head");
            Assert.InRange((flame - head).Length() / height, 0.25, 0.5);
            Assert.True(double3.Dot(flame - head, right) > aside && double3.Dot(flame - head, ahead) > 0.2 && double3.Dot(flame - wrist, up) > 0.25, $"Frame {frame}: the flame is at {flame - head} from the head");
            foreach (var finger in (string[])["rightIndexDistal", "rightMiddleDistal", "rightThumbDistal"])
            {
                var from = At(finger) - flame;
                var off = (from - (way * double3.Dot(from, way))).Length();
                Assert.True(off is > 0.012 and < 0.045, $"Frame {frame}: {finger} is {off * 100:F1} cm off the middle of the stick");
            }
        }

        double3 At(string bone) => driver.Pose.Place(human.Names.IndexOf(bone), default, Quaternion.Identity).Position;
    }

    // Who stands with a staff keeps the fist round it for a minute, breathing and shifting their weight from leg to leg, while the staff stays where it stands: on the ground, on the right and off the head. The fist slides neither along it nor
    // round it. The arm is a guard's in a photograph of 1930: elbow low and out, forearm steep, hand about at the shoulder's height, and wrist and forearm in one line but for some 10 degrees.
    [Theory]
    [InlineData(1.55f, 0f, 0.013f)]
    [InlineData(1.85f, 1f, 0.018f)]
    public void A_fist_stays_round_a_staff_that_stands(float height, float build, float radius)
    {
        var human = new HumanGenerator().Generate(HumanRecipe.From(height, Seed.From(3)) with { Male = build, Muscle = build, Weight = build }, new GenContext(new GenScratch(0)));
        var (driver, layers) = (new GaitDriver(human.Skeleton, human.Gait), new PoseLayers(human.Skeleton, human.Names));
        var hand = new StaffHand(human, radius);
        var rest = new RestMovements(human.Skeleton, human.Names, new RestPlan { Breath = new RestBreath(), Weight = new RestWeight(), Movements = [] }, Seed.From(8));
        layers.Add(HumanoidBones.RightUpperArm).Play(hand.Arm, fade: 0);
        var (up, ahead) = (new double3(0, 1, 0), new double3(0, 0, 1));
        var stands = new CreatureMotion(up, ahead, 0, 0);
        driver.Advance(new Flat(), stands, 0);
        hand.Stand(driver.Pose, ahead, new Flat());
        var (foot, turn) = hand.Staff;
        Assert.Equal(Radius, foot.Length(), 0.001);
        var way = new double3(2 * ((turn.X * turn.Y) - (turn.W * turn.Z)), 1 - (2 * ((turn.X * turn.X) + (turn.Z * turn.Z))), 2 * ((turn.Y * turn.Z) + (turn.W * turn.X)));
        var (right, wristBone) = (double3.Cross(ahead, up), human.Names.IndexOf(HumanoidBones.RightHand));
        var (held, stuck) = (default(double3), default(double3));
        for (var frame = 0; frame < 60 * 60; frame++)
        {
            driver.Advance(new Flat(), stands, 1 / 60.0);
            rest.Stand(driver.Pose, 1 / 60.0);
            layers.Apply(driver.Pose, 1 / 60.0);
            hand.Apply(driver.Pose, 1 / 60.0);
            var grip = driver.Pose.Place(wristBone, hand.Grip, Quaternion.Identity).Position;
            var along = driver.Pose.Place(wristBone, hand.Grip + hand.Stick, Quaternion.Identity).Position - grip;
            Assert.True(double3.Dot(along, way) > 0.9999, $"Frame {frame}: the fist is turned off the staff");
            Assert.True(Off(grip) < 0.002, $"Frame {frame}: the fist is {Off(grip) * 1000:F1} mm off the staff");
            Assert.True(Off(At(HumanoidBones.Head)) > 0.15 * height, $"Frame {frame}: the staff is at the head");
            var (shoulder, elbow, wrist) = (At(HumanoidBones.RightUpperArm), At(HumanoidBones.RightLowerArm), At(HumanoidBones.RightHand));
            Assert.True(double3.Dot(shoulder - elbow, up) > 0.08 * height && double3.Dot(elbow - shoulder, right) > 0 && double3.Dot(wrist - elbow, up) > 0, $"Frame {frame}: the arm isn't at ease");
            Assert.InRange(double3.Dot(grip - shoulder, up) / height, -0.02, 0.1);

            // As the bones of forearm and hand lie at rest, hanging straight.
            var bones = human.Skeleton.Bones;
            var rests = Vector3.Normalize(bones[wristBone].Position - bones[human.Names.IndexOf(HumanoidBones.RightLowerArm)].Position);
            var straight = driver.Pose.Place(wristBone, rests, Quaternion.Identity).Position - wrist;
            var fore = (wrist - elbow) * (1 / (wrist - elbow).Length());
            Assert.True(double3.Dot(fore, straight) > Math.Cos(13 * Math.PI / 180), $"Frame {frame}: the wrist is bent by {Math.Acos(double3.Dot(fore, straight)) * 180 / Math.PI:F0} degrees");

            // Seen from the front, as the photograph shows it: 53 and 71 degrees there, to about 10.
            Assert.InRange(Math.Atan2(double3.Dot(fore, up), Math.Abs(double3.Dot(fore, right))) * 180 / Math.PI, 45, 80);

            // A mark on the staff at the thumb stays at the thumb.
            var (stands_, turns) = hand.Staff;
            var mark = Inverse(turns, driver.Pose.Place(wristBone, hand.Grip + new Vector3(0, 0, 0.02f), Quaternion.Identity).Position - stands_);
            (held, stuck) = frame == 0 ? (grip, mark) : (held, stuck);
            Assert.True((grip - held).Length() < 0.002 && (mark - stuck).Length() < 0.002, $"Frame {frame}: the fist slides on the staff");
        }

        double3 At(string bone) => driver.Pose.Place(human.Names.IndexOf(bone), default, Quaternion.Identity).Position;

        static double3 Inverse(doubleQuat turn, double3 v)
        {
            var axis = new double3(-turn.X, -turn.Y, -turn.Z);
            var twice = double3.Cross(axis, v) * 2;
            return v + (twice * turn.W) + double3.Cross(axis, twice);
        }

        double Off(double3 place)
        {
            var from = place - foot;
            return (from - (way * double3.Dot(from, way))).Length();
        }
    }

    private static ClipFile Stride(string name) =>
        ClipFile.TryRead(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "strides", name + ".clip")), out var clip, out var problem) ? clip : throw new InvalidDataException(problem);

    private sealed class Flat : ISurface
    {
        public double Radius => TorchHandTests.Radius;

        public bool IsForLookingOnly => false;

        public HeightRange Bounds(NodeId node) => new(0, 0);

        public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

        public void Build(NodeId node, SurfaceChunk chunk) => throw new NotSupportedException();

        public SurfaceSample Sample(double3 direction) => new(0, direction);
    }
}
