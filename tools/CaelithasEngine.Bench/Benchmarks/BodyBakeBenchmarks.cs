using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>One whole body from its request to its coarse map, on a pool that does nothing else and without a cache:
/// <c>BodyBake.Threads1</c> and <c>BodyBake.Threads4</c>.</summary>
internal sealed class BodyBakeWhole(int threads) : Benchmark
{
    private GenerationPool? _pool;
    private BodyBakes? _bakes;

    public override string Name => threads == 1 ? "BodyBake.Threads1" : "BodyBake.Threads4";

    public BodyMap? Coarse { get; private set; }

    public static Benchmark[] All() => [new BodyBakeWhole(1), new BodyBakeWhole(4)];

    public override void Setup(BenchContext context)
    {
        _pool = new GenerationPool(new GenerationPoolOptions { Threads = threads, TeamThreads = threads, Priority = ThreadPriority.Normal });
        _bakes = new BodyBakes(_pool);
    }

    public override void Invoke()
    {
        var body = _bakes!.Request(new BodyRecipe { Seed = 1 });
        var spinner = default(SpinWait);
        while (body.State == BodyBakeState.Baking)
        {
            _bakes.Integrate();
            spinner.SpinOnce();
        }

        Coarse = body.Coarse ?? throw new InvalidOperationException($"The Bake ended {body.State}.");
    }

    public override void Dispose()
    {
        _bakes?.Dispose();
        _pool?.Dispose();
        base.Dispose();
    }
}
