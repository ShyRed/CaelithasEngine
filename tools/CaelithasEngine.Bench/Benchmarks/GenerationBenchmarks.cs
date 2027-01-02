using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// The Generation Scheduler's own cost: 64 Recipes per invoke, each requested twice (the second merges), on the default
/// two threads with no cache, then integrated. The Generator only returns its Seed, so this times keys, merging, the
/// threads' hand-off and Integration, not generation. One operation is one Recipe.
/// </summary>
internal sealed class GenerationRequest64 : Benchmark
{
    private const int RecipesPerInvoke = 64;

    private readonly CountingSink _sink = new();
    private GenerationScheduler? _scheduler;
    private GeneratorRequests<SeedRecipe, ulong>? _requests;
    private ulong _next;

    public override string Name => "Generation.Request64";

    public override int OperationsPerInvoke => RecipesPerInvoke;

    public override void Setup(BenchContext context)
    {
        _scheduler = new GenerationScheduler(new GenerationOptions { Priority = ThreadPriority.Normal, ScratchBytes = 0 });
        _requests = _scheduler.Add(new SeedGenerator(), _sink);
    }

    public override void Invoke()
    {
        var requests = _requests!;
        var target = _sink.Count + RecipesPerInvoke;
        for (var i = 0; i < RecipesPerInvoke; i++)
        {
            var recipe = new SeedRecipe(_next++);
            requests.Request(recipe, priority: i % 7, out _);
            requests.Request(recipe, priority: i % 5, out _);
        }

        var spinner = default(SpinWait);
        while (_sink.Count < target)
        {
            if (_scheduler!.Integrate() == 0)
            {
                spinner.SpinOnce();
            }
        }
    }

    public override void Dispose()
    {
        _scheduler?.Dispose();
        base.Dispose();
    }

    internal readonly record struct SeedRecipe(Seed Seed) : IRecipe
    {
        public void Write(ref RecipeWriter writer) => writer.Write(Seed);
    }

    internal sealed class SeedGenerator(int pausePoints = 0) : Generator<SeedRecipe, ulong>
    {
        public override string Id => "bench-seed";

        public override int Version => 1;

        public override ulong Generate(in SeedRecipe recipe, in GenContext context)
        {
            for (var i = 0; i < pausePoints; i++)
            {
                context.PausePoint();
            }

            return recipe.Seed.Value;
        }
    }

    internal sealed class CountingSink : IGenerationSink<SeedRecipe, ulong>
    {
        public long Count { get; private set; }

        public void Integrate(UInt128 key, in SeedRecipe recipe, ulong output) => Count++;
    }
}

/// <summary>A pause point that nothing waits at (<see cref="GenContext.PausePoint"/>), inside a Generator's run: what every
/// check for a cancel and every chunk edge costs. One operation is one pause point.</summary>
internal sealed class GenerationPausePoint : Benchmark
{
    private const int PausePoints = 1 << 16;

    private readonly GenerationRequest64.CountingSink _sink = new();
    private GenerationScheduler? _scheduler;
    private GeneratorRequests<GenerationRequest64.SeedRecipe, ulong>? _requests;
    private ulong _next;

    public override string Name => "Generation.PausePoint";

    public override int OperationsPerInvoke => PausePoints;

    public override void Setup(BenchContext context)
    {
        _scheduler = new GenerationScheduler(new GenerationOptions { Priority = ThreadPriority.Normal, ScratchBytes = 0 });
        _requests = _scheduler.Add(new GenerationRequest64.SeedGenerator(PausePoints), _sink);
    }

    public override void Invoke()
    {
        _requests!.Request(new GenerationRequest64.SeedRecipe(_next++), priority: 0, out _);
        var spinner = default(SpinWait);
        while (_scheduler!.Integrate() == 0)
        {
            // Never asleep: Windows' timer step would be most of what is measured.
            spinner.SpinOnce(sleep1Threshold: -1);
        }
    }

    public override void Dispose()
    {
        _scheduler?.Dispose();
        base.Dispose();
    }
}
