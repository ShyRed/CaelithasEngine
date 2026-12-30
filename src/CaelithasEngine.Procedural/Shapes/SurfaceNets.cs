using System.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>
/// Surface nets over a grid of field samples: one vertex per surface patch in each cell, at the mean of the patch's
/// edge crossings, and one quad per grid edge whose ends differ in sign, joining the vertices of the four cells around it.
/// </summary>
/// <remarks>
/// <para>
/// Plain surface nets put one vertex in each cell, which makes a non-manifold edge wherever a cell face has all four
/// edges crossing (docs/research/rock-generators.md, section 3). Here a cell holds one vertex per patch, as in
/// Nielson's Dual Marching Cubes: crossing edges are joined along each cell face, two at a time, and an ambiguous face
/// pairs each inside corner's two edges, the same rule from both cells. A sample below zero is inside; zero is outside.
/// </para>
/// <para>
/// Samples are <c>x + (nx + 1) (y + (ny + 1) z)</c>. The outermost samples must be positive, so the surface is closed.
/// Cells and edges are visited in z, y, x order, so the output order is fixed.
/// </para>
/// </remarks>
[Deterministic]
internal static class SurfaceNets
{
    /// <summary>Bytes the patch table takes: one per cube edge per corner mask.</summary>
    public const int TableBytes = 256 * 12;

    /// <summary>The most patches one cell holds.</summary>
    public const int MaxPatches = 4;

    private const byte NoPatch = 0xFF;

    /// <summary>Fills the patch table: per corner mask (bit k set when corner k is inside), each cube edge's patch, or 0xFF.</summary>
    /// <remarks>Corner k sits at (k &amp; 1, k &gt;&gt; 1 &amp; 1, k &gt;&gt; 2 &amp; 1). Edges 0 to 3 run along x, 4 to 7 along y, 8 to 11 along z.</remarks>
    public static void Patches(Span<byte> table)
    {
        Span<int> parent = stackalloc int[12];
        Span<int> label = stackalloc int[12];
        Span<int> face = stackalloc int[4];
        for (var mask = 0; mask < 256; mask++)
        {
            for (var e = 0; e < 12; e++)
            {
                parent[e] = e;
            }

            for (var f = 0; f < 6; f++)
            {
                Face(f, face);
                var crossings = 0;
                for (var k = 0; k < 4; k++)
                {
                    crossings += Inside(mask, face[k]) != Inside(mask, face[(k + 1) & 3]) ? 1 : 0;
                }

                for (var k = 0; k < 4; k++)
                {
                    // The edge before corner k and the edge after it share a patch when there are only two crossings
                    // on this face, or when corner k is inside on an ambiguous face.
                    var before = Edge(face[(k + 3) & 3], face[k]);
                    var after = Edge(face[k], face[(k + 1) & 3]);
                    var crossBefore = Inside(mask, face[(k + 3) & 3]) != Inside(mask, face[k]);
                    var crossAfter = Inside(mask, face[k]) != Inside(mask, face[(k + 1) & 3]);
                    if (crossBefore && crossAfter && (crossings == 2 || Inside(mask, face[k])))
                    {
                        Union(parent, before, after);
                    }
                }

                if (crossings == 2)
                {
                    // Two crossings on opposite edges: no corner joins them, so join them directly.
                    var first = -1;
                    for (var k = 0; k < 4; k++)
                    {
                        if (Inside(mask, face[k]) != Inside(mask, face[(k + 1) & 3]))
                        {
                            var edge = Edge(face[k], face[(k + 1) & 3]);
                            if (first < 0)
                            {
                                first = edge;
                            }
                            else
                            {
                                Union(parent, first, edge);
                            }
                        }
                    }
                }
            }

            // Number the patches by their lowest edge, so the order is fixed.
            label.Fill(-1);
            var patches = 0;
            for (var e = 0; e < 12; e++)
            {
                var (a, b) = Corners(e);
                if (Inside(mask, a) == Inside(mask, b))
                {
                    table[(mask * 12) + e] = NoPatch;
                    continue;
                }

                var root = Find(parent, e);
                if (label[root] < 0)
                {
                    label[root] = patches++;
                }

                table[(mask * 12) + e] = (byte)label[root];
            }

            if (patches > MaxPatches)
            {
                throw new InvalidOperationException($"Corner mask {mask} has {patches} patches; a cell holds at most {MaxPatches}.");
            }
        }
    }

