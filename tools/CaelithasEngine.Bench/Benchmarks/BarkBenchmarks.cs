using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bark;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One bark tile at 1024² per operation, per species (nature foundation N5c): <c>Bark.&lt;Species&gt;</c> runs the
/// <see cref="BarkGenerator"/> to its float maps, as a generation worker does for a tree's bark. Each operation
/// allocates its maps; this is worker work, not a hot path.
/// </summary>
internal sealed class BarkGenerate(string species) : Benchmark
{
    private readonly BarkGenerator _generator = new();
    private BarkRecipe _recipe;
    private GenContext _context;
    private int _bytes;

    public override string Name => "Bark." + species;

    public static Benchmark[] All() => [new BarkGenerate("Broadleaf"), new BarkGenerate("Birch"), new BarkGenerate("Conifer"), new BarkGenerate("Furrowed")];

    public override void Setup(BenchContext context)
    {
        var seed = Seed.From((ulong)context.Seed);
        var recipe = species switch
        {
            "Birch" => BarkSpecies.Birch(seed),
            "Conifer" => BarkSpecies.Conifer(seed),
            "Furrowed" => BarkSpecies.Furrowed(seed),
            _ => BarkSpecies.Broadleaf(seed),
        };
        _recipe = recipe with { Size = 1024 };
        _context = new GenContext(new GenScratch(0));
    }

    public override void Invoke() => _bytes += _generator.Generate(_recipe, _context).Height.Length;
}
