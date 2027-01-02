using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>A height for every direction, with its gradient: what <see cref="RockyGround"/> makes a Surface's answers
/// from.</summary>
internal interface IHeightField
{
    /// <summary>The height at a unit direction, in metres.</summary>
    double Height(double3 direction);

    /// <summary>The height a grid shows there, and its gradient per unit of direction. Only the part along the ground
    /// counts.</summary>
    /// <param name="direction">A unit direction.</param>
    /// <param name="grid">Between the grid's points, as a chord: what is too narrow for it may be left out. 0 for the ground itself, whose height
    /// is the other's to the bit.</param>
    /// <param name="gradient">How it changes.</param>
    double Height(double3 direction, double grid, out double3 gradient);
}

/// <summary>What the rocky Surfaces share: they differ in their heights alone.</summary>
[Deterministic]
internal static class RockyGround
{
    private const float WaterAlbedo = 0.06f;
    private const float LandAlbedo = 0.25f;

    /// <summary>Between the points of a level's grid, as a chord, the same for all of its Nodes.</summary>
    /// <param name="level">The level.</param>
    /// <param name="step">As <see cref="SurfaceChunk.GridStep"/>.</param>
    public static double GridOf(int level, int step) => step * Math.PI / 2 / ((long)SurfaceChunk.Quads << level);

    /// <summary>A Node's centre, and the largest chord from there to any direction in the Node.</summary>
    /// <remarks>Its edges are great circles, so the farthest point from the centre is a corner.</remarks>
    public static double3 Centre(NodeId node, out double reach)
    {
        var centre = CubeSphere.LatticeDirection(node, 1, 1, 2);
        reach = 0.0;
        for (var corner = 0; corner < 4; corner++)
        {
            var chord = CubeSphere.LatticeDirection(node, corner & 1, corner >> 1, 1) - centre;
            reach = Math.Max(reach, (chord.X * chord.X) + (chord.Y * chord.Y) + (chord.Z * chord.Z));
        }

        reach = Math.Sqrt(reach);
        return centre;
    }

    /// <summary>A range of heights that also holds them as floats, which round by up to half a float ulp.</summary>
    public static HeightRange Padded(double min, double max) => new(min - FloatRounding(min), max + FloatRounding(max));

    /// <summary>The ground at a direction.</summary>
    public static SurfaceSample Sample(IHeightField field, double radius, double3 direction)
    {
        var height = field.Height(direction, 0, out var gradient);
        return new SurfaceSample(height, Normal(direction, gradient, radius + height));
    }

    /// <summary>Writes a Node's Surface Chunk (<see cref="ISurface.Build"/>).</summary>
    public static void Build(IHeightField field, double radius, NodeId node, SurfaceChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        chunk.Node = node;
        var heights = chunk.Heights;
        var normals = chunk.Normals;
        var points = chunk.Points;

        // The lattice's exact binary fractions, as CubeSphere.LatticeDirection computes them, continued past the edges.
        const int Quads = SurfaceChunk.Quads;
        var scale = 1.0 / ((long)Quads << node.Level);
        var grid = GridOf(node.Level, chunk.GridStep);
        for (var j = -SurfaceChunk.Border; j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
        {
            var t = (((long)node.Y * Quads) + j) * scale;
            for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
            {
                var s = (((long)node.X * Quads) + i) * scale;
                var direction = CubeSphere.Direction(node.Face, s, t);
                var height = field.Height(direction, grid, out var gradient);
                var index = SurfaceChunk.IndexOf(i, j);
                heights[index] = (float)height;
                normals[index] = SurfaceChunk.EncodeNormal(Normal(direction, gradient, radius + height));
                points[index] = direction * (radius + height);
            }
        }
    }

    /// <summary>The direction <see cref="Build"/> puts a sample at, to the bit, border included.</summary>
    public static double3 Direction(NodeId node, int i, int j)
    {
        var scale = 1.0 / ((long)SurfaceChunk.Quads << node.Level);
        return CubeSphere.Direction(node.Face, (((long)node.X * SurfaceChunk.Quads) + i) * scale, (((long)node.Y * SurfaceChunk.Quads) + j) * scale);
    }

    /// <summary>The mean of a 3 by 3 grid over the Node: heights, the share under the sea, and albedo by that share.</summary>
    public static SurfaceEstimate Estimate(IHeightField field, NodeId node, double seaLevel)
    {
        var sum = 0.0;
        var wet = 0;
        for (var j = 0; j <= 2; j++)
        {
            for (var i = 0; i <= 2; i++)
            {
                var height = field.Height(CubeSphere.LatticeDirection(node, i, j, 2));
                sum += height;
                wet += height < seaLevel ? 1 : 0;
            }
        }

        var water = wet / 9f;
        return new SurfaceEstimate(sum / 9, LandAlbedo + ((WaterAlbedo - LandAlbedo) * water), water);
    }

    /// <summary>One sea at one level, over a whole Node.</summary>
    public static void FillLiquid(in LiquidSample sea, Span<LiquidSample> samples)
    {
        if (samples.Length < SurfaceChunk.TileLength)
        {
            throw new ArgumentException($"A Node has {SurfaceChunk.TileLength} samples, but the buffer holds {samples.Length}. Make it SurfaceChunk.TileLength long.", nameof(samples));
        }

        samples[..SurfaceChunk.TileLength].Fill(sea);
    }

    /// <summary>The same with the ice on it, where a body has any.</summary>
    /// <param name="ground">The ground without it.</param>
    /// <param name="ice">The body's; null for none.</param>
    /// <param name="sea">Its sea.</param>
    /// <param name="node">The Node.</param>
    /// <param name="samples">As for the sea alone.</param>
    public static void FillLiquid(IHeightField ground, IceField? ice, in LiquidSample sea, NodeId node, Span<LiquidSample> samples)
    {
        FillLiquid(sea, samples);
        ice?.FillSea(ground, node, samples);
    }

    /// <summary>Between what levels that lies.</summary>
    public static HeightRange LiquidBounds(IceField? ice, in LiquidSample sea) => new(ice is null ? sea.Level : sea.Level - IceField.Below, sea.Level);

    /// <summary>Half the squared radius of the circle around a triangle of a level's lattice, in face coordinates: Taylor's
    /// factor for a second derivative. The diagonal, a lattice step times the square root of 2, is the circle's
    /// diameter.</summary>
    public static double TaylorFactor(int level)
    {
        var step = 1.0 / ((double)SurfaceChunk.Quads * (1L << level));
        return step * step * 0.25;
    }

    // Only the gradient along the ground tilts the normal.
    public static double3 Normal(double3 direction, double3 gradient, double distance)
    {
        var along = (gradient.X * direction.X) + (gradient.Y * direction.Y) + (gradient.Z * direction.Z);
        var tilt = (gradient - (direction * along)) * (1 / distance);
        var n = direction - tilt;
        return n * (1 / Math.Sqrt((n.X * n.X) + (n.Y * n.Y) + (n.Z * n.Z)));
    }

    private static double FloatRounding(double height) => (Math.Abs(height) * (1.0 / (1 << 23))) + 1e-9;
}
