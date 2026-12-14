using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One rock per operation, per <see cref="RockShape"/> at its default budgets (M3 slice 9): the field on its grid,
/// surface nets, four simplified Detail Levels, the hull and the mass, on one thread with the Generation Scheduler's
/// 16 MiB of scratch. Each operation allocates its levels; this is worker work, not a hot path.
/// </summary>
internal sealed class RockGenerate(RockShape shape) : Benchmark
{
    private readonly RockGenerator _generator = new();
    private GenScratch _scratch = null!;
    private RockRecipe _recipe;
    private int _triangles;

    public override string Name => "Rock." + shape;

    public static Benchmark[] All() => [.. Enum.GetValues<RockShape>().Select(shape => (Benchmark)new RockGenerate(shape))];

    public override void Setup(BenchContext context)
    {
        _recipe = RockRecipe.From(shape, Seed.From((ulong)context.Seed));
        _scratch = new GenScratch(16 << 20);
    }

    public override void Invoke()
    {
        _scratch.Reset();
        _triangles += _generator.Generate(_recipe, new GenContext(_scratch)).Levels[0].Triangles;
    }
}
