using System.Numerics;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>A solid as a function of place: negative inside, zero on its surface, and near there about the distance to it, in metres.</summary>
internal interface IShapeField
{
    /// <summary>The field at a point.</summary>
    double Distance(double x, double y, double z);
}

/// <summary>Where the mesher gets the field from: a retry may be given one with less detail.</summary>
internal interface IShapeSource<out TField>
    where TField : IShapeField
{
    /// <summary>The field for a try, 0 the first.</summary>
    TField At(int attempt);
}

/// <summary>What a mesh's vertices carry besides their places, taken from the solid they lie on.</summary>
internal interface IMeshSkin
{
    /// <summary>Gives every vertex its normal and its colour word.</summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="snap">Whether to move the vertices onto the surface first.</param>
    void Dress(ref MeshDraft mesh, bool snap);
}

/// <summary>
/// Makes closed, manifold meshes of a solid's field: surface nets on a grid, moved and tried again when a handle thinner than a cell
/// leaves them open, and coarser levels of them that stay closed.
/// </summary>
/// <remarks>Exact arithmetic only (ADR 0029): a rock's collider comes from it.</remarks>
[Deterministic]
internal static class SurfaceMesher
{
    private const int MaxAttempts = 4;

    /// <summary>
    /// Meshes a solid around the origin and keeps its largest piece. Past <paramref name="most"/> triangles the cells grow to give
    /// about <paramref name="aim"/>. A handle as thin as a cell can leave an edge on four quads: then the grid moves by a fraction of
    /// a cell and meshes again, up to four times.
    /// </summary>
    /// <param name="source">The field, one a try. Its text names it in the message of a failure.</param>
    /// <param name="reach">How far from the origin the solid can lie along each axis.</param>
    /// <param name="cell">A cell's side in metres.</param>
    /// <param name="aim">How many triangles larger cells should give.</param>
    /// <param name="most">Past how many triangles the cells grow.</param>
    /// <param name="context">Scratch memory for all of it, and cancellation.</param>
    /// <param name="positions">The vertices.</param>
    /// <param name="indices">Three per triangle.</param>
    /// <param name="corners">Working memory for <see cref="IsClosed"/> on any mesh with no more triangles.</param>
    /// <returns>The field and the cell it was meshed with.</returns>
    /// <exception cref="InvalidOperationException">No grid gave a closed surface.</exception>
    public static Meshed<TField> Mesh<TSource, TField>(
        scoped in TSource source, scoped in Reach reach, double cell, double aim, double most, scoped in GenContext context,
        out Span<Vector3> positions, out Span<int> indices, out Span<Corner> corners)
        where TSource : struct, IShapeSource<TField>
        where TField : IShapeField
    {
        var scratch = context.Scratch;
        var grid = new Grid(Cells(reach.X, cell), Cells(reach.Y, cell), Cells(reach.Z, cell), cell);
        var samples = scratch.Take<float>((grid.X + 1) * (grid.Y + 1) * (grid.Z + 1));
        var table = scratch.Take<byte>(SurfaceNets.TableBytes);
        SurfaceNets.Patches(table);
        var masks = scratch.Take<byte>(grid.X * grid.Y * grid.Z);
        var first = scratch.Take<int>(grid.X * grid.Y * grid.Z);

        // A retry reuses the last attempt's buffers and takes larger ones only when it needs them, as the scratch cannot
        // give memory back.
        Span<Vector3> positionBuffer = default;
        Span<int> indexBuffer = default, parent = default, counts = default;
        corners = default;
        for (int attempt = 0, coarser = 0; ;)
        {
            var field = source.At(attempt);
            var shift = attempt * 0.29 * cell;
            var origin = ((-grid.X * cell * 0.5) + shift, (-grid.Y * cell * 0.5) + (0.61 * shift), (-grid.Z * cell * 0.5) + (0.37 * shift));
            Sample(field, grid, origin, samples);
            context.ThrowIfCancelled();
            var (vertexCount, triangleCount) = SurfaceNets.Count(samples, grid.X, grid.Y, grid.Z, table, masks);
            if (triangleCount > most && coarser++ < MaxAttempts)
            {
                // Fewer, larger cells: the grid's buffers still fit.
                cell *= Math.Sqrt(triangleCount / aim);
                grid = new Grid(Cells(reach.X, cell), Cells(reach.Y, cell), Cells(reach.Z, cell), cell);
                continue;
            }

            if (positionBuffer.Length < vertexCount)
            {
                positionBuffer = scratch.Take<Vector3>(vertexCount);
                parent = scratch.Take<int>(vertexCount);
                counts = scratch.Take<int>(vertexCount);
            }

            if (indexBuffer.Length < triangleCount * 3)
            {
                indexBuffer = scratch.Take<int>(triangleCount * 3);
                corners = scratch.Take<Corner>(triangleCount * 3);
            }

            positions = positionBuffer[..vertexCount];
            indices = indexBuffer[..(triangleCount * 3)];
            SurfaceNets.Mesh(samples, grid.X, grid.Y, grid.Z, table, masks, origin, cell, first, positions, indices);
            var (kept, keptIndices) = SurfaceNets.KeepLargest(positions, indices, parent[..vertexCount], counts[..vertexCount]);
            positions = positions[..kept];
            indices = indices[..keptIndices];
            if (IsClosed(MemoryMarshal.Cast<int, uint>(indices), corners))
            {
                return new Meshed<TField>(field, cell);
            }

            if (++attempt == MaxAttempts)
            {
                throw new InvalidOperationException($"{source} did not mesh to a closed surface on {MaxAttempts} grids; its field has detail finer than a cell.");
            }
        }
    }

