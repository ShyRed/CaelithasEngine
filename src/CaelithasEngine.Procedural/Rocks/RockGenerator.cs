using System.Numerics;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Rocks;

/// <summary>
/// The rock Generator: meshes a <see cref="RockRecipe"/>'s signed distance field by surface nets and returns a
/// <see cref="MeshBundle"/> of four Detail Levels simplified from Level 0, with one convex hull and a mass
/// (docs/design/procedural-content.md, "Rocks").
/// </summary>
/// <remarks>
/// <para>
/// Stages: sample the field on a grid sized so the raw mesh has about 1.3 times Level 0's budget; mesh it with
/// surface nets, keeping the largest piece, and mesh a shifted grid again if a handle thinner than a cell left it
/// non-manifold; simplify it to Level 0; move Level 0's vertices onto the surface by two Newton steps along the field's
/// gradient, and take normals and masks there; simplify Levels 1 to 3 from Level 0 with a growing absolute error, so
/// errors do not add up. After each simplification, folds (two triangles on the same vertices) are dropped and the
/// level is checked closed; one that is not is simplified again to 90% and 80% of its budget, then replaced by a convex
/// hull of Level 0 within its budget. So every level is closed and manifold.
/// </para>
/// <para>
/// No UVs: rocks are shaded triplanar. The vertex colour holds masks: R faces up (moss), G is cavity, B is the strata
/// band and A is 255. <see cref="DetailBudgets.LowPoly"/> flat-shades every level. The collider is one convex hull of
/// at most <see cref="PhysicsDescription.MaxHullPoints"/> points that holds every level; the mass is Level 0's
/// volume times <see cref="RockRecipe.Density"/>. Rocks over 2 m ask for an Impostor.
/// </para>
/// <para>
/// Scratch: up to about 13 MiB for <see cref="RockShape.CliffChunk"/>'s default budgets, 7 MiB for a boulder. Output
/// depends on meshoptimizer's version (<see cref="MeshDraft"/>).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// MeshBundle boulder = new RockGenerator().Generate(RockRecipe.From(RockShape.Boulder, Seed.From(3)), context);
/// </code>
/// </example>
[Deterministic]
public sealed class RockGenerator : Generator<RockRecipe, MeshBundle>
{
    /// <summary>The size above which a rock asks for an Impostor after Level 3, in metres.</summary>
    public const float ImpostorSize = 2f;

    // Raw surface-net triangles per triangle of Level 0's budget, and quads per unit of area per cell² (the mean of
    // |nx| + |ny| + |nz| over directions).
    private const double RawShare = 1.3;
    private const double MaxRawShare = 1.4;
    private const double QuadsPerArea = 1.5;
    private const int MinCells = 4;
    private const int MaxCells = 96;
    private const int MaxAttempts = 4;

    // Each level's error bound as a share of the rock's largest extent; the budget wins when the bound stops short.
    private static ReadOnlySpan<float> Errors => [0.001f, 0.005f, 0.02f, 0.06f];

    // The collider's and the mass's, whoever makes them (RockColliderGenerator).
    internal const int GameplayVersion = 2;

    /// <inheritdoc/>
    public override string Id => "rock";

    /// <inheritdoc/>
    public override int Version => GameplayVersion;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">A parameter is outside its range.</exception>
    public override MeshBundle Generate(in RockRecipe recipe, in GenContext context)
    {
        Make(recipe, context, isMeshWanted: true, out var mesh);
        return mesh!;
    }

