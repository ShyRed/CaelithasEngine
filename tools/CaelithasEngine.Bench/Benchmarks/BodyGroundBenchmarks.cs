using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>One Surface Chunk of a generated body's exact ground with its water, 610 m wide, in the valley of the body's largest
/// river: <c>BodyGround.Chunk</c> with the hills and valleys rivers make, <c>BodyGround.ChunkNoise</c> the same Nodes with hills
/// of noise (<see cref="BodyRecipe.Valleys"/> 0). Each invoke builds the next of 64 Nodes, a square of 5 km. The first is to take
/// at most twice as long as the second. <c>BodyGround.FarChunk</c> and <c>BodyGround.FartherChunk</c> are Nodes as High draws them from 90 and from 1,200 km,
/// 20 and 156 km wide, which are told of their rivers (<see cref="BodyList.LeastFarRiver"/>). <c>BodyGround.Classes</c> is what covers a Node 76 m wide, built
/// beforehand, in the same valley; <c>BodyGround.ClassesIce</c> the same on a frozen sea, and <c>BodyGround.ClassesIcePatches</c> with snow on that in patches
/// (<see cref="SurfaceClass.Patches"/>).</summary>
internal sealed class BodyGroundChunk(string name, double? valleys, int level = 14, SurfaceClasses? classes = null, bool isIce = false) : Benchmark
{
    private const int Side = 8;

    private readonly NodeId[] _nodes = new NodeId[Side * Side];
    private readonly SurfaceChunk _chunk = new();
    private readonly LiquidSample[] _liquid = new LiquidSample[SurfaceChunk.TileLength];
    private readonly SurfaceChunk[] _built = new SurfaceChunk[classes is null ? 0 : Side * Side];
    private ISurface? _ground;
    private int _next;

    public override string Name => name;

    public static Benchmark[] All() => [new BodyGroundChunk("BodyGround.Chunk", null), new BodyGroundChunk("BodyGround.ChunkNoise", 0),
        new BodyGroundChunk("BodyGround.FarChunk", null, 9), new BodyGroundChunk("BodyGround.FartherChunk", null, 6),
        new BodyGroundChunk("BodyGround.Classes", null, 17, SurfaceClasses.Default),
        new BodyGroundChunk("BodyGround.ClassesIce", null, 17, SurfaceClasses.Default, isIce: true),
        new BodyGroundChunk("BodyGround.ClassesIcePatches", null, 17, SurfaceClasses.Default.Before("water ice", new SurfaceClass("drift") { Liquid = SurfaceLiquid.Ice, Patches = new SurfacePatches(0.2, 6) { Drawn = 3 } }), isIce: true)];

    public override void Setup(BenchContext context)
    {
        using var pool = new GenerationPool(new GenerationPoolOptions { Priority = ThreadPriority.Normal });
        using var bodies = new BodyList(pool);
        var body = bodies.Add((isIce ? BodyRecipe.Frozen : new BodyRecipe()) with { Seed = 47, Valleys = valleys, SurfaceClasses = classes ?? SurfaceClasses.Default });
        Wait(() => body.Ground is not null);
        var square = CubeSphere.NodeAt(isIce ? Deepest(body.Bake!.Coarse!) : LargestRiver(body.Bake!.Coarse!), level - 3);
        Wait(() =>
        {
            body.Ground!.Want([new GroundWant(square, 1)]);
            return body.Ground.TryGround(square, out _ground);
        });
        for (var k = 0; k < _nodes.Length; k++)
        {
            _nodes[k] = square.Child(k >> 4).Child((k >> 2) & 3).Child(k & 3);
        }

        for (var k = 0; k < _built.Length; k++)
        {
            _ground!.Build(_nodes[k], _built[k] = new SurfaceChunk());
            _built[k].BuildLiquid(_ground);
        }

        void Wait(Func<bool> isThere)
        {
            while (!isThere())
            {
                if (body.Bake!.State is BodyBakeState.Failed)
                {
                    throw new InvalidOperationException("The body could not be made.");
                }

                bodies.Want(body);
                bodies.Integrate();
                Thread.Sleep(1);
            }
        }
    }

    public override void Invoke()
    {
        if (_built.Length > 0)
        {
            _built[_next++ % _built.Length].BuildClasses(_ground!);
            return;
        }

        var node = _nodes[_next++ % _nodes.Length];
        _ground!.Build(node, _chunk);
        _ground.BuildLiquid(node, _liquid);
    }

    // The middle of the lowest coarse cell: no shore is near.
    private static double3 Deepest(BodyMap map)
    {
        var (height, lowest) = (map.Layer<float>("height"), 0);
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            lowest = height[cell] < height[lowest] ? cell : lowest;
        }

        return map.Grid.Direction(lowest);
    }

    // The middle of the coarse cell through which the most water runs to the sea, among hills.
    private static double3 LargestRiver(BodyMap map)
    {
        var (height, drained) = (map.Layer<float>("height"), map.Layer<float>("drained"));
        var best = -1;
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            best = height[cell] is > 200 and < 1_500 && (best < 0 || drained[cell] > drained[best]) ? cell : best;
        }

        return map.Grid.Direction(best);
    }
}