    // Simplifies source into destination within the budget, dropping folds, and keeps the result only if it is closed and faces
    // outwards (a simplifier can turn a mesh of a few triangles inside out, which stays closed). Otherwise it tries 90% and 80% of the
    // budget, then takes the convex hull of at most budget / 2 + 2 of the source's vertices, which is closed, within the budget and
    // inside the collider. Returns the error.
    public static float Reduce<TSkin>(in MeshDraft source, ref MeshDraft destination, int budget, float maxError, Span<Corner> corners, GenScratch scratch, in TSkin skin)
        where TSkin : struct, IMeshSkin
    {
        for (var tenths = 10; tenths >= 8; tenths--)
        {
            var result = source.Simplify(ref destination, budget * tenths / 10, maxError);
            destination.DropFolds();
            if (destination.Triangles >= 4 && IsClosed(destination.Indices, corners) && Volume(destination).Volume > 0)
            {
                return result.Error;
            }
        }

        var points = Positions(source, scratch);
        var hull = scratch.Take<Vector3>(Math.Min(PhysicsDescription.MaxHullPoints, (budget / 2) + 2));
        var triangles = scratch.Take<int>(3 * ((2 * hull.Length) - 4));
        var (vertices, count) = ConvexHull.Build(points, hull, scratch, triangles, hold: false);
        destination.Clear();
        for (var v = 0; v < vertices; v++)
        {
            destination.AddVertex(new MeshFileVertex { Position = hull[v], Color = uint.MaxValue });
        }

        for (var t = 0; t < count; t += 3)
        {
            destination.AddTriangle(triangles[t], triangles[t + 1], triangles[t + 2]);
        }

        skin.Dress(ref destination, snap: false);

        // The hull lies inside the source's own hull, so its error is the farthest a source vertex lies past a face.
        var error = 0f;
        for (var t = 0; t < count; t += 3)
        {
            var (a, b, c) = (hull[triangles[t]], hull[triangles[t + 1]], hull[triangles[t + 2]]);
            var normal = Vector3.Cross(b - a, c - a);
            var length = normal.Length();
            if (length > 0)
            {
                normal /= length;
                foreach (var q in points)
                {
                    error = Math.Max(error, Vector3.Dot(normal, q - a));
                }
            }
        }

        return error;
    }

    // Whether the mesh is closed and manifold: no triangle repeats a vertex, every directed edge appears once and its
    // reverse once, and the triangles around each vertex form one fan. Sorts each corner as (vertex, next, after).
    public static bool IsClosed(ReadOnlySpan<uint> indices, Span<Corner> corners)
    {
        if (indices.Length > corners.Length)
        {
            throw new InvalidOperationException("The edge check's memory is smaller than the mesh; this is a bug in SurfaceMesher.");
        }

        corners = corners[..indices.Length];
        for (var k = 0; k < indices.Length; k++)
        {
            var t = k - (k % 3);
            var (a, b, c) = (indices[k], indices[t + ((k + 1) % 3)], indices[t + ((k + 2) % 3)]);
            if (a == b || b == c || a == c)
            {
                return false;
            }

            corners[k] = new Corner(((ulong)a << 32) | b, c);
        }

        corners.Sort(static (x, y) => x.Edge.CompareTo(y.Edge));
        for (var start = 0; start < corners.Length;)
        {
            // The corners at one vertex are a run; each leads from its edge's far end to the next edge's.
            var vertex = corners[start].Edge >> 32;
            var end = start;
            while (end < corners.Length && corners[end].Edge >> 32 == vertex)
            {
                if ((end > start && corners[end].Edge == corners[end - 1].Edge) || Find(corners, (corners[end].Edge << 32) | vertex) < 0)
                {
                    return false;
                }

                end++;
            }

            var run = corners[start..end];
            var at = 0;
            for (var steps = 1; steps <= run.Length; steps++)
            {
                at = Find(run, (vertex << 32) | run[at].After);
                if (at < 0)
                {
                    return false;
                }

                if (at == 0)
                {
                    if (steps != run.Length)
                    {
                        return false;
                    }

                    break;
                }
            }

            start = end;
        }

        return true;

        static int Find(ReadOnlySpan<Corner> sorted, ulong edge)
        {
            var (low, high) = (0, sorted.Length - 1);
            while (low <= high)
            {
                var mid = (low + high) >>> 1;
                if (sorted[mid].Edge == edge)
                {
                    return mid;
                }

                (low, high) = sorted[mid].Edge < edge ? (mid + 1, high) : (low, mid - 1);
            }

            return -1;
        }
    }

