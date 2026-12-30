using System.Numerics;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Meshes;

/// <summary>Ways to lay a texture onto a mesh in pieces: each triangle lies in one chart, and each chart gives its vertices their place on the texture.</summary>
internal interface IUvCharts
{
    /// <summary>How many there are.</summary>
    int Count { get; }

    /// <summary>The chart a triangle lies in.</summary>
    int Of(Vector3 a, Vector3 b, Vector3 c);

    /// <summary>A vertex's place on a chart, and the way u runs there, along the surface, with the bitangent's sign in W.</summary>
    (Vector2 Uv, Vector4 Tangent) At(Vector3 position, Vector3 normal, int chart);
}

/// <summary>The six sides of a box: a triangle takes the one it faces most.</summary>
internal readonly struct BoxCharts(float metresPerTile) : IUvCharts
{
    public int Count => 6;

    public int Of(Vector3 a, Vector3 b, Vector3 c)
    {
        var normal = Vector3.Cross(b - a, c - a);
        var axis = MeshDraft.MainAxis(normal);
        return (axis * 2) + (axis switch { 0 => normal.X < 0, 1 => normal.Y < 0, _ => normal.Z < 0 } ? 1 : 0);
    }

    // The way u runs in MeshDraft.Along, laid onto the surface. No side is mirrored, so the bitangent's sign is always plus.
    // Known exactly, it also holds for triangles too thin for MeshDraft.Tangents to tell their way.
    public (Vector2 Uv, Vector4 Tangent) At(Vector3 position, Vector3 normal, int chart)
    {
        var (axis, isNegative) = (chart / 2, chart % 2 == 1);
        var across = axis switch
        {
            0 => new Vector3(0, 0, isNegative ? 1 : -1),
            1 => Vector3.UnitX,
            _ => new Vector3(isNegative ? -1 : 1, 0, 0),
        };
        return (MeshDraft.Along(position, axis, isNegative, metresPerTile), new Vector4(OnSurface(across, normal), 1));
    }

    /// <summary>A direction laid onto the surface.</summary>
    internal static Vector3 OnSurface(Vector3 along, Vector3 normal)
    {
        var tangent = along - (normal * Vector3.Dot(along, normal));

        // The shading normal may point along u itself: any way along the surface will do.
        return Vector3.Normalize(tangent.LengthSquared() < 1e-6f ? Vector3.Cross(normal, Vector3.UnitY) : tangent);
    }
}

/// <summary>Each Loft of a Shape in two halves, from its upper side down to its lower one, and a box for its other parts.</summary>
internal readonly struct PartCharts(ShapeDraft shape, float metresPerTile) : IUvCharts
{
    private readonly BoxCharts _box = new(metresPerTile);

    public int Count => (2 * shape.Parts) + _box.Count;

    public int Of(Vector3 a, Vector3 b, Vector3 c)
    {
        Span<PartShare> shares = stackalloc PartShare[ShapeDraft.MaxParts];
        var middle = (a + b + c) / 3;

        // The largest share comes first.
        var part = shape.At(middle, shares) > 0 ? shares[0].Part : 0;
        return shape.LiesOn(part, middle) is { } place ? (2 * part) + (place.Around < 0 ? 1 : 0) : (2 * shape.Parts) + _box.Of(a, b, c);
    }

    public (Vector2 Uv, Vector4 Tangent) At(Vector3 position, Vector3 normal, int chart)
    {
        if (chart >= 2 * shape.Parts)
        {
            return _box.At(position, normal, chart - (2 * shape.Parts));
        }

        var place = shape.LiesOn(chart / 2, position)!.Value;
        var half = chart % 2 == 0 ? 1 : -1;

        // From above, 0, down this half to below, π. A corner a little past either goes on beyond it.
        var around = place.Around * half;
        around = around < -MathF.PI / 2 ? around + (2 * MathF.PI) : around;

        // Around grows towards ahead × up, and the bitangent, normal × tangent, points against v, as on the box.
        return (new Vector2(place.Metres, around * place.Reach) / metresPerTile, new Vector4(BoxCharts.OnSurface(place.Ahead, normal), half));
    }
}
