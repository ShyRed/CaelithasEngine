using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Views;

// The CPU mirror of the Hi-Z pyramid (hiz.slang) and of cull.slang's occlusion test, in the same float operations.
// Under reversed Z the farthest depth is the smallest, so each texel keeps the MIN of the depths it covers. Level 0 is
// a View's area halved and rounded up, each next level the one before halved and rounded up, down to 1 x 1; a texel of
// level m covers the pixels whose coordinates shifted right by m + 1 give its own, clamped at the area's last row and
// column, so it never reads past the area and odd sizes lose nothing (docs/research/two-pass-hi-z.md).
// A sphere is occluded when its nearest depth is below the MIN of the texels under its projected box.
internal static class HiZ
{
    // The most levels a pyramid has: enough for a View 65,536 pixels across.
    public const int MaxLevels = 16;

    // How many levels a View of this size builds: down to 1 x 1.
    public static int Levels(int2 area)
    {
        var largest = Math.Max(area.X, area.Y);
        var levels = 1;
        while ((1 << levels) < largest)
        {
            levels++;
        }

        return levels;
    }

    // The size of level m of a View's pyramid.
    public static int2 LevelSize(int2 area, int level)
    {
        var shift = level + 1;
        var round = (1 << shift) - 1;
        return new int2((area.X + round) >> shift, (area.Y + round) >> shift);
    }

    // Floats a whole pyramid of a View this size holds, level 0 first, each row by row.
    public static int Length(int2 area)
    {
        var length = 0;
        for (var level = 0; level < Levels(area); level++)
        {
            var size = LevelSize(area, level);
            length += size.X * size.Y;
        }

        return length;
    }

    // hiz.slang's reduce over a whole pyramid: depth is the View's area, row by row.
    public static void Build(ReadOnlySpan<float> depth, int2 area, Span<float> pyramid)
    {
        var parent = depth;
        var parentSize = area;
        var offset = 0;
        for (var level = 0; level < Levels(area); level++)
        {
            var size = LevelSize(area, level);
            var texels = pyramid.Slice(offset, size.X * size.Y);
            for (var y = 0; y < size.Y; y++)
            {
                for (var x = 0; x < size.X; x++)
                {
                    int px = x * 2, py = y * 2;
                    var qx = Math.Min(px + 1, parentSize.X - 1);
                    var qy = Math.Min(py + 1, parentSize.Y - 1);
                    var row = py * parentSize.X;
                    var next = qy * parentSize.X;
                    texels[(y * size.X) + x] = MathF.Min(MathF.Min(parent[row + px], parent[row + qx]), MathF.Min(parent[next + px], parent[next + qx]));
                }
            }

            parent = texels;
            parentSize = size;
            offset += size.X * size.Y;
        }
    }

    // cull.slang's occluded: whether a sphere, centre in view axes (the camera looks down -z) and radius, lies behind
    // every texel of the pyramid under its projected box. A sphere reaching the near plane is never occluded.
    public static bool Occluded(in CullView view, float3 centre, float radius, int2 area, ReadOnlySpan<float> pyramid)
    {
        var forward = -centre.Z;
        var near = view.Projection.Z;
        if (forward - radius <= near)
        {
            return false;
        }

        // The tangents from the eye to the sphere in the x-z and y-z planes, as slopes x / forward (Mara and McGuire
        // 2013); a tangent past 90 degrees from the view axis has no slope, so that side of the box is open.
        var c2 = (forward * forward) - (radius * radius);
        var (left, right) = Tangents(centre.X, forward, radius, c2);
        var (bottom, top) = Tangents(centre.Y, forward, radius, c2);

        // Clip x = f / aspect * x, y = -f * y; pixels run right and down.
        var x0 = Pixel(view.Projection.X * left, area.X);
        var x1 = Pixel(view.Projection.X * right, area.X);
        var y0 = Pixel(-view.Projection.Y * top, area.Y);
        var y1 = Pixel(-view.Projection.Y * bottom, area.Y);

        // The finest level whose texels split the box's pixel span at most once per axis: the highest bit in which
        // its first and last pixel differ.
        var differ = (x0 ^ x1) | (y0 ^ y1);
        var highest = differ == 0 ? 0 : 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)differ);
        var level = Math.Min(Math.Max(highest, 1) - 1, Levels(area) - 1);
        var offset = 0;
        for (var m = 0; m < level; m++)
        {
            var s = LevelSize(area, m);
            offset += s.X * s.Y;
        }

        var size = LevelSize(area, level);
        var shift = level + 1;
        int tx0 = x0 >> shift, tx1 = x1 >> shift, ty0 = y0 >> shift, ty1 = y1 >> shift;
        var farthest = MathF.Min(
            MathF.Min(pyramid[offset + (ty0 * size.X) + tx0], pyramid[offset + (ty0 * size.X) + tx1]),
            MathF.Min(pyramid[offset + (ty1 * size.X) + tx0], pyramid[offset + (ty1 * size.X) + tx1]));

        // Reversed Z, infinite far: depth = near / distance, so the sphere's nearest depth is the largest it has.
        return near / (forward - radius) < farthest;
    }

    // The slopes c / forward of the two tangents from the eye to a circle at (c, forward), radius r.
    private static (float Low, float High) Tangents(float c, float forward, float radius, float c2)
    {
        const float open = 1e30f;
        var length = MathF.Sqrt((c * c) + c2);
        var lowDenominator = (forward * length) + (c * radius);
        var highDenominator = (forward * length) - (c * radius);
        var low = lowDenominator > 0 ? ((c * length) - (radius * forward)) / lowDenominator : -open;
        var high = highDenominator > 0 ? ((c * length) + (radius * forward)) / highDenominator : open;
        return (low, high);
    }

    // The pixel column (or row) a clip coordinate falls in, clamped to the area.
    private static int Pixel(float clip, int size) => (int)Math.Clamp(MathF.Floor(((clip * 0.5f) + 0.5f) * size), 0f, size - 1);
}