    private static void Sample<TField>(TField field, in Grid grid, (double X, double Y, double Z) origin, Span<float> samples)
        where TField : IShapeField
    {
        for (var z = 0; z <= grid.Z; z++)
        {
            for (var y = 0; y <= grid.Y; y++)
            {
                for (var x = 0; x <= grid.X; x++)
                {
                    var border = x == 0 || y == 0 || z == 0 || x == grid.X || y == grid.Y || z == grid.Z;
                    var d = (float)field.Distance(origin.X + (x * grid.Cell), origin.Y + (y * grid.Cell), origin.Z + (z * grid.Cell));
                    samples[x + ((grid.X + 1) * (y + ((grid.Y + 1) * z)))] = border ? Math.Max(d, (float)grid.Cell) : d;
                }
            }
        }
    }

    /// <summary>Moves a point onto the surface by two Newton steps along the gradient, each at most <paramref name="h"/> long.</summary>
    public static (double X, double Y, double Z) Onto<TField>(TField field, double x, double y, double z, double h)
        where TField : IShapeField
    {
        for (var step = 0; step < 2; step++)
        {
            var (d, gx, gy, gz, _) = Probe(field, x, y, z, h);
            var g2 = (gx * gx) + (gy * gy) + (gz * gz);
            if (g2 > 0)
            {
                var (sx, sy, sz) = (d * gx / g2, d * gy / g2, d * gz / g2);
                var length = Math.Sqrt((sx * sx) + (sy * sy) + (sz * sz));
                var limit = length > h ? h / length : 1;
                (x, y, z) = (x - (sx * limit), y - (sy * limit), z - (sz * limit));
            }
        }

        return (x, y, z);
    }

    // The field, its gradient and its Laplacian at a point, by central differences h apart.
    public static (double D, double Gx, double Gy, double Gz, double Laplacian) Probe<TField>(TField field, double x, double y, double z, double h)
        where TField : IShapeField
    {
        var d = field.Distance(x, y, z);
        var (xp, xm) = (field.Distance(x + h, y, z), field.Distance(x - h, y, z));
        var (yp, ym) = (field.Distance(x, y + h, z), field.Distance(x, y - h, z));
        var (zp, zm) = (field.Distance(x, y, z + h), field.Distance(x, y, z - h));
        var laplacian = (xp + xm + yp + ym + zp + zm - (6 * d)) / (h * h);
        return (d, (xp - xm) / (2 * h), (yp - ym) / (2 * h), (zp - zm) / (2 * h), laplacian);
    }

    public static ReadOnlySpan<Vector3> Positions(in MeshDraft mesh, GenScratch scratch)
    {
        var positions = scratch.Take<Vector3>(mesh.VertexCount);
        for (var v = 0; v < positions.Length; v++)
        {
            positions[v] = mesh.Vertices[v].Position;
        }

        return positions;
    }

    // The enclosed volume and its centroid, from the signed tetrahedra to the origin, summed in triangle order.
    public static (double Volume, Vector3 Centre) Volume(in MeshDraft mesh)
    {
        double volume = 0, cx = 0, cy = 0, cz = 0;
        var vertices = mesh.Vertices;
        var indices = mesh.Indices;
        for (var t = 0; t < indices.Length; t += 3)
        {
            var a = vertices[(int)indices[t]].Position;
            var b = vertices[(int)indices[t + 1]].Position;
            var c = vertices[(int)indices[t + 2]].Position;
            var (ax, ay, az) = ((double)a.X, (double)a.Y, (double)a.Z);
            var (bx, by, bz) = ((double)b.X, (double)b.Y, (double)b.Z);
            var (qx, qy, qz) = ((double)c.X, (double)c.Y, (double)c.Z);
            var det = (ax * ((by * qz) - (bz * qy))) - (ay * ((bx * qz) - (bz * qx))) + (az * ((bx * qy) - (by * qx)));
            volume += det;
            cx += det * (ax + bx + qx);
            cy += det * (ay + by + qy);
            cz += det * (az + bz + qz);
        }

        return (volume / 6, volume > 0 ? new Vector3((float)(cx / (4 * volume)), (float)(cy / (4 * volume)), (float)(cz / (4 * volume))) : Vector3.Zero);
    }

    private static int Cells(double half, double cell) => (2 * (int)Math.Ceiling(half / cell)) + 4;

    /// <summary>How far a solid lies from the origin along each axis, in metres.</summary>
    public readonly record struct Reach(double X, double Y, double Z);

    /// <summary>What a mesh was made with in the end.</summary>
    public readonly record struct Meshed<TField>(TField Field, double Cell);

    private readonly record struct Grid(int X, int Y, int Z, double Cell);

    // A triangle's corner: its edge from this vertex to the next (vertex in the high word), and the vertex after that.
    public readonly record struct Corner(ulong Edge, uint After);
}
