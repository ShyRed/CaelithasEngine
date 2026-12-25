using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>One whole body from its request to its coarse map, on a pool that does nothing else and without a cache:
/// <c>BodyBake.Threads1</c> and <c>BodyBake.Threads4</c>, and only to its shape from afar, <c>BodyBake.Shape4</c>. Four is
/// what play has.</summary>
internal sealed class BodyBakeWhole(string name, int threads, bool onlyShape = false) : Benchmark
{
    private GenerationPool? _pool;
    private BodyBakes? _bakes;

    public override string Name => name;

    public BodyMap? Map { get; private set; }

    public static Benchmark[] All() => [new BodyBakeWhole("BodyBake.Threads1", 1), new BodyBakeWhole("BodyBake.Threads4", 4), new BodyBakeWhole("BodyBake.Shape4", 4, onlyShape: true)];

    public override void Setup(BenchContext context)
    {
        _pool = new GenerationPool(new GenerationPoolOptions { Threads = threads, TeamThreads = threads, Priority = ThreadPriority.Normal });
        _bakes = new BodyBakes(_pool);
    }

    public override void Invoke()
    {
        var body = _bakes!.Request(new BodyRecipe { Seed = 1 });
        var spinner = default(SpinWait);
        while (body.State == BodyBakeState.Baking && !(onlyShape && body.Shape is not null))
        {
            _bakes.Integrate();
            spinner.SpinOnce();
        }

        Map = (onlyShape ? body.Shape : body.Coarse) ?? throw new InvalidOperationException($"The Bake ended {body.State}.");
        body.Cancel();
    }

    public override void Dispose()
    {
        _bakes?.Dispose();
        _pool?.Dispose();
        base.Dispose();
    }
}
