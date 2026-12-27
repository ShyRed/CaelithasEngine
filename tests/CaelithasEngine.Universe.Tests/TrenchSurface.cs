using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Universe.Tests;

/// <summary>Ground with one trench cut into it along a great circle: deep, narrow and long, as a river's channel is. It says how rough
/// it is there for the Nodes the trench lies in alone, so the rest of the body keeps the ground's own Level Error.</summary>
/// <remarks>Across, the floor rises as <c>1 - (1 - t²)²</c> to the ground's height at <c>t = 1</c>, half the width from the
/// middle; along, it does over the last tenth of its length.</remarks>
internal sealed class TrenchSurface : ISurface
{
    private readonly ISurface _ground;
    private readonly double3 _middle;
    private readonly double3 _along;
    private readonly double3 _across;
    private readonly double _depth;

    // Angles from the body's centre: half the width, and half the length.
    private readonly double _half;
    private readonly double _reach;

    /// <param name="ground">The ground it is cut into.</param>
    /// <param name="middle">The direction of its middle.</param>
    /// <param name="along">Roughly the way it runs.</param>
    /// <param name="depth">Its depth, in metres.</param>
    /// <param name="width">Its width, in metres.</param>
    /// <param name="length">Its length, in metres.</param>
    public TrenchSurface(ISurface ground, double3 middle, double3 along, double depth, double width, double length)
    {
        (_ground, _depth, _half, _reach) = (ground, depth, width / 2 / ground.Radius, length / 2 / ground.Radius);
        _middle = middle / middle.Length();
        var side = double3.Cross(_middle, along);
        _across = side / side.Length();
        _along = double3.Cross(_across, _middle);
    }

    public double Radius => _ground.Radius;

    public bool IsForLookingOnly => _ground.IsForLookingOnly;

    public HeightRange Bounds(NodeId node)
    {
        var bounds = _ground.Bounds(node);
        return Touches(node) ? new HeightRange(bounds.Min - _depth, bounds.Max) : bounds;
    }

    public double LevelError(int level) => _ground.LevelError(level);

    public double NodeError(NodeId area, int level) => _ground.NodeError(area, level) + (Touches(area) ? TrenchError(level) : 0);

    /// <summary>How far a level's drawn grid lies from the trench at most, by Taylor's bound, as a terrain Surface's own error.</summary>
    public double TrenchError(int level)
    {
        const double Stretch = CubeSphere.FaceStretch * CubeSphere.FaceStretch;
        var step = 1.0 / ((double)SurfaceChunk.Quads * (1L << level));

        // The profile's slope is at most 1.54 and its change of slope 8, for a half width and a depth of 1.
        var (slope, bend) = (1.6 * _depth / _half, 8.5 * _depth / (_half * _half));
        return Math.Min(step * step / 4 * ((bend * Stretch) + (slope * (CubeSphere.FaceBend + (2 * Stretch))) + (_depth * CubeSphere.FaceBend)), _depth);
    }

    /// <summary>Whether any of the trench lies in a Node: never missed, seldom claimed for one just beside it.</summary>
    public bool Touches(NodeId node)
    {
        // Great circles are straight lines on the face's plane, so over the Node's square what follows is largest and smallest at
        // its corners.
        var axis = CubeSphere.LatticeDirection(node, 1, 1, 2);
        var (x, y, z) = (Math.Abs(axis.X), Math.Abs(axis.Y), Math.Abs(axis.Z));
        var (left, right, near, far) = (double.PositiveInfinity, double.NegativeInfinity, double.PositiveInfinity, double.NegativeInfinity);
        var (longest, isAhead) = (0.0, true);
        for (var k = 0; k < 4; k++)
        {
            var corner = CubeSphere.LatticeDirection(node, k & 1, k >> 1, 1);
            var normal = x >= y && x >= z ? corner.X : y >= z ? corner.Y : corner.Z;
            corner *= 1 / Math.Abs(normal);
            var (across, forward) = (double3.Dot(corner, _across), double3.Dot(corner, _middle));
            (left, right) = (Math.Min(left, across), Math.Max(right, across));
            longest = Math.Max(longest, corner.Length());
            isAhead &= forward > 0.01;
            var along = double3.Dot(corner, _along) / forward;
            (near, far) = (Math.Min(near, along), Math.Max(far, along));
        }

        var band = Math.Sin(_half) * longest;
        return left <= band && right >= -band && (!isAhead || (near <= Math.Tan(_reach) && far >= -Math.Tan(_reach)));
    }

    public SurfaceEstimate Estimate(NodeId node) => _ground.Estimate(node);

    public LiquidSample SampleLiquid(double3 direction) => _ground.SampleLiquid(direction);

    public HeightRange LiquidBounds(NodeId node) => _ground.LiquidBounds(node);

    public SurfaceSample Sample(double3 direction)
    {
        var sample = _ground.Sample(direction);
        var cut = Cut(direction, out var slope);
        return cut == 0 ? sample : new SurfaceSample(sample.Height - cut, Tilted(sample.Normal, direction, slope, Radius + sample.Height - cut));
    }

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        _ground.Build(node, chunk);
        for (var n = 0; n < SurfaceChunk.TileLength; n++)
        {
            var distance = chunk.Points[n].Length();
            var up = chunk.Points[n] / distance;
            var cut = Cut(up, out var slope);
            if (cut != 0)
            {
                chunk.Heights[n] -= (float)cut;
                chunk.Points[n] = up * (distance - cut);
                chunk.Normals[n] = SurfaceChunk.EncodeNormal(Tilted(SurfaceChunk.DecodeNormal(chunk.Normals[n]), up, slope, distance - cut));
            }
        }
    }

    // How deep it is there, and how the ground falls for each unit of direction.
    private double Cut(double3 direction, out double3 slope)
    {
        slope = default;
        var across = double3.Dot(direction, _across);
        var t = across / _half;
        var along = double3.Dot(direction, _along) / _reach;
        if (Math.Abs(t) >= 1 || Math.Abs(along) >= 1 || double3.Dot(direction, _middle) <= 0)
        {
            return 0;
        }

        var (left, end) = (1 - (t * t), Math.Clamp((1 - Math.Abs(along)) * 10, 0, 1));
        var taper = end * end * (3 - (2 * end));
        slope = _across * (4 * t * left * _depth * taper / _half);
        return _depth * left * left * taper;
    }

    private static double3 Tilted(double3 normal, double3 up, double3 slope, double distance)
    {
        var tilted = normal - ((slope - (up * double3.Dot(slope, up))) / distance);
        return tilted / tilted.Length();
    }
}