    // The rock, or only its Gameplay stage (ADR 0029): the collider and the mass, which come from Level 0's surface.
    internal static PhysicsDescription Make(in RockRecipe recipe, in GenContext context, bool isMeshWanted, out MeshBundle? mesh)
    {
        mesh = null;
        Validate(recipe);
        var scratch = context.Scratch;
        var field = new RockField(recipe);
        var budgets = recipe.Details;

        // The grid: a cell size that gives about RawShare times Level 0's budget, padded so the outermost samples lie
        // outside the surface.
        var (hx, hy, hz) = field.HalfExtents;
        var area = 8 * ((hx * hy) + (hy * hz) + (hz * hx)) * (1 - (0.48 * recipe.Roundness));
        var cell = Math.Sqrt(QuadsPerArea * area / (RawShare * budgets.Of(0) / 2));
        var pad = field.Reach0;
        cell = Math.Max(cell, 2 * (Math.Max(Math.Max(hx, hy), hz) + pad) / (MaxCells - 6));
        cell = Math.Min(cell, 2 * Math.Min(Math.Min(hx, hy), hz) / MinCells);
        var grid = new Grid(Cells(hx + pad, cell), Cells(hy + pad, cell), Cells(hz + pad, cell), cell);
        var samples = scratch.Take<float>((grid.X + 1) * (grid.Y + 1) * (grid.Z + 1));
        var table = scratch.Take<byte>(SurfaceNets.TableBytes);
        SurfaceNets.Patches(table);
        var masks = scratch.Take<byte>(grid.X * grid.Y * grid.Z);
        var first = scratch.Take<int>(grid.X * grid.Y * grid.Z);

        // Surface nets, keeping the largest piece. A rough rock has more surface than its box suggests: past
        // MaxRawShare times Level 0's budget, the cells grow to fit and the grid is sampled again. A handle as thin as
        // a cell can leave an edge on four quads: then the grid moves by a fraction of a cell and meshes again, and
        // from the third grid on the field is calmed, as detail finer than the cells is what makes such handles.
        // A retry reuses the last attempt's buffers and takes larger ones only when it needs them, as the scratch cannot
        // give memory back.
        Span<Vector3> positions, positionBuffer = default;
        Span<int> indices, indexBuffer = default, parent = default, counts = default;
        Span<Corner> edges = default;
        for (int attempt = 0, coarser = 0; ;)
        {
            if (attempt >= 2)
            {
                field = new RockField(recipe, calm: attempt - 1);
            }

            var shift = attempt * 0.29 * cell;
            var origin = ((-grid.X * cell * 0.5) + shift, (-grid.Y * cell * 0.5) + (0.61 * shift), (-grid.Z * cell * 0.5) + (0.37 * shift));
            Sample(field, grid, origin, samples);
            context.ThrowIfCancelled();
            var (vertexCount, triangleCount) = SurfaceNets.Count(samples, grid.X, grid.Y, grid.Z, table, masks);
            if (triangleCount > MaxRawShare * budgets.Of(0) && coarser++ < MaxAttempts)
            {
                // Fewer, larger cells: the grid's buffers still fit.
                cell *= Math.Sqrt(triangleCount / (RawShare * budgets.Of(0)));
                grid = new Grid(Cells(hx + pad, cell), Cells(hy + pad, cell), Cells(hz + pad, cell), cell);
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
                edges = scratch.Take<Corner>(triangleCount * 3);
            }

            positions = positionBuffer[..vertexCount];
            indices = indexBuffer[..(triangleCount * 3)];
            SurfaceNets.Mesh(samples, grid.X, grid.Y, grid.Z, table, masks, origin, cell, first, positions, indices);
            var (kept, keptIndices) = SurfaceNets.KeepLargest(positions, indices, parent[..vertexCount], counts[..vertexCount]);
            positions = positions[..kept];
            indices = indices[..keptIndices];
            if (IsClosed(MemoryMarshal.Cast<int, uint>(indices), edges))
            {
                break;
            }

            if (++attempt == MaxAttempts)
            {
                throw new InvalidOperationException($"Rock {recipe.Seed} did not mesh to a closed surface on {MaxAttempts} grids; its field has detail finer than a cell.");
            }
        }

        // Flat shading unwelds a level, so it needs a vertex per index.
        var flat = budgets.LowPoly ? 3 : 0;
        var raw = MeshDraft.Take(scratch, Math.Max(positions.Length, flat * budgets.Of(1)), indices.Length);
        foreach (var position in positions)
        {
            raw.AddVertex(new MeshFileVertex { Position = position, Color = uint.MaxValue });
        }

        for (var t = 0; t < indices.Length; t += 3)
        {
            raw.AddTriangle(indices[t], indices[t + 1], indices[t + 2]);
        }

        raw.Normals();
        context.ThrowIfCancelled();

        // Level 0, on the surface; then the collider and mass from it. They are Gameplay Output, so this path (the field,
        // Reduce, Surface) stays exact and is never marked [VisualOutput]: CE0003 does not follow calls (ADR 0029).
        var size = 2 * (float)field.Largest;
        var level0 = MeshDraft.Take(scratch, Math.Max(positions.Length, flat * budgets.Of(0)), 3 * Math.Min(budgets.Of(0), raw.Triangles));
        var errors = (stackalloc float[MeshBundle.LevelCount]);
        errors[0] = Reduce(raw, ref level0, budgets.Of(0), Errors[0] * size, edges, scratch, field, cell);
        Surface(field, ref level0, cell, snap: true);
        context.ThrowIfCancelled();

        var points = Positions(level0, scratch);
        var hull = scratch.Take<Vector3>(PhysicsDescription.MaxHullPoints);
        hull = hull[..ConvexHull.Build(points, hull, scratch).Vertices];
        var (volume, centre) = Volume(level0);
        var physics = new PhysicsDescription((float)(volume * recipe.Density), centre, hulls: [new HullCollider(hull)]);
        if (!isMeshWanted)
        {
            return physics;
        }

        // Levels 1 to 3 from Level 0, into the raw draft's memory; Level 0 last, as flat shading unwelds it.
        var levels = new DetailLevel[MeshBundle.LevelCount];
        for (var n = 1; n < MeshBundle.LevelCount; n++)
        {
            errors[n] = Reduce(level0, ref raw, budgets.Of(n), Errors[n] * size, edges, scratch, field, cell);
            Shade(ref raw, budgets.LowPoly);
            levels[n] = raw.ToDetailLevel(errors[n]);
            context.ThrowIfCancelled();
        }

        Shade(ref level0, budgets.LowPoly);
        levels[0] = level0.ToDetailLevel(errors[0]);

        // Each level hands over where the next one's error grows to a pixel at 1080p; Level 3 to the Impostor, if any.
        var impostor = size > ImpostorSize ? ImpostorRequest.For(new Vector3(0, -(float)hy, 0)) : (ImpostorRequest?)null;
        var switches = (stackalloc float[MeshBundle.LevelCount]);
        for (var n = 0; n < MeshBundle.LevelCount - 1; n++)
        {
            var share = size / (Math.Max(errors[n + 1], size * 1e-4f) * 1080f);
            switches[n] = n == 0 ? share : Math.Min(share, switches[n - 1]);
        }

        switches[3] = impostor is null ? 0 : Math.Min(ImpostorRequest.DefaultSwitchScreenHeight, switches[2]);
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            levels[n] = levels[n].WithSwitchScreenHeight(switches[n]);
        }

