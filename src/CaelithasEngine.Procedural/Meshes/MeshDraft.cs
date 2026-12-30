using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.MeshOptimizer;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Meshes;

/// <summary>Which vertices share a smooth normal in <see cref="MeshDraft.Normals"/>.</summary>
public enum NormalSmoothing
{
    /// <summary>Every vertex at the same position, so UV seams stay smooth.</summary>
    AcrossSeams,

    /// <summary>Each vertex on its own: after <see cref="MeshDraft.Unweld"/>, each triangle is flat.</summary>
    PerVertex,
}

/// <summary>How <see cref="MeshDraft.ProjectUvs"/> maps positions to texture coordinates.</summary>
public enum UvProjection
{
    /// <summary>Along the axis the vertex's normal points most along, so each side of a box gets its own square.</summary>
    Box,

    /// <summary>Along X, as seen from +X.</summary>
    AlongX,

    /// <summary>Along Y, as seen from above.</summary>
    AlongY,

    /// <summary>Along Z, as seen from +Z.</summary>
    AlongZ,
}

/// <summary>A rigid move with a uniform scale: scale, then rotate, then translate.</summary>
/// <param name="Translation">Added last.</param>
/// <param name="Rotation">A unit quaternion.</param>
/// <param name="Scale">A positive factor applied first.</param>
public readonly record struct MeshTransform(Vector3 Translation, Quaternion Rotation, float Scale)
{
    /// <summary>No change.</summary>
    public static MeshTransform Identity => new(Vector3.Zero, Quaternion.Identity, 1);
}

/// <summary>What <see cref="MeshDraft.Simplify"/> achieved.</summary>
/// <param name="Triangles">The triangles left, never over the target.</param>
/// <param name="Error">
/// How far, in metres, the result strays from the source, by meshoptimizer's quadric estimate: an estimate, not a
/// bound. In the property test the farthest source vertex lay up to 1.8 times as far from the result.
/// </param>
/// <param name="WithinError">Whether <paramref name="Error"/> stayed within the bound asked for; when the bound stops short of the target, the target wins.</param>
public readonly record struct SimplifyResult(int Triangles, float Error, bool WithinError);