    /// <summary>Counts the vertices and triangles <see cref="Mesh"/> will make, and writes each cell's corner mask.</summary>
    public static (int Vertices, int Triangles) Count(ReadOnlySpan<float> samples, int nx, int ny, int nz, ReadOnlySpan<byte> table, Span<byte> masks)
    {
        var vertices = 0;
        for (var z = 0; z < nz; z++)
        {
            for (var y = 0; y < ny; y++)
            {
                for (var x = 0; x < nx; x++)
                {
                    var mask = Mask(samples, nx, ny, x, y, z);
                    masks[x + (nx * (y + (ny * z)))] = (byte)mask;
                    vertices += PatchCount(table, mask);
                }
            }
        }

        var crossings = 0;
        var (sx, sy) = (nx + 1, (nx + 1) * (ny + 1));
        for (var z = 0; z <= nz; z++)
        {
            for (var y = 0; y <= ny; y++)
            {
                for (var x = 0; x <= nx; x++)
                {
                    var i = x + (sx * y) + (sy * z);
                    var inside = samples[i] < 0;
                    crossings += x < nx && inside != (samples[i + 1] < 0) ? 1 : 0;
                    crossings += y < ny && inside != (samples[i + sx] < 0) ? 1 : 0;
                    crossings += z < nz && inside != (samples[i + sy] < 0) ? 1 : 0;
                }
            }
        }

        return (vertices, 2 * crossings);
    }

