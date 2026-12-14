using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// Grows a broadleaf's Tree Skeleton by space colonisation (Runions, Lane and Prusinkiewicz 2007), written from the
/// paper: attraction points fill an ellipsoid crown, each pulls its nearest node within the influence radius, every
/// pulled node grows one step along the mean pull, and points within the kill distance of a node are removed. Radii
/// follow the pipe model.
/// </summary>
/// <remarks>
/// Deterministic by construction: points come from the Seed by index; a point's nearest node is updated only by new
/// nodes, in index order, so ties keep the older node; pulls are summed in point order and nodes grow in index order.
/// A point grid of cells at least as wide as the influence radius keeps the search local.
/// <para>
/// A bush grows the same way from several stems: they rise from one root, splayed outwards, before the crown pulls them,
/// and the crown's points may keep out of its core so the leaves form a shell (Runions et al. grow shrubs from points
/// near the envelope). Its trunk is a stub at the root, so every stem is a limb that sways.
/// </para>
/// </remarks>
[Deterministic]
internal static class SpaceColonisation
{
    /// <summary>The most nodes the growth makes before it stops.</summary>
    public const int MaxNodes = 8_192;

    private const int MaxIterations = 400;
    private const int MaxCellsPerAxis = 48;

    /// <summary>The most nodes and limbs the skeleton gets: a limb's first node repeats its parent's.</summary>
    public static (int Nodes, int Limbs) Capacity => (2 * MaxNodes, MaxNodes);

    /// <summary>Grows the skeleton: a tree's trunk, or with <paramref name="stems"/> a bush's stems, then the crown.</summary>
    /// <param name="skeleton">Receives the limbs.</param>
    /// <param name="recipe">The crown, steps, pipe exponent and Seed.</param>
    /// <param name="scratch">Working memory.</param>
    /// <param name="stems">0 for a tree's trunk; otherwise how many stems rise from the root.</param>
    /// <param name="shell">How far out of the crown's core its points lie, as a share of its radius: 0 fills it.</param>
    public static void Grow(ref SkeletonDraft skeleton, in TreeRecipe recipe, GenScratch scratch, int stems = 0, float shell = 0)
    {
        var height = recipe.Height;
        var step = recipe.SegmentLength;
        var influence = recipe.InfluenceRadius * step;
        var seed = recipe.Seed.Derive("space-colonisation");

        // The crown: an ellipsoid from the crown base to the top, a little uneven per tree.
        var shape = seed.Derive("crown");
        var crownBase = recipe.CrownBase * height;
        var half = new Vector3(
            recipe.CrownRadius * height * (1 + (0.1f * TreeMaths.Signed(shape, 0))),
            (height - crownBase) * 0.5f,
            recipe.CrownRadius * height * (1 + (0.1f * TreeMaths.Signed(shape, 1))));
        var centre = new Vector3(0.05f * half.X * TreeMaths.Signed(shape, 2), crownBase + half.Y, 0);

        var points = scratch.Take<Vector3>(recipe.AttractionPoints);
        var count = 0;
        var pointSeeds = seed.Derive("points");
        var tries = (ulong)points.Length * (shell == 0 ? 4UL : 16UL);
        for (var k = 0UL; count < points.Length && k < tries; k++)
        {
            if (TreeMaths.InBall(pointSeeds.At(k), out var u) && (shell == 0 || TreeMaths.Dot(u, u) >= shell * shell))
            {
                points[count++] = new Vector3(centre.X + (u.X * half.X), centre.Y + (u.Y * half.Y), centre.Z + (u.Z * half.Z));
            }
        }

        points = points[..count];
        var grid = new PointGrid(scratch, points, centre, half, influence);
        var graph = new Graph(scratch);
        graph.Add(Vector3.Zero, -1);

        if (stems == 0)
        {
            // The trunk grows straight up to the crown, with a slight lean.
            var lean = seed.Derive("lean");
            var trunk = TreeMaths.Normalize(new Vector3(0.03f * TreeMaths.Signed(lean, 0), 1, 0.03f * TreeMaths.Signed(lean, 1)), Vector3.UnitY);
            while (graph.Position[graph.Count - 1].Y < crownBase - (0.5f * step) && graph.Count < MaxNodes)
            {
                graph.Add(TreeMaths.AddScaled(graph.Position[graph.Count - 1], trunk, step), graph.Count - 1);
            }
        }
        else
        {
            // Each stem rises straight from the root for a quarter of the height, splayed out at its own angle.
            var stemSeeds = seed.Derive("stems");
            var run = Math.Max(1, (int)(0.25f * height / step));
            for (var s = 0; s < stems; s++)
            {
                var stem = stemSeeds.At((ulong)s);
                var turn = 2 * Math.PI * (s + 0.5 + (0.4 * TreeMaths.Signed(stem, 0))) / stems;
                var splay = 0.45f + (0.25f * TreeMaths.Signed(stem, 1));
                var outward = new Vector3((float)DetMath.Cos(turn), 0, (float)DetMath.Sin(turn));
                var direction = TreeMaths.Normalize(TreeMaths.AddScaled(Vector3.UnitY, outward, splay), Vector3.UnitY);
                var from = 0;
                for (var k = 0; k < run && graph.Count < MaxNodes - 1; k++)
                {
                    graph.Add(TreeMaths.AddScaled(graph.Position[from], direction, step), from);
                    from = graph.Count - 1;
                }
            }
        }

        // A bush keeps one node for its stub.
        Colonise(ref graph, grid, points, scratch, recipe.KillDistance * step, influence, step, recipe.Tropism, stems == 0 ? MaxNodes : MaxNodes - 1);
        var stub = -1;
        if (stems > 0)
        {
            stub = graph.Count;
            graph.Add(new Vector3(0, 0.5f * step, 0), 0);
        }

        var power = scratch.Take<double>(graph.Count);
        var radius = scratch.Take<float>(graph.Count);
        PipeRadii(graph, power, radius, recipe.PipeExponent, recipe.TrunkRadius);
        ToLimbs(ref skeleton, graph, power, radius, scratch, stub);
    }

