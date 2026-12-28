using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// Ground with a round hill added, or a hollow where the metres are below 0: what a step of a generated body's ground does to
// it, with a size and place a test can choose.
internal sealed class RaisedGround(ISurface ground, double3 middle, double angle, double metres) : ISurface
{
    private readonly double _cos = Math.Cos(angle);

    // How often bounds were worked out.
    public int BoundsAsked { get; private set; }

    public double Radius => ground.Radius;

    public bool IsForLookingOnly => true;

    public HeightRange Bounds(NodeId node)
    {
        BoundsAsked++;
        var bounds = ground.Bounds(node);
        return IsNear(node) ? new HeightRange(bounds.Min + Math.Min(metres, 0), bounds.Max + Math.Max(metres, 0)) : bounds;
    }

    // How much larger its Level Errors are than those of the ground before.
    public double Coarser { get; init; } = 1;

    public double LevelError(int level) => Coarser * ground.LevelError(level);

    // How often its level's error a Node's is where the hill lies.
    public double Rougher { get; init; } = 1;

    public double NodeError(NodeId area, int level) => (IsNear(area) ? Rougher : 1) * LevelError(level);

    public SurfaceEstimate Estimate(NodeId node) => ground.Estimate(node);

    public SurfaceClass? SampleClass(double3 direction) => new("raised");

    public LiquidSample SampleLiquid(double3 direction) => ground.SampleLiquid(direction);

    public HeightRange LiquidBounds(NodeId node) => ground.LiquidBounds(node);

    public void BuildLiquid(NodeId node, Span<LiquidSample> samples) => ground.BuildLiquid(node, samples);

    public SurfaceSample Sample(double3 direction)
    {
        var sample = ground.Sample(direction);
        return sample with { Height = sample.Height + Change(direction, out _) };
    }

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        ground.Build(node, chunk);
        for (var n = 0; n < SurfaceChunk.TileLength; n++)
        {
            var point = chunk.Points[n];
            var distance = point.Length();
            var up = point / distance;
            var change = Change(up, out var slope);
            if (change == 0)
            {
                continue;
            }

            chunk.Heights[n] += (float)change;
            chunk.Points[n] = up * (distance + change);
            var normal = SurfaceChunk.DecodeNormal(chunk.Normals[n]) - ((slope - (up * double3.Dot(slope, up))) / (distance + change));
            chunk.Normals[n] = SurfaceChunk.EncodeNormal(normal / normal.Length());
        }
    }

    // Whether a Node's Surface Chunk may reach the hill.
    public bool IsNear(NodeId node)
    {
        var centre = CubeSphere.LatticeDirection(node, 1, 1, 2);
        var reach = 0.0;
        for (var k = 0; k < 4; k++)
        {
            reach = Math.Max(reach, 1.1 * (CubeSphere.LatticeDirection(node, k & 1, k >> 1, 1) - centre).Length());
        }

        return metres != 0 && Math.Acos(Math.Clamp(double3.Dot(centre, middle), -1, 1)) < angle + (1.1 * reach);
    }

    // Smooth from the middle to the edge, and its slope for each unit of direction.
    private double Change(double3 direction, out double3 slope)
    {
        var t = Math.Clamp((double3.Dot(direction, middle) - _cos) / (1 - _cos), 0, 1);
        slope = middle * (metres * 6 * t * (1 - t) / (1 - _cos));
        return metres * t * t * (3 - (2 * t));
    }
}

// A step that adds the hill. Its builds may wait for a gate, and may fail.
internal sealed class RaisedStep(ISurface before, double3 middle, double angle, double metres, double coarser = 1, double rougher = 1) : IGroundStep, IDisposable
{
    private readonly RaisedGround _after = new(before, middle, angle, metres) { Coarser = coarser, Rougher = rougher };
    private int _started;

    public ManualResetEventSlim Gate { get; } = new(initialState: true);

    // Builds that don't wait for the gate.
    public int Free { get; init; }

    public Func<NodeId, bool>? Fails { get; init; }

    // Nodes whose builds wait for a gate of their own.
    public Func<NodeId, bool>? Holds { get; set; }

    public ManualResetEventSlim HeldGate { get; } = new();

    // For a test's own waiting in Holds: opened at the end, so that no build outlives a test that fails.
    public ManualResetEventSlim LateGate { get; } = new();

    public ISurface Before => before;

    public ISurface After => _after;

    public double Largest => Math.Abs(metres);

    public bool Differs(NodeId node) => _after.IsNear(node);

    public bool IsFinal(NodeId node) => false;

    public void Build(NodeId node, SurfaceChunk chunk, Span<float> higher, Span<uint> normalsBefore)
    {
        if (Interlocked.Increment(ref _started) > Free)
        {
            Gate.Wait();
        }

        if (Holds?.Invoke(node) == true)
        {
            HeldGate.Wait();
        }

        if (Fails?.Invoke(node) == true)
        {
            throw new InvalidOperationException($"{node} can't be built.");
        }

        var was = new SurfaceChunk();
        before.Build(node, was);
        _after.Build(node, chunk);
        was.Normals.CopyTo(normalsBefore);
        for (var n = 0; n < higher.Length; n++)
        {
            higher[n] = (float)(chunk.Points[n].Length() - was.Points[n].Length());
        }
    }

    // Not disposed: builds may still wait for it, and must end before their pool does.
    public void Dispose()
    {
        Gate.Set();
        HeldGate.Set();
        LateGate.Set();
    }
}
