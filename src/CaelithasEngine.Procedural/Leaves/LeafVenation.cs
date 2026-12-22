using System.Runtime.InteropServices;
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
[VisualOutput]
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
        var grid = new PointGrid(left, bottom, influence, columns, rows);

        // The nodes so far again, in cells a hair over the darts' distance from them, so its nine cells hold every one.
        var clearance = 0.6 * birth;
        var cell = 1.000001 * clearance;
        var clear = new PointGrid(left, bottom, cell, (int)Math.Ceiling(columns * influence / cell) + 1, (int)Math.Ceiling(rows * influence / cell) + 1);
        for (var i = 0; i < _x.Count; i++)
        {
            grid.Add(_x[i], _y[i]);
            clear.Add(_x[i], _y[i]);
        }

        // Darts: a source is a birth distance from every other and 0.6 of it from every vein node.
        var sources = new PointGrid(left, bottom, birth, (int)Math.Ceiling(columns * influence / birth) + 1, (int)Math.Ceiling(rows * influence / birth) + 1);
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
            var edge = outline.Edge(y, right);
            var x = (right ? 1 : -1) * key.At(2).ToUnitDouble() * edge * 0.97;
            if (edge - Math.Abs(x) < 0.3 * birth || sources.Any(x, y, birth) || clear.Any(x, y, clearance))
            {
                continue;
            }

            sources.Add(x, y);
        }

        // What each source has seen of the veins. Nodes are only ever added, so each step reads just the new ones.
        var count = sources.Count;
        var alive = new bool[count];
        Array.Fill(alive, true);
        var nearest = new int[count];
        Array.Fill(nearest, -1);
        var nearestD = new double[count];
        Array.Fill(nearestD, influence * influence);
        var hoods = closed ? new Neighbourhood[count] : [];
        for (var s = 0; s < hoods.Length; s++)
        {
            hoods[s] = new Neighbourhood();
        }

        var (fresh, merged) = (new List<Near>(), new List<Near>());
        See(0);
        var firstVeinlet = _x.Count;
        var pulls = new List<Pull>();
        var (living, stalled) = (count, 0);
        for (var iteration = 0; iteration < 400 && _x.Count - firstVeinlet < MaxVeinlets && stalled < 12; iteration++)
        {
            CollectionsMarshal.SetCount(pulls, _x.Count);
            var pull = CollectionsMarshal.AsSpan(pulls);
            pull.Clear();
            var any = false;
            for (var s = 0; s < count; s++)
            {
                if (!alive[s] || nearest[s] < 0)
                {
                    continue;
                }

                var (sx, sy) = sources[s];
                foreach (var v in closed ? hoods[s].Neighbours : new ReadOnlySpan<int>(in nearest[s]))
                {
                    var (dx, dy) = (sx - _x[v], sy - _y[v]);
                    var length = Math.Sqrt((dx * dx) + (dy * dy));
                    if (length <= kill)
                    {
                        continue;
                    }

                    ref var p = ref pull[v];
                    p.X += dx / length;
                    p.Y += dy / length;
                    p.Count++;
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
                var (px, py, n) = pull[v];
                if (n == 0)
                {
                    continue;
                }

                // Sources on opposite sides cancel: a node between them would zigzag without reaching either.
                var length = Math.Sqrt((px * px) + (py * py));
                if (length < 0.3 * n && n > 1)
                {
                    continue;
                }

                var (x, y) = (_x[v] + (step * px / length), _y[v] + (step * py / length));
                if (y <= 0 || y >= 1 || Math.Abs(x) > outline.Edge(y, x >= 0))
                {
                    continue;
                }

                Add(x, y, v, 4, Veinlet);
                grid.Add(x, y);
            }

            if (_x.Count == before)
            {
                break;
            }

            // Sources die once reached: open, by any node; closed, by all their relative neighbours, which then join.
            See(before);
            for (var s = 0; s < count; s++)
            {
                // Until a node is within the kill distance, no source is reached: the nearest node is a neighbour.
                if (!alive[s] || nearestD[s] >= kill * kill)
                {
                    continue;
                }

                if (!closed)
                {
                    alive[s] = false;
                    continue;
                }

                var (sx, sy) = sources[s];
                var neighbours = hoods[s].Neighbours;
                var arrived = true;
                foreach (var v in neighbours)
                {
                    var (dx, dy) = (sx - _x[v], sy - _y[v]);
                    arrived &= (dx * dx) + (dy * dy) <= kill * kill;
                }

                if (!arrived)
                {
                    continue;
                }

                alive[s] = false;
                for (var k = 1; k < neighbours.Length; k++)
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

        // Shows every living source the nodes from `first` on.
        void See(int first)
        {
            for (var s = 0; s < count; s++)
            {
                if (!alive[s])
                {
                    continue;
                }

                var (sx, sy) = sources[s];
                if (!closed)
                {
                    grid.Nearest(sx, sy, first, ref nearest[s], ref nearestD[s]);
                    continue;
                }

                var hood = hoods[s];
                fresh.Clear();

                // A node at exactly the influence is not near enough to be the nearest but may be a neighbour later, so a
                // source without a nearest node keeps nothing and looks at every node again.
                grid.Within(sx, sy, nearest[s] < 0 ? 0 : first, hood.ReachSquared(influence), fresh);
                if (fresh.Count > 0)
                {
                    hood.Merge(fresh, merged, influence, ref nearest[s], ref nearestD[s]);
                }
            }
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

    // The sources' pull on a node, and how many of them pull.
    private record struct Pull(double X, double Y, int Count);

    // A node near a source: the grid's cell that holds it, its squared distance from the source, and where it is.
    private readonly record struct Near(int Node, int Slot, double Distance, double X, double Y);

    // One source's relative neighbourhood in a closed venation: the nodes that no other node is nearer to both the source
    // and that node than. Neighbours from other veins lie within about twice the nearest node's distance; nodes beyond
    // are ignored. That reach only shrinks as veins grow, so the nodes within it are the last ones still inside it and
    // the new ones. They stay in the grid's order, cell by cell and newest first, which orders the joins.
    private sealed class Neighbourhood
    {
        private Near[] _near = [];
        private int[] _neighbours = [];
        private int _count;
        private int _neighbourCount;
        private double _reach = double.MaxValue;

        public ReadOnlySpan<int> Neighbours => _neighbours.AsSpan(0, _neighbourCount);

        public double ReachSquared(double influence)
        {
            var reach = Math.Min(influence, _reach);
            return reach * reach;
        }

        // Takes in new nodes within the reach, in the grid's order, and works the neighbours out again; `merged` is scratch.
        public void Merge(List<Near> fresh, List<Near> merged, double influence, ref int nearest, ref double nearestD)
        {
            foreach (var n in fresh)
            {
                if (n.Distance < nearestD || (n.Distance == nearestD && nearest >= 0 && n.Node < nearest))
                {
                    (nearest, nearestD) = (n.Node, n.Distance);
                }
            }

            if (nearest < 0)
            {
                return;
            }

            _reach = Math.Min(influence, 2 * Math.Sqrt(nearestD));
            var limit = _reach * _reach;
            merged.Clear();
            var (i, j) = (0, 0);
            while (i < fresh.Count || j < _count)
            {
                var next = j == _count || (i < fresh.Count && fresh[i].Slot <= _near[j].Slot) ? fresh[i++] : _near[j++];
                if (next.Distance <= limit)
                {
                    merged.Add(next);
                }
            }

            _count = merged.Count;
            if (_near.Length < _count)
            {
                _near = new Near[_count + (_count / 2)];
            }

            var near = _near.AsSpan(0, _count);
            CollectionsMarshal.AsSpan(merged).CopyTo(near);
            _neighbourCount = 0;
            var (nx, ny) = (0.0, 0.0);
            foreach (ref readonly var u in near)
            {
                if (u.Node == nearest)
                {
                    (nx, ny) = (u.X, u.Y);
                    break;
                }
            }

            foreach (ref readonly var v in near)
            {
                // The nearest node blocks most of the others, so it is asked first. A node never blocks itself: it is no
                // nearer to the source than itself.
                var blocked = nearestD < v.Distance && Square(nx - v.X, ny - v.Y) < v.Distance;
                for (var k = 0; k < near.Length && !blocked; k++)
                {
                    ref readonly var u = ref near[k];
                    blocked = u.Distance < v.Distance && Square(u.X - v.X, u.Y - v.Y) < v.Distance;
                }

                if (!blocked)
                {
                    if (_neighbourCount == _neighbours.Length)
                    {
                        Array.Resize(ref _neighbours, Math.Max(4, 2 * _neighbourCount));
                    }

                    _neighbours[_neighbourCount++] = v.Node;
                }
            }
        }
    }

    // Points numbered as they are added, in a uniform grid whose cells are linked lists, newest first. A search reads the
    // nine cells around a position, so its radius is at most a cell.
    private sealed class PointGrid(double left, double bottom, double cell, int columns, int rows)
    {
        private readonly int[] _head = Filled(columns * rows);
        private readonly List<(double X, double Y, int Next)> _points = [];

        public int Count => _points.Count;

        public (double X, double Y) this[int i]
        {
            get
            {
                var p = _points[i];
                return (p.X, p.Y);
            }
        }

        public void Add(double x, double y)
        {
            ref var head = ref _head[(Row(y) * columns) + Column(x)];
            _points.Add((x, y, head));
            head = _points.Count - 1;
        }

        // Whether any point lies within radius. Its own cell answers yes most often, so it is asked first.
        public bool Any(double x, double y, double radius)
        {
            var (cx, cy) = (Column(x), Row(y));
            if (AnyIn(cx, cy, x, y, radius))
            {
                return true;
            }

            for (var r = Math.Max(0, cy - 1); r <= Math.Min(rows - 1, cy + 1); r++)
            {
                for (var c = Math.Max(0, cx - 1); c <= Math.Min(columns - 1, cx + 1); c++)
                {
                    if ((r != cy || c != cx) && AnyIn(c, r, x, y, radius))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // Moves best to the nearest of the points from `first` on, if one is nearer; of equals, the first added.
        public void Nearest(double x, double y, int first, ref int best, ref double bestD)
        {
            var points = CollectionsMarshal.AsSpan(_points);
            var (c0, c1, r0, r1) = Around(x, y, bestD);
            for (var r = r0; r <= r1; r++)
            {
                for (var c = c0; c <= c1; c++)
                {
                    for (var e = _head[(r * columns) + c]; e >= first; e = points[e].Next)
                    {
                        var d = Square(points[e].X - x, points[e].Y - y);
                        if (d < bestD || (d == bestD && best >= 0 && e < best))
                        {
                            (best, bestD) = (e, d);
                        }
                    }
                }
            }
        }

        // The points from `first` on whose squared distance is at most `limit`, cell by cell, newest first.
        public void Within(double x, double y, int first, double limit, List<Near> result)
        {
            var points = CollectionsMarshal.AsSpan(_points);
            var (c0, c1, r0, r1) = Around(x, y, limit);
            for (var r = r0; r <= r1; r++)
            {
                for (var c = c0; c <= c1; c++)
                {
                    for (var e = _head[(r * columns) + c]; e >= first; e = points[e].Next)
                    {
                        var d = Square(points[e].X - x, points[e].Y - y);
                        if (d <= limit)
                        {
                            result.Add(new Near(e, (r * columns) + c, d, points[e].X, points[e].Y));
                        }
                    }
                }
            }
        }

        // The cells, of the nine around a position, that a squared distance reaches, with a little for rounding.
        private (int Left, int Right, int Bottom, int Top) Around(double x, double y, double squared)
        {
            var reach = 1.000001 * Math.Sqrt(squared);
            var (cx, cy) = (Column(x), Row(y));
            return (Math.Max(cx - 1, Column(x - reach)), Math.Min(cx + 1, Column(x + reach)), Math.Max(cy - 1, Row(y - reach)), Math.Min(cy + 1, Row(y + reach)));
        }

        private bool AnyIn(int column, int row, double x, double y, double radius)
        {
            var points = CollectionsMarshal.AsSpan(_points);
            for (var e = _head[(row * columns) + column]; e >= 0; e = points[e].Next)
            {
                if (Square(points[e].X - x, points[e].Y - y) < radius * radius)
                {
                    return true;
                }
            }

            return false;
        }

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
