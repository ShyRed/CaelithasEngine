using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One baked Leaf Cluster atlas at 1024² per operation, per species (nature foundation N5b): <c>Twig.&lt;Species&gt;</c>
/// runs the <see cref="TwigGenerator"/> to its float maps, its leaves' own atlas included, as a generation worker does
/// for a tree's leaves on a cold Asset Cache. Each operation allocates its maps; this is worker work, not a hot path.
/// </summary>
internal sealed class TwigGenerate(string species) : Benchmark
{
    private readonly TwigGenerator _generator = new();
    private TwigRecipe _recipe;
    private GenContext _context;
    private int _bytes;

    public override string Name => "Twig." + species;

    public static Benchmark[] All() => [new TwigGenerate("Broadleaf"), new TwigGenerate("Birch"), new TwigGenerate("Conifer")];

    public override void Setup(BenchContext context)
    {
        var seed = Seed.From((ulong)context.Seed);
        var recipe = species switch
        {
            "Birch" => TwigSpecies.Birch(seed),
            "Conifer" => TwigSpecies.Conifer(seed),
            _ => TwigSpecies.Broadleaf(seed),
        };
        _recipe = recipe with { Size = 1024 };
        _context = new GenContext(new GenScratch(0));
    }

    public override void Invoke() => _bytes += _generator.Generate(_recipe, _context).Height.Length;
}

/// <summary>
/// One tree species' leaves material at 64² per operation, compressed: the Ladder's coarse rung (ADR 0031) that every
/// Stand-in of the species waits for, from the very Recipe the species names. <c>Twig.&lt;Species&gt;Compressed64</c>
/// runs the <see cref="MaterialTextureGenerator"/> on one thread, as a generation worker does. The Recipes' Seeds are
/// the species' own, so <c>--seed</c> does not change them.
/// </summary>
internal sealed class TwigRung(string species) : Benchmark
{
    private readonly MaterialTextureGenerator _textures = new();
    private MaterialRecipe _recipe;
    private GenContext _context;
    private int _bytes;

    public override string Name => "Twig." + species + "Compressed64";

    public static Benchmark[] All() => [new TwigRung("Broadleaf"), new TwigRung("Birch"), new TwigRung("Conifer")];

    public override void Setup(BenchContext context)
    {
        var twigs = species switch
        {
            "Birch" => TreeSpecies.BirchTwigs,
            "Conifer" => TreeSpecies.SpruceTwigs,
            _ => TreeSpecies.BeechTwigs,
        };
        _recipe = TwigMaterials.Atlas(twigs) with { Size = 64 };
        _context = new GenContext(new GenScratch(0));
    }

    public override void Invoke() => _bytes += _textures.Generate(_recipe, _context).Albedo.Levels[0].Length;
}
