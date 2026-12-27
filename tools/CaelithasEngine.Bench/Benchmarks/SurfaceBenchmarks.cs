using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One Detail Level selection over 20 levels for a camera 2 m above a 6,000 km body: 1080p, a 60° vertical field of
/// view, 4 px of screen-space error, the whole sphere covered (3,999 Nodes on terrain). Each invoke moves the camera a
/// metre, cycling through 64 positions, so nearly every Node's bounds are cached: the steady case. The slice-13 budget is 0.2 ms and no allocation.
/// </summary>
/// <remarks><c>Surface.Select20Levels</c> selects on the terrain Surface, whose <see cref="ISurface.Bounds"/> samples
/// noise; <c>Surface.Select20LevelsBare</c> on a bare sphere whose bounds cost almost nothing, to show what the selector
/// itself costs.</remarks>
internal sealed class SurfaceSelect20Levels(bool terrain) : Benchmark
{
    private const double Radius = 6.0e6;

    private readonly DetailSelector _selector = new(capacity: 8192);
    private readonly ISurface _surface = terrain ? Terrain(Radius) : new ReliefSurface();
    private double3 _below;
    private int _step;

    public override string Name => terrain ? "Surface.Select20Levels" : "Surface.Select20LevelsBare";

    public int Selected { get; private set; }

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        var direction = new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
        direction /= Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y) + (direction.Z * direction.Z));
        _below = direction * (Radius + _surface.Sample(direction).Height + 2);
    }

    public override void Invoke()
    {
        var camera = _below + new double3(0, _step++ & 63, 0);
        var view = DetailView.Perspective(camera, viewportHeight: 1080, verticalFov: Math.PI / 3, pixelError: 4, maxLevel: 20);
        Selected = _selector.Select(_surface, view).Length;
    }

    /// <summary>The default terrain Recipe on a body of <paramref name="radius"/> metres.</summary>
    internal static TerrainSurface Terrain(double radius) =>
        new TerrainGenerator().Generate(new TerrainRecipe { Seed = Seed.From(7), Radius = radius }, new GenContext(new GenScratch(0)));

    /// <summary>A bare sphere whose height bounds shrink with the Node, as terrain's do.</summary>
    private sealed class ReliefSurface : ISurface
    {
        public double Radius => SurfaceSelect20Levels.Radius;

        public bool IsForLookingOnly => false;

        public HeightRange Bounds(NodeId node)
        {
            var relief = 0.02 * DetailView.Spacing(Radius, node.Level) * SurfaceChunk.Quads;
            return new HeightRange(-relief, relief);
        }

        public SurfaceEstimate Estimate(NodeId node) => default;

        public void Build(NodeId node, SurfaceChunk chunk)
        {
            chunk.Node = node;
            chunk.Heights.Clear();
        }

        public SurfaceSample Sample(double3 direction) => new(0, direction);
    }
}

/// <summary>
/// Builds one terrain Surface Chunk: 67 × 67 heights, normals and vertices from 20 octaves of noise, on a 6,000 km body.
/// Each invoke builds the next of 64 level-16 Nodes along a face.
/// </summary>
internal sealed class SurfaceBuildChunk : Benchmark
{
    private readonly TerrainSurface _surface = SurfaceSelect20Levels.Terrain(6.0e6);
    private readonly SurfaceChunk _chunk = new();
    private int _step;

    public override string Name => "Surface.BuildChunk";

    public override void Setup(BenchContext context)
    {
    }

    public override void Invoke() => _surface.Build(new NodeId(2, 16, 30_000 + (_step++ & 63), 20_000), _chunk);
}

/// <summary>
/// A Detail Level selection on the terrain Surface after a teleport: each invoke puts the camera 2 m above a new ground
/// point, one of 64 spread over the body, so the selector has cached almost none of the Nodes. The worst Frame, not the
/// usual one; same view as <see cref="SurfaceSelect20Levels"/>.
/// </summary>
internal sealed class SurfaceSelectAfterTeleport : Benchmark
{
    private const double Radius = 6.0e6;

    private readonly DetailSelector _selector = new(capacity: 8192);
    private readonly TerrainSurface _surface = SurfaceSelect20Levels.Terrain(Radius);
    private readonly double3[] _cameras = new double3[64];
    private int _step;

    public override string Name => "Surface.SelectAfterTeleport";

