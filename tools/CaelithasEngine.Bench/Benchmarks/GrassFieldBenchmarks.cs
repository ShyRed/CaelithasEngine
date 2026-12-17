using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One Node's Grass Field (N6a) on an Earth-sized terrain, among <see cref="ScatterForestNode"/>'s forest: trees with
/// 3.5 m crowns, bushes and rocks, so the field reads several hundred crowns and footprints. The ground is built in Setup.
/// <c>GrassField.Node</c> is <see cref="SurfaceGrass.Build"/> alone; <c>GrassField.NodeAndPlace</c> adds the
/// placement with the field's margin, what a Generation thread spends per Surface Chunk for its grass. Neither
/// allocates.
/// </summary>
internal sealed class GrassFieldNode(bool place) : Benchmark
{
    private ScatterGround[] _grounds = [];
    private ScatterChunk[] _placed = [];
    private SurfaceScatter? _scatter;
    private SurfaceGrass? _grass;
    private GrassField? _field;
    private int _step;

    public override string Name => place ? "GrassField.NodeAndPlace" : "GrassField.Node";

    public override void Setup(BenchContext context)
    {
        var surface = new TerrainGenerator().Generate(new TerrainRecipe { Seed = Seed.From(7) }, new GenContext(new GenScratch(0)));
        var forest = new ScatterGenerator().Generate(ScatterForestNode.Forest(surface.Radius), new GenContext(new GenScratch(0)));
        _grass = new GrassFieldGenerator().Generate(new GrassFieldRecipe
        {
            Seed = Seed.From(7),
            Layers = [new(Footprint: 0.3f, Fade: 0.5f, Crown: 3.5f, Opacity: 0.65f), new(0.2f, 0.3f, 1, 0.5f), new(0.6f, 0.4f, 0, 0)],
        }, new GenContext(new GenScratch(0)));
        _scatter = forest.WithMargin(_grass.MarginFor(forest));
        _field = new GrassField();
        var level = _scatter.Level;
        _grounds = new ScatterGround[4];
        _placed = new ScatterChunk[4];
        for (var i = 0; i < _grounds.Length; i++)
        {
            var node = new NodeId(2, level, (1 << (level - 1)) + (i & 1), (1 << (level - 1)) + (i >> 1));
            _grounds[i] = new ScatterGround();
            _grounds[i].Build(surface, node);
            _placed[i] = new ScatterChunk(_scatter);
            _scatter.Place(_grounds[i], _placed[i]);
        }
    }

    public override void Invoke()
    {
        var at = _step++ & 3;
        if (place)
        {
            _scatter!.Place(_grounds[at], _placed[at]);
        }

        _grass!.Build(_grounds[at], _placed[at], _field!);
    }
}
