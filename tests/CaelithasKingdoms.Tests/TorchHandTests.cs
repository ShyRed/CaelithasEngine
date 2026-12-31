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
