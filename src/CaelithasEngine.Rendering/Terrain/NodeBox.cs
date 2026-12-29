using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// The box of some of a Surface Chunk's points, in the body-fixed frame. A Node keeps one a quarter: its children morph into the points there.
internal readonly record struct NodeBox(double3 Min, double3 Max)
{
    public const int Quarters = 4;

    private const int Half = SurfaceChunk.Quads / 2;

    public static readonly NodeBox Empty = new(new double3(double.MaxValue), new double3(double.MinValue));

    [HotPath]
    public NodeBox With(double3 p) => new(
        new double3(Math.Min(Min.X, p.X), Math.Min(Min.Y, p.Y), Math.Min(Min.Z, p.Z)),
        new double3(Math.Max(Max.X, p.X), Math.Max(Max.Y, p.Y), Math.Max(Max.Z, p.Z)));

    [HotPath]
    public NodeBox With(in NodeBox other) => new(
        new double3(Math.Min(Min.X, other.Min.X), Math.Min(Min.Y, other.Min.Y), Math.Min(Min.Z, other.Min.Z)),
        new double3(Math.Max(Max.X, other.Max.X), Math.Max(Max.Y, other.Max.Y), Math.Max(Max.Z, other.Max.Z)));

    // The sphere around it, widened by the Skirt's depth.
    [HotPath]
    public NodeBounds Sphere(double skirt)
    {
        var half = (Max - Min) * 0.5;
        return new NodeBounds((Min + Max) * 0.5, Math.Sqrt((half.X * half.X) + (half.Y * half.Y) + (half.Z * half.Z)) + skirt);
    }

    // The boxes of a chunk's quarters, by child (NodeId.Child), its own points only and not its border's. The rows in the middle belong to both sides.
    // before: of the points as they were before the step the chunk was built for.
    [HotPath]
    public static void Of(SurfaceChunk chunk, Span<NodeBox> quarters, bool before = false)
    {
        var points = chunk.Points;
        var higher = before ? chunk.Higher : [];
        for (var quarter = 0; quarter < Quarters; quarter++)
        {
            var box = Empty;
            var (left, top) = ((quarter & 1) * Half, (quarter >> 1) * Half);
            for (var j = top; j <= top + Half; j++)
            {
                var first = SurfaceChunk.IndexOf(left, j);
                for (var i = first; i <= first + Half; i++)
                {
                    var p = points[i];
                    if (before)
                    {
                        p *= 1 - (higher[i] / Math.Sqrt(double3.Dot(p, p)));
                    }

                    box = box.With(p);
                }
            }

            quarters[quarter] = box;
        }
    }

    public static NodeBox Of(ReadOnlySpan<NodeBox> quarters) => quarters[0].With(quarters[1]).With(quarters[2]).With(quarters[3]);
}
