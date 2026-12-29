using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Procedural.Trees;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// Physics among the bench's forest on an Earth-sized terrain: every tree has its trunk's capsules and every rock its hull, on
/// Surface Chunks of 76 m. <c>Physics.StepInForest</c> is one Character's step, of ten that run to and fro among the trunks; it
/// allocates nothing. <c>Physics.ForestChunk</c> is a chunk's whole way from being asked for to standing there, on one Generation
/// thread: the ground around, placing, all shapes and the scene's own part.
/// </summary>
internal sealed class PhysicsInForest(bool arrives) : Benchmark
{
    private const int Walkers = 10;

    private readonly double3[] _places = new double3[2];
    private readonly double3[] _ways = new double3[Walkers];
    private GenerationPool _pool = null!;
    private PhysicsScene _scene = null!;
    private GroundColliders _ground = null!;
    private int _step;

    public override string Name => arrives ? "Physics.ForestChunk" : "Physics.StepInForest";

    public override int OperationsPerInvoke => arrives ? 1 : Walkers;

    public override void Setup(BenchContext context)
    {
        var generation = new GenContext(new GenScratch(0));
        var surface = new TerrainGenerator().Generate(new TerrainRecipe { Seed = Seed.From(7) }, generation);
        var scatter = new ScatterGenerator().Generate(ScatterForestNode.Forest(surface.Radius), generation);
        var trees = new ScatterColliders(
            scatter,
            new ScatterColliderLayer("trees", [Tree(1), Tree(2), Tree(3)]),
            new ScatterColliderLayer("rocks", [rock => new RockColliderGenerator().Generate(RockRecipe.From(RockShape.Boulder, Seed.From(4)), rock)]));

        // Two Nodes in the middle of face 2, far enough apart that nothing of one serves the other.
        var half = 1 << (scatter.Level - 1);
        for (var i = 0; i < _places.Length; i++)
        {
            var up = CubeSphere.LatticeDirection(new NodeId(2, scatter.Level, half + (8 * i), half), 1, 1, 2);
            _places[i] = up * (surface.Radius + surface.Sample(up).Height + 0.5);
        }

        _pool = new GenerationPool(new GenerationPoolOptions { Threads = 1, Priority = ThreadPriority.Normal });
        _scene = new PhysicsScene(At(_places[0]), Gravity.OnSurface(surface.Radius, 9.81));
        _ground = _scene.AddGround(surface, _pool, new GroundColliderOptions { Reach = arrives ? 1 : 64, Sources = [trees] });
        var random = context.Random();
        for (var i = 0; i < (arrives ? 1 : Walkers); i++)
        {
            _ways[i] = double3.Normalize(new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5));
            _scene.AddCharacter(At(_places[0]));
        }

        Await();
    }

    public override void Invoke()
    {
        _step++;
        if (arrives)
        {
            _scene.Characters[0].Teleport(At(_places[_step & 1]));
            Await();
            return;
        }

        for (var i = 0; i < Walkers; i++)
        {
            _scene.Characters[i].Input = new CharacterInput { Move = _ways[i] * (_step % 600 < 300 ? 1 : -1), Run = true };
        }

        _scene.Step();
    }

    public override void Dispose()
    {
        _scene?.Dispose();
        _pool?.Dispose();
        base.Dispose();
    }

    private static UniversePosition At(double3 place) => new(default, place);

    private static Func<GenContext, PhysicsDescription> Tree(ulong seed) =>
        context => new TreeColliderGenerator().Generate(TreeSpecies.Birch(Seed.From(seed)), context);

    private void Await()
    {
        var spinner = default(SpinWait);
        do
        {
            _scene.Advance(TimeSpan.Zero);
            spinner.SpinOnce(sleep1Threshold: -1);
        }
        while (_ground.Readiness != Readiness.Placed);
    }
}
