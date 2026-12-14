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

    private readonly record struct SeedRecipe(Seed Seed) : IRecipe
    {
        public void Write(ref RecipeWriter writer) => writer.Write(Seed);
    }

    private sealed class SeedGenerator : Generator<SeedRecipe, ulong>
    {
        public override string Id => "bench-seed";

        public override int Version => 1;

        public override ulong Generate(in SeedRecipe recipe, in GenContext context) => recipe.Seed.Value;
    }

    private sealed class CountingSink : IGenerationSink<SeedRecipe, ulong>
    {
        public long Count { get; private set; }

        public void Integrate(UInt128 key, in SeedRecipe recipe, ulong output) => Count++;
    }
}