    private static void Colonise(ref Graph graph, in PointGrid grid, ReadOnlySpan<Vector3> points, GenScratch scratch, float kill, float influence, float step, float tropism, int limit)
    {
        var count = points.Length;
        var alive = scratch.Take<bool>(count);
        var nearest = scratch.Take<int>(count);
        var best = scratch.Take<float>(count);
        alive.Fill(true);
        nearest.Fill(-1);
        best.Fill(influence * influence);
        var living = count;
        var pull = scratch.Take<Vector3>(MaxNodes);
        var pulled = scratch.Take<int>(MaxNodes);
        var up = new Vector3(0, tropism, 0);
        var killSquared = kill * kill;
        var duplicate = 0.09f * step * step;
        var fresh = 0;
        for (var iteration = 0; iteration < MaxIterations && living > 0; iteration++)
        {
            // New nodes take the points they are now nearest to, and reach the points within the kill distance.
            for (var n = fresh; n < graph.Count; n++)
            {
                var p = graph.Position[n];
                var (cx, cy, cz) = grid.Coordinates(p);
                for (var z = Math.Max(cz - 1, 0); z <= Math.Min(cz + 1, grid.Z - 1); z++)
                {
                    for (var y = Math.Max(cy - 1, 0); y <= Math.Min(cy + 1, grid.Y - 1); y++)
                    {
                        for (var x = Math.Max(cx - 1, 0); x <= Math.Min(cx + 1, grid.X - 1); x++)
                        {
                            var c = grid.Index(x, y, z);
                            for (var k = grid.Start[c]; k < grid.Start[c + 1]; k++)
                            {
                                var i = grid.Points[k];
                                if (!alive[i])
                                {
                                    continue;
                                }

                                var d = TreeMaths.Sub(points[i], p);
                                var squared = TreeMaths.Dot(d, d);
                                if (squared <= killSquared)
                                {
                                    alive[i] = false;
                                    living--;
                                }
                                else if (squared < best[i])
                                {
                                    best[i] = squared;
                                    nearest[i] = n;
                                }
                            }
                        }
                    }
                }
            }

            fresh = graph.Count;
            if (living == 0)
            {
                break;
            }

            // Each living point pulls its nearest node, summed in point order.
            pull[..graph.Count].Clear();
            pulled[..graph.Count].Clear();
            for (var i = 0; i < count; i++)
            {
                var n = nearest[i];
                if (alive[i] && n >= 0)
                {
                    pull[n] = TreeMaths.Add(pull[n], TreeMaths.Normalize(TreeMaths.Sub(points[i], graph.Position[n]), Vector3.UnitY));
                    pulled[n]++;
                }
            }

            // Every pulled node grows one step, in node order; pulls that cancel, or a step it already took, grow nothing.
            var grew = false;
            var existing = graph.Count;
            for (var n = 0; n < existing && graph.Count < limit; n++)
            {
                if (pulled[n] == 0)
                {
                    continue;
                }

                var sum = pull[n];
                var length = TreeMaths.Length(sum);
                if (length < 1e-3f * pulled[n])
                {
                    continue;
                }

                var direction = TreeMaths.Normalize(TreeMaths.AddScaled(up, sum, 1 / length), Vector3.UnitY);
                var next = TreeMaths.AddScaled(graph.Position[n], direction, step);
                var repeat = false;
                for (var c = graph.FirstChild[n]; c >= 0 && !repeat; c = graph.NextSibling[c])
                {
                    var d = TreeMaths.Sub(graph.Position[c], next);
                    repeat = TreeMaths.Dot(d, d) < duplicate;
                }

                if (!repeat)
                {
                    graph.Add(next, n);
                    grew = true;
                }
            }

            if (!grew)
            {
                break;
            }
        }
    }