/// <summary>
/// A mesh being built in a Generator's scratch memory, and the pure mesh ops: weld, normals, tangents, UVs, merge,
/// bend and twist, and simplify. <see cref="ToDetailLevel"/> turns it into one Detail Level of a <see cref="MeshBundle"/>.
/// </summary>
/// <remarks>
/// <para>
/// Vertices are in the Cooked Mesh layout (<see cref="MeshFileVertex"/>). Triangles belong to parts, one per material
/// slot of the Generator, in the order they were started; <see cref="StartPart"/> starts one. A part keeps its own
/// vertices: weld never joins two parts' vertices, and <see cref="Simplify"/> refuses a vertex two parts share.
/// </para>
/// <para>
/// Everything an op needs is taken from the <see cref="GenScratch"/> once, in <see cref="Take"/>, so the ops allocate
/// nothing; only <see cref="ToDetailLevel"/> allocates, the level's own arrays. Each op is deterministic: the same
/// draft gives the same bytes on every OS. Weld, tangents, simplify and Meshlets run meshoptimizer
/// (BRUTAL.MeshOptimizer), whose version is part of every mesh Generator's output: a bump changes their golden
/// hashes, so it bumps their Versions.
/// </para>
/// <para>
/// For a mesh that bends, <see cref="Weigh"/> says which bones a vertex hangs on. Every op carries that along, and
/// <see cref="Simplify"/> keeps the rings a joint needs. It takes the place of the second UV set, which such a mesh hasn't.
/// </para>
/// <para>
/// A draft is a <c>ref struct</c> over scratch memory: it is valid until the scratch is reset, and is passed by
/// <c>ref</c> or <c>in</c>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var mesh = MeshDraft.Take(context.Scratch, maxVertices: 4_000, maxIndices: 12_000);
/// var a = mesh.AddVertex(new MeshFileVertex { Position = new Vector3(0, 0, 0) });
/// // ... more vertices and triangles ...
/// mesh.Weld();
/// mesh.Normals();
/// mesh.ProjectUvs(UvProjection.Box, metresPerTile: 2);
/// mesh.Tangents();
/// DetailLevel level0 = mesh.ToDetailLevel(switchScreenHeight: 0.4f);
/// </code>
/// </example>
[Deterministic]
public ref struct MeshDraft
{
    // meshoptimizer's option bits, from meshoptimizer.h of the pinned build.
    private const int SimplifyLockBorder = 1 << 0;
    private const int SimplifyErrorAbsolute = 1 << 2;
    private const int TangentCompatible = 1 << 0;

    // As Cook's glTF importer, so a generated mesh's Meshlets are built as an imported one's.
    private const float ConeWeight = 0.25f;

    // How much a change of unit normal counts against a change of position, with positions scaled to the mesh's
    // extent: keeps creases and silhouettes without stopping simplification on curved surfaces.
    private const float NormalWeight = 0.25f;

    // How much a change of bones counts beside the same. Chosen by trial, on a four-legged body cut from 5,900 triangles to 1,000
    // and bent by a radian at every joint: the farthest vertex lies 192 mm off with 0, 75 with 0.1, 71 with 0.3 and with 1, which
    // keeps the shape at rest less well. A rope gains little.
    private const float BoneWeight = 0.3f;

    // How much a change of brightness counts beside the same, on a mesh with bones: a deer's eyes and nose are a few dark vertices on a
    // smooth head, and by shape alone the coarser levels lose them. On one of a single colour it isn't counted, so nothing changes.
    private const float BrightnessWeight = 0.3f;

    // How much a change of alpha counts beside the same, on a mesh with bones: there it can say what a vertex is of, so that a border
    // between skin and cloth of like brightness, or an iris, stays where it is. All alike, as on an animal, it counts nothing.
    private const float AlphaWeight = 4f;

    private const int Alignment = 16;

    private readonly Span<MeshFileVertex> _vertices;
    private readonly Span<uint> _indices;
    private readonly Span<Part> _parts;
    private readonly Span<byte> _work;
    private int _partCount;

    // Whether a vertex hangs on bones: then TexCoord1 holds the BoneWeights of each.
    private bool _hasBones;

    private MeshDraft(Span<MeshFileVertex> vertices, Span<uint> indices, Span<Part> parts, Span<byte> work)
    {
        _vertices = vertices;
        _indices = indices;
        _parts = parts;
        _work = work;
        _partCount = 1;
    }

    /// <summary>The vertices so far; a Generator may change them in place.</summary>
    public readonly Span<MeshFileVertex> Vertices => _vertices[..VertexCount];

    /// <summary>The triangles so far, three indices each, part by part.</summary>
    public readonly ReadOnlySpan<uint> Indices => _indices[..IndexCount];

    /// <summary>The vertex count.</summary>
    public int VertexCount { get; private set; }

    /// <summary>The index count, three per triangle.</summary>
    public int IndexCount { get; private set; }

    /// <summary>The triangle count.</summary>
    public readonly int Triangles => IndexCount / 3;

    /// <summary>The most vertices it can hold.</summary>
    public readonly int MaxVertices => _vertices.Length;

    /// <summary>The most indices it can hold.</summary>
    public readonly int MaxIndices => _indices.Length;

    /// <summary>Takes an empty draft and the working memory of its ops from <paramref name="scratch"/>.</summary>
    /// <param name="scratch">The Generator call's scratch memory; the draft lives until it is reset.</param>
    /// <param name="maxVertices">The most vertices. <see cref="Unweld"/> and <see cref="Tangents"/> may need as many as indices.</param>
    /// <param name="maxIndices">The most indices, three per triangle.</param>
    /// <param name="maxParts">The most parts (material slots).</param>
    /// <returns>The draft, with one part for material slot 0 started.</returns>
    /// <exception cref="InvalidOperationException">The scratch budget is too small: a draft takes about 100 bytes per index and 75 per vertex.</exception>
    public static MeshDraft Take(GenScratch scratch, int maxVertices, int maxIndices, int maxParts = 8)
    {
        ArgumentNullException.ThrowIfNull(scratch);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxVertices);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxIndices);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxParts);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxVertices, MeshFile.MaxElements);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxIndices, MeshFile.MaxElements);
        var work = WorkBytes(maxVertices, maxIndices, maxParts);
        if (work > int.MaxValue)
        {
            throw new InvalidOperationException($"A draft of {maxVertices} vertices and {maxIndices} indices needs {work} bytes of working memory, more than one span holds.");
        }

        return new MeshDraft(scratch.Take<MeshFileVertex>(maxVertices), scratch.Take<uint>(maxIndices), scratch.Take<Part>(maxParts), scratch.Take<byte>((int)work));
    }

    /// <summary>
    /// Takes a draft too large for scratch memory from what the run's threads share, with working memory for no more than
    /// <see cref="Normals"/>, <see cref="Simplify"/> and <see cref="DropFolds"/>: a mesher's raw mesh, which is reduced at once.
    /// </summary>
    internal static MeshDraft Raw(scoped in GenContext context, int maxVertices, int maxIndices)
    {
        const int Parts = 1;
        var work = (72L * maxVertices) + (8L * maxIndices) + (16L * Alignment);
        return work <= int.MaxValue
            ? new MeshDraft(context.Rent<MeshFileVertex>(maxVertices).Span, context.Rent<uint>(maxIndices).Span, context.Rent<Part>(Parts).Span, context.Rent<byte>((int)work).Span)
            : throw new InvalidOperationException($"A raw mesh of {maxIndices / 3} triangles is too large; mesh it with a larger cell.");
    }

    /// <summary>Adds a copy of a vertex, with its bones.</summary>
    internal int AddCopy(int vertex)
    {
        EnsureVertices(VertexCount + 1);
        _vertices[VertexCount] = _vertices[vertex];
        return VertexCount++;
    }

    /// <summary>What a vertex hangs on, in a draft with bones.</summary>
    internal readonly BoneWeights WeightsOf(int vertex) => Unsafe.BitCast<Vector2, BoneWeights>(_vertices[vertex].TexCoord1);

    /// <summary>The material slot of the part an index belongs to.</summary>
    internal readonly uint MaterialOf(int index)
    {
        var part = _partCount - 1;
        while (part > 0 && _parts[part].FirstIndex > index)
        {
            part--;
        }

        return _parts[part].Material;
    }

    /// <summary>Gives one corner of a triangle another vertex.</summary>
    internal readonly void Rehang(int corner, int vertex) => _indices[corner] = (uint)vertex;

    /// <summary>Empties the draft, keeping its memory.</summary>
    public void Clear()
    {
        VertexCount = 0;
        IndexCount = 0;
        _parts[0] = new Part(0, 0);
        _partCount = 1;
        _hasBones = false;
    }

    /// <summary>Adds a vertex.</summary>
    /// <param name="vertex">The vertex; its reserved word is cleared.</param>
    /// <returns>Its index.</returns>
    /// <exception cref="InvalidOperationException">The draft is full.</exception>
    public int AddVertex(in MeshFileVertex vertex)
    {
        if (VertexCount == _vertices.Length)
        {
            throw new InvalidOperationException($"The draft holds at most {_vertices.Length} vertices; take a larger one.");
        }

        _vertices[VertexCount] = vertex with { Reserved = 0 };
        return VertexCount++;
    }

    /// <summary>Hangs a vertex on bones, for a mesh that bends. Once one vertex hangs on bones, each has to.</summary>
    /// <remarks>
    /// Vertices at one place should hang on the same bones: where they don't, the surface opens when it bends. Taken from the second
    /// UV set's place in <see cref="Vertices"/>, so leave that alone afterwards.
    /// </remarks>
    /// <param name="vertex">A vertex index, such as <see cref="AddVertex"/> gave.</param>
    /// <param name="weights">The bones, by their numbers in <see cref="MeshBundle.Joints"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The index names no vertex.</exception>
    /// <example>
    /// <code>
    /// mesh.Weigh(mesh.AddVertex(vertex), BoneWeights.Between(upper, lower, 0.5f));
    /// </code>
    /// </example>
    public void Weigh(int vertex, BoneWeights weights)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)vertex, (uint)VertexCount, nameof(vertex));
        _vertices[vertex] = _vertices[vertex] with { TexCoord1 = Unsafe.BitCast<BoneWeights, Vector2>(weights) };
        _hasBones = true;
    }

    /// <summary>Adds a triangle to the current part, counter-clockwise seen from its front.</summary>
    /// <param name="a">A vertex index.</param>
    /// <param name="b">The next one.</param>
    /// <param name="c">The last one.</param>
    /// <exception cref="ArgumentOutOfRangeException">An index names no vertex.</exception>
    /// <exception cref="InvalidOperationException">The draft is full.</exception>
    public void AddTriangle(int a, int b, int c)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)a, (uint)VertexCount, nameof(a));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)b, (uint)VertexCount, nameof(b));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)c, (uint)VertexCount, nameof(c));
        if (IndexCount + 3 > _indices.Length)
        {
            throw new InvalidOperationException($"The draft holds at most {_indices.Length} indices; take a larger one.");
        }

        _indices[IndexCount++] = (uint)a;
        _indices[IndexCount++] = (uint)b;
        _indices[IndexCount++] = (uint)c;
    }

    /// <summary>Sends the triangles added from now on to material slot <paramref name="material"/>.</summary>
    /// <param name="material">The Generator's material slot, which becomes the Submesh's <see cref="MeshFileSubmesh.Material"/>.</param>
    /// <exception cref="InvalidOperationException">The draft has no room for another part.</exception>
    public void StartPart(uint material)
    {
        ref var last = ref _parts[_partCount - 1];
        if (last.FirstIndex == IndexCount)
        {
            last = new Part(IndexCount, material);
        }
        else if (last.Material != material)
        {
            if (_partCount == _parts.Length)
            {
                throw new InvalidOperationException($"The draft holds at most {_parts.Length} parts; take a larger one.");
            }

            _parts[_partCount++] = new Part(IndexCount, material);
        }
    }

    /// <summary>
    /// Adds a <see cref="Sheet"/>: rows and columns laid on a surface, with normals, and texture coordinates in metres (u around, v along).
    /// </summary>
    /// <param name="sheet">How many rows and columns, which part of the surface, and how thick.</param>
    /// <param name="surface">Where the surface lies: a <see cref="Loft.Skin"/>, a <see cref="Turned"/> line or the game's own, which must be pure.</param>
    /// <param name="spots">
    /// Receives where on the Sheet each new vertex lies, for its colour and its bones: <see cref="Sheet.MaxVertices"/> of them, or none.
    /// </param>
    /// <returns>The number of the first new vertex; those after it are the Sheet's too, to the last.</returns>
    /// <exception cref="ArgumentException">
    /// A part, a start or an end leaves nothing of it, the surface isn't finite or doesn't spread out, it bends more sharply than it is thick, or there are too few spots.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">It has too few rows or columns, or a thickness is below 0.</exception>
    /// <exception cref="InvalidOperationException">The draft is full; <see cref="Sheet.MaxVertices"/> and <see cref="Sheet.MaxTriangles"/> say what it needs.</exception>
    /// <example>
    /// <code>
    /// // A tunic, a little outside the body, open in front below the belt.
    /// var tunic = new Sheet { Rows = 24, Columns = 32, Thickness = 0.004f, End = _ =&gt; 5, Keep = [3.2f, 3.5f], Part = along =&gt; Slit(along) };
    /// mesh.Lay(tunic, (along, around) =&gt; body.Skin(along, around, 0.008f), spots);
    /// </code>
    /// </example>
    public int Lay(Sheet sheet, SheetSurface surface, scoped Span<SheetSpot> spots = default)
    {
        if (sheet.Rows < 1 || sheet.Columns < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sheet), (sheet.Rows, sheet.Columns), "A Sheet has a row and a column at least.");
        }

        if (!(sheet.Thickness >= 0) || !float.IsFinite(sheet.Thickness) || !(sheet.Lining is null or >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(sheet), (sheet.Thickness, sheet.Lining), "Thickness and Lining are 0 or more, in metres.");
        }

        if (!spots.IsEmpty && spots.Length < sheet.MaxVertices)
        {
            throw new ArgumentException($"There is room for {spots.Length} spots, and the Sheet may have {sheet.MaxVertices} vertices.", nameof(spots));
        }

        var offset = 0;
        var nodes = (sheet.Rows + 1) * (sheet.Columns + 1);
        EnsureVertices(VertexCount + nodes);
        return SheetMesher.Lay(sheet, surface, ref this, Work<SheetMesher.Node>(ref offset, nodes), Work<float>(ref offset, SheetMesher.Lengths), Work<int>(ref offset, SheetMesher.Counts(sheet)), spots);
    }

    /// <summary>
    /// Adds a <see cref="Profile"/> with depth: a face at each end and sides all round, with exact edges, normals, and texture coordinates in metres.
    /// </summary>
    /// <remarks>It is closed. The middle of its depth lies at z = 0. For a coarser Detail Level give a larger error.</remarks>
    /// <param name="profile">The outline and its holes.</param>
    /// <param name="depth">How deep it is, along z, in metres.</param>
    /// <param name="bevel">How much is taken off every edge of the two faces, at half a right angle; one no wider than the error is left out.</param>
    /// <param name="error">How far a curve's pieces may lie off it, in metres. A hole no larger than twice that closes.</param>
    /// <returns>The number of the first new vertex.</returns>
    /// <exception cref="ArgumentException">Its lines cross, a hole touches another or the outline, or the bevel is wider than its narrowest place allows.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The depth is not above zero, the bevel is negative or takes all of the depth, or the error is too small.</exception>
    /// <exception cref="InvalidOperationException">The draft is full; <see cref="Profile.MaxVertices"/> and <see cref="Profile.MaxTriangles"/> say what it needs.</exception>
    public int Extrude(Profile profile, float depth, float bevel = 0, float error = 0.002f)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!(depth > 0) || !float.IsFinite(depth))
        {
            throw new ArgumentOutOfRangeException(nameof(depth), depth, "The depth is above zero, in metres.");
        }

        if (!(bevel >= 0 && bevel < depth / 2))
        {
            throw new ArgumentOutOfRangeException(nameof(bevel), bevel, $"A bevel is 0 or more and less than half the depth of {depth} m.");
        }

        return ProfileMesher.Of(profile, error).Extrude(ref this, depth, bevel, error);
    }

    /// <summary>
    /// Joins vertices whose every byte is equal within a part, drops vertices no triangle uses, and drops triangles that
    /// then repeat a vertex. Keeps the order of first use.
    /// </summary>
    public unsafe void Weld()
    {
        var offset = 0;
        var remap = Work<int>(ref offset, VertexCount);
        var source = Work<MeshFileVertex>(ref offset, VertexCount);
        MarkParts();
        Vertices.CopyTo(source);
        int unique;
        fixed (int* map = remap)
        fixed (uint* i = _indices)
        fixed (MeshFileVertex* from = source)
        fixed (MeshFileVertex* to = _vertices)
        {
            var size = (Brutal.ByteSize64)sizeof(MeshFileVertex);
            unique = (int)(long)MeshOptimizer.GenerateVertexRemap(map, (int*)i, IndexCount, from, VertexCount, size);
            MeshOptimizer.RemapVertexBuffer(to, from, VertexCount, size, map);
            MeshOptimizer.RemapIndexBuffer((int*)i, (int*)i, IndexCount, map);
        }

        VertexCount = unique;
        ClearReserved();
        DropDegenerate();
    }

    /// <summary>Gives every corner of every triangle its own vertex, for flat shading with <see cref="NormalSmoothing.PerVertex"/>.</summary>
    /// <exception cref="InvalidOperationException">The draft holds fewer vertices than indices.</exception>
    public void Unweld()
    {
        EnsureVertices(IndexCount);
        var offset = 0;
        var source = Work<MeshFileVertex>(ref offset, VertexCount);
        Vertices.CopyTo(source);
        for (var k = 0; k < IndexCount; k++)
        {
            _vertices[k] = source[(int)_indices[k]];
            _indices[k] = (uint)k;
        }

        VertexCount = IndexCount;
    }

    /// <summary>Sets every vertex's normal to the area-weighted mean of the faces around it.</summary>
    /// <param name="smoothing">Which vertices share one normal.</param>
    public unsafe void Normals(NormalSmoothing smoothing = NormalSmoothing.AcrossSeams)
    {
        var offset = 0;
        var owner = Work<int>(ref offset, VertexCount);
        var sums = Work<Vector3>(ref offset, VertexCount);
        sums.Clear();
        if (smoothing == NormalSmoothing.AcrossSeams)
        {
            fixed (int* map = owner)
            fixed (MeshFileVertex* v = _vertices)
            {
                MeshOptimizer.GeneratePositionRemap(map, (float*)v, VertexCount, (Brutal.ByteSize64)sizeof(MeshFileVertex));
            }
        }
        else
        {
            for (var v = 0; v < VertexCount; v++)
            {
                owner[v] = v;
            }
        }

        for (var t = 0; t < IndexCount; t += 3)
        {
            var (a, b, c) = ((int)_indices[t], (int)_indices[t + 1], (int)_indices[t + 2]);
            var face = Cross(Sub(_vertices[b].Position, _vertices[a].Position), Sub(_vertices[c].Position, _vertices[a].Position));
            sums[owner[a]] = Add(sums[owner[a]], face);
            sums[owner[b]] = Add(sums[owner[b]], face);
            sums[owner[c]] = Add(sums[owner[c]], face);
        }

        for (var v = 0; v < VertexCount; v++)
        {
            var sum = sums[owner[v]];
            var length = MathF.Sqrt(Dot(sum, sum));
            _vertices[v] = _vertices[v] with { Normal = length > 0 ? new Vector3(sum.X / length, sum.Y / length, sum.Z / length) : Vector3.UnitY };
        }
    }

    /// <summary>
    /// Sets tangents from positions, normals and the first UV set, with MikkTSpace's weighting and fallbacks, so normal
    /// maps made for MikkTSpace read right. Splits a vertex where its corners need different tangents, as at mirrored UVs.
    /// </summary>
    /// <remarks>Normals must be set first. The tangent is in xyz and the bitangent's sign in w: bitangent = cross(normal, tangent) · w.</remarks>
    /// <exception cref="InvalidOperationException">The split needs more vertices than the draft holds.</exception>
    public unsafe void Tangents()
    {
        var offset = 0;
        var tangents = Work<Vector4>(ref offset, IndexCount);
        var corners = Work<MeshFileVertex>(ref offset, IndexCount);
        var remap = Work<int>(ref offset, IndexCount);
        fixed (Vector4* t = tangents)
        fixed (uint* i = _indices)
        fixed (MeshFileVertex* v = _vertices)
        {
            var stride = (Brutal.ByteSize64)sizeof(MeshFileVertex);
            MeshOptimizer.GenerateTangents((float*)t, (int*)i, IndexCount, (float*)v, VertexCount, stride, (float*)v + 3, stride, (float*)v + 10, stride, TangentCompatible);
        }

        for (var p = 0; p < _partCount; p++)
        {
            var (first, end) = PartRange(p);
            for (var k = first; k < end; k++)
            {
                corners[k] = _vertices[(int)_indices[k]] with { Tangent = tangents[k], Reserved = (uint)p };
            }
        }

        int unique;
        fixed (int* map = remap)
        fixed (MeshFileVertex* from = corners)
        {
            unique = (int)(long)MeshOptimizer.GenerateVertexRemap(map, null, IndexCount, from, IndexCount, (Brutal.ByteSize64)sizeof(MeshFileVertex));
        }

        EnsureVertices(unique);
        for (var k = 0; k < IndexCount; k++)
        {
            _vertices[remap[k]] = corners[k] with { Reserved = 0 };
            _indices[k] = (uint)remap[k];
        }

        VertexCount = unique;
    }

    /// <summary>Sets the first UV set by projecting positions, one texture tile per <paramref name="metresPerTile"/>.</summary>
    /// <remarks>
    /// With <see cref="UvProjection.Box"/>, a vertex shared by faces that point along different axes gets one side's
    /// projection: give each side its own vertices, as <see cref="MeshBundle.WithBoxUvs"/> does, or shade with triplanar mapping.
    /// </remarks>
    /// <param name="projection">How positions map to UVs.</param>
    /// <param name="metresPerTile">The size of one tile, in metres.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="metresPerTile"/> is not positive and finite.</exception>
    public readonly void ProjectUvs(UvProjection projection, float metresPerTile)
    {
        if (!float.IsFinite(metresPerTile) || metresPerTile <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(metresPerTile), metresPerTile, "A tile must be a positive, finite size.");
        }

        for (var v = 0; v < VertexCount; v++)
        {
            var vertex = _vertices[v];
            var (p, n) = (vertex.Position, vertex.Normal);
            var axis = projection switch
            {
                UvProjection.AlongX => 0,
                UvProjection.AlongY => 1,
                UvProjection.AlongZ => 2,
                _ => MainAxis(n),
            };

            var negative = projection == UvProjection.Box && axis switch { 0 => n.X < 0, 1 => n.Y < 0, _ => n.Z < 0 };
            _vertices[v] = vertex with { TexCoord0 = Along(p, axis, negative, metresPerTile) };
        }
    }

    // The axis a direction points most along: 0 for X, 1 for Y, 2 for Z.
    internal static int MainAxis(Vector3 n) =>
        Math.Abs(n.X) >= Math.Abs(n.Y) && Math.Abs(n.X) >= Math.Abs(n.Z) ? 0 : Math.Abs(n.Y) >= Math.Abs(n.Z) ? 1 : 2;

    // A place seen along an axis from outside, from the negative side or the positive: u runs right and v down, as images do, so
    // no side is mirrored.
    internal static Vector2 Along(Vector3 p, int axis, bool negative, float metresPerTile)
    {
        var (u, w) = (axis, negative) switch
        {
            (0, false) => (-p.Z, -p.Y),
            (0, true) => (p.Z, -p.Y),
            (1, false) => (p.X, p.Z),
            (1, true) => (p.X, -p.Z),
            (_, false) => (p.X, -p.Y),
            (_, true) => (-p.X, -p.Y),
        };
        return new Vector2(u / metresPerTile, w / metresPerTile);
    }

    /// <summary>Merges another draft into this one, moved by <paramref name="transform"/>; its parts follow this one's.</summary>
    /// <param name="source">The draft to copy; a different one from this.</param>
    /// <param name="transform">Where its copy goes. Normals and tangents turn with it.</param>
    /// <exception cref="ArgumentException">The source is this draft.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The transform's scale is not positive and finite.</exception>
    /// <exception cref="InvalidOperationException">This draft has no room for the source's vertices, indices or parts; it is left as it was.</exception>
    public void Append(scoped in MeshDraft source, in MeshTransform transform)
    {
        if (!float.IsFinite(transform.Scale) || transform.Scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(transform), transform.Scale, "A merge scales by a positive, finite factor.");
        }

        if (Unsafe.AreSame(ref MemoryMarshal.GetReference(_vertices), ref MemoryMarshal.GetReference(source._vertices)))
        {
            throw new ArgumentException("A draft cannot merge into itself; append a copy.", nameof(source));
        }

        EnsureVertices(VertexCount + source.VertexCount);
        if (IndexCount + source.IndexCount > _indices.Length)
        {
            throw new InvalidOperationException($"The draft holds at most {_indices.Length} indices; take a larger one.");
        }

        // Count the parts StartPart will open, so a draft without room for them is left as it was.
        var parts = _partCount;
        var (material, empty) = (_parts[_partCount - 1].Material, _parts[_partCount - 1].FirstIndex == IndexCount);
        for (var p = 0; p < source._partCount; p++)
        {
            var opens = !empty && source._parts[p].Material != material;
            parts += opens ? 1 : 0;
            var (begin, end) = source.PartRange(p);
            (material, empty) = (source._parts[p].Material, (empty || opens) && begin == end);
        }

        if (parts > _parts.Length)
        {
            throw new InvalidOperationException($"The draft holds at most {_parts.Length} parts; take a larger one.");
        }

        _hasBones |= source._hasBones;
        var q = transform.Rotation;
        var s = transform.Scale;
        var t = transform.Translation;
        var first = (uint)VertexCount;
        for (var v = 0; v < source.VertexCount; v++)
        {
            var vertex = source._vertices[v];
            var position = Rotate(q, vertex.Position);
            var tangent = Rotate(q, new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z));
            _vertices[VertexCount++] = vertex with
            {
                Position = new Vector3((position.X * s) + t.X, (position.Y * s) + t.Y, (position.Z * s) + t.Z),
                Normal = Rotate(q, vertex.Normal),
                Tangent = new Vector4(tangent.X, tangent.Y, tangent.Z, vertex.Tangent.W),
            };
        }

        for (var p = 0; p < source._partCount; p++)
        {
            StartPart(source._parts[p].Material);
            var (begin, end) = source.PartRange(p);
            for (var k = begin; k < end; k++)
            {
                _indices[IndexCount++] = source._indices[k] + first;
            }
        }
    }

    /// <summary>
    /// Bends the mesh's +Y axis into an arc of radius 1 / <paramref name="curvature"/> towards +X (towards −X when
    /// negative), so a vertex at height y turns by y · curvature radians. Normals and tangents turn with it.
    /// </summary>
    /// <param name="curvature">Radians per metre of height; zero leaves the mesh as it is.</param>
    public readonly void Bend(float curvature)
    {
        if (curvature == 0)
        {
            return;
        }

        // x' = R − (R − x) cos θ and y' = (R − x) sin θ, with R = 1 / curvature, rewritten so a gentle bend (a large R)
        // cancels nothing: R (1 − cos θ) = 2 sin²(θ / 2) / curvature. In double, then rounded once.
        for (var v = 0; v < VertexCount; v++)
        {
            var vertex = _vertices[v];
            var angle = vertex.Position.Y * (double)curvature;
            var (sin, cos, half) = (DetMath.Sin(angle), DetMath.Cos(angle), DetMath.Sin(angle * 0.5));
            var x = (double)vertex.Position.X;
            var (s, c) = ((float)sin, (float)cos);
            _vertices[v] = vertex with
            {
                Position = new Vector3((float)((x * cos) + (2 * half * half / curvature)), (float)((sin / curvature) - (x * sin)), vertex.Position.Z),
                Normal = TurnZ(vertex.Normal, s, c),
                Tangent = TurnZ4(vertex.Tangent, s, c),
            };
        }

        static Vector3 TurnZ(Vector3 n, float sin, float cos) => new((n.X * cos) + (n.Y * sin), (n.Y * cos) - (n.X * sin), n.Z);

        static Vector4 TurnZ4(Vector4 n, float sin, float cos) => new((n.X * cos) + (n.Y * sin), (n.Y * cos) - (n.X * sin), n.Z, n.W);
    }

    /// <summary>Twists the mesh about its Y axis: a vertex at height y turns by y · <paramref name="radiansPerMetre"/>. Normals and tangents turn with it.</summary>
    /// <param name="radiansPerMetre">The turn per metre of height, counter-clockwise seen from above; zero leaves the mesh as it is.</param>
    public readonly void Twist(float radiansPerMetre)
    {
        if (radiansPerMetre == 0)
        {
            return;
        }

        for (var v = 0; v < VertexCount; v++)
        {
            var vertex = _vertices[v];
            var angle = vertex.Position.Y * (double)radiansPerMetre;
            var (sin, cos) = ((float)DetMath.Sin(angle), (float)DetMath.Cos(angle));
            _vertices[v] = vertex with
            {
                Position = TurnY(vertex.Position, sin, cos),
                Normal = TurnY(vertex.Normal, sin, cos),
                Tangent = new Vector4(TurnY(new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z), sin, cos), vertex.Tangent.W),
            };
        }

        static Vector3 TurnY(Vector3 p, float sin, float cos) => new((p.X * cos) + (p.Z * sin), p.Y, (p.Z * cos) - (p.X * sin));
    }

    /// <summary>
    /// Writes a simplified copy into <paramref name="destination"/>: at most <paramref name="maxTriangles"/> triangles,
    /// collapsing edges while the error stays within <paramref name="maxError"/> metres. When the error bound stops
    /// short of the target, the target wins and the result says so. This draft is left as it is.
    /// </summary>
    /// <remarks>
    /// Simplify each coarser level from Level 0, not from the level before, so errors do not add up. Each part is
    /// simplified on its own, with a share of the budget by its triangles, and keeps its material and vertices; a part
    /// whose share rounds to nothing vanishes.
    /// </remarks>
    /// <param name="destination">Another draft, emptied first, large enough for this one's vertices and indices.</param>
    /// <param name="maxTriangles">The budget; the result never has more.</param>
    /// <param name="maxError">The error bound in metres.</param>
    /// <param name="lockBorder">Keeps vertices on open edges in place, so pieces that meet along a border stay joined.</param>
    /// <returns>What was achieved.</returns>
    /// <exception cref="ArgumentException">A vertex is shared by two parts.</exception>
    /// <exception cref="InvalidOperationException">The destination is too small.</exception>
    public readonly SimplifyResult Simplify(ref MeshDraft destination, int maxTriangles, float maxError, bool lockBorder = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxTriangles);
        if (!float.IsFinite(maxError) || maxError < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxError), maxError, "The error bound must be finite and not negative.");
        }

        // Each part is simplified alone, from a compact copy of its vertices in their original order: the sloppy pass
        // keeps one vertex per grid cell out of every vertex it is given, so one call over every part filed triangles
        // under another part's material and vertices. The original order keeps a one-part result as it was.
        var offset = 0;
        var map = Work<int>(ref offset, VertexCount);
        var placed = Work<int>(ref offset, VertexCount);
        var local = Work<MeshFileVertex>(ref offset, VertexCount);
        var localIndices = Work<uint>(ref offset, IndexCount);
        var result = Work<uint>(ref offset, IndexCount);
        map.Fill(-1);
        for (var p = 0; p < _partCount; p++)
        {
            var (first, end) = PartRange(p);
            for (var k = first; k < end; k++)
            {
                ref var owner = ref map[(int)_indices[k]];
                if (owner >= 0 && owner != p)
                {
                    throw new ArgumentException($"Vertex {_indices[k]} is used by parts {owner} and {p}; give each part its own vertices before simplifying.");
                }

                owner = p;
            }
        }

        destination.Clear();
        destination._hasBones = _hasBones;
        destination.EnsureVertices(VertexCount);
        var target = (long)Math.Min(maxTriangles, Triangles);
        var error = 0f;
        for (var p = 0; p < _partCount; p++)
        {
            destination.StartPart(_parts[p].Material);
            var (first, end) = PartRange(p);
            var partTarget = target * ((end - first) / 3) / Math.Max(Triangles, 1) * 3;
            if (partTarget == 0)
            {
                continue;
            }

            var (vertexCount, isColoured, hasBorders) = (0, false, false);
            for (var v = 0; v < VertexCount; v++)
            {
                if (map[v] == p)
                {
                    placed[v] = vertexCount;
                    isColoured |= _hasBones && vertexCount > 0 && _vertices[v].Color != local[0].Color;
                    hasBorders |= _hasBones && vertexCount > 0 && Alpha(_vertices[v].Color) != local[0].TexCoord0.Y;

                    // With bones, the simplifier reads what a vertex hangs on beside its normal, where the copy's tangent is, and the
                    // reserved word finds the vertex again; and its brightness and alpha, where the texture coordinates are.
                    local[vertexCount++] = _hasBones ? _vertices[v] with { Tangent = Hung(_vertices[v]), TexCoord0 = new Vector2(Brightness(_vertices[v].Color), Alpha(_vertices[v].Color)), Reserved = (uint)v } : _vertices[v];
                }
            }

            for (var k = first; k < end; k++)
            {
                localIndices[k - first] = (uint)placed[(int)_indices[k]];
            }

            var count = SimplifyPart(local[..vertexCount], localIndices[..(end - first)], result, partTarget, maxError, lockBorder, _hasBones ? hasBorders ? 9 : isColoured ? 8 : 7 : 3, out var achieved);
            error = Math.Max(error, achieved);
            if (destination.IndexCount + count > destination._indices.Length)
            {
                throw new InvalidOperationException($"The destination holds at most {destination._indices.Length} indices; more are needed.");
            }

            // Copy the part's triangles into the destination, its vertices in order of first use.
            placed[..vertexCount].Fill(-1);
            for (var k = 0; k < count; k++)
            {
                var source = (int)result[k];
                if (placed[source] < 0)
                {
                    placed[source] = destination.VertexCount;
                    destination._vertices[destination.VertexCount++] = _hasBones ? _vertices[(int)local[source].Reserved] : local[source];
                }

                destination._indices[destination.IndexCount++] = (uint)placed[source];
            }
        }

        return new SimplifyResult(destination.Triangles, error, error <= maxError);
    }

    /// <summary>
    /// Drops pairs of triangles on the same three vertices that face opposite ways: the folds a simplifier leaves
    /// where it flattens a thin part. Their edges keep the triangles around them, so a closed mesh stays closed.
    /// </summary>
    /// <returns>How many triangles were dropped.</returns>
    public int DropFolds()
    {
        var offset = 0;
        var keys = Work<Fold>(ref offset, Triangles);
        for (var t = 0; t < Triangles; t++)
        {
            var (a, b, c) = (_indices[3 * t], _indices[(3 * t) + 1], _indices[(3 * t) + 2]);

            // Sort the corners, counting swaps: an odd count is the opposite turn.
            var odd = false;
            if (a > b)
            {
                (a, b, odd) = (b, a, !odd);
            }

            if (b > c)
            {
                (b, c, odd) = (c, b, !odd);
            }

            if (a > b)
            {
                (a, b, odd) = (b, a, !odd);
            }

            keys[t] = new Fold(((ulong)a << 32) | b, c, t, odd);
        }

        keys.Sort(static (x, y) => x.Corners != y.Corners ? x.Corners.CompareTo(y.Corners) : x.Last != y.Last ? x.Last.CompareTo(y.Last) : x.Triangle.CompareTo(y.Triangle));

        // Within each run of equal corners, pair each triangle with the next unpaired one of the other turn.
        var dropped = 0;
        for (var start = 0; start < keys.Length;)
        {
            var end = start + 1;
            while (end < keys.Length && keys[end].Corners == keys[start].Corners && keys[end].Last == keys[start].Last)
            {
                end++;
            }

            for (var i = start; i < end; i++)
            {
                for (var j = i + 1; j < end && !keys[i].Dropped; j++)
                {
                    if (!keys[j].Dropped && keys[j].Odd != keys[i].Odd)
                    {
                        keys[i] = keys[i] with { Dropped = true };
                        keys[j] = keys[j] with { Dropped = true };
                        dropped += 2;
                    }
                }
            }

            start = end;
        }

        if (dropped > 0)
        {
            // A dropped triangle's first index becomes the second, so DropDegenerate removes it with the rest.
            foreach (var key in keys)
            {
                if (key.Dropped)
                {
                    _indices[3 * key.Triangle] = _indices[(3 * key.Triangle) + 1];
                }
            }

            DropDegenerate();
        }

        return dropped;
    }

    // Simplifies one part's compact copy into result, at most target indices; returns the index count. It counts the first attributes of a
    // vertex: 3 for its normal, 7 with its bones, 8 with its brightness too.
    private static unsafe int SimplifyPart(Span<MeshFileVertex> vertices, Span<uint> indices, Span<uint> result, long target, float maxError, bool lockBorder, int attributes, out float error)
    {
        fixed (uint* to = result)
        fixed (uint* from = indices)
        fixed (MeshFileVertex* v = vertices)
        {
            var stride = (Brutal.ByteSize64)sizeof(MeshFileVertex);
            var weights = stackalloc float[9];
            weights[0] = weights[1] = weights[2] = NormalWeight;
            weights[3] = weights[4] = weights[5] = weights[6] = BoneWeight;
            weights[7] = BrightnessWeight;
            weights[8] = AlphaWeight;
            var options = SimplifyErrorAbsolute | (lockBorder ? SimplifyLockBorder : 0);
            float achieved;
            var count = (int)(long)MeshOptimizer.SimplifyWithAttributes((int*)to, (int*)from, indices.Length, (float*)v, vertices.Length, stride, (float*)v + 3, stride, weights, attributes, null, target, maxError, options, &achieved);
            if (count > target)
            {
                count = (int)(long)MeshOptimizer.SimplifyWithAttributes((int*)to, (int*)from, indices.Length, (float*)v, vertices.Length, stride, (float*)v + 3, stride, weights, attributes, null, target, float.MaxValue, options, &achieved);
            }

            if (count > target)
            {
                // Topology (or a locked border) stops the collapses: the sloppy simplifier ignores it to meet the budget.
                count = (int)(long)MeshOptimizer.SimplifySloppy((int*)to, (int*)from, indices.Length, (float*)v, vertices.Length, stride, null, target, float.MaxValue, &achieved);
                achieved *= MeshOptimizer.SimplifyScale((float*)v, vertices.Length, stride);
            }

            if (count > target)
            {
                throw new InvalidOperationException($"meshoptimizer could not bring {indices.Length / 3} triangles down to {target / 3}.");
            }

            error = achieved;
            return count;
        }
    }

    // A linear vertex colour's brightness, about as evenly as an eye sees it.
    private static float Brightness(uint colour) =>
        MathF.Sqrt(((0.2126f * (colour & 0xFF)) + (0.7152f * ((colour >> 8) & 0xFF)) + (0.0722f * ((colour >> 16) & 0xFF))) / 255);

    private static float Alpha(uint colour) => (colour >> 24) / 255f;

    // What a vertex hangs on as four numbers that a simplifier can compare: each bone has a place in a unit cube of four dimensions,
    // far from that of the bones numbered next to it, and a vertex lies between its bones' places by their shares. The numbers stay
    // the same along a bone and change where a joint's soft part begins and ends, so the rings there are kept. The steps are the
    // powers of 1 / 1.16730397826..., the root of x^5 = x + 1, which spread points evenly.
    private static Vector4 Hung(in MeshFileVertex vertex)
    {
        var weights = Unsafe.BitCast<Vector2, BoneWeights>(vertex.TexCoord1);
        var (x, y, z, w) = (0.0, 0.0, 0.0, 0.0);
        for (var k = 0; k < BoneWeights.MaxBones; k++)
        {
            var (bone, share) = weights[k];
            x += share * Place(bone, 0.8566748838545029);
            y += share * Place(bone, 0.733891856627126);
            z += share * Place(bone, 0.6287067210378087);
            w += share * Place(bone, 0.5385972572236101);
        }

        return new Vector4((float)(x / BoneWeights.Whole), (float)(y / BoneWeights.Whole), (float)(z / BoneWeights.Whole), (float)(w / BoneWeights.Whole));

        static double Place(int bone, double step) => ((bone + 1) * step) - Math.Floor((bone + 1) * step);
    }

    /// <summary>
    /// Makes a Detail Level of the draft in the Cooked Mesh layout: vertex cache and fetch order, a Submesh per part
    /// and Meshlets per Submesh, as Cook's glTF importer makes them. Allocates only the level's own arrays.
    /// </summary>
    /// <param name="error">How far it strays from Level 0, in metres, such as <see cref="SimplifyResult.Error"/>.</param>
    /// <param name="switchScreenHeight">The switch-distance hint; see <see cref="DetailLevel.SwitchScreenHeight"/>.</param>
    /// <param name="floor">
    /// A height below which the level's geometry is buried, such as a tree's sunk foot: its bounds and sphere hold only
    /// what is above it, where a triangle crosses it included, so it switches and is framed by what shows. By default
    /// they hold everything.
    /// </param>
    /// <returns>The level. The draft is left as it is.</returns>
    /// <exception cref="InvalidOperationException">The draft has no triangles, or some of its vertices hang on bones and one doesn't.</exception>
    public readonly unsafe DetailLevel ToDetailLevel(float error = 0, float switchScreenHeight = 0, float floor = float.NegativeInfinity)
    {
        if (IndexCount == 0)
        {
            throw new InvalidOperationException("A Detail Level needs at least one triangle.");
        }

        var offset = 0;
        var vertices = Work<MeshFileVertex>(ref offset, VertexCount);
        var indices = Work<uint>(ref offset, IndexCount);
        Vertices.CopyTo(vertices);
        Indices.CopyTo(indices);
        var stride = (Brutal.ByteSize64)sizeof(MeshFileVertex);
        int unique;
        fixed (uint* i = indices)
        fixed (MeshFileVertex* v = vertices)
        {
            for (var p = 0; p < _partCount; p++)
            {
                var (first, end) = PartRange(p);
                MeshOptimizer.OptimizeVertexCache((int*)(i + first), (int*)(i + first), end - first, VertexCount);
            }

            unique = (int)(long)MeshOptimizer.OptimizeVertexFetch(v, (int*)i, IndexCount, v, VertexCount, stride);
        }

        vertices = vertices[..unique];
        var weights = _hasBones ? new BoneWeights[unique] : [];
        for (var k = 0; k < vertices.Length; k++)
        {
            if (_hasBones)
            {
                weights[k] = Unsafe.BitCast<Vector2, BoneWeights>(vertices[k].TexCoord1);
                if (weights[k][0].Share == 0)
                {
                    throw new InvalidOperationException($"The vertex at {vertices[k].Position} hangs on no bone, but others do: give each its BoneWeights with Weigh.");
                }

                vertices[k] = vertices[k] with { TexCoord1 = default };
            }

            vertices[k] = vertices[k] with { Reserved = 0 };
        }

        // Meshlets, part by part, staged in working memory so the level's arrays are allocated at their final sizes.
        const int MaxVertices = MeshFile.MaxMeshletVertices;
        const int MaxTriangles = MeshFile.MaxMeshletTriangles;
        var largest = 0;
        var total = 0;
        for (var p = 0; p < _partCount; p++)
        {
            var (first, end) = PartRange(p);
            var bound = (int)(long)MeshOptimizer.BuildMeshletsBound(end - first, (Brutal.ByteSize64)MaxVertices, (Brutal.ByteSize64)MaxTriangles);
            largest = Math.Max(largest, bound);
            total += bound;
        }

        var built = Work<MeshOptMeshlet>(ref offset, largest);
        var builtVertices = Work<int>(ref offset, largest * MaxVertices);
        var builtTriangles = Work<byte>(ref offset, largest * MaxTriangles * 3);
        var meshlets = Work<MeshFileMeshlet>(ref offset, total);
        var meshletVertices = Work<uint>(ref offset, total * MaxVertices);
        var meshletTriangles = Work<byte>(ref offset, total * ((MaxTriangles * 3) + 3));
        var submeshes = Work<MeshFileSubmesh>(ref offset, _partCount);
        var (meshletCount, vertexCount, triangleBytes, submeshCount) = (0, 0, 0, 0);
        fixed (MeshOptMeshlet* m = built)
        fixed (int* mv = builtVertices)
        fixed (byte* mt = builtTriangles)
        fixed (uint* i = indices)
        fixed (MeshFileVertex* v = vertices)
        {
            for (var p = 0; p < _partCount; p++)
            {
                var (first, end) = PartRange(p);
                if (end == first)
                {
                    continue;
                }

                var count = (int)(long)MeshOptimizer.BuildMeshlets(m, mv, mt, (int*)(i + first), end - first, (float*)v, unique, stride, (Brutal.ByteSize64)MaxVertices, (Brutal.ByteSize64)MaxTriangles, ConeWeight);
                submeshes[submeshCount++] = new MeshFileSubmesh((uint)first, (uint)(end - first), (uint)meshletCount, (uint)count, _parts[p].Material, 0, 0, 0);
                for (var k = 0; k < count; k++)
                {
                    var meshlet = built[k];
                    MeshOptimizer.OptimizeMeshlet(mv + meshlet.VertexOffset, mt + meshlet.TriangleOffset, meshlet.TriangleCount, meshlet.VertexCount);
                    var bounds = MeshOptimizer.ComputeMeshletBounds(mv + meshlet.VertexOffset, mt + meshlet.TriangleOffset, meshlet.TriangleCount, (float*)v, unique, stride);
                    meshlets[meshletCount++] = new MeshFileMeshlet(
                        (uint)vertexCount,
                        (uint)triangleBytes,
                        (uint)meshlet.VertexCount,
                        (uint)meshlet.TriangleCount,
                        new Vector4(bounds.Center.X, bounds.Center.Y, bounds.Center.Z, bounds.Radius),
                        new Vector4(bounds.ConeApex.X, bounds.ConeApex.Y, bounds.ConeApex.Z, 0),
                        new Vector4(bounds.ConeAxis.X, bounds.ConeAxis.Y, bounds.ConeAxis.Z, bounds.ConeCutoff));
                    for (var j = 0; j < meshlet.VertexCount; j++)
                    {
                        meshletVertices[vertexCount++] = (uint)builtVertices[meshlet.VertexOffset + j];
                    }

                    var bytes = meshlet.TriangleCount * 3;
                    builtTriangles.Slice(meshlet.TriangleOffset, bytes).CopyTo(meshletTriangles[triangleBytes..]);
                    triangleBytes += bytes;
                    while (triangleBytes % 4 != 0)
                    {
                        meshletTriangles[triangleBytes++] = 0;
                    }
                }
            }
        }

        // Over a floor, every vertex counts lifted onto it, and so do the feet on it of a crossing triangle's corners
        // above it: the part of such a triangle above the floor lies between those feet and the corners themselves.
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var vertex in vertices)
        {
            var p = Lift(vertex.Position, floor);
            min = new Vector3(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
            max = new Vector3(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
        }

        var centre = new Vector3((min.X + max.X) * 0.5f, (min.Y + max.Y) * 0.5f, (min.Z + max.Z) * 0.5f);
        var radiusSquared = 0f;
        foreach (var vertex in vertices)
        {
            var d = Sub(Lift(vertex.Position, floor), centre);
            radiusSquared = Math.Max(radiusSquared, Dot(d, d));
        }

        for (var t = 0; floor > float.NegativeInfinity && t < indices.Length; t += 3)
        {
            var (a, b, c) = (vertices[(int)indices[t]].Position, vertices[(int)indices[t + 1]].Position, vertices[(int)indices[t + 2]].Position);
            var below = (a.Y < floor ? 1 : 0) + (b.Y < floor ? 1 : 0) + (c.Y < floor ? 1 : 0);
            if (below is 0 or 3)
            {
                continue;
            }

            foreach (var corner in (ReadOnlySpan<Vector3>)[a, b, c])
            {
                var d = Sub(corner with { Y = floor }, centre);
                radiusSquared = Math.Max(radiusSquared, Dot(d, d));
            }
        }

        return new DetailLevel(
            vertices.ToArray(),
            indices.ToArray(),
            submeshes[..submeshCount].ToArray(),
            meshlets[..meshletCount].ToArray(),
            meshletVertices[..vertexCount].ToArray(),
            meshletTriangles[..triangleBytes].ToArray(),
            min,
            max,
            new Vector4(centre, MathF.Sqrt(radiusSquared)),
            error,
            switchScreenHeight,
            weights);
    }

    // The working memory the ops share, the most any of them takes: Tangents' corners and their tangents, or Weld's
    // copy, or ToDetailLevel's copies and staged Meshlets (about 22 bytes an index), or Simplify's copy of a part,
    // plus alignment.
    private static long WorkBytes(int maxVertices, int maxIndices, int maxParts) =>
        Math.Max(
            Math.Max((88L * maxIndices) + (8L * maxVertices), (68L * maxVertices) + (28L * maxIndices) + (1400L * maxParts)),
            (72L * maxVertices) + (8L * maxIndices)) + (16L * Alignment) + 4096;

    private readonly Span<T> Work<T>(scoped ref int offset, int count)
        where T : unmanaged
    {
        offset = (offset + (Alignment - 1)) & ~(Alignment - 1);
        var bytes = (long)count * Unsafe.SizeOf<T>();
        if (bytes > _work.Length - offset)
        {
            throw new InvalidOperationException($"A mesh op needs {bytes} more bytes of working memory than the draft took; this is a bug in MeshDraft.WorkBytes.");
        }

        var span = MemoryMarshal.Cast<byte, T>(_work.Slice(offset, (int)bytes));
        offset += (int)bytes;
        return span;
    }

    private readonly void EnsureVertices(int count)
    {
        if (count > _vertices.Length)
        {
            throw new InvalidOperationException($"The draft holds at most {_vertices.Length} vertices; {count} are needed. Take a larger one.");
        }
    }

    private readonly (int First, int End) PartRange(int part) =>
        (_parts[part].FirstIndex, part + 1 < _partCount ? _parts[part + 1].FirstIndex : IndexCount);

    // Writes each used vertex's part into its reserved word, so a weld never joins two parts' vertices.
    private readonly void MarkParts()
    {
        for (var p = 0; p < _partCount; p++)
        {
            var (first, end) = PartRange(p);
            for (var k = first; k < end; k++)
            {
                ref var vertex = ref _vertices[(int)_indices[k]];
                vertex = vertex with { Reserved = (uint)p };
            }
        }
    }

    private readonly void ClearReserved()
    {
        for (var v = 0; v < VertexCount; v++)
        {
            _vertices[v] = _vertices[v] with { Reserved = 0 };
        }
    }

    // Drops triangles that repeat a vertex, keeping the rest in order and every part's start in step.
    private void DropDegenerate()
    {
        var kept = 0;
        for (var p = 0; p < _partCount; p++)
        {
            var (first, end) = PartRange(p);
            _parts[p] = _parts[p] with { FirstIndex = kept };
            for (var t = first; t < end; t += 3)
            {
                var (a, b, c) = (_indices[t], _indices[t + 1], _indices[t + 2]);
                if (a != b && b != c && a != c)
                {
                    (_indices[kept], _indices[kept + 1], _indices[kept + 2]) = (a, b, c);
                    kept += 3;
                }
            }
        }

        IndexCount = kept;
    }

    private static Vector3 Rotate(Quaternion q, Vector3 v)
    {
        // v + 2w (u × v) + 2 u × (u × v), with u the quaternion's vector part: scalar arithmetic only.
        var u = new Vector3(q.X, q.Y, q.Z);
        var c = Cross(u, v);
        var cc = Cross(u, c);
        return new Vector3(v.X + (2 * ((q.W * c.X) + cc.X)), v.Y + (2 * ((q.W * c.Y) + cc.Y)), v.Z + (2 * ((q.W * c.Z) + cc.Z)));
    }

    private static Vector3 Lift(Vector3 p, float floor) => p.Y < floor ? p with { Y = floor } : p;

    private static Vector3 Sub(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    private static Vector3 Add(Vector3 a, Vector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    private static float Dot(Vector3 a, Vector3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static Vector3 Cross(Vector3 a, Vector3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Part(int FirstIndex, uint Material);

    // A triangle's sorted corners, its number, which way it turns and whether DropFolds pairs it away.
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Fold(ulong Corners, uint Last, int Triangle, bool Odd, bool Dropped = false);
}