    /// <summary>
    /// Writes the vertices, in metres, and the triangles, counter-clockwise seen from outside, as <see cref="Count"/>
    /// counted them.
    /// </summary>
    /// <param name="samples">The field at every grid point.</param>
    /// <param name="nx">Cells along x.</param>
    /// <param name="ny">Cells along y.</param>
    /// <param name="nz">Cells along z.</param>
    /// <param name="table">The patch table.</param>
    /// <param name="masks">Each cell's corner mask, from <see cref="Count"/>.</param>
    /// <param name="origin">Where grid point (0, 0, 0) lies.</param>
    /// <param name="cell">A cell's side in metres.</param>
    /// <param name="first">Working memory, one per cell: its first vertex.</param>
    /// <param name="positions">The vertices.</param>
    /// <param name="indices">Three per triangle.</param>
    public static void Mesh(
        ReadOnlySpan<float> samples, int nx, int ny, int nz, ReadOnlySpan<byte> table, ReadOnlySpan<byte> masks,
        (double X, double Y, double Z) origin, double cell, Span<int> first, Span<Vector3> positions, Span<int> indices)
    {
        var (sx, sy) = (nx + 1, (nx + 1) * (ny + 1));
        Span<double> sums = stackalloc double[MaxPatches * 4];
        var vertex = 0;
        for (var z = 0; z < nz; z++)
        {
            for (var y = 0; y < ny; y++)
            {
                for (var x = 0; x < nx; x++)
                {
                    var c = x + (nx * (y + (ny * z)));
                    var mask = masks[c];
                    first[c] = vertex;
                    var patches = PatchCount(table, mask);
                    if (patches == 0)
                    {
                        continue;
                    }

                    // Each patch's vertex is the mean of its crossings, in grid units.
                    sums.Clear();
                    var corner = x + (sx * y) + (sy * z);
                    for (var e = 0; e < 12; e++)
                    {
                        var patch = table[(mask * 12) + e];
                        if (patch == NoPatch)
                        {
                            continue;
                        }

                        var (a, b) = Corners(e);
                        var va = samples[corner + (a & 1) + (sx * ((a >> 1) & 1)) + (sy * (a >> 2))];
                        var vb = samples[corner + (b & 1) + (sx * ((b >> 1) & 1)) + (sy * (b >> 2))];
                        var t = va / (double)(va - vb);
                        sums[patch * 4] += (a & 1) + (((b & 1) - (a & 1)) * t);
                        sums[(patch * 4) + 1] += ((a >> 1) & 1) + ((((b >> 1) & 1) - ((a >> 1) & 1)) * t);
                        sums[(patch * 4) + 2] += (a >> 2) + (((b >> 2) - (a >> 2)) * t);
                        sums[(patch * 4) + 3] += 1;
                    }

                    for (var p = 0; p < patches; p++)
                    {
                        var n = sums[(p * 4) + 3];
                        positions[vertex++] = new Vector3(
                            (float)(origin.X + ((x + (sums[p * 4] / n)) * cell)),
                            (float)(origin.Y + ((y + (sums[(p * 4) + 1] / n)) * cell)),
                            (float)(origin.Z + ((z + (sums[(p * 4) + 2] / n)) * cell)));
                    }
                }
            }
        }

        // One quad per crossing edge. Seen from the outside, the four cells around an edge along axis a, with (a, b, c)
        // a right-handed cycle of the axes, run (b−1, c−1), (b, c−1), (b, c), (b−1, c) counter-clockwise when the
        // inside is at the edge's lower end.
        var count = 0;
        var at = new Lookup(first, table, masks, nx, ny);
        for (var z = 0; z <= nz; z++)
        {
            for (var y = 0; y <= ny; y++)
            {
                for (var x = 0; x <= nx; x++)
                {
                    var i = x + (sx * y) + (sy * z);
                    var inside = samples[i] < 0;
                    if (x < nx && inside != (samples[i + 1] < 0))
                    {
                        Quad(
                            at.Vertex(x, y - 1, z - 1, 3), at.Vertex(x, y, z - 1, 2), at.Vertex(x, y, z, 0), at.Vertex(x, y - 1, z, 1),
                            inside, positions, indices, ref count);
                    }

                    if (y < ny && inside != (samples[i + sx] < 0))
                    {
                        Quad(
                            at.Vertex(x - 1, y, z - 1, 7), at.Vertex(x - 1, y, z, 5), at.Vertex(x, y, z, 4), at.Vertex(x, y, z - 1, 6),
                            inside, positions, indices, ref count);
                    }

                    if (z < nz && inside != (samples[i + sy] < 0))
                    {
                        Quad(
                            at.Vertex(x - 1, y - 1, z, 11), at.Vertex(x, y - 1, z, 10), at.Vertex(x, y, z, 8), at.Vertex(x - 1, y, z, 9),
                            inside, positions, indices, ref count);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Keeps only the largest connected piece, by triangles (the lowest-numbered on a tie): drops floating chips and
    /// closed bubbles inside. Renumbers the kept vertices in their order.
    /// </summary>
    /// <param name="positions">The vertices; compacted in place.</param>
    /// <param name="indices">The triangles; compacted in place.</param>
    /// <param name="parent">Working memory, one per vertex.</param>
    /// <param name="counts">Working memory, one per vertex.</param>
    /// <returns>The vertices and indices kept.</returns>
    public static (int Vertices, int Indices) KeepLargest(Span<Vector3> positions, Span<int> indices, Span<int> parent, Span<int> counts)
    {
        for (var v = 0; v < positions.Length; v++)
        {
            parent[v] = v;
        }

        for (var t = 0; t < indices.Length; t += 3)
        {
            Union(parent, indices[t], indices[t + 1]);
            Union(parent, indices[t], indices[t + 2]);
        }

        counts.Clear();
        var best = -1;
        for (var t = 0; t < indices.Length; t += 3)
        {
            var root = Find(parent, indices[t]);
            counts[root]++;
            if (best < 0 || counts[root] > counts[best] || (counts[root] == counts[best] && root < best))
            {
                best = root;
            }
        }

        // counts becomes each kept vertex's new number.
        var kept = 0;
        for (var v = 0; v < positions.Length; v++)
        {
            if (Find(parent, v) == best)
            {
                counts[v] = kept;
                positions[kept++] = positions[v];
            }
            else
            {
                counts[v] = -1;
            }
        }

        var index = 0;
        for (var t = 0; t < indices.Length; t += 3)
        {
            if (counts[indices[t]] >= 0)
            {
                indices[index++] = counts[indices[t]];
                indices[index++] = counts[indices[t + 1]];
                indices[index++] = counts[indices[t + 2]];
            }
        }

        return (kept, index);
    }

    // The vertex a cell holds for one of its cube edges.
    private readonly ref struct Lookup
    {
        private readonly ReadOnlySpan<int> _first;
        private readonly ReadOnlySpan<byte> _table;
        private readonly ReadOnlySpan<byte> _masks;
        private readonly int _nx;
        private readonly int _ny;

        public Lookup(ReadOnlySpan<int> first, ReadOnlySpan<byte> table, ReadOnlySpan<byte> masks, int nx, int ny)
        {
            _first = first;
            _table = table;
            _masks = masks;
            _nx = nx;
            _ny = ny;
        }

        public int Vertex(int x, int y, int z, int edge)
        {
            var c = x + (_nx * (y + (_ny * z)));
            return _first[c] + _table[(_masks[c] * 12) + edge];
        }
    }

    private static void Quad(int a, int b, int c, int d, bool insideBelow, ReadOnlySpan<Vector3> positions, Span<int> indices, ref int count)
    {
        if (!insideBelow)
        {
            (b, d) = (d, b);
        }

        // Split along the shorter diagonal.
        var ac = Vector3.DistanceSquared(positions[a], positions[c]);
        var bd = Vector3.DistanceSquared(positions[b], positions[d]);
        if (ac <= bd)
        {
            (indices[count], indices[count + 1], indices[count + 2]) = (a, b, c);
            (indices[count + 3], indices[count + 4], indices[count + 5]) = (a, c, d);
        }
        else
        {
            (indices[count], indices[count + 1], indices[count + 2]) = (b, c, d);
            (indices[count + 3], indices[count + 4], indices[count + 5]) = (b, d, a);
        }

        count += 6;
    }

    private static int Mask(ReadOnlySpan<float> samples, int nx, int ny, int x, int y, int z)
    {
        var (sx, sy) = (nx + 1, (nx + 1) * (ny + 1));
        var corner = x + (sx * y) + (sy * z);
        var mask = 0;
        for (var k = 0; k < 8; k++)
        {
            mask |= samples[corner + (k & 1) + (sx * ((k >> 1) & 1)) + (sy * (k >> 2))] < 0 ? 1 << k : 0;
        }

        return mask;
    }

    private static int PatchCount(ReadOnlySpan<byte> table, int mask)
    {
        var count = 0;
        for (var e = 0; e < 12; e++)
        {
            var patch = table[(mask * 12) + e];
            count = patch != NoPatch && patch + 1 > count ? patch + 1 : count;
        }

        return count;
    }

    private static bool Inside(int mask, int corner) => ((mask >> corner) & 1) != 0;

    // A cube face's corners in cyclic order: x = 0, x = 1, y = 0, y = 1, z = 0, z = 1.
    private static void Face(int f, Span<int> corners)
    {
        (corners[0], corners[1], corners[2], corners[3]) = f switch
        {
            0 => (0, 2, 6, 4),
            1 => (1, 3, 7, 5),
            2 => (0, 1, 5, 4),
            3 => (2, 3, 7, 6),
            4 => (0, 1, 3, 2),
            _ => (4, 5, 7, 6),
        };
    }

    // The cube edge between two corners that differ in one bit.
    private static int Edge(int a, int b)
    {
        var low = Math.Min(a, b);
        return (a ^ b) switch
        {
            1 => (low >> 1) & 3,
            2 => 4 + ((low & 1) | ((low >> 1) & 2)),
            _ => 8 + (low & 3),
        };
    }

    private static (int A, int B) Corners(int edge) => edge switch
    {
        < 4 => (edge << 1, (edge << 1) | 1),
        < 8 => (((edge - 4) & 1) | (((edge - 4) & 2) << 1), (((edge - 4) & 1) | (((edge - 4) & 2) << 1)) | 2),
        _ => (edge - 8, (edge - 8) | 4),
    };

    private static int Find(Span<int> parent, int v)
    {
        while (parent[v] != v)
        {
            parent[v] = parent[parent[v]];
            v = parent[v];
        }

        return v;
    }

    // Joins two sets under the lower root, so every root is its set's lowest member.
    private static void Union(Span<int> parent, int a, int b)
    {
        var (ra, rb) = (Find(parent, a), Find(parent, b));
        if (ra < rb)
        {
            parent[rb] = ra;
        }
        else if (rb < ra)
        {
            parent[ra] = rb;
        }
    }
}
