using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>A stone's axes where it lies, x along the face, y up it and z out of it, and its own turn within them.</summary>
[VisualOutput]
internal readonly record struct StoneFrame(Vector3 Centre, Vector3 X, Vector3 Y, Vector3 Z, Quaternion Turn)
{
    public Vector3 Direction(Vector3 local)
    {
        var turned = Vector3.Transform(local, Turn);
        return (X * turned.X) + (Y * turned.Y) + (Z * turned.Z);
    }

    public Vector3 Point(Vector3 local) => Centre + Direction(local);
}

/// <summary>
/// A rock of the rock Generator's as a stone to build with: its levels with a vertex for every axis its triangles are
/// projected along, so no triangle smears, fitted to a place in a face.
/// </summary>
[VisualOutput]
internal sealed class StoneRock
{
    /// <summary>Working memory for one rock: far below a boulder's 7 MiB, as these have few triangles.</summary>
    public const int ScratchBytes = 4 << 20;

    private readonly Vector3 _centre;
    private readonly (Vertex[] Vertices, int[] Indices)[] _levels = new (Vertex[], int[])[MeshBundle.LevelCount];

    private StoneRock(MeshBundle mesh)
    {
        Size = mesh.BoundsMax - mesh.BoundsMin;
        _centre = (mesh.BoundsMax + mesh.BoundsMin) * 0.5f;
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            _levels[n] = Split(mesh.Levels[n]);
        }
    }

    /// <summary>A vertex's colour word from where it lies, which way it faces, how hollow the rock is there and how deep it lies behind the face.</summary>
    public delegate uint Colour(Vector3 position, Vector3 normal, float hollow, float depth);

    /// <summary>The rock's own size in metres.</summary>
    public Vector3 Size { get; }

    /// <summary>Makes a rock at a stone's few triangles.</summary>
    public static StoneRock Make(in RockRecipe recipe, GenScratch scratch, in GenContext context)
    {
        context.ThrowIfCancelled();
        scratch.Reset();
        return new StoneRock(new RockGenerator().Generate(recipe with { Details = new DetailBudgets(300, 130, 56, 24) }, new GenContext(scratch, context.Cancellation)));
    }

    /// <summary>Lays the rock into a place at one of its levels, without the triangles that lie deeper than <paramref name="hidden"/>.</summary>
    /// <param name="draft">Takes the triangles.</param>
    /// <param name="tier">The rock's level, 0 the finest.</param>
    /// <param name="frame">The place.</param>
    /// <param name="size">The place's size in metres.</param>
    /// <param name="flip">1 or -1 for each axis, an even number of them -1: one of the four ways a stone can lie in its place.</param>
    /// <param name="shift">Moves its texture coordinates, so no two stones show the same piece.</param>
    /// <param name="origin">The mesh's origin.</param>
    /// <param name="budget">The most triangles the draft may hold.</param>
    /// <param name="hidden">The depth in metres past which a triangle is left out.</param>
    /// <param name="depth">How deep a point lies behind the face.</param>
    /// <param name="colour">A vertex's colour word.</param>
    /// <returns>False once the budget is used up.</returns>
    public bool Lay(ref MeshDraft draft, int tier, in StoneFrame frame, Vector3 size, Vector3 flip, Vector2 shift, Vector3 origin, int budget, float hidden, Func<Vector3, float> depth, Colour colour)
    {
        var scale = size / Size;
        var (vertices, indices) = _levels[tier];
        Span<float> depths = stackalloc float[vertices.Length];
        Span<int> made = stackalloc int[vertices.Length];
        for (var v = 0; v < vertices.Length; v++)
        {
            depths[v] = depth(frame.Point((vertices[v].Position - _centre) * flip * scale));
        }

        made.Fill(-1);
        Span<int> corners = stackalloc int[3];
        for (var t = 0; t < indices.Length; t += 3)
        {
            if (depths[indices[t]] > hidden && depths[indices[t + 1]] > hidden && depths[indices[t + 2]] > hidden)
            {
                continue;
            }

            if (draft.Triangles >= budget || draft.VertexCount + 3 > draft.MaxVertices)
            {
                return false;
            }

            // A vertex is made when the first triangle that stays needs it.
            for (var k = 0; k < 3; k++)
            {
                var v = indices[t + k];
                if (made[v] < 0)
                {
                    made[v] = draft.AddVertex(In(vertices[v], frame, flip, scale, shift, origin, depths[v], colour));
                }

                corners[k] = made[v];
            }

            draft.AddTriangle(corners[0], corners[1], corners[2]);
        }

        return true;
    }

    /// <summary>One side of a stone as a flat piece, for a stone seen from far off: two triangles.</summary>
    /// <param name="draft">Takes the triangles; the caller sees that they fit.</param>
    /// <param name="frame">The stone's place.</param>
    /// <param name="half">Half its size.</param>
    /// <param name="outward">The side, one of the frame's axes either way.</param>
    /// <param name="dice">The stone's own numbers.</param>
    /// <param name="origin">The mesh's origin.</param>
    /// <param name="colour">A vertex's colour word.</param>
    /// <param name="corners">For each of the stone's eight corners how far out it lies along X and Y, as shares of the half size, so that its sides meet; without them each side draws its own from the dice.</param>
    public static void Flat(ref MeshDraft draft, in StoneFrame frame, Vector3 half, Vector3 outward, ref Dice dice, Vector3 origin, Colour colour, scoped ReadOnlySpan<Vector2> corners = default)
    {
        var up = outward.Y == 0 ? Vector3.UnitY : -Vector3.UnitZ;
        var side = Vector3.Cross(up, outward);
        var normal = frame.Direction(outward);
        var first = draft.VertexCount;
        for (var k = 0; k < 4; k++)
        {
            // No corner quite square, or a wall far off is one of bricks.
            var corner = outward + (side * (k is 1 or 2 ? 1 : -1)) + (up * (k > 1 ? 1 : -1));
            corner = corners.IsEmpty
                ? (outward + (side * (k is 1 or 2 ? 1 : -1) * dice.In(0.84f, 1)) + (up * (k > 1 ? 1 : -1) * dice.In(0.78f, 1))) * half
                : corner * new Vector3(corners[(corner.X > 0 ? 1 : 0) + (corner.Y > 0 ? 2 : 0) + (corner.Z > 0 ? 4 : 0)], 1) * half;
            draft.AddVertex(new MeshFileVertex
            {
                Position = frame.Point(corner) - origin,
                Normal = normal,
                Tangent = new Vector4(frame.Direction(side), 1),
                TexCoord0 = new Vector2(Vector3.Dot(corner, side), -Vector3.Dot(corner, up)),
                Color = colour(frame.Point(corner), normal, 0, 0),
            });
        }

        draft.AddTriangle(first, first + 1, first + 2);
        draft.AddTriangle(first, first + 2, first + 3);
    }

    private MeshFileVertex In(in Vertex from, in StoneFrame frame, Vector3 flip, Vector3 scale, Vector2 shift, Vector3 origin, float depth, Colour colour)
    {
        var local = (from.Position - _centre) * flip * scale;
        var position = frame.Point(local);
        var normal = frame.Direction(Vector3.Normalize(from.Normal * flip / scale));
        var (u, w, axis, up) = from.Axis switch
        {
            0 => (local.Z, local.Y, Vector3.UnitZ, Vector3.UnitY),
            1 => (local.X, local.Z, Vector3.UnitX, Vector3.UnitZ),
            _ => (local.X, local.Y, Vector3.UnitX, Vector3.UnitY),
        };
        var tangent = frame.Direction(axis);
        tangent = Vector3.Normalize(tangent - (normal * Vector3.Dot(normal, tangent)));

        // The bitangent runs against v, as MeshDraft.ProjectUvs lays images: a side seen in the mirror turns it round.
        var hand = Vector3.Dot(Vector3.Cross(normal, tangent), frame.Direction(up)) > 0 ? 1 : -1;
        return new MeshFileVertex
        {
            Position = position - origin,
            Normal = normal,
            Tangent = new Vector4(tangent, hand),
            TexCoord0 = new Vector2(u, -w) + shift,
            Color = colour(position, normal, from.Hollow, depth),
        };
    }

    private static (Vertex[] Vertices, int[] Indices) Split(DetailLevel level)
    {
        var vertices = new List<Vertex>();
        var indices = new int[level.Indices.Length];
        var made = new int[level.Vertices.Length * 3];
        var sides = new List<Vector3>();
        Array.Fill(made, -1);
        for (var t = 0; t < indices.Length; t += 3)
        {
            var a = level.Vertices[(int)level.Indices[t]].Position;
            var across = Vector3.Cross(level.Vertices[(int)level.Indices[t + 1]].Position - a, level.Vertices[(int)level.Indices[t + 2]].Position - a);
            var normal = Vector3.Abs(across);
            var axis = normal.X > normal.Y ? (normal.X > normal.Z ? 0 : 2) : (normal.Y > normal.Z ? 1 : 2);
            for (var k = 0; k < 3; k++)
            {
                var from = (int)level.Indices[t + k];
                ref var at = ref made[(from * 3) + axis];
                if (at < 0)
                {
                    at = vertices.Count;
                    var vertex = level.Vertices[from];
                    vertices.Add(new Vertex(vertex.Position, vertex.Normal, ((vertex.Color >> 8) & 0xFF) / 255f, axis));
                    sides.Add(default);
                }

                sides[at] += across;
                indices[t + k] = at;
            }
        }

        // Each side shades by its own triangles for the most part, so its edges are a broken stone's, not a loaf's.
        for (var v = 0; v < vertices.Count; v++)
        {
            vertices[v] = vertices[v] with { Normal = Vector3.Normalize(Vector3.Lerp(vertices[v].Normal, Vector3.Normalize(sides[v]), 0.75f)) };
        }

        return ([.. vertices], indices);
    }

    /// <summary>A vertex of the rock with the axis its texture coordinates are projected along.</summary>
    private readonly record struct Vertex(Vector3 Position, Vector3 Normal, float Hollow, int Axis);
}
