using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One whole tree per operation, per <see cref="TreeSpecies"/> preset (M3 slice 7): <c>Tree.&lt;Species&gt;</c> runs
/// <see cref="TreeGenerator"/> from the Recipe to the Mesh Bundle, all four Detail Levels, colliders and skeleton
/// included, on one warm scratch as a generation worker does. Each operation allocates only its output.
/// </summary>
internal sealed class TreeGenerate(string species) : Benchmark
{
    private const int ScratchBytes = 16 << 20;

    private readonly TreeGenerator _generator = new();
    private TreeRecipe _recipe;
    private GenScratch _scratch = null!;
    private GenContext _context;
    private int _triangles;

    public override string Name => "Tree." + species;

    public static Benchmark[] All() => [new TreeGenerate("Broadleaf"), new TreeGenerate("Conifer"), new TreeGenerate("Birch")];

    public override void Setup(BenchContext context)
    {
        var seed = Seed.From((ulong)context.Seed);
        _recipe = species switch
        {
            "Conifer" => TreeSpecies.Conifer(seed),
            "Birch" => TreeSpecies.Birch(seed),
            _ => TreeSpecies.Broadleaf(seed),
        };
        _scratch = new GenScratch(ScratchBytes);
        _context = new GenContext(_scratch);
    }

    public override void Invoke()
    {
        _scratch.Reset();
        _triangles += _generator.Generate(_recipe, _context).Mesh.Levels[0].Triangles;
    }
}
