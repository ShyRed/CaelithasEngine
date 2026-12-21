using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// CPU Scatter of one Node at forest density on an Earth-sized terrain (M3 slice 10): trees 3 m apart, each lit by the
/// trees within 15 m as the sample's are (N7c), bushes 1.5 m with 1 m clearance, rocks 2 m with 1.5 m; level 17, 76 m
/// Nodes. The ground around each Node is built in Setup, so
/// an operation is <see cref="SurfaceScatter.Place"/> alone, which allocates nothing. <c>Scatter.ForestNode</c> is a Node
/// in the middle of face 2; <c>Scatter.ForestNodeCorner</c> touches a cube corner, so its neighbours fold onto two other
/// faces.
/// </summary>
internal sealed class ScatterForestNode(bool corner) : Benchmark
{
    private ScatterGround[] _grounds = [];
    private SurfaceScatter? _scatter;
    private ScatterChunk? _chunk;
    private int _step;

    public override string Name => corner ? "Scatter.ForestNodeCorner" : "Scatter.ForestNode";

    public static ScatterRecipe Forest(double radius) => new(Seed.From(7), radius,
    [
        new ScatterLayer("trees", 3)
        {
            MaxSlope = 35,
            MinAltitude = 0,
            Weights = [5, 3, 2],
            MinScale = 0.8f,
            MaxScale = 1.2f,
            Context = new ScatterLightContext(15) { Open = [5, 3, 2], Edge = [5, 3, 2], Interior = [5, 3, 2] },
        },
        new ScatterLayer("bushes", 1.5) { Density = 0.4, Clearance = 1, MaxSlope = 40, Weights = [1, 1] },
        new ScatterLayer("rocks", 2) { Density = 0.1, Clearance = 1.5, MinScale = 0.5f, MaxScale = 2 },
    ]);

    public override void Setup(BenchContext context)
    {
        var surface = new TerrainGenerator().Generate(new TerrainRecipe { Seed = Seed.From(7) }, new GenContext(new GenScratch(0)));
        _scatter = new ScatterGenerator().Generate(Forest(surface.Radius), new GenContext(new GenScratch(0)));
        _chunk = new ScatterChunk(_scatter);
        var level = _scatter.Level;
        var last = (1 << level) - 1;
        _grounds = new ScatterGround[4];
        for (var i = 0; i < _grounds.Length; i++)
        {
            // Land on face 2: the middle of the face, or its corner at the largest s and t.
            var node = corner
                ? new NodeId(2, level, last - (i & 1), last - (i >> 1))
                : new NodeId(2, level, (1 << (level - 1)) + (i & 1), (1 << (level - 1)) + (i >> 1));
            _grounds[i] = new ScatterGround();
            _grounds[i].Build(surface, node);
        }
    }

    public override void Invoke() => _scatter!.Place(_grounds[_step++ & 3], _chunk!);
}
