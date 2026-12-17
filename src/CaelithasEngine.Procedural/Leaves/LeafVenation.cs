using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Leaves;

/// <summary>
/// One leaf's veins in the outline's frame (blade lengths, +Y to the tip): a midrib, secondaries from the Recipe,
/// percurrent tertiaries between them, and veinlets grown by Runions et al. 2005's space colonisation.
/// </summary>
/// <remarks>
/// <para>
/// The midrib and secondaries are placed parametrically, as N5a's research recommends: their count, angle and arch are
/// species traits. Craspedodromous secondaries end at the margin, where <see cref="LeafOutline.Margin"/> puts a tooth;
/// brochidodromous ones arch up inside it and join the next. Tertiaries cross between neighbouring secondaries.
/// </para>
/// <para>
/// Veinlets fill the rest from auxin sources dart-thrown a birth distance apart over the blade, all at once (the
/// paper's static case). Each step every vein node moves one step towards the sources it serves. Open: a source serves
/// its nearest node and dies when any node is within the kill distance. Closed: a source serves every node in its
/// relative neighbourhood and dies once all of them have arrived, and the veins that met there are joined, so they
/// loop. Veinlet widths follow Murray's law with exponent 2, as in the paper's figures.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class LeafVenation
{
    // Half-widths in blade lengths: the midrib's at the blade's base, then the secondaries', tertiaries' and veinlets'
    // as about 1 : 0.5 : 0.2 : 0.1 of it (docs/research/nature-leaf-generator.md).
    public const double Midrib = 0.0085;
    public const double Secondary = 0.5 * Midrib;
    public const double Tertiary = 0.2 * Midrib;
    public const double Veinlet = 0.1 * Midrib;

    private const double Step = 0.008;

    // How far up the margin a tooth's point sits from where its secondary meets the margin, in blade lengths.
    private const double ToothLead = 0.008;
    private const int MaxVeinlets = 24_000;

    private readonly List<double> _x = [];
    private readonly List<double> _y = [];
    private readonly List<int> _parent = [];
    private readonly List<byte> _order = [];
    private readonly List<double> _radius = [];
    private readonly List<int> _joins = [];
    private readonly List<int> _midrib = [];

    public LeafVenation(in LeafRecipe recipe, LeafOutline outline, Seed seed)
    {
        var pairs = recipe.SecondaryPairs.Min + (int)Math.Floor((recipe.SecondaryPairs.Max - recipe.SecondaryPairs.Min + 1) * seed.At(0).ToUnitDouble());
        pairs = Math.Min(pairs, recipe.SecondaryPairs.Max);

        // The petiole and midrib, from the petiole's base to the tip.
        var count = (int)Math.Ceiling((1 + outline.Petiole) / Step);
        for (var k = 0; k <= count; k++)
        {
            var y = -outline.Petiole + ((1 + outline.Petiole) * k / count);
            var r = y < 0 ? outline.StalkRadius * 0.9 : (Midrib * (1 - (0.8 * y))) + Veinlet;
            _midrib.Add(Add(0, y, k == 0 ? -1 : _x.Count - 1, 1, r));
        }

        var secondaries = new List<int>[2] { [], [] };
        var ends = new List<double>[2] { [], [] };
        for (var side = 0; side < 2; side++)
        {
            var sign = side == 0 ? 1.0 : -1.0;
            var n = Math.Max(0, pairs + (side == 1 && seed.At(1).ToUnitDouble() < 0.25 ? (seed.At(2).ToUnitDouble() < 0.5 ? -1 : 1) : 0));
            n = Math.Clamp(n, recipe.SecondaryPairs.Min, recipe.SecondaryPairs.Max);
            const double first = 0.045;
            var last = 0.66 + (0.1 * recipe.WidestAt);
            var spacing = n > 1 ? (last - first) / (n - 1) : 0;
            for (var i = 0; i < n; i++)
            {
                var jitter = 0.15 * spacing * LeafOutline.Signed(seed.At(10 + (ulong)(side * 32) + (ulong)i));
                var t0 = Math.Clamp(first + (i * spacing) + (side == 1 ? 0.35 * spacing : 0) + jitter, 0.02, 0.9);
                var angle = (recipe.SecondaryAngle * (1 - (0.35 * t0))) + (0.04 * LeafOutline.Signed(seed.At(80 + (ulong)(side * 32) + (ulong)i)));
                var start = _x.Count;
                var end = MarchSecondary(recipe, outline, sign, t0, angle, side == 0);
                if (_x.Count - start < 2)
                {
                    continue;
                }

                secondaries[side].Add(start);
                secondaries[side].Add(_x.Count - 1);
                ends[side].Add(end);
            }
        }

        if (recipe.Secondaries == SecondaryVeins.Brochidodromous)
        {
            Arches(outline, secondaries, ends);
        }

        var (right, left) = (Tips(ends[0], recipe.Secondaries, out var veinedRight), Tips(ends[1], recipe.Secondaries, out var veinedLeft));
        outline.Margin(right, left, (veinedRight, veinedLeft), recipe.LobeDepth, recipe.ToothDepth, recipe.MinorTeeth, recipe.MinorDepth, seed.At(5));

        // Deep sinuses can cut across a secondary's last stretch: keep its points inside the margin as cut.
        for (var i = 0; i < _x.Count; i++)
        {
            if (_order[i] == 2 && _y[i] > 0 && _y[i] < 1)
            {
                var limit = 0.95 * outline.Edge(_y[i], _x[i] >= 0);
                _x[i] = Math.Clamp(_x[i], -limit, limit);
            }
        }

        // A craspedodromous secondary runs on into its tooth's point.
        if (recipe.Secondaries == SecondaryVeins.Craspedodromous)
        {
            for (var side = 0; side < 2; side++)
            {
                var list = secondaries[side];
                for (var i = 0; i + 1 < list.Count; i += 2)
                {
                    var end = list[i + 1];
                    var tip = Math.Min(_y[end] + ToothLead, 0.97);
                    var sign = _x[end] >= 0 ? 1.0 : -1.0;
                    Add(sign * 0.96 * outline.Edge(tip, side == 0), tip, end, 2, _radius[end]);
                }
            }
        }

        if (recipe.Tertiaries > 0)
        {
            Tertiaries(outline, recipe.Tertiaries, secondaries, seed.At(3));
        }

        SecondaryPairs = Math.Max(secondaries[0].Count, secondaries[1].Count) / 2;
        if (SecondaryPairs > 0)
        {
            Veinlets(recipe, outline, seed.At(4));
        }
    }

    /// <summary>Secondary veins on the side with more of them.</summary>
    public int SecondaryPairs { get; }

    public int Count => _x.Count;

    public double X(int i) => _x[i];

    public double Y(int i) => _y[i];

    public int Parent(int i) => _parent[i];

    public byte Order(int i) => _order[i];

    public double Radius(int i) => _radius[i];

    public List<int> Joins => _joins;

    private int Add(double x, double y, int parent, byte order, double radius)
    {
        _x.Add(x);
        _y.Add(y);
        _parent.Add(parent);
        _order.Add(order);
        _radius.Add(radius);
        return _x.Count - 1;
    }

    // The midrib node at or just below blade position y.
    private int MidribAt(double y)
    {
        var best = _midrib[0];
        foreach (var m in _midrib)
        {
            if (_y[m] <= y)
            {
                best = m;
            }
        }

        return best;
    }

    // Marches a secondary from the midrib at t0, turning towards the tip as it nears the margin; returns where it ends.
    private double MarchSecondary(in LeafRecipe recipe, LeafOutline outline, double sign, double t0, double angle, bool right)
    {
        var parent = MidribAt(t0);
        var (x, y) = (0.0, t0);
        var turn = angle;
        var reach = recipe.Secondaries == SecondaryVeins.Craspedodromous ? 0.9 : 0.8;
        for (var step = 0; step < 400; step++)
        {
            var width = outline.Smooth(y, right);
            var q = width > 0 ? Math.Abs(x) / width : 1;
            if (q >= reach || y >= 0.985)
            {
                break;
            }

            turn = Math.Max(0.05, turn - (recipe.SecondaryArch * Step * 6 * q * q));
            x += sign * Step * DetMath.Sin(turn);
            y += Step * DetMath.Cos(turn);
            var width2 = outline.Smooth(y, right);
            var q2 = width2 > 0 ? Math.Min(1, Math.Abs(x) / width2) : 1;
            if (q2 >= reach)
            {
                x = sign * reach * width2;
            }

            parent = Add(x, y, parent, 2, (Secondary * (1 - (0.55 * q2))) + Veinlet);
        }

        return y;
    }

    // Brochidodromous loops: each secondary's end climbs just inside the margin and joins the next one's end.
    private void Arches(LeafOutline outline, List<int>[] secondaries, List<double>[] ends)
    {
        for (var side = 0; side < 2; side++)
        {
            var list = secondaries[side];
            for (var i = 0; i + 1 < list.Count; i += 2)
            {
                var end = list[i + 1];
                var target = i + 3 < list.Count ? _y[list[i + 3]] : 0.95;
                var parent = end;
                var sign = _x[end] >= 0 ? 1.0 : -1.0;
                var y = _y[end];
                while (y + Step < target)
                {
                    y += Step;
                    var x = sign * 0.84 * outline.Smooth(y, side == 0);
                    parent = Add(x, y, parent, 2, _radius[end]);
                }

                if (i + 3 < list.Count)
                {
                    _joins.Add(parent);
                    _joins.Add(list[i + 3]);
                }
            }

            ends[side].Clear();
        }
    }

    // Tooth tips: each craspedodromous secondary's end, then smaller teeth on to the tip at the last spacing; `veined`
    // counts the first kind.
    private static double[] Tips(List<double> ends, SecondaryVeins kind, out int veined)
    {
        var tips = new List<double>();
        if (kind == SecondaryVeins.Craspedodromous)
        {
            // A tooth leans towards the leaf's tip, so its point sits a little above where its vein meets the margin.
            ends.Sort();
            foreach (var end in ends)
            {
                tips.Add(Math.Min(end + ToothLead, 0.97));
            }
        }

        veined = tips.Count;

        if (tips.Count < 2)
        {
            return [.. tips];
        }

        var spacing = tips[^1] - tips[^2];
        var t = tips[^1];
        while (spacing > 0.01)
        {
            spacing *= 0.85;
            t += spacing;
            if (t > 0.9)
            {
                break;
            }

            tips.Add(t);
        }

        return [.. tips];
    }

    // Percurrent tertiaries: cross-veins between neighbouring secondaries of a side, a little wavy, joined at both ends.
    private void Tertiaries(LeafOutline outline, int count, List<int>[] secondaries, Seed seed)
    {
        for (var side = 0; side < 2; side++)
        {
            var list = secondaries[side];
            for (var i = 0; i + 3 < list.Count; i += 2)
            {
                var (a0, a1, b0, b1) = (list[i], list[i + 1], list[i + 2], list[i + 3]);
                for (var j = 0; j < count; j++)
                {
                    var key = seed.At((ulong)((side * 4096) + (i * 64) + j));
                    var f = Math.Clamp((j + 0.5 + (0.3 * LeafOutline.Signed(key.At(0)))) / count, 0.06, 0.94);
                    var from = a0 + (int)Math.Round(f * (a1 - a0));
                    // Rungs cross at about right angles to the secondaries: to the next one's nearest point, a little off.
                    var to = b0;
                    var best = double.MaxValue;
                    for (var c = b0; c <= b1; c++)
                    {
                        var d = Square(_x[c] - _x[from], _y[c] - _y[from]);
                        if (d < best)
                        {
                            (to, best) = (c, d);
                        }
                    }

                    to = Math.Clamp(to + (int)Math.Round(0.06 * (b1 - b0) * LeafOutline.Signed(key.At(1))), b0, b1);
                    var (fx, fy, tx, ty) = (_x[from], _y[from], _x[to], _y[to]);
                    var length = Math.Sqrt(((tx - fx) * (tx - fx)) + ((ty - fy) * (ty - fy)));
                    var steps = (int)Math.Ceiling(length / (0.6 * Step));
                    if (steps < 2)
                    {
                        continue;
                    }

                    var wave = 0.12 * length * LeafOutline.Signed(key.At(2));
                    var (nx, ny) = (-(ty - fy) / length, (tx - fx) / length);

                    // Near the margin a cross-vein may cut through a sinus: such a one is left out.
                    var inside = true;
                    for (var s = 1; s < steps && inside; s++)
                    {
                        var u = (double)s / steps;
                        var bow = wave * 4 * u * (1 - u);
                        var (x, y) = (fx + ((tx - fx) * u) + (nx * bow), fy + ((ty - fy) * u) + (ny * bow));
                        inside = y > 0 && y < 1 && Math.Abs(x) < 0.95 * outline.Edge(y, x >= 0);
                    }

                    if (!inside)
                    {
                        continue;
                    }

                    var parent = from;
                    for (var s = 1; s < steps; s++)
                    {
                        var u = (double)s / steps;
                        var bow = wave * 4 * u * (1 - u);
                        parent = Add(fx + ((tx - fx) * u) + (nx * bow), fy + ((ty - fy) * u) + (ny * bow), parent, 3, Tertiary);
                    }

                    _joins.Add(parent);
                    _joins.Add(to);
                }
            }
        }
    }

    // Runions et al.'s space colonisation for the veinlets, with static sources.
    private void Veinlets(in LeafRecipe recipe, LeafOutline outline, Seed seed)
    {
        var birth = recipe.VeinletSpacing;
        var step = birth / 5;
        var kill = 1.2 * step;
        var influence = 3 * birth;
        var closed = recipe.Veinlets == Venation.Closed;

        // The grid covers the blade's bounds in cells of the influence radius.
        var left = -1.2 * outline.HalfWidth * outline.LeftScale;
        var bottom = -0.05;
        var columns = (int)Math.Ceiling(2.4 * outline.HalfWidth * Math.Max(outline.LeftScale, outline.RightScale) / influence) + 1;
        var rows = (int)Math.Ceiling(1.1 / influence) + 1;
        var grid = new NodeGrid(left, bottom, influence, columns, rows);
        for (var i = 0; i < _x.Count; i++)
        {
            grid.Add(i, _x[i], _y[i]);
        }

        // Darts: a source is a birth distance from every other and 0.6 of it from every vein node.
        var sources = new List<(double X, double Y)>();
        var sourceGrid = new NodeGrid(left, bottom, birth, (int)Math.Ceiling(columns * influence / birth) + 1, (int)Math.Ceiling(rows * influence / birth) + 1);
        var area = 0.0;
        for (var k = 0; k < 64; k++)
        {
            var t = (k + 0.5) / 64;
            area += (outline.Edge(t, true) + outline.Edge(t, false)) / 64;
        }

        var darts = (int)Math.Min(40_000, 30 * area / (birth * birth));
        for (var d = 0; d < darts; d++)
        {
            var key = seed.At((ulong)d);
            var y = key.At(0).ToUnitDouble();
            var right = key.At(1).ToUnitDouble() < 0.5;
            var x = (right ? 1 : -1) * key.At(2).ToUnitDouble() * outline.Edge(y, right) * 0.97;
            if (outline.Edge(y, right) - Math.Abs(x) < 0.3 * birth
                || sourceGrid.Nearest(sources, x, y, birth) >= 0
                || grid.NearestNode(_x, _y, x, y, 0.6 * birth) >= 0)
            {
                continue;
            }

            sourceGrid.Add(sources.Count, x, y);
            sources.Add((x, y));
        }

        var alive = new bool[sources.Count];
        Array.Fill(alive, true);
        var firstVeinlet = _x.Count;
        var pullX = new List<double>();
        var pullY = new List<double>();
        var pulls = new List<int>();
        var near = new List<int>();
        var neighbours = new List<int>();
        var (living, stalled) = (sources.Count, 0);
        for (var iteration = 0; iteration < 400 && _x.Count - firstVeinlet < MaxVeinlets && stalled < 12; iteration++)
        {
            for (var i = pullX.Count; i < _x.Count; i++)
            {
                pullX.Add(0);
                pullY.Add(0);
                pulls.Add(0);
            }

            var any = false;
            for (var s = 0; s < sources.Count; s++)
            {
                if (!alive[s])
                {
                    continue;
                }

                var (sx, sy) = sources[s];
                if (closed)
                {
                    RelativeNeighbours(grid, sx, sy, influence, near, neighbours);
                }
                else
                {
                    neighbours.Clear();
                    var nearest = grid.NearestNode(_x, _y, sx, sy, influence);
                    if (nearest >= 0)
                    {
                        neighbours.Add(nearest);
                    }
                }

                foreach (var v in neighbours)
                {
                    var (dx, dy) = (sx - _x[v], sy - _y[v]);
                    var length = Math.Sqrt((dx * dx) + (dy * dy));
                    if (length <= kill)
                    {
                        continue;
                    }

                    pullX[v] += dx / length;
                    pullY[v] += dy / length;
                    pulls[v]++;
                    any = true;
                }
            }

            if (!any)
            {
                break;
            }

            var before = _x.Count;
            for (var v = 0; v < before; v++)
            {
                if (pulls[v] == 0)
                {
                    continue;
                }

                var (px, py) = (pullX[v], pullY[v]);
                pullX[v] = 0;
                pullY[v] = 0;
                // Sources on opposite sides cancel: a node between them would zigzag without reaching either.
                var length = Math.Sqrt((px * px) + (py * py));
                if (length < 0.3 * pulls[v] && pulls[v] > 1)
                {
                    pulls[v] = 0;
                    continue;
                }

                pulls[v] = 0;

                var (x, y) = (_x[v] + (step * px / length), _y[v] + (step * py / length));
                if (y <= 0 || y >= 1 || Math.Abs(x) > outline.Edge(y, x >= 0))
                {
                    continue;
                }

                var added = Add(x, y, v, 4, Veinlet);
                grid.Add(added, x, y);
            }

            if (_x.Count == before)
            {
                break;
            }

            // Sources die once reached: open, by any node; closed, by all their relative neighbours, which then join.
            for (var s = 0; s < sources.Count; s++)
            {
                if (!alive[s])
                {
                    continue;
                }

                var (sx, sy) = sources[s];
                // Until a node is within the kill distance, no source is reached: the nearest node is a neighbour.
                var reached = grid.NearestNode(_x, _y, sx, sy, kill) >= 0;
                if (!closed || !reached)
                {
                    alive[s] = !reached;
                    continue;
                }

                RelativeNeighbours(grid, sx, sy, influence, near, neighbours);
                var arrived = true;
                foreach (var v in neighbours)
                {
                    var (dx, dy) = (sx - _x[v], sy - _y[v]);
                    arrived &= (dx * dx) + (dy * dy) <= kill * kill;
                }

                if (neighbours.Count == 0 || !arrived)
                {
                    continue;
                }

                alive[s] = false;
                for (var k = 1; k < neighbours.Count; k++)
                {
                    if (!Related(neighbours[0], neighbours[k]))
                    {
                        _joins.Add(neighbours[0]);
                        _joins.Add(neighbours[k]);
                    }
                }
            }

            // Stop once no source has died for a dozen steps: the rest are out of reach.
            var now = 0;
            foreach (var a in alive)
            {
                now += a ? 1 : 0;
            }

            (living, stalled) = now < living ? (now, 0) : (living, stalled + 1);
        }

        // Murray's law, exponent 2: a tip is the thinnest, a node with children as wide as their squares' sum allows,
        // so an unbranched run keeps its width and widens only where veins join.
        var sum = new double[_x.Count];
        for (var i = _x.Count - 1; i >= firstVeinlet; i--)
        {
            var r = sum[i] > 0 ? Math.Min(Tertiary, Math.Sqrt(sum[i])) : Veinlet;
            _radius[i] = r;
            var p = _parent[i];
            if (p >= firstVeinlet)
            {
                sum[p] += r * r;
            }
        }
    }

    // The vein nodes in a source's relative neighbourhood: no other node is nearer to both the source and that node.
    private void RelativeNeighbours(NodeGrid grid, double sx, double sy, double radius, List<int> near, List<int> result)
    {
        near.Clear();
        result.Clear();
        var nearest = grid.NearestNode(_x, _y, sx, sy, radius);
        if (nearest < 0)
        {
            return;
        }

        // Neighbours from other veins lie within about twice the nearest node's distance; nodes beyond are ignored.
        var reach = Math.Min(radius, 2 * Math.Sqrt(Square(_x[nearest] - sx, _y[nearest] - sy)));
        grid.Within(_x, _y, sx, sy, reach, near);
        foreach (var v in near)
        {
            var dv = Square(_x[v] - sx, _y[v] - sy);
            var blocked = false;
            foreach (var u in near)
            {
                if (u != v && Square(_x[u] - sx, _y[u] - sy) < dv && Square(_x[u] - _x[v], _y[u] - _y[v]) < dv)
                {
                    blocked = true;
                    break;
                }
            }

            if (!blocked)
            {
                result.Add(v);
            }
        }
    }

    // Whether two nodes are within a few steps of each other along the tree, so joining them would not close a loop.
    private bool Related(int a, int b)
    {
        for (var (i, p) = (0, a); i < 12 && p >= 0; i++, p = _parent[p])
        {
            for (var (j, q) = (0, b); j < 12 && q >= 0; j++, q = _parent[q])
            {
                if (p == q)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static double Square(double x, double y) => (x * x) + (y * y);

    // A uniform grid of point indices, each cell a linked list.
    private sealed class NodeGrid(double left, double bottom, double cell, int columns, int rows)
    {
        private readonly int[] _head = Filled(columns * rows);
        private readonly List<int> _next = [];
        private readonly List<int> _item = [];

        public void Add(int item, double x, double y)
        {
            var c = Cell(x, y);
            _item.Add(item);
            _next.Add(_head[c]);
            _head[c] = _item.Count - 1;
        }

        // The nearest node within radius, or −1; the radius is at most a cell.
        public int NearestNode(List<double> xs, List<double> ys, double x, double y, double radius)
        {
            var best = -1;
            var bestD = radius * radius;
            var (cx, cy) = (Column(x), Row(y));
            for (var r = Math.Max(0, cy - 1); r <= Math.Min(rows - 1, cy + 1); r++)
            {
                for (var c = Math.Max(0, cx - 1); c <= Math.Min(columns - 1, cx + 1); c++)
                {
                    for (var e = _head[(r * columns) + c]; e >= 0; e = _next[e])
                    {
                        var i = _item[e];
                        var d = Square(xs[i] - x, ys[i] - y);
                        if (d < bestD || (d == bestD && best >= 0 && i < best))
                        {
                            (best, bestD) = (i, d);
                        }
                    }
                }
            }

            return best;
        }

        public int Nearest(List<(double X, double Y)> points, double x, double y, double radius)
        {
            var (cx, cy) = (Column(x), Row(y));
            for (var r = Math.Max(0, cy - 1); r <= Math.Min(rows - 1, cy + 1); r++)
            {
                for (var c = Math.Max(0, cx - 1); c <= Math.Min(columns - 1, cx + 1); c++)
                {
                    for (var e = _head[(r * columns) + c]; e >= 0; e = _next[e])
                    {
                        var p = points[_item[e]];
                        if (Square(p.X - x, p.Y - y) < radius * radius)
                        {
                            return _item[e];
                        }
                    }
                }
            }

            return -1;
        }

        public void Within(List<double> xs, List<double> ys, double x, double y, double radius, List<int> result)
        {
            var (cx, cy) = (Column(x), Row(y));
            for (var r = Math.Max(0, cy - 1); r <= Math.Min(rows - 1, cy + 1); r++)
            {
                for (var c = Math.Max(0, cx - 1); c <= Math.Min(columns - 1, cx + 1); c++)
                {
                    for (var e = _head[(r * columns) + c]; e >= 0; e = _next[e])
                    {
                        var i = _item[e];
                        if (Square(xs[i] - x, ys[i] - y) <= radius * radius)
                        {
                            result.Add(i);
                        }
                    }
                }
            }
        }

        private int Cell(double x, double y) => (Row(y) * columns) + Column(x);

        private int Column(double x) => Math.Clamp((int)Math.Floor((x - left) / cell), 0, columns - 1);

        private int Row(double y) => Math.Clamp((int)Math.Floor((y - bottom) / cell), 0, rows - 1);

        private static int[] Filled(int length)
        {
            var array = new int[length];
            Array.Fill(array, -1);
            return array;
        }
    }
}
