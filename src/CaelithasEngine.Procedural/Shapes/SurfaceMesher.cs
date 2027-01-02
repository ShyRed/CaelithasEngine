using System.Numerics;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>Where the mesher gets the field from: a retry may be given one with less detail.</summary>
internal interface IShapeSource<out TField>
    where TField : IShapeField
{
    /// <summary>On how many grids it is tried. More than <see cref="SurfaceMesher.MaxAttempts"/> only help if the field calms meanwhile.</summary>
    int Attempts => SurfaceMesher.MaxAttempts;

    /// <summary>The field for a try, 0 the first.</summary>
    TField At(int attempt);
}

/// <summary>What a mesh's vertices carry besides their places, taken from the solid they lie on.</summary>
internal interface IMeshSkin
{
    /// <summary>Whether a level that can't be kept closed may become the convex hull of the level it came from.</summary>
    bool IsHullFine { get; }

    // Whether an edge that one sheet has twice is flipped at the first try, not only where nothing else helped.
    bool FlipsAtOnce => false;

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
    /// <summary>On how many grids a solid is tried: each is moved by another part of a cell.</summary>
    public const int MaxAttempts = 4;

    // The least share of its source's volume a level keeps. Under it a level is flat, and rounding alone says which way it faces.
    private const double LeastVolume = 1e-6;

    /// <summary>
    /// Meshes a solid. Past <paramref name="most"/> triangles the cells grow to give about <paramref name="aim"/>. A handle as thin as a cell can leave an edge on four quads: then the grid moves by a fraction of
    /// a cell and meshes again, as often as the source says.
    /// </summary>
    /// <param name="source">The field, one a try. Its text names it in the message of a failure.</param>
    /// <param name="room">Where the solid can lie.</param>
    /// <param name="cell">A cell's side in metres.</param>
    /// <param name="aim">How many triangles larger cells should give.</param>
    /// <param name="most">Past how many triangles the cells grow.</param>
    /// <param name="memory">
    /// For a grid too large for scratch memory: memory that the run's threads share, used again by a later try. Then the grid is sampled on all
    /// of them, skipping what is free, every piece is kept, and the caller sees whether the mesh is closed. Null for scratch memory, and only
    /// the largest piece.
    /// </param>
    /// <param name="from">The try to begin with: how far the grid is moved.</param>
    /// <param name="context">Scratch memory for all of it, and cancellation.</param>
    /// <param name="positions">The vertices.</param>
    /// <param name="indices">Three per triangle.</param>
    /// <param name="corners">Working memory for <see cref="IsClosed"/> on any mesh with no more triangles.</param>
    /// <returns>The field and the cell it was meshed with.</returns>
    /// <exception cref="InvalidOperationException">No grid gave a closed surface.</exception>
    public static Meshed<TField> Mesh<TSource, TField>(
        scoped in TSource source, scoped in Room room, double cell, double aim, double most, Shared? memory, int from, scoped in GenContext context,
        out Span<Vector3> positions, out Span<int> indices, out Span<Corner> corners)
        where TSource : struct, IShapeSource<TField>
        where TField : IShapeField
    {
        var scratch = context.Scratch;
        var grid = new Grid(Cells(room.X, cell), Cells(room.Y, cell), Cells(room.Z, cell), cell);
        var points = (grid.X + 1) * (grid.Y + 1) * (grid.Z + 1);
        var samples = memory is null ? scratch.Take<float>(points) : Shared.Need(ref memory.Samples, points, context);
        var table = scratch.Take<byte>(SurfaceNets.TableBytes);
        SurfaceNets.Patches(table);
        var masks = memory is null ? scratch.Take<byte>(grid.X * grid.Y * grid.Z) : Shared.Need(ref memory.Masks, grid.X * grid.Y * grid.Z, context);
        var first = memory is null ? scratch.Take<int>(grid.X * grid.Y * grid.Z) : Shared.Need(ref memory.First, grid.X * grid.Y * grid.Z, context);

        // A retry reuses the last attempt's buffers and takes larger ones only when it needs them, as the scratch cannot
        // give memory back.
        Span<Vector3> positionBuffer = default;
        Span<int> indexBuffer = default, parent = default, counts = default;
        corners = default;
        for (int attempt = from, coarser = 0; ;)
        {
            var field = source.At(attempt);
            var shift = attempt % MaxAttempts * 0.29 * cell;
            var origin = (
                room.Middle.X + ((-grid.X * cell * 0.5) + shift),
                room.Middle.Y + ((-grid.Y * cell * 0.5) + (0.61 * shift)),
                room.Middle.Z + ((-grid.Z * cell * 0.5) + (0.37 * shift)));
            if (memory is not null)
            {
                SampleOnAll(field, grid, origin, memory.Samples, context);
            }
            else
            {
                Sample(field, grid, origin, samples);
            }

            context.ThrowIfCancelled();
            var (vertexCount, triangleCount) = SurfaceNets.Count(samples, grid.X, grid.Y, grid.Z, table, masks);
            if (triangleCount > most && coarser++ < MaxAttempts)
            {
                // Fewer, larger cells: the grid's buffers still fit.
                cell *= Math.Sqrt(triangleCount / aim);
                grid = new Grid(Cells(room.X, cell), Cells(room.Y, cell), Cells(room.Z, cell), cell);
                continue;
            }

            if (positionBuffer.Length < vertexCount)
            {
                positionBuffer = memory is null ? scratch.Take<Vector3>(vertexCount) : Shared.Need(ref memory.Positions, vertexCount, context);
                parent = memory is null ? scratch.Take<int>(vertexCount) : default;
                counts = memory is null ? scratch.Take<int>(vertexCount) : default;
            }

            if (indexBuffer.Length < triangleCount * 3)
            {
                indexBuffer = memory is null ? scratch.Take<int>(triangleCount * 3) : Shared.Need(ref memory.Indices, triangleCount * 3, context);
                corners = memory is null ? scratch.Take<Corner>(triangleCount * 3) : Shared.Need(ref memory.Corners, triangleCount * 3, context);
            }

            positions = positionBuffer[..vertexCount];
            indices = indexBuffer[..(triangleCount * 3)];
            SurfaceNets.Mesh(samples, grid.X, grid.Y, grid.Z, table, masks, origin, cell, first, positions, indices);
            if (memory is null)
            {
                var (kept, keptIndices) = SurfaceNets.KeepLargest(positions, indices, parent[..vertexCount], counts[..vertexCount]);
                positions = positions[..kept];
                indices = indices[..keptIndices];
            }

            if (memory is not null || IsClosed(MemoryMarshal.Cast<int, uint>(indices), corners))
            {
                return new Meshed<TField>(field, cell);
            }

            if (++attempt >= source.Attempts)
            {
                throw new InvalidOperationException($"{source} did not mesh to a closed surface on {source.Attempts} grids; its field has detail finer than a cell.");
            }
        }
    }

