using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One whole bush or grass clump per operation (M3 slice 8): <c>Bush.Shrub</c> runs <see cref="BushGenerator"/> and
/// <c>Grass.&lt;Species&gt;</c> runs <see cref="GrassGenerator"/>, from the Recipe to the Mesh Bundle, on one warm
/// scratch as a generation worker does. Each operation allocates only its output.
/// </summary>
internal sealed class SmallFloraGenerate(string name) : Benchmark
{
    private const int ScratchBytes = 4 << 20;

    private readonly BushGenerator _bushes = new();
    private readonly GrassGenerator _grass = new();
    private BushRecipe _bush;
    private GrassRecipe _clump;
    private GenScratch _scratch = null!;
    private GenContext _context;
    private int _triangles;

    public override string Name => name;

    public static Benchmark[] All() =>
        [new SmallFloraGenerate("Bush.Shrub"), new SmallFloraGenerate("Grass.Meadow"), new SmallFloraGenerate("Grass.Flowers"), new SmallFloraGenerate("Grass.GroundCover")];

    public override void Setup(BenchContext context)
    {
        var seed = Seed.From((ulong)context.Seed);
        _bush = BushSpecies.Shrub(seed);
        _clump = name switch
        {
            "Grass.Flowers" => GrassSpecies.Flowers(seed),
            "Grass.GroundCover" => GrassSpecies.GroundCover(seed),
            _ => GrassSpecies.Meadow(seed),
        };
        _scratch = new GenScratch(ScratchBytes);
        _context = new GenContext(_scratch);
    }

    public override void Invoke()
    {
        _scratch.Reset();
        _triangles += name == "Bush.Shrub"
            ? _bushes.Generate(_bush, _context).Mesh.Levels[0].Triangles
            : _grass.Generate(_clump, _context).Levels[0].Triangles;
    }
}
