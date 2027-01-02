using System.Diagnostics.CodeAnalysis;
using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Physics.Tests;

/// <summary>A body whose height is a formula, of one class all over or of none.</summary>
internal sealed class TestGround(double radius, Func<double3, double> height, LiquidSample liquid = default, string? of = null) : ISurface
{
    private readonly SurfaceClass[] _classes = of is null ? [] : [new SurfaceClass(of)];

    public double Radius => radius;

    public bool IsForLookingOnly => false;

    /// <summary>Hills some 60 m long, whose steepest slope is about the one given as rise over run.</summary>
    public static TestGround Rolling(double radius, double slope, string? of = null)
    {
        const double Waves = 60 / (2 * Math.PI);
        return new TestGround(radius, d =>
        {
            var at = d * (radius / Waves);
            return slope * Waves / 2 * (Math.Sin(at.X) + Math.Sin(at.Y + 1) + Math.Sin(at.Z + 2));
        }, of: of);
    }

    public HeightRange Bounds(NodeId node) => new(-100, 100);

    public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        chunk.Node = node;
        for (var j = 0; j <= SurfaceChunk.Quads; j++)
        {
            for (var i = 0; i <= SurfaceChunk.Quads; i++)
            {
                var direction = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                chunk.Points[SurfaceChunk.IndexOf(i, j)] = direction * (radius + height(direction));
            }
        }
    }

    public SurfaceSample Sample(double3 direction) => new(height(direction), direction);

    public LiquidSample SampleLiquid(double3 direction) => liquid;

    public IReadOnlyList<SurfaceClass> Classes => _classes;

    public SurfaceClass? SampleClass(double3 direction) => _classes.Length > 0 ? _classes[0] : null;
}

/// <summary>A body's ground that is made when a test says so.</summary>
internal sealed class LateGround(ISurface surface) : IExactGround
{
    /// <summary>What <see cref="StateOf"/> answers for every Node but <see cref="Made"/>.</summary>
    public GroundState State { get; set; }

    /// <summary>A Node that is there from the start.</summary>
    public NodeId? Made { get; init; }

    public double Radius => surface.Radius;

    public int CoarsestLevel => 0;

    public GroundState StateOf(NodeId node) => node == Made ? GroundState.Exact : State;

    public bool TryGround(NodeId node, [NotNullWhen(true)] out ISurface? ground)
    {
        ground = StateOf(node) == GroundState.Exact ? surface : null;
        return ground is not null;
    }
}
