using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One material at 1024² per operation, per <see cref="MaterialTemplate"/> (M3 slice 5): <c>Material.&lt;Template&gt;</c>
/// runs the Texture Graph to the float maps (<see cref="MaterialGenerator"/>), and <c>Material.&lt;Template&gt;Compressed</c>
/// also builds the mips and block-compresses every map on one thread (<see cref="MaterialTextureGenerator"/>), as a
/// generation worker does. Each operation allocates its maps and blocks; this is worker work, not a hot path.
/// </summary>
internal sealed class MaterialGenerate(MaterialTemplate template, bool compressed) : Benchmark
{
    private const int Size = 1024;

    private readonly MaterialGenerator _maps = new();
    private readonly MaterialTextureGenerator _textures = new();
    private MaterialRecipe _recipe;
    private GenContext _context;
    private int _bytes;

    public override string Name => "Material." + template + (compressed ? "Compressed" : string.Empty);

    public static Benchmark[] All()
    {
        var templates = Enum.GetValues<MaterialTemplate>();
        var all = new Benchmark[templates.Length * 2];
        for (var i = 0; i < templates.Length; i++)
        {
            all[i] = new MaterialGenerate(templates[i], compressed: false);
            all[templates.Length + i] = new MaterialGenerate(templates[i], compressed: true);
        }

        return all;
    }

    public override void Setup(BenchContext context)
    {
        _recipe = MaterialRecipe.From(template, Seed.From((ulong)context.Seed), Size);
        _context = new GenContext(new GenScratch(0));
    }

    public override void Invoke()
    {
        _bytes += compressed
            ? _textures.Generate(_recipe, _context).Albedo.Levels[0].Length
            : _maps.Generate(_recipe, _context).Height.Length;
    }
}