        mesh = MeshBundle.Create(levels, budgets, physics, impostor);
        return physics;
    }

    // Simplifies source into destination within the budget, dropping folds, and keeps the result only if it is closed
    // and faces outwards (a simplifier can turn a mesh of a few triangles inside out, which stays closed): otherwise tries 90% and 80% of the budget, then takes the convex hull of at most budget / 2 + 2 of the source's
    // vertices, which is closed, within the budget and inside the collider. Returns the error.
    private static float Reduce(in MeshDraft source, ref MeshDraft destination, int budget, float maxError, Span<Corner> edges, GenScratch scratch, RockField field, double cell)
    {
        for (var tenths = 10; tenths >= 8; tenths--)
        {
            var result = source.Simplify(ref destination, budget * tenths / 10, maxError);
            destination.DropFolds();
            if (destination.Triangles >= 4 && IsClosed(destination.Indices, edges) && Volume(destination).Volume > 0)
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

        Surface(field, ref destination, cell, snap: false);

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
    private static bool IsClosed(ReadOnlySpan<uint> indices, Span<Corner> corners)
    {
        if (indices.Length > corners.Length)
        {
            throw new InvalidOperationException("The edge check's memory is smaller than the mesh; this is a bug in RockGenerator.");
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

    private static void Sample(RockField field, in Grid grid, (double X, double Y, double Z) origin, Span<float> samples)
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

    private static void Validate(in RockRecipe recipe)
    {
        if (!(InRange(recipe.Size.X, 0.01f, 64) && InRange(recipe.Size.Y, 0.01f, 64) && InRange(recipe.Size.Z, 0.01f, 64)))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Size, "Size is the rock's extents in metres, each from 0.01 to 64; start from RockRecipe.From.");
        }

        if (!InRange(recipe.Roundness, 0, 1) || !InRange(recipe.Roughness, 0, 1) || !InRange(recipe.StrataTilt, 0, 1))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), "Roundness, Roughness and StrataTilt are each from 0 to 1.");
        }

        if (recipe.Fractures is < 0 or > 8 || recipe.Strata is < 0 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), "Fractures are 0 to 8 and Strata 0 to 32.");
        }

        if (!(float.IsFinite(recipe.Density) && recipe.Density >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Density, "Density is kilograms per cubic metre, finite and not negative.");
        }

        if (recipe.Details.Of(3) < 4)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Details, "A closed rock needs at least 4 triangles at Level 3.");
        }

        static bool InRange(float value, float low, float high) => value >= low && value <= high;
    }

    private static int Cells(double half, double cell) => (2 * (int)Math.Ceiling(half / cell)) + 4;

    // Two Newton steps onto the surface along the gradient, each at most half a cell, then the gradient's normal and the
    // masks there. Central differences half a cell apart smooth the normal and the curvature.
    private static void Surface(RockField field, ref MeshDraft mesh, double cell, bool snap)
    {
        var h = cell * 0.5;
        var reach = field.Smallest * 0.5;
        var vertices = mesh.Vertices;
        for (var v = 0; v < vertices.Length; v++)
        {
            var p = vertices[v].Position;
            var (x, y, z) = ((double)p.X, (double)p.Y, (double)p.Z);
            for (var step = 0; snap && step < 2; step++)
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

            var (_, nx, ny, nz, laplacian) = Probe(field, x, y, z, h);
            var norm = Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
            var normal = norm > 0 ? new Vector3((float)(nx / norm), (float)(ny / norm), (float)(nz / norm)) : Vector3.UnitY;
            var up = Byte(normal.Y);
            var cavity = Byte(-laplacian * reach * 0.5);
            var color = up | (cavity << 8) | ((uint)field.Layer(x, y, z) << 16) | (0xFFu << 24);
            vertices[v] = vertices[v] with { Position = new Vector3((float)x, (float)y, (float)z), Normal = normal, Color = color };
        }
    }

    // The field, its gradient and its Laplacian at a point, by central differences h apart.
    private static (double D, double Gx, double Gy, double Gz, double Laplacian) Probe(RockField field, double x, double y, double z, double h)
    {
        var d = field.Distance(x, y, z);
        var (xp, xm) = (field.Distance(x + h, y, z), field.Distance(x - h, y, z));
        var (yp, ym) = (field.Distance(x, y + h, z), field.Distance(x, y - h, z));
        var (zp, zm) = (field.Distance(x, y, z + h), field.Distance(x, y, z - h));
        var laplacian = (xp + xm + yp + ym + zp + zm - (6 * d)) / (h * h);
        return (d, (xp - xm) / (2 * h), (yp - ym) / (2 * h), (zp - zm) / (2 * h), laplacian);
    }

    private static uint Byte(double value) => (uint)Math.Floor((Math.Clamp(value, 0, 1) * 255) + 0.5);

    private static void Shade(ref MeshDraft mesh, bool flat)
    {
        if (flat)
        {
            mesh.Unweld();
            mesh.Normals(NormalSmoothing.PerVertex);
        }
    }

    private static ReadOnlySpan<Vector3> Positions(in MeshDraft mesh, GenScratch scratch)
    {
        var positions = scratch.Take<Vector3>(mesh.VertexCount);
        for (var v = 0; v < positions.Length; v++)
        {
            positions[v] = mesh.Vertices[v].Position;
        }

        return positions;
    }

    // The enclosed volume and its centroid, from the signed tetrahedra to the origin, summed in triangle order.
    private static (double Volume, Vector3 Centre) Volume(in MeshDraft mesh)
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

    private readonly record struct Grid(int X, int Y, int Z, double Cell);

    // A triangle's corner: its edge from this vertex to the next (vertex in the high word), and the vertex after that.
    private readonly record struct Corner(ulong Edge, uint After);
}