    // Radii by the pipe model, tips first: r^e of a node is the sum of its children's, each tip's 1; then scaled so the
    // trunk's foot has the Recipe's radius.
    private static void PipeRadii(in Graph graph, Span<double> power, Span<float> radius, float pipeExponent, float trunkRadius)
    {
        var inverse = 1 / (double)pipeExponent;
        for (var n = graph.Count - 1; n >= 0; n--)
        {
            if (graph.FirstChild[n] < 0)
            {
                power[n] = 1;
            }

            radius[n] = (float)DetMath.Pow(power[n], inverse);
            if (graph.Parent[n] >= 0)
            {
                power[graph.Parent[n]] += power[n];
            }
        }

        var scale = trunkRadius / radius[0];
        for (var n = 0; n < graph.Count; n++)
        {
            radius[n] *= scale;
        }
    }

    // Limbs: each node continues along its thickest child (the first on a tie); the others start limbs, queued so
    // parents come first. A bush's root continues along its stub, so each stem starts a limb.
    private static void ToLimbs(ref SkeletonDraft skeleton, in Graph graph, ReadOnlySpan<double> power, ReadOnlySpan<float> radius, GenScratch scratch, int stub)
    {
        var queueNode = scratch.Take<int>(graph.Count);
        var queueLimb = scratch.Take<int>(graph.Count);
        var queueAt = scratch.Take<int>(graph.Count);
        var (head, tail) = (0, 0);
        skeleton.StartLimb(-1, -1);
        var n = 0;
        while (true)
        {
            var limb = skeleton.LimbCount - 1;
            while (n >= 0)
            {
                skeleton.AddNode(graph.Position[n], radius[n]);
                var at = skeleton.NodeCount - 1;
                var thickest = -1;
                for (var c = graph.FirstChild[n]; c >= 0; c = graph.NextSibling[c])
                {
                    if (thickest < 0 || power[c] > power[thickest])
                    {
                        thickest = c;
                    }
                }

                if (n == 0 && stub >= 0)
                {
                    thickest = stub;
                }

                for (var c = graph.FirstChild[n]; c >= 0; c = graph.NextSibling[c])
                {
                    if (c != thickest)
                    {
                        (queueNode[tail], queueLimb[tail], queueAt[tail]) = (c, limb, at);
                        tail++;
                    }
                }

                n = thickest;
            }

            if (head == tail)
            {
                return;
            }

            n = queueNode[head];
            skeleton.StartLimb(queueLimb[head], queueAt[head]);
            skeleton.AddNode(skeleton.Nodes[queueAt[head]].Position, radius[n]);
            head++;
        }
    }

