using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

/// <summary>A ball with rivers side by side along a great circle, in beds that a coarse grid misses.</summary>
/// <param name="radius">In metres.</param>
/// <param name="ahead">A unit direction, the way the rivers go.</param>
/// <param name="left">Another one, square to it, to their left.</param>
/// <param name="width">From bank to bank, in metres.</param>
/// <param name="rivers">How far to the left of the great circle each river's middle lies, and how far it swings to either side, in metres.</param>
internal sealed class RiverSurface(double radius, double3 ahead, double3 left, double width, (double Offset, double Swing)[] rivers) : ISurface
{
    private const double Banks = 3;
    private const double Reach = 800;
    private const double Piece = 10;

    // As far from bend to bend as of an average river.
    private readonly double _bend = 12.5 * width;

    public double Radius => radius;

    public bool IsForLookingOnly => false;

    public HeightRange Bounds(NodeId node) => new(-1, Banks);

    // So a view takes the finest Nodes it may.
    public double LevelError(int level) => 8_000 >> level;

    public SurfaceEstimate Estimate(NodeId node) => default;

    public SurfaceSample Sample(double3 direction) => new(Height(direction), direction);

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        chunk.Node = node;
        var scale = 1.0 / ((long)SurfaceChunk.Quads << node.Level);
        for (var j = -SurfaceChunk.Border; j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
        {
            for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
            {
                var index = SurfaceChunk.IndexOf(i, j);
                var direction = CubeSphere.Direction(node.Face, (((long)node.X * SurfaceChunk.Quads) + i) * scale, (((long)node.Y * SurfaceChunk.Quads) + j) * scale);
                var height = Height(direction);
                (chunk.Heights[index], chunk.Points[index], chunk.Normals[index]) = ((float)height, direction * (radius + height), SurfaceChunk.EncodeNormal(direction));
            }
        }
    }

    public LiquidSample SampleLiquid(double3 direction)
    {
        var across = Across(direction);
        return new(LiquidKind.Water, 0) { Across = (float)across, RiverWidth = Math.Abs(across) < Reach ? (float)width : 0, IsRiver = true };
    }

    // To the nearest river's middle, above 0 on its left.
    private double Across(double3 direction)
    {
        var (along, aside) = (radius * Math.Asin(double3.Dot(direction, ahead)), radius * Math.Asin(double3.Dot(direction, left)));
        var nearest = double.MaxValue;
        foreach (var (offset, swing) in rivers)
        {
            var across = swing == 0 || Math.Abs(aside - offset) > swing + Reach ? aside - offset : AcrossBends(along, aside - offset, swing);
            nearest = Math.Abs(across) < Math.Abs(nearest) ? across : nearest;
        }

        return nearest;
    }

    private double AcrossBends(double along, double aside, double swing)
    {
        var (least, side) = (double.MaxValue, 0.0);
        for (var from = along - Reach; from < along + Reach; from += Piece)
        {
            var way = new double2(Piece, Middle(from + Piece, swing) - Middle(from, swing));
            var off = new double2(along - from, aside - Middle(from, swing));
            var crossed = (way.X * off.Y) - (way.Y * off.X);
            off -= way * Math.Clamp(((off.X * way.X) + (off.Y * way.Y)) / ((way.X * way.X) + (way.Y * way.Y)), 0, 1);
            var distance = (off.X * off.X) + (off.Y * off.Y);
            (least, side) = distance < least ? (distance, crossed) : (least, side);
        }

        return Math.CopySign(Math.Sqrt(least), side);
    }

    private double Middle(double along, double swing) => swing * Math.Sin(2 * Math.PI * along / _bend);

    private double Height(double3 direction) => Math.Clamp(Math.Abs(Across(direction)) - (width / 2), -1, Banks);
}