    public int Selected { get; private set; }

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        for (var i = 0; i < _cameras.Length; i++)
        {
            var direction = new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
            direction /= Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y) + (direction.Z * direction.Z));
            _cameras[i] = direction * (Radius + _surface.Sample(direction).Height + 2);
        }
    }

    public override void Invoke()
    {
        var view = DetailView.Perspective(_cameras[_step++ & 63], viewportHeight: 1080, verticalFov: Math.PI / 3, pixelError: 4, maxLevel: 20);
        Selected = _selector.Select(_surface, view).Length;
    }
}

/// <summary>
/// A Detail Level selection on the terrain Surface under a fast camera: each invoke moves the camera 20 m along a great
/// circle, 2 m above the ground (1.2 km/s at 60 Frames a second), so the finest levels miss the bounds cache while the
/// coarse ones hit. Between <see cref="SurfaceSelect20Levels"/> and <see cref="SurfaceSelectAfterTeleport"/>; same view.
/// </summary>
internal sealed class SurfaceSelectMoving : Benchmark
{
    private const double Radius = 6.0e6;
    private const double Stride = 20;

    private readonly DetailSelector _selector = new(capacity: 8192);
    private readonly TerrainSurface _surface = SurfaceSelect20Levels.Terrain(Radius);
    private double3 _start;
    private double3 _toward;
    private long _step;

    public override string Name => "Surface.SelectMoving";

    public int Selected { get; private set; }

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        _start = Unit(new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5));
        var across = new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
        var along = (across.X * _start.X) + (across.Y * _start.Y) + (across.Z * _start.Z);
        _toward = Unit(across - (_start * along));
    }

    public override void Invoke()
    {
        var angle = _step++ * (Stride / Radius);
        var direction = (_start * Math.Cos(angle)) + (_toward * Math.Sin(angle));
        var camera = direction * (Radius + _surface.Sample(direction).Height + 2);
        var view = DetailView.Perspective(camera, viewportHeight: 1080, verticalFov: Math.PI / 3, pixelError: 4, maxLevel: 20);
        Selected = _selector.Select(_surface, view).Length;
    }

    private static double3 Unit(double3 v) => v / Math.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));
}

/// <summary>
/// The Detail Level selection of the Frame in which a step of the ground is over (<see cref="IGroundStep"/>): each invoke expects
/// a step that changes nothing and selects from the ground after it, so all bounds stay cached and what the selector asks
/// anew for a step shows. Same view as <see cref="SurfaceSelect20Levels"/>, on one place.
/// </summary>
internal sealed class SurfaceSelectAfterStep : Benchmark
{
    private const double Radius = 6.0e6;

    private readonly DetailSelector _selector = new(capacity: 8192);
    private readonly Step[] _steps;
    private double3 _camera;
    private int _step;

    public SurfaceSelectAfterStep()
    {
        var (one, other) = (SurfaceSelect20Levels.Terrain(Radius), SurfaceSelect20Levels.Terrain(Radius));
        _steps = [new Step(one, other), new Step(other, one)];
    }

    public override string Name => "Surface.SelectAfterStep";

    public int Selected { get; private set; }

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        var direction = new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
        direction /= Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y) + (direction.Z * direction.Z));
        _camera = direction * (Radius + _steps[0].Before.Sample(direction).Height + 2);
        Select(_steps[0].Before);
    }

    public override void Invoke()
    {
        var step = _steps[_step++ & 1];
        _selector.Expect(step);
        Select(step.After);
    }

    private void Select(ISurface surface)
    {
        var view = DetailView.Perspective(_camera, viewportHeight: 1080, verticalFov: Math.PI / 3, pixelError: 4, maxLevel: 20);
        Selected = _selector.Select(surface, view).Length;
    }

    /// <summary>A step between two Surfaces with the same ground.</summary>
    private sealed class Step(ISurface before, ISurface after) : IGroundStep
    {
        public ISurface Before => before;

        public ISurface After => after;

        public double Largest => 0;

        public bool Differs(NodeId node) => false;

        public bool IsFinal(NodeId node) => true;

        public void Build(NodeId node, SurfaceChunk chunk, Span<float> higher, Span<uint> normalsBefore) => throw new NotSupportedException();
    }
}

/// <summary>One terrain <see cref="ISurface.Bounds"/> query on a level-16 Node, as selection makes thousands of.</summary>
internal sealed class SurfaceTerrainBounds : Benchmark
{
    private readonly TerrainSurface _surface = SurfaceSelect20Levels.Terrain(6.0e6);
    private int _step;

    public override string Name => "Surface.TerrainBounds";

    public double Max { get; private set; }

    public override void Setup(BenchContext context)
    {
    }

    public override void Invoke() => Max = _surface.Bounds(new NodeId(2, 16, 30_000 + (_step++ & 63), 20_000)).Max;
}