    // Simplifies source into destination within the budget, dropping folds, and keeps the result only if it is closed and faces
    // outwards (a simplifier can turn a mesh of a few triangles inside out or press it flat, which stays closed). Otherwise it tries 90% and 80% of the
    // budget, then takes the convex hull of at most budget / 2 + 2 of the source's vertices, which is closed, within the budget and
    // inside the collider. Where a hull is no likeness of the solid, it tries down to 40%, then all of that again with flipped edges, and
    // then gives up: a negative number.
    // Returns the error.
    public static float Reduce<TSkin>(in MeshDraft source, ref MeshDraft destination, int budget, float maxError, Span<Corner> corners, in TSkin skin, in GenContext context)
        where TSkin : struct, IMeshSkin
    {
        var scratch = context.Scratch;

        // Edges are flipped only where nothing else helped, so that what closes without keeps its shape to the bit.
        var steps = skin.IsHullFine ? 3 : skin.FlipsAtOnce ? 7 : 14;
        var least = Math.Max(0, LeastVolume * Volume(source).Volume);
        for (var step = 0; step < steps; step++)
        {
            context.PausePoint();
            var tenths = 10 - (step % 7);
            var result = source.Simplify(ref destination, budget * tenths / 10, maxError);
            destination.DropFolds();
            if (!skin.IsHullFine && !IsClosed(destination.Indices, corners))
            {
                Unpinch(ref destination, context);
                for (var time = 0; (step >= 7 || skin.FlipsAtOnce) && time < 4 && !IsClosed(destination.Indices, corners); time++)
                {
                    FlipDoubled(ref destination, context);
                }
            }

            if (destination.Triangles >= 4 && IsClosed(destination.Indices, corners) && Volume(destination).Volume > least)
            {
                return result.Error;
            }
        }

        if (!skin.IsHullFine)
        {
            return -1;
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

    // Where two sheets of skin come closer than a cell, as in a crevice, or a simplifier lets them touch, they share a vertex or a whole edge.
    // Each sheet gets vertices of its own there (Guéziec et al. 2001, "Cutting and stitching"): nothing moves and no triangle is added. Around an
    // edge of more than two triangles, those two belong together that have solid between them.
    public static void Unpinch(ref MeshDraft mesh, scoped in GenContext context)
    {
        var count = mesh.IndexCount;
        var sides = context.Rent<Side>(count).Span;
        for (var k = 0; k < count; k++)
        {
            var (a, b) = (mesh.Indices[k], mesh.Indices[Next(k)]);
            sides[k] = new Side(((ulong)Math.Min(a, b) << 32) | Math.Max(a, b), k, a < b, 0);
        }

        sides.Sort(static (x, y) => x.Edge != y.Edge ? x.Edge.CompareTo(y.Edge) : x.Corner.CompareTo(y.Corner));

        // Corners of one vertex that belong to one sheet, joined over every pair of triangles.
        var sheet = context.Rent<int>(count).Span;
        for (var k = 0; k < count; k++)
        {
            sheet[k] = k;
        }

        for (var start = 0; start < count;)
        {
            var end = start + 1;
            while (end < count && sides[end].Edge == sides[start].Edge)
            {
                end++;
            }

            var around = sides[start..end];
            if (around.Length > 2)
            {
                Turn(mesh, around);
            }

            // Each one that runs down takes the next free one that runs up. One sheet that meets itself along the whole edge stays joined: FlipDoubled mends that.
            for (var ahead = 1; ahead < around.Length; ahead++)
            {
                for (var i = 0; i < around.Length; i++)
                {
                    ref var one = ref around[i];
                    ref var other = ref around[(i + ahead) % around.Length];
                    if (!one.IsUp && other.IsUp && !one.IsTaken && !other.IsTaken)
                    {
                        (one, other) = (one with { IsTaken = true }, other with { IsTaken = true });
                        Join(sheet, one.Corner, Next(other.Corner));
                        Join(sheet, Next(one.Corner), other.Corner);
                    }
                }
            }

            start = end;
        }

        // The sheet with a vertex's first corner keeps it; every other one gets a copy.
        var keeper = context.Rent<int>(mesh.VertexCount).Span;
        keeper.Fill(-1);
        var own = context.Rent<int>(count).Span;
        for (var k = 0; k < count; k++)
        {
            var root = Root(sheet, k);
            var vertex = (int)mesh.Indices[k];
            if (root == k)
            {
                own[k] = keeper[vertex] < 0 ? vertex : mesh.AddCopy(vertex);
                keeper[vertex] = k;
            }
        }

        for (var k = 0; k < count; k++)
        {
            mesh.Rehang(k, own[Root(sheet, k)]);
        }

        static int Next(int corner) => corner % 3 == 2 ? corner - 2 : corner + 1;

        static int Root(Span<int> sheet, int k)
        {
            while (sheet[k] != k)
            {
                sheet[k] = sheet[sheet[k]];
                k = sheet[k];
            }

            return k;
        }

        // Under the lower one, so that a root is its sheet's first corner.
        static void Join(Span<int> sheet, int a, int b)
        {
            (a, b) = (Root(sheet, a), Root(sheet, b));
            sheet[Math.Max(a, b)] = Math.Min(a, b);
        }
    }

    // One sheet that touches itself has the same edge twice, as where a simplifier closes a mouth, and no copy of a vertex parts the two. So one
    // of them becomes the other diagonal between its two triangles, if there isn't one already. It adds nothing, and leaves alone what it can't mend.
    public static void FlipDoubled(ref MeshDraft mesh, scoped in GenContext context)
    {
        var count = mesh.IndexCount;
        var sides = context.Rent<Side>(count).Span;
        for (var k = 0; k < count; k++)
        {
            var (a, b) = (mesh.Indices[k], mesh.Indices[After(k)]);
            sides[k] = new Side(((ulong)Math.Min(a, b) << 32) | Math.Max(a, b), k, a < b, 0);
        }

        sides.Sort(static (x, y) => x.Edge != y.Edge ? x.Edge.CompareTo(y.Edge) : x.Corner.CompareTo(y.Corner));
        var isTurned = context.Rent<bool>(count / 3).Span;
        isTurned.Clear();
        for (var start = 0; start < count;)
        {
            var end = start + 1;
            while (end < count && sides[end].Edge == sides[start].Edge)
            {
                end++;
            }

            var around = sides[start..end];
            start = end;
            if (around.Length <= 2)
            {
                continue;
            }

            Turn(mesh, around);
            for (var i = 0; i < around.Length; i++)
            {
                // The two with solid between them, and what lies across the edge from each.
                var (one, other) = (around[i], around[(i + 1) % around.Length]);
                var (left, right) = (mesh.Indices[After(After(one.Corner))], mesh.Indices[After(After(other.Corner))]);
                if (one.IsUp || !other.IsUp || left == right || isTurned[one.Corner / 3] || isTurned[other.Corner / 3] || Has(sides, left, right))
                {
                    continue;
                }

                mesh.Rehang(After(one.Corner), (int)right);
                mesh.Rehang(After(other.Corner), (int)left);
                (isTurned[one.Corner / 3], isTurned[other.Corner / 3]) = (true, true);
                break;
            }
        }

        static int After(int corner) => corner % 3 == 2 ? corner - 2 : corner + 1;

        static bool Has(ReadOnlySpan<Side> sorted, uint a, uint b)
        {
            var edge = ((ulong)Math.Min(a, b) << 32) | Math.Max(a, b);
            var (low, high) = (0, sorted.Length - 1);
            while (low <= high)
            {
                var mid = (low + high) >>> 1;
                if (sorted[mid].Edge == edge)
                {
                    return true;
                }

                (low, high) = sorted[mid].Edge < edge ? (mid + 1, high) : (low, mid - 1);
            }

            return false;
        }
    }

    // Puts the triangles around one edge in order of their angle about it, counter-clockwise seen from its upper end, so that the solid
    // lies between a triangle that runs down the edge and the next one, which runs up it.
    private static void Turn(in MeshDraft mesh, Span<Side> around)
    {
        var (foot, head) = (mesh.Vertices[(int)(around[0].Edge >> 32)].Position, mesh.Vertices[(int)(uint)around[0].Edge].Position);
        var axis = Vector3.Normalize(head - foot);
        var zero = Vector3.Zero;
        for (var i = 0; i < around.Length; i++)
        {
            var corner = around[i].Corner;
            var third = mesh.Vertices[(int)mesh.Indices[corner % 3 == 0 ? corner + 2 : corner - 1]].Position - foot;
            var across = third - (axis * Vector3.Dot(axis, third));
            zero = i == 0 ? across : zero;

            // An angle's stand-in that grows with it and needs no arc tangent: 0 to 4 for a full turn.
            var (x, y) = (Vector3.Dot(across, zero), Vector3.Dot(Vector3.Cross(axis, zero), across));
            var sum = Math.Abs(x) + Math.Abs(y);
            var turn = sum > 0 ? y >= 0 ? 1 - (x / sum) : 3 + (x / sum) : 0;
            around[i] = around[i] with { Turn = turn };
        }

        around.Sort(static (x, y) => x.Turn != y.Turn ? x.Turn.CompareTo(y.Turn) : x.Corner.CompareTo(y.Corner));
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

    // The same on all threads of the run, a layer a chunk. Outside, the samples within the room around a point only need their sign, and so do
    // those beside them. Inside, each is looked at. The border is outside, as the room holds the solid. A point on the skin counts as a hair
    // outside: at exactly 0, the cells around it would all put their vertices on it, and a simplifier drops the triangles between those.
    private static void SampleOnAll<TField>(TField field, Grid grid, (double X, double Y, double Z) origin, Memory<float> shared, in GenContext context)
        where TField : IShapeField
        => context.For(grid.Z + 1, 1, (from, to) =>
        {
            var samples = shared.Span;
            var (outside, hair) = ((float)grid.Cell, 1e-3 * grid.Cell);
            for (var z = from; z < to; z++)
            {
                for (var y = 0; y <= grid.Y; y++)
                {
                    var row = samples.Slice((grid.X + 1) * (y + ((grid.Y + 1) * z)), grid.X + 1);
                    if (y == 0 || z == 0 || y == grid.Y || z == grid.Z)
                    {
                        row.Fill(outside);
                        continue;
                    }

                    row[0] = row[^1] = outside;
                    for (var x = 1; x < grid.X; x++)
                    {
                        var (px, py, pz) = (origin.X + (x * grid.Cell), origin.Y + (y * grid.Cell), origin.Z + (z * grid.Cell));
                        var d = field.Distance(px, py, pz);
                        row[x] = (float)(Math.Abs(d) < hair ? hair : d);
                        if (d > 2 * grid.Cell)
                        {
                            for (var free = Math.Min((ShapeMaths.Clear(field, px, py, pz) / grid.Cell) - 1, grid.X - 1 - x); free >= 1; free--)
                            {
                                row[++x] = outside;
                            }
                        }
                    }
                }
            }
        });

    /// <summary>
    /// Levels 1 to 3 from Level 0, each reduced from it with an error bound of its own and closed, and Level 0 itself, with the screen
    /// heights at which one hands over to the next.
    /// </summary>
    /// <param name="level0">Level 0. Unwelded when the budgets ask for low-poly.</param>
    /// <param name="spare">A draft for the others, one after the other.</param>
    /// <param name="budgets">The most triangles of each.</param>
    /// <param name="size">The solid's largest extent, in metres.</param>
    /// <param name="error0">Level 0's error.</param>
    /// <param name="shares">Each level's error bound as a share of the size; its budget wins when the bound stops short.</param>
    /// <param name="last">At which screen height Level 3 hands over to an Impostor; 0 for never.</param>
    /// <param name="corners">From <see cref="Mesh"/>, or as many as Level 0 has indices.</param>
    /// <param name="skin">Dresses a level that became a hull.</param>
    /// <param name="context">Scratch memory and cancellation.</param>
    /// <exception cref="InvalidOperationException">A level can't be kept closed within its budget, and a hull won't do.</exception>
    public static DetailLevel[] Levels<TSkin>(
        ref MeshDraft level0, ref MeshDraft spare, in DetailBudgets budgets, float size, float error0, ReadOnlySpan<float> shares, float last,
        Span<Corner> corners, in TSkin skin, in GenContext context)
        where TSkin : struct, IMeshSkin
    {
        var levels = new DetailLevel[MeshBundle.LevelCount];
        var errors = (stackalloc float[MeshBundle.LevelCount]);
        errors[0] = error0;
        for (var n = 1; n < MeshBundle.LevelCount; n++)
        {
            errors[n] = Reduce(level0, ref spare, budgets.Of(n), shares[n] * size, corners, skin, context);
            if (errors[n] < 0)
            {
                throw new InvalidOperationException($"Detail Level {n} doesn't stay closed at {budgets.Of(n)} triangles or fewer: give it a larger budget.");
            }

            Shade(ref spare, budgets.LowPoly);
            levels[n] = spare.ToDetailLevel(errors[n]);
            context.ThrowIfCancelled();
        }

        Shade(ref level0, budgets.LowPoly);
        levels[0] = level0.ToDetailLevel(errors[0]);

        // Each level hands over where the next one's error grows to a pixel at 1080p; Level 3 to the Impostor, if any.
        var switches = (stackalloc float[MeshBundle.LevelCount]);
        for (var n = 0; n < MeshBundle.LevelCount - 1; n++)
        {
            var share = size / (Math.Max(errors[n + 1], size * 1e-4f) * 1080f);
            switches[n] = n == 0 ? share : Math.Min(share, switches[n - 1]);
        }

        switches[3] = Math.Min(last, switches[2]);
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            levels[n] = levels[n].WithSwitchScreenHeight(switches[n]);
        }

        return levels;

        static void Shade(ref MeshDraft mesh, bool flat)
        {
            if (flat)
            {
                mesh.Unweld();
                mesh.Normals(NormalSmoothing.PerVertex);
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

    /// <summary>Memory for a large grid and its mesh, held until the run ends and used again by a later try.</summary>
    public sealed class Shared
    {
        public Memory<float> Samples;
        public Memory<byte> Masks;
        public Memory<int> First;
        public Memory<Vector3> Positions;
        public Memory<int> Indices;
        public Memory<Corner> Corners;

        /// <summary>One of them, large enough.</summary>
        public static Span<T> Need<T>(ref Memory<T> memory, int count, scoped in GenContext context)
            where T : unmanaged
        {
            memory = memory.Length < count ? context.Rent<T>(count) : memory;
            return memory.Span[..count];
        }
    }

    /// <summary>A box that holds a solid: its middle, and half its size along each axis, in metres.</summary>
    public readonly record struct Room((double X, double Y, double Z) Middle, double X, double Y, double Z);

    /// <summary>What a mesh was made with in the end.</summary>
    public readonly record struct Meshed<TField>(TField Field, double Cell);

    private readonly record struct Grid(int X, int Y, int Z, double Cell);

    // A triangle's side: its edge, lower vertex first; the corner it starts at; whether it runs from the lower vertex to the higher; and
    // its angle about the edge; and whether another side has been matched with it.
    private readonly record struct Side(ulong Edge, int Corner, bool IsUp, float Turn, bool IsTaken = false);

    // A triangle's corner: its edge from this vertex to the next (vertex in the high word), and the vertex after that.
    public readonly record struct Corner(ulong Edge, uint After);
}