    // The growing graph: positions, parents and child lists in the order nodes were added.
    private ref struct Graph
    {
        public readonly Span<Vector3> Position;
        public readonly Span<int> Parent;
        public readonly Span<int> FirstChild;
        public readonly Span<int> NextSibling;
        private readonly Span<int> _lastChild;

        public Graph(GenScratch scratch)
        {
            Position = scratch.Take<Vector3>(MaxNodes);
            Parent = scratch.Take<int>(MaxNodes);
            FirstChild = scratch.Take<int>(MaxNodes);
            NextSibling = scratch.Take<int>(MaxNodes);
            _lastChild = scratch.Take<int>(MaxNodes);
            FirstChild.Fill(-1);
            NextSibling.Fill(-1);
            _lastChild.Fill(-1);
        }

        public int Count { get; private set; }

        public void Add(Vector3 position, int parent)
        {
            Position[Count] = position;
            Parent[Count] = parent;
            if (parent >= 0)
            {
                if (_lastChild[parent] < 0)
                {
                    FirstChild[parent] = Count;
                }
                else
                {
                    NextSibling[_lastChild[parent]] = Count;
                }

                _lastChild[parent] = Count;
            }

            Count++;
        }
    }

    // The attraction points by cell, counting-sorted so each cell lists its points in index order.
    private readonly ref struct PointGrid
    {
        public readonly Span<int> Start;
        public readonly Span<int> Points;
        public readonly int X;
        public readonly int Y;
        public readonly int Z;
        private readonly Vector3 _origin;
        private readonly float _cell;

        public PointGrid(GenScratch scratch, ReadOnlySpan<Vector3> points, Vector3 centre, Vector3 half, float influence)
        {
            _origin = TreeMaths.Sub(TreeMaths.Sub(centre, half), new Vector3(influence));
            _cell = Math.Max(influence, 2 * (Math.Max(half.X, Math.Max(half.Y, half.Z)) + influence) / (MaxCellsPerAxis - 1));
            (X, Y, Z) = (Cells(half.X, influence), Cells(half.Y, influence), Cells(half.Z, influence));
            Start = scratch.Take<int>((X * Y * Z) + 1);
            Points = scratch.Take<int>(points.Length);
            var cellOf = scratch.Take<int>(points.Length);
            for (var i = 0; i < points.Length; i++)
            {
                var (x, y, z) = Coordinates(points[i]);
                cellOf[i] = Index(x, y, z);
                Start[cellOf[i] + 1]++;
            }

            for (var c = 1; c < Start.Length; c++)
            {
                Start[c] += Start[c - 1];
            }

            var fill = scratch.Take<int>(Start.Length);
            Start.CopyTo(fill);
            for (var i = 0; i < points.Length; i++)
            {
                Points[fill[cellOf[i]]++] = i;
            }
        }

        public (int X, int Y, int Z) Coordinates(Vector3 p) => (
            Math.Clamp((int)((p.X - _origin.X) / _cell), 0, X - 1),
            Math.Clamp((int)((p.Y - _origin.Y) / _cell), 0, Y - 1),
            Math.Clamp((int)((p.Z - _origin.Z) / _cell), 0, Z - 1));

        public int Index(int x, int y, int z) => (((z * Y) + y) * X) + x;

        private int Cells(float h, float influence) => Math.Min(MaxCellsPerAxis, (int)(2 * (h + influence) / _cell) + 1);
    }
}
