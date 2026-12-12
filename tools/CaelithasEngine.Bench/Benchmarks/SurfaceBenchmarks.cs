using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One Detail Level selection over 20 levels for a camera 2 m above a 6,000 km body: 1080p, a 60° vertical field of
/// view, 4 px of screen-space error, the whole sphere covered (about 3,700 Nodes). Each invoke moves the camera a
/// metre, so nothing carries over between invokes. The slice-13 budget is 0.2 ms and no allocation.
/// </summary>
internal sealed class SurfaceSelect20Levels : Benchmark
{
    private const double Radius = 6.0e6;

    private readonly DetailSelector _selector = new(capacity: 8192);
    private readonly ReliefSurface _surface = new();
    private double3 _direction;
    private int _step;

    public override string Name => "Surface.Select20Levels";

    public int Selected { get; private set; }

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        var direction = new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
        _direction = direction / Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y) + (direction.Z * direction.Z));
    }

    public override void Invoke()
    {
        var camera = (_direction * (Radius + 2)) + new double3(0, _step++ & 63, 0);
        var view = DetailView.Perspective(camera, viewportHeight: 1080, verticalFov: Math.PI / 3, pixelError: 4, maxLevel: 20);
        Selected = _selector.Select(_surface, view).Length;
    }

    /// <summary>A bare sphere whose height bounds shrink with the Node, as terrain's do.</summary>
    private sealed class ReliefSurface : ISurface
    {
        public double Radius => SurfaceSelect20Levels.Radius;

        public HeightRange Bounds(NodeId node)
        {
            var relief = 0.02 * DetailView.NodeError(Radius, node.Level) * SurfaceChunk.Quads;
            return new HeightRange(-relief, relief);
        }

        public SurfaceEstimate Estimate(NodeId node) => default;

        public void Build(NodeId node, SurfaceChunk chunk)
        {
            chunk.Node = node;
            chunk.Origin = CubeSphere.LatticeDirection(node, 1, 1, 2) * Radius;
            chunk.Heights.Clear();
        }

        public SurfaceSample Sample(double3 direction) => new(0, direction);
    }
}
