using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// What a person who goes along costs a Frame of 1/60 s (<see cref="GaitDriver"/>), on level ground whose height costs nothing: <c>Animation.PersonByClips</c> by a recorded walk and run half way
/// between the two, where both are read and mixed, and <c>Animation.PersonByGait</c> at the same speed by the gait alone.
/// </summary>
internal sealed class WalkingPerson(bool isByClips) : Benchmark
{
    private const int Frames = 200;
    private const double Speed = 2.2;

    private readonly Level _ground = new();
    private GaitDriver _driver = null!;
    private double _way;

    public override string Name => isByClips ? "Animation.PersonByClips" : "Animation.PersonByGait";

    public override int OperationsPerInvoke => Frames;

    public override void Setup(BenchContext context)
    {
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)), new GenContext(new GenScratch(0)));
        _driver = isByClips
            ? new GaitDriver(human.Skeleton, new StrideClips(human.Skeleton, human.Names).Add(1.4f, Clip("walk")).Add(3, Clip("run")))
            : new GaitDriver(human.Skeleton, [human.Gait, .. human.Faster]);
        for (var i = 0; i < 10; i++)
        {
            Invoke();
        }
    }

    public override void Invoke()
    {
        for (var i = 0; i < Frames; i++)
        {
            _way += Speed / 60;
            var (sin, cos) = Math.SinCos(_way / _ground.Radius);
            _driver.Advance(_ground, new CreatureMotion(new double3(0, cos, sin), new double3(0, -sin, cos), Speed), 1.0 / 60);
        }
    }

    // The two strides that the animation tests hold bodies against (tests/CaelithasEngine.Animation.Tests/Assets/strides/README.md).
    private static ClipFile Clip(string name) =>
        ClipFile.TryRead(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "strides", name + ".clip")), out var clip, out var problem) ? clip : throw new InvalidDataException(problem);

    private sealed class Level : ISurface
    {
        public double Radius => 6_371_000;

        public bool IsForLookingOnly => false;

        public HeightRange Bounds(NodeId node) => new(-1, 1);

        public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

        public void Build(NodeId node, SurfaceChunk chunk) => throw new NotSupportedException();

        public SurfaceSample Sample(double3 direction) => new(0, direction / direction.Length());
    }
}
