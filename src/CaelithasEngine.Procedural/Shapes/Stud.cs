using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>The flat round heads of rivets and nails, each closed.</summary>
[Deterministic]
internal static class Stud
{
    private const int Rows = 4;

    // Both ends of its line are points.
    public static int TrianglesOf(int columns) => columns * ((2 * Rows) - 2);

    /// <summary>Lays one on a surface.</summary>
    /// <param name="mesh">Where it is added.</param>
    /// <param name="at">Its middle, on the surface.</param>
    /// <param name="away">Off the surface, of length 1.</param>
    /// <param name="up">Along the surface, of length 1.</param>
    /// <param name="radius">In metres.</param>
    /// <param name="columns">How many corners it has.</param>
    /// <returns>Its first vertex.</returns>
    public static int Lay(ref MeshDraft mesh, Vector3 at, Vector3 away, Vector3 up, float radius, int columns)
    {
        // It begins a little inside the surface, so that no light comes through under it.
        var head = Turned.Line([(0, -0.0006f), (radius, -0.0006f), (radius, -0.0006f), (0.8f * radius, 0.0018f), (0, 0.0026f)]);
        var side = Vector3.Cross(up, away);
        return mesh.Lay(new Sheet { Rows = Rows, Columns = columns, End = static _ => 4, Keep = [1] }, (along, around) =>
        {
            var p = head(along, around);
            return at + (side * p.Z) + (away * p.Y) + (up * p.X);
        });
    }
}
