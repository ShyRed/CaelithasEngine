using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>
/// One Node of a body's cube-sphere quadtree: a cube face, a Detail Level and a position <c>(x, y)</c> in the face's
/// <c>2^level</c> by <c>2^level</c> grid. A Surface Chunk is the data of one Node.
/// </summary>
/// <remarks>
/// Faces follow S2 (<see cref="CubeSphere"/>): 0 to 5 are +X, +Y, +Z, −X, −Y, −Z. <c>x</c> runs along the face's S2
/// <c>s</c> (<c>u</c>) axis and <c>y</c> along <c>t</c> (<c>v</c>). Level 0 is a whole face; each level halves a Node's
/// side. Neighbours across a face edge have the same level. The default is face 0's level-0 Node.
/// </remarks>
[Deterministic]
public readonly record struct NodeId
{
    /// <summary>The finest Detail Level, as S2's leaf level: a level-30 Node on an Earth-sized body is about 1 cm.</summary>
    public const int MaxLevel = 30;

    private readonly byte _face;
    private readonly byte _level;

    /// <summary>Names the Node at <paramref name="x"/>, <paramref name="y"/> of a face's grid at a level.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A face outside 0 to 5, a level outside 0 to
    /// <see cref="MaxLevel"/>, or a position outside the level's grid.</exception>
    public NodeId(int face, int level, int x, int y)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)face, 5u, nameof(face));
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)level, (uint)MaxLevel, nameof(level));
        var size = 1u << level;
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)x, size, nameof(x));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)y, size, nameof(y));
        _face = (byte)face;
        _level = (byte)level;
        X = x;
        Y = y;
    }

    /// <summary>Names a Node the caller already knows is valid.</summary>
    private NodeId(byte face, byte level, int x, int y)
    {
        _face = face;
        _level = level;
        X = x;
        Y = y;
    }

    /// <summary>The cube face, 0 to 5: +X, +Y, +Z, −X, −Y, −Z.</summary>
    public int Face => _face;

    /// <summary>The Detail Level: 0 is a whole face, <see cref="MaxLevel"/> the finest.</summary>
    public int Level => _level;

    /// <summary>The position along the face's <c>s</c> axis, from 0 to <c>2^Level − 1</c>.</summary>
    public int X { get; }

    /// <summary>The position along the face's <c>t</c> axis, from 0 to <c>2^Level − 1</c>.</summary>
    public int Y { get; }

    /// <summary>The Node one level coarser that contains this one.</summary>
    /// <exception cref="InvalidOperationException">This is a level-0 Node.</exception>
    public NodeId Parent => Level > 0
        ? new NodeId(_face, (byte)(_level - 1), X >> 1, Y >> 1)
        : throw new InvalidOperationException("A level-0 Node is a whole face and has no parent.");

    /// <summary>One of the four Nodes one level finer: bit 0 of <paramref name="index"/> picks the larger <c>x</c>,
    /// bit 1 the larger <c>y</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside 0 to 3.</exception>
    /// <exception cref="InvalidOperationException">This Node is at <see cref="MaxLevel"/>.</exception>
    public NodeId Child(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)index, 3u, nameof(index));
        if (Level == MaxLevel)
        {
            throw new InvalidOperationException($"A level-{MaxLevel} Node has no children.");
        }

        return ChildUnchecked(index);
    }

    /// <summary><see cref="Child"/> for a caller that knows the index and level are valid.</summary>
    internal NodeId ChildUnchecked(int index) =>
        new(_face, (byte)(_level + 1), (X << 1) | (index & 1), (Y << 1) | (index >> 1));

    /// <summary>The Node of the same level across one edge, on this face or the next.</summary>
    /// <remarks>
    /// Across a face edge it follows S2's method on the integer lattice: step one Node past the edge in the face's
    /// plane, fold that square onto the face the step crossed into, and read its position there. Exact at every level.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="edge"/> is not exactly one edge.</exception>
    public NodeId Neighbour(NodeEdges edge)
    {
        var x = (long)X;
        var y = (long)Y;
        switch (edge)
        {
            case NodeEdges.MinX: x--; break;
            case NodeEdges.MaxX: x++; break;
            case NodeEdges.MinY: y--; break;
            case NodeEdges.MaxY: y++; break;
            default: throw new ArgumentException($"Expected exactly one edge, got {edge}.", nameof(edge));
        }

        var size = 1L << Level;
        if (x >= 0 && x < size && y >= 0 && y < size)
        {
            return new NodeId(_face, _level, (int)x, (int)y);
        }

        // Centres in half-Node units: the face spans -size..size, and the stepped Node's centre sits at size + 1.
        var a = (2 * x) + 1 - size;
        var b = (2 * y) + 1 - size;
        Span<long> p = stackalloc long[3];
        FaceToCube(Face, a, b, size, p);

        // Fold over the crossed edge: the old normal axis comes half a Node inside, the crossed axis becomes the normal.
        var oldAxis = Face % 3;
        p[oldAxis] = p[oldAxis] > 0 ? size - 1 : 1 - size;
        var newAxis = Math.Abs(p[0]) > size ? 0 : Math.Abs(p[1]) > size ? 1 : 2;
        var newFace = p[newAxis] > 0 ? newAxis : newAxis + 3;
        p[newAxis] = p[newAxis] > 0 ? size : -size;

        CubeToFace(newFace, p, out var u, out var v);
        return new NodeId((byte)newFace, _level, (int)((u + size - 1) >> 1), (int)((v + size - 1) >> 1));
    }

    /// <summary>The Nodes of the same level around this one, those across a corner included: eight, or seven at a cube
    /// corner, where three faces meet.</summary>
    /// <returns>How many it wrote.</returns>
    internal int Around(Span<NodeId> nodes)
    {
        if (_level == 0)
        {
            // Every other face but the one opposite.
            for (var k = 0; k < 4; k++)
            {
                nodes[k] = Neighbour((NodeEdges)(1 << k));
            }

            return 4;
        }

        var last = (1 << _level) - 1;
        var count = 0;
        for (var k = 0; k < 9; k++)
        {
            var (x, y) = (X + (k % 3) - 1, Y + (k / 3) - 1);
            var (isInX, isInY) = (x >= 0 && x <= last, y >= 0 && y <= last);
            if (k == 4 || !(isInX || isInY))
            {
                continue;
            }

            // Along the face's edge first, then over it.
            nodes[count++] = isInX && isInY ? new NodeId(_face, _level, x, y)
                : isInY ? new NodeId(_face, _level, X, y).Neighbour(x < 0 ? NodeEdges.MinX : NodeEdges.MaxX)
                : new NodeId(_face, _level, x, Y).Neighbour(y < 0 ? NodeEdges.MinY : NodeEdges.MaxY);
        }

        return count;
    }

    /// <inheritdoc/>
    public override string ToString() => $"Node {Face}/{Level}/{X},{Y}";

    /// <summary>S2's <c>FaceUVtoXYZ</c> on the integer lattice, with <paramref name="one"/> standing for 1.</summary>
    private static void FaceToCube(int face, long u, long v, long one, Span<long> p)
    {
        switch (face)
        {
            case 0: p[0] = one; p[1] = u; p[2] = v; break;
            case 1: p[0] = -u; p[1] = one; p[2] = v; break;
            case 2: p[0] = -u; p[1] = -v; p[2] = one; break;
            case 3: p[0] = -one; p[1] = -v; p[2] = -u; break;
            case 4: p[0] = v; p[1] = -one; p[2] = -u; break;
            default: p[0] = v; p[1] = u; p[2] = -one; break;
        }
    }

    /// <summary>The inverse of <see cref="FaceToCube"/> for a point on the face's plane.</summary>
    private static void CubeToFace(int face, ReadOnlySpan<long> p, out long u, out long v)
    {
        switch (face)
        {
            case 0: u = p[1]; v = p[2]; break;
            case 1: u = -p[0]; v = p[2]; break;
            case 2: u = -p[0]; v = -p[1]; break;
            case 3: u = -p[2]; v = -p[1]; break;
            case 4: u = -p[2]; v = p[0]; break;
            default: u = p[1]; v = p[0]; break;
        }
    }
}
