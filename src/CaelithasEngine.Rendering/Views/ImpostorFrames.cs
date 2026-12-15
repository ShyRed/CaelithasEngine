using System.Numerics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Rendering.Views;

// The CPU mirror of impostor-frames.slang and of impostor.slang's frame pick: where each of an Impostor's N x N frames
// looks from, the frame's image axes, and which three frames a view blends with what weights. The bake takes its view
// directions from here; tests hold the mapping to its promises (docs/design/impostors.md).
internal static class ImpostorFrames
{
    // impostor-frames.slang's word bits: views per side, the whole sphere, the atlas's side as a power of two.
    public const uint ViewsMask = 0xFF;

    // The most views a side the word holds.
    public const int MaxViews = (int)ViewsMask;
    public const uint FullBit = 1u << 8;
    public const int SizeShift = 9;

    // The mesh row's Impostor word for a request (impostor-frames.slang).
    public static uint Word(in ImpostorRequest request) =>
        (uint)request.Views | (request.Layout == ImpostorLayout.Octahedral ? FullBit : 0) | ((uint)System.Numerics.BitOperations.Log2((uint)request.AtlasSize) << SizeShift);

    // Texels across one frame's cell: the atlas holds Views whole cells per side, the rest of it is border.
    public static int CellSize(in ImpostorRequest request) => request.AtlasSize / request.Views;

    // frameEncode: a unit direction to [0, 1]^2.
    public static Vector2 Encode(Vector3 n, bool full)
    {
        if (full)
        {
            var sum = MathF.Abs(n.X) + MathF.Abs(n.Y) + MathF.Abs(n.Z);
            var p = new Vector2(n.X / sum, n.Z / sum);
            if (n.Y < 0)
            {
                p = new Vector2((1 - MathF.Abs(p.Y)) * SignNotZero(p.X), (1 - MathF.Abs(p.X)) * SignNotZero(p.Y));
            }

            return (p * 0.5f) + new Vector2(0.5f);
        }

        var y = MathF.Max(n.Y, 0);
        var l1 = MathF.Abs(n.X) + y + MathF.Abs(n.Z) + 1e-9f;
        var q = new Vector2(n.X / l1, n.Z / l1);
        return (new Vector2(q.X + q.Y, q.X - q.Y) * 0.5f) + new Vector2(0.5f);
    }

    // frameDecode: [0, 1]^2 back to a unit direction.
    public static Vector3 Decode(Vector2 e, bool full)
    {
        e = (e * 2f) - Vector2.One;
        if (full)
        {
            var n = new Vector3(e.X, 1 - MathF.Abs(e.X) - MathF.Abs(e.Y), e.Y);
            if (n.Y < 0)
            {
                n = new Vector3((1 - MathF.Abs(n.Z)) * SignNotZero(n.X), n.Y, (1 - MathF.Abs(n.X)) * SignNotZero(n.Z));
            }

            return Vector3.Normalize(n);
        }

        var p = new Vector2(e.X + e.Y, e.X - e.Y) * 0.5f;
        return Vector3.Normalize(new Vector3(p.X, 1 - MathF.Abs(p.X) - MathF.Abs(p.Y), p.Y));
    }

    // The view direction of the frame in cell (column, row) of a grid of views per side.
    public static Vector3 Direction(int column, int row, int views, bool full) =>
        Decode(new Vector2(column, row) / (views - 1), full);

    // frameBasis: right and up span the frame's image plane for a view from d.
    public static (Vector3 Right, Vector3 Up) Basis(Vector3 d)
    {
        var reference = MathF.Abs(d.Y) > 0.999f ? Vector3.UnitZ : Vector3.UnitY;
        var right = Vector3.Normalize(Vector3.Cross(reference, d));
        return (right, Vector3.Cross(d, right));
    }

    // impostor.slang's pick: the three grid cells around a view from d and their weights, which sum to 1.
    public static (Vector2 C0, Vector2 C1, Vector2 C2, Vector3 Weights) Blend(Vector3 d, int views, bool full)
    {
        float last = views - 1;
        var grid = Encode(d, full) * last;
        // Clamped both ways: a direction on the square's edge rounds a hair outside it.
        var b = Vector2.Clamp(new Vector2(MathF.Floor(grid.X), MathF.Floor(grid.Y)), Vector2.Zero, new Vector2(last - 1));
        var f = grid - b;
        var c1 = b + Vector2.UnitX;
        var c2 = b + Vector2.UnitY;
        return f.X + f.Y <= 1
            ? (b, c1, c2, new Vector3(1 - f.X - f.Y, f.X, f.Y))
            : (b + Vector2.One, c1, c2, new Vector3(f.X + f.Y - 1, 1 - f.Y, 1 - f.X));
    }

    private static float SignNotZero(float v) => v >= 0 ? 1 : -1;
}
