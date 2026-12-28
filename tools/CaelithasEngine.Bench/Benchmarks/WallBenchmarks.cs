using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Structures;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// Twenty metres of dry stone wall per operation: its rocks, the layout and five stretches in four Detail Levels, on one
/// thread with the Generation Scheduler's 16 MiB of scratch. Worker work, not a hot path.
/// </summary>
internal sealed class WallGenerate : Benchmark
{
    private readonly WallGenerator _generator = new();
    private GenScratch _scratch = null!;
    private WallRecipe _recipe;
    private int _stones;

    public override string Name => "Wall.Generate20m";

    public override void Setup(BenchContext context)
    {
        _recipe = new WallRecipe(Seed.From((ulong)context.Seed), [.. Enumerable.Range(0, 21).Select(i => new WallPoint(new Vector3(i, 0, 0)))]);
        _scratch = new GenScratch(16 << 20);
    }

    public override void Invoke()
    {
        _scratch.Reset();
        _stones += _generator.Generate(_recipe, new GenContext(_scratch)).Stones.Length;
    }
}

/// <summary>
/// The whole watchtower of <see cref="StoneBuildings"/> per operation, in all its panels and Detail Levels, on one thread.
/// Worker work, not a hot path.
/// </summary>
internal sealed class StoneBuildingGenerate : Benchmark
{
    private readonly StoneBuildingGenerator _generator = new();
    private GenScratch _scratch = null!;
    private StoneBuildingRecipe _recipe;
    private int _stones;

    public override string Name => "StoneBuilding.GenerateWatchtower";

    public override void Setup(BenchContext context)
    {
        _recipe = StoneBuildings.Watchtower(Seed.From((ulong)context.Seed));
        _scratch = new GenScratch(16 << 20);
    }

    public override void Invoke()
    {
        _scratch.Reset();
        _stones += _generator.Generate(_recipe, new GenContext(_scratch)).Stones.Length;
    }
}
