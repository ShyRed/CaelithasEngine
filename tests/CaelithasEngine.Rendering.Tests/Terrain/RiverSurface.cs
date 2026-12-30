using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

/// <summary>A ball with rivers side by side along a great circle, in beds that a coarse grid misses.</summary>
/// <param name="radius">In metres.</param>
/// <param name="ahead">A unit direction, the way the rivers go.</param>
/// <param name="left">Another one, square to it, to their left.</param>
/// <param name="width">From bank to bank, in metres.</param>
/// <param name="rivers">How far to the left of the great circle each river's middle lies, and how far it swings to either side, in metres.</param>
/// <param name="along">How far along two more, as wide, join the first.</param>
/// <param name="slopes">By how much a metre each of them leads to the right from there.</param>
internal sealed class RiverSurface(double radius, double3 ahead, double3 left, double width, (double Offset, double Swing)[] rivers, double along, (double First, double Second) slopes) : ISurface
{
    private const double Banks = 3;
    private const double Reach = 800;
    private const double Piece = 10;

    // As far from bend to bend as of an average river.
    private readonly double _bend = 12.5 * width;

    /// <summary>From so far along on every place tells of a third river, too far off to show, and not only those near where two join.</summary>
    public double CrowdedFrom { get; init; } = double.MaxValue;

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
        var ((across, wide), one, two) = (Nearest(direction), Joining(direction, slopes.First), Joining(direction, slopes.Second));
        var isCrowded = radius * Math.Asin(double3.Dot(direction, ahead)) > CrowdedFrom;
        var (isOne, isTwo) = (Math.Abs(one.Across) < Reach, Math.Abs(two.Across) < Reach);
        var (other, otherWide) = isOne ? one : two;
        var isJoining = Math.Abs(other) - (otherWide / 2) < Math.Abs(across) - (wide / 2);
        ((across, wide), (other, otherWide)) = isJoining ? ((other, otherWide), (across, wide)) : ((across, wide), (other, otherWide));
        return new(LiquidKind.Water, 0)
        {
            Across = (float)across, RiverWidth = Math.Abs(across) < Reach ? (float)wide : 0, IsRiver = true, IsJoining = isJoining,
            OtherAcross = (float)other, OtherWidth = Math.Abs(other) < Reach ? (float)otherWide : 0,
            Narrowest = (default, isCrowded ? new RiverSide((float)(2 * width), (float)width) : new RiverSide((float)two.Across, (float)two.Width)), IsCrowded = (false, isCrowded || (isOne && isTwo)),
        };
    }

    private (double Across, double Width) Nearest(double3 direction) => (Across(direction), width);

    // One that joins the first. Where it begins, on that one's middle, its width runs out.
    private (double Across, double Width) Joining(double3 direction, double slope)
    {
        var (past, aside) = ((radius * Math.Asin(double3.Dot(direction, ahead))) - along, (radius * Math.Asin(double3.Dot(direction, left))) - rivers[0].Offset);
        var way = new double2(1, -slope) * (1 / Math.Sqrt(1 + (slope * slope)));
        return ((way.X * aside) - (way.Y * past), width + (2 * Math.Min((past * way.X) + (aside * way.Y), 0)));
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

    private double Height(double3 direction) =>
        Math.Clamp(Math.Min(Math.Abs(Across(direction)) - (width / 2), Math.Min(Beside(Joining(direction, slopes.First)), Beside(Joining(direction, slopes.Second)))), -1, Banks);

    private static double Beside((double Across, double Width) river) => Math.Abs(river.Across) - (river.Width / 2);
}
