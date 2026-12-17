using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Leaves;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One 2 × 2 leaf atlas at 1024² per operation, per species (nature foundation N5a): <c>Leaf.&lt;Species&gt;</c> runs
/// the <see cref="LeafGenerator"/> to its float maps, as a generation worker does for a bush's single-leaf atlas. Each
/// operation allocates its maps; this is worker work, not a hot path.
/// </summary>
internal sealed class LeafGenerate(string species) : Benchmark
{
    private readonly LeafGenerator _generator = new();
    private LeafRecipe _recipe;
    private GenContext _context;
    private int _bytes;

    public override string Name => "Leaf." + species;

    public static Benchmark[] All() => [new LeafGenerate("Broadleaf"), new LeafGenerate("Birch")];

    public override void Setup(BenchContext context)
    {
        var seed = Seed.From((ulong)context.Seed);
        _recipe = (species == "Birch" ? LeafSpecies.Birch(seed) : LeafSpecies.Broadleaf(seed)) with { Size = 1024, Cells = 2 };
        _context = new GenContext(new GenScratch(0));
    }

    public override void Invoke() => _bytes += _generator.Generate(_recipe, _context).Height.Length;
}
