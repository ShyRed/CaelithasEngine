using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How the samples of a far Node lie to its rivers (<see cref="LiquidSample.Across"/>), for a grid too coarse for a place to find them by itself.</summary>
/// <remarks>
/// <para>
/// A place asked by itself knows a river as far as its banks reach (<see cref="ValleyShape.BankOf"/>). On a coarser grid most places beside a river would know
/// of none, and a triangle shows a river only if all its corners do. So here each river is laid once for the whole Node, as straight as its grid can show it,
/// and told to every sample near it.
/// </para>
/// <para>
/// <b>Which rivers</b> follows from the water they carry and not from their banks, so none comes and goes along its way: from a share of the grid on that shows
/// nowhere, and softly from there to twice as much. Half as wide ones are known but not drawn, so that they fade in on the next finer grid.
/// </para>
/// <para>What a sample says follows from its place, the level and the rivers alone: Nodes beside each other agree on their edge to the bit.</para>
/// </remarks>
[VisualOutput]
internal sealed class RiverLines
{
    // Metres between points, on a body of Earth's cells, from which on a brook's banks no longer reach all corners of a triangle it runs through.
    private const double From = 60;

    /// <summary>What is usual for how narrow a river may be to be drawn, as a share of the distance between a Node's points.</summary>
    /// <remarks>Rivers from twice as wide on are drawn as wide as they are, and from half as wide on they are known, so that they fade in on the next finer
    /// grid.</remarks>
    public const double UsualLeast = 1.0 / 24;

    // In steps of the grid: how far from its edge a river is told of, over which way around its turning point it is of both kinds, how far it goes on along the
    // one it joins, and how long its straight pieces are, along its bends and along its course.
    private const double Reach = 2.2;
    private const double Both = 2;
    private const double GoesOn = 2.5;
    private const double AlongBends = 1.0 / 3;
    private const double AlongCourse = 1.0 / 1.5;

    // How near a wider river is for a sample to go by it and not by the nearest: as far as samples of one triangle may lie apart.
    private const double Keeps = 1.4143;

    // Samples of one triangle that go by two rivers, one on either side, show a line between them where they lie nearer to those together than so many times
    // their distance: it is no steeper than a river's own then (SteepestAcross in water.slang), with some room as grids are uneven.
    private const double Steep = 1.7;

    // A side arm shows from half a step of its river's width on.
    private const double Arms = 0.5;

    // By how much closer together than at its corners and in its middle a Node's samples may lie, and those just past its edge. And how far a place may lie to the
    // side of a face to be on its grid.
    private const double Closer = 1.1;
    private const double Aside = 0.15;

    // So many metres from where a river turns into a side river: farther than any grid reaches.
    private const double Nowhere = 1e12;

    // Metres by which a level lies under the ground that no water is to show on, and where it is there only to be drawn by lines.
    private const double UnderGround = 0.2, FarUnder = 1_000;

    private const int Kinds = 2;

    // Where the numbers of small rivers and of side arms begin: a body has far fewer large rivers, and a region fewer small ones.
    private const int SmallFrom = 1 << 28, ArmsFrom = 1 << 29;

    [ThreadStatic]
    private static Desk? _desk;

    private readonly RiverCells _large;
    private readonly BodyGrid _grid;
    private readonly double _radius;
    private readonly double _from;

    // How wide the widest of its large rivers is: a grid too coarse for that needs to look for none.
    private readonly double _widest;
    private readonly double _least;
    private readonly bool _hasSea;

    /// <param name="field">The body's rivers in its ground.</param>
    /// <param name="large">Its large ones (<see cref="RiverField.Large"/>).</param>
    /// <param name="radius">Its radius, in metres.</param>
    /// <param name="least">How narrow a river may be to be drawn (<see cref="BodyList.LeastFarRiver"/>).</param>
    public RiverLines(RiverField field, RiverCells large, double radius, double least)
    {
        (_large, _grid, _radius, _from, _least, _hasSea) = (large, BodyGrid.Whole(field.FineSize), radius, From * field.Size, least, field.HasSea);
        var rivers = large.Ends.Rivers;
        for (var node = 0; node < rivers.Nodes; node++)
        {
            _widest = Math.Max(_widest, rivers.DischargeOf(node));
        }

        _widest = RiverShape.WidthOf(_widest);
    }

    /// <summary>Whether a grid is so coarse that its samples take their rivers from here.</summary>
    /// <param name="grid">As for <see cref="IHeightField"/>, in radians.</param>
    public bool AreFor(double grid) => grid * _radius > _from;

    /// <summary>How wide a river is drawn by a line, in metres: as wide as it is from twice the limit on, and nothing of it is left at that.</summary>
    /// <param name="width">How wide it is.</param>
    /// <param name="grid">Metres between two samples that are drawn.</param>
    public double Drawn(double width, double grid) => width * ShareOf(width, grid, _least);

    private static double ShareOf(double width, double grid, double least) => Math.Clamp((width / (least * grid)) - 1, 0, 1);

    /// <summary>Lays a Node's rivers. Good until the same thread lays another's.</summary>
    /// <param name="node">The Node.</param>
    /// <param name="step">As <see cref="SurfaceChunk.GridStep"/>.</param>
    /// <param name="small">The small rivers of the region it lies in; null for none.</param>
    /// <param name="showsSmall">Whether those are drawn. If not they are known, so that they fade in on the next finer grid.</param>
    [HotPath]
    public Desk Lay(NodeId node, int step, RiverCells? small, bool showsSmall)
    {
        var desk = _desk ?? Open();
        var spacing = DetailView.Spacing(_radius, node.Level);
        desk.Begin(node, _radius, spacing, step * spacing, _least, _hasSea);
        if (_widest >= 0.5 * _least * desk.Grid)
        {
            Take(desk, _large, isShown: true);
        }

        if (small is not null)
        {
            Take(desk, small, showsSmall);
        }

        desk.DropStrays();

        return desk;
    }

    // Once for each thread.
    private static Desk Open() => _desk = new Desk();

    // The reaches that can come near the Node, river by river.
    private void Take(Desk desk, RiverCells cells, bool isShown)
    {
        desk.IsShown = isShown;
        var (ends, size, node) = (cells.Ends, _grid.Size, desk.Node);
        var around = RiverStretches.Look + (int)Math.Ceiling((Reach + GoesOn) * desk.Grid * size / (Math.PI / 2 * _radius));
        var side = size / (double)(1L << node.Level);
        var (left, low) = ((int)(node.X * side) - around, (int)(node.Y * side) - around);
        var (right, high) = ((int)((node.X + 1) * side) + around, (int)((node.Y + 1) * side) + around);
        desk.Found.Clear();
        for (var row = low; row <= high; row++)
        {
            for (var column = left; column <= right; column++)
            {
                if (BodyGrid.Number(node.Face, column, row, size) is >= 0 and var cell)
                {
                    cells.AddTo(desk.Found, cell);
                }
            }
        }

        desk.Found.Sort();
        var (rivers, last) = (ends.Rivers, -1);
        foreach (var from in desk.Found)
        {
            if (!ends.HasWater(from) || RiverShape.WidthOf(rivers.MostOf(from)) < 0.5 * _least * desk.Grid)
            {
                continue;
            }

            if (rivers.RiverOf(from) != last)
            {
                desk.EndRiver();
                last = rivers.RiverOf(from);
                desk.River = NumberOf(cells, last);
            }

            var reach = ends.Reach(from);
            if (!desk.IsNear(reach))
            {
                continue;
            }

            var along = AlongAt(rivers, ends, from, desk.Grid, out var length);
            LayReach(desk, reach, along, length, rivers.AboveOf(from) is var above && (above < 0 || !ends.HasWater(above)));
            if (reach.IsLast)
            {
                GoOn(desk, ends, from, reach, along);
                desk.End();
            }
        }

        desk.EndRiver();
        foreach (var from in desk.Found)
        {
            for (var arm = rivers.ArmsOf(from) - 1; arm >= 0; arm--)
            {
                desk.River = ArmsFrom + rivers.NumberOf(from, arm);
                LayArm(desk, ends, from, arm);
                desk.EndRiver();
            }
        }
    }

    // What tells a river from the others near it. One that goes on as a large river is that one: where the one ends and the other begins, no samples are to be
    // dropped between them.
    private int NumberOf(RiverCells cells, int river)
    {
        var rivers = cells.Ends.Rivers;
        var last = rivers.LastOf(river);
        return rivers.GoesOn(last) && rivers.TryGetJoint(rivers.DownOf(last), out var joint) ? _large.Ends.Rivers.RiverOf(joint.Node)
            : ReferenceEquals(cells, _large) ? river : SmallFrom + river;
    }

    // How many metres past the place where its river turns into a side river a node's reach begins, below 0 for before it; nowhere near for one that doesn't. By
    // straight ways from cell to cell, so that every Node that has the reach says the same.
    private double AlongAt(RiverNetwork rivers, RiverEnds ends, int node, double grid, out double length)
    {
        length = LengthOf(node);
        var ahead = 0.0;
        for (var at = node; ahead < (Both + 1) * grid; at--)
        {
            if (rivers.Joins(at))
            {
                return -(ahead + (RiverNetwork.TurnsAt(ends.Reach(at).End) * LengthOf(at)));
            }

            if (rivers.DownOf(at) != at - 1 || rivers.DownOf(at - 1) < 0)
            {
                break;
            }

            ahead += LengthOf(at);
        }

        return -Nowhere;

        double LengthOf(int at) => (_grid.Direction(rivers.CellOf(at)) - _grid.Direction(rivers.CellOf(rivers.DownOf(at)))).Length() * _radius;
    }

    private static void LayReach(Desk desk, in RiverReach reach, double along, double length, bool isSpring)
    {
        var steps = desk.Places(reach, out var arms);
        for (var k = 0; k <= steps; k++)
        {
            var t = reach.End * k / steps;
            var width = RiverShape.WidthOf(WaterAt(reach, t, arms)) * desk.Swells[k];
            desk.Go(desk.Laid[k], width, along + (t * length), isFirst: k == 0, isSpring: k == 0 && isSpring);
        }
    }

    // All the water there, but for what arms have that are drawn themselves.
    private static double WaterAt(in RiverReach reach, double t, double arms)
    {
        var water = reach.DischargeAt(t);
        foreach (ref readonly var arm in reach.Arms.Span)
        {
            var taken = arm.TakenAt(t);
            water *= (1 - (taken * arms)) / (1 - taken);
        }

        return water;
    }

    // On along the river it joins, over that one's own line: a line that ended there would end up to a step of the grid before it, and one that went straight on
    // would come out on the other side.
    private void GoOn(Desk desk, RiverEnds ends, int last, in RiverReach reach, double along)
    {
        var rivers = ends.Rivers;
        var (others, node) = (ends, rivers.DownOf(last));
        var (from, water) = (_grid.Direction(rivers.CellOf(last)), rivers.DischargeOf(last));
        if (rivers.TryGetJoint(node, out var joint))
        {
            (others, node) = (_large.Ends, joint.Node);
        }
        else if (node == last - 1)
        {
            // It ends in no other river.
            return;
        }

        var width = RiverShape.WidthOf(reach.DischargeAt(reach.End));
        var on = rivers.Joins(last) ? Nowhere : along;
        if (others.Rivers.ArmsOf(node) > 0 && desk.ArmsOf(others.Reach(node)) > 0 && GoOnAlongArm(desk, others, node, width, on))
        {
            return;
        }

        Follow(desk, others, node, others.Rivers.PlaceOfJoint(node, from, rivers.GoesOn(last) ? double.PositiveInfinity : water), width, on);
    }

    // The same where it ends at a side arm of that river, which is drawn by itself: to the other one it would cross the island.
    private bool GoOnAlongArm(Desk desk, RiverEnds ends, int node, double width, double along)
    {
        var (main, place) = (ends.Reach(node), desk.Last);
        var (least, which, at) = (Nearest(desk, main, place, out _), -1, 0);
        for (var arm = ends.Rivers.ArmsOf(node) - 1; arm >= 0; arm--)
        {
            if (Nearest(desk, ends.Rivers.Arm(node, arm), place, out var step) is var away && away < least)
            {
                (least, which, at) = (away, arm, step);
            }
        }

        if (which < 0)
        {
            return false;
        }

        var steps = desk.Places(ends.Rivers.Arm(node, which), out _);
        for (var k = at; k <= steps; k++)
        {
            desk.Go(desk.Laid[k], width, along, isFirst: false, isSpring: false);
        }

        Follow(desk, ends, node, main.Arms.Span[which].To, width, along);
        return true;
    }

    private static double Nearest(Desk desk, in RiverReach reach, double3 place, out int at)
    {
        var (steps, least) = (desk.Places(reach, out _), double.MaxValue);
        at = 0;
        for (var k = 0; k <= steps; k++)
        {
            (least, at) = (desk.Laid[k] - place).Length() is var away && away < least ? (away, k) : (least, at);
        }

        return least;
    }

    private void Follow(Desk desk, RiverEnds ends, int node, double t, double width, double along)
    {
        for (var left = GoesOn * desk.Grid; left > 0;)
        {
            var rivers = ends.Rivers;
            var down = rivers.DownOf(node);
            if (down < 0)
            {
                // At its mouth, which may lie on one of the body's large rivers.
                if (!rivers.TryGetJoint(node, out var joint) || rivers.AboveOf(node) is not (>= 0 and var last))
                {
                    return;
                }

                (ends, node, t) = (_large.Ends, joint.Node, _large.Ends.Rivers.PlaceOfJoint(joint.Node, _grid.Direction(rivers.CellOf(last)), rivers.GoesOn(last) ? double.PositiveInfinity : rivers.DischargeOf(last)));
                continue;
            }

            if (!ends.HasWater(node))
            {
                return;
            }

            var reach = ends.Reach(node);
            var steps = desk.Places(reach, out _);
            for (var k = (int)(t / reach.End * steps) + 1; k <= steps && left > 0; k++)
            {
                left -= desk.Go(desk.Laid[k], width, along, isFirst: false, isSpring: false);
            }

            (node, t) = (down, down == node - 1 ? 0 : rivers.PlaceOfJoint(down, node));
        }
    }

    private void LayArm(Desk desk, RiverEnds ends, int node, int number)
    {
        var (main, arm) = (ends.Reach(node), ends.Rivers.Arm(node, number));
        var of = main.Arms.Span[number];
        if (desk.ArmsOf(main) <= 0 || !desk.IsNear(main))
        {
            return;
        }

        var steps = desk.Places(main, out var share);

        // From before it leaves the other, as after it comes back.
        var (width, left) = (RiverShape.WidthOf(arm.Most * share), GoesOn * desk.Grid);
        var first = (int)Math.Ceiling(of.From / main.End * steps) - 1;
        var begin = first;
        for (; begin > 0 && left > 0; begin--)
        {
            left -= (desk.Laid[begin] - desk.Laid[begin - 1]).Length() * desk.Radius;
        }

        for (var k = begin; k <= first; k++)
        {
            desk.Go(desk.Laid[k], width, Nowhere, isFirst: k == begin, isSpring: k == begin);
        }

        steps = desk.Places(arm, out _);
        for (var k = 0; k <= steps; k++)
        {
            desk.Go(desk.Laid[k], width * desk.Swells[k], Nowhere, isFirst: first < 0 && k == 0, isSpring: first < 0 && k == 0);
        }

        Follow(desk, ends, node, of.To, width, Nowhere);
        desk.End();
    }

    /// <summary>One thread's room for a Node's lines: some 600 KB.</summary>
    internal sealed class Desk
    {
        private readonly Pick[] _lines = new Pick[Kinds * SurfaceChunk.TileLength];
        private readonly Pick[] _narrow = new Pick[Kinds * SurfaceChunk.TileLength];
        private readonly byte[] _count = new byte[Kinds * SurfaceChunk.TileLength];

        // Of the river in hand the nearest of it to each sample, and which samples have any.
        private readonly Near[] _near = new Near[SurfaceChunk.TileLength];
        private readonly List<int> _touched = [];
        private readonly List<int> _dropped = [];

        // Which of _lines say something.
        private readonly List<int> _told = [];
        private readonly double3[] _directions = new double3[SurfaceChunk.TileLength];
        private readonly bool[] _hasDirection = new bool[SurfaceChunk.TileLength];
        private double3[] _laid = new double3[256];
        private double3[] _course = new double3[256];
        private double[] _at = new double[256];
        private double[] _swells = new double[256];
        private double3 _right;
        private double3 _up;
        private double3 _out;
        private double3 _middle;
        private double _half;
        private double _spacing;
        private double _least;
        private double _closest;
        private bool _hasSea;
        private (double3 Place, double Width, double Along, bool IsSpring) _last;
        private bool _hasLast;
        private (double3 From, double3 To, double Width, double WidthTo, double Along, double AlongTo, bool IsSpring) _piece;
        private bool _hasPiece;

        internal List<int> Found { get; } = new(512);

        internal NodeId Node { get; private set; }

        internal double Radius { get; private set; }

        /// <summary>Metres between two samples that are drawn.</summary>
        internal double Grid { get; private set; }

        /// <summary>Whether the rivers laid from now on are drawn, or only known.</summary>
        internal bool IsShown { get; set; }

        /// <summary>The place gone to last.</summary>
        internal double3 Last => _last.Place;

        /// <summary>The number of the river laid from now on.</summary>
        internal int River { get; set; }

        internal ReadOnlySpan<double3> Laid => _laid;

        /// <summary>At each place of <see cref="Laid"/> how many times as wide as its water asks for the river is by its banks: as far as its bends show.</summary>
        internal ReadOnlySpan<double> Swells => _swells;

        internal void Begin(NodeId node, double radius, double spacing, double grid, double least, bool hasSea)
        {
            (Node, Radius, _spacing, Grid, _least, _hasSea) = (node, radius, spacing, grid, least, hasSea);
            _lines.AsSpan().Clear();
            _narrow.AsSpan().Clear();
            _count.AsSpan().Clear();
            (_hasLast, _hasPiece) = (false, false);

            // The cube's face as a plane, as CubeSphere has it.
            _out = CubeSphere.Direction(node.Face, 0.5, 0.5);
            _right = (CubeSphere.Direction(node.Face, 1, 0.5) * Math.Sqrt(2)) - _out;
            _up = (CubeSphere.Direction(node.Face, 0.5, 1) * Math.Sqrt(2)) - _out;
            _hasDirection.AsSpan().Clear();
            _middle = CubeSphere.LatticeDirection(node, 1, 1, 2);
            (_half, _closest) = (0, double.MaxValue);
            for (var k = 0; k < 9; k++)
            {
                // From the cube's faces onto the ball the way from sample to sample differs by up to 1.67 times, and by hardly anything within a small Node.
                var (i, j) = (Math.Min(k % 3 * (SurfaceChunk.Quads / 2), SurfaceChunk.Quads - 1), Math.Min(k / 3 * (SurfaceChunk.Quads / 2), SurfaceChunk.Quads - 1));
                var place = RockyGround.Direction(node, i, j);
                _closest = Math.Min(_closest, Math.Min((RockyGround.Direction(node, i + 1, j) - place).Length(), (RockyGround.Direction(node, i, j + 1) - place).Length()) * radius / Closer);
            }

            for (var corner = 0; corner < 4; corner++)
            {
                _half = Math.Max(_half, (CubeSphere.LatticeDirection(node, corner & 1, corner >> 1, 1) - _middle).Length() * radius);
            }
        }

        internal bool IsNear(in RiverReach reach)
        {
            var (middle, radius) = reach.Ball;
            return (middle - _middle).Length() * Radius <= radius + _half + ((Reach + GoesOn) * Grid) + RiverShape.WidthOf(reach.Most);
        }

        /// <summary>How far a reach's side arms are drawn by themselves, 0 to 1.</summary>
        internal double ArmsOf(in RiverReach reach) => Math.Clamp((RiverShape.WidthOf(reach.Most) / (Arms * Grid)) - 1, 0, 1);

        /// <summary>Lays a reach into <see cref="Laid"/> for this grid: with its bends as far as that shows them. The same for every Node of a level.</summary>
        /// <param name="reach">The reach.</param>
        /// <param name="arms">How far its side arms are drawn by themselves, 0 to 1.</param>
        /// <returns>How many pieces; one place more.</returns>
        internal int Places(in RiverReach reach, out double arms)
        {
            arms = ArmsOf(reach);
            var length = (reach.WithoutBends(1) - reach.WithoutBends(0)).Length() * Radius;

            // A bend of four steps shows, one of two doesn't.
            var bends = Math.Clamp((length / reach.Bends / (2 * Grid)) - 1, 0, 1);
            var steps = Math.Max(1, (int)Math.Ceiling(reach.End * length / (Grid * (bends > 0 ? AlongBends : AlongCourse))));
            if (_laid.Length <= steps)
            {
                (_laid, _course, _at, _swells) = (new double3[2 * steps], new double3[2 * steps], new double[2 * steps], new double[2 * steps]);
            }

            for (var k = 0; k <= steps; k++)
            {
                _at[k] = reach.End * k / steps;
            }

            var at = _at.AsSpan(0, steps + 1);
            var laid = _laid.AsSpan(0, steps + 1);
            var swells = _swells.AsSpan(0, steps + 1);
            swells.Fill(1);
            if (bends > 0)
            {
                reach.Lay(at, laid);
                reach.Swell(at, swells);
                foreach (ref var swell in swells)
                {
                    swell = 1 + ((swell - 1) * bends);
                }
            }

            if (bends < 1)
            {
                var course = _course.AsSpan(0, steps + 1);
                reach.LayCourse(at, course);
                for (var k = 0; k <= steps; k++)
                {
                    var place = bends > 0 ? course[k] + ((laid[k] - course[k]) * bends) : course[k];
                    laid[k] = place * (1 / place.Length());
                }
            }

            return steps;
        }

        /// <summary>On to the next place of a river.</summary>
        /// <returns>How far that is, in metres.</returns>
        internal double Go(double3 place, double width, double along, bool isFirst, bool isSpring)
        {
            var length = 0.0;
            if (!isFirst && _hasLast)
            {
                length = (place - _last.Place).Length() * Radius;
                if (length > 0)
                {
                    Put(isLast: false);
                    (_piece, _hasPiece) = ((_last.Place, place, _last.Width, width, _last.Along, along, _last.IsSpring), true);
                }
            }

            if (isFirst)
            {
                Put(isLast: false);
            }

            (_last, _hasLast) = ((place, width, along, isSpring), true);
            return length;
        }

        /// <summary>The river ends at the last place.</summary>
        internal void End()
        {
            Put(isLast: true);
            _hasLast = false;
        }

        // Tells the piece in hand to all samples near it.
        private void Put(bool isLast)
        {
            if (!_hasPiece)
            {
                return;
            }

            _hasPiece = false;
            var (from, to, width, widthTo, along, alongTo, isSpring) = _piece;
            if (!TryPlace(from, out var i, out var j) || !TryPlace(to, out var i2, out var j2))
            {
                return;
            }

            var most = (0.5 * Math.Max(width, widthTo)) + (Reach * Grid);
            var around = most / _closest;
            var (left, right) = ((int)Math.Max(-1, Math.Ceiling(Math.Min(i, i2) - around)), (int)Math.Min(SurfaceChunk.Samples, Math.Floor(Math.Max(i, i2) + around)));
            var (low, high) = ((int)Math.Max(-1, Math.Ceiling(Math.Min(j, j2) - around)), (int)Math.Min(SurfaceChunk.Samples, Math.Floor(Math.Max(j, j2) + around)));
            var way = to - from;
            var (square, length) = (double3.Dot(way, way), way.Length());
            for (var row = low; row <= high; row++)
            {
                for (var column = left; column <= right; column++)
                {
                    var index = SurfaceChunk.IndexOf(column, row);
                    if (!_hasDirection[index])
                    {
                        (_directions[index], _hasDirection[index]) = (RockyGround.Direction(Node, column, row), true);
                    }

                    var place = _directions[index];
                    var off = place - from;
                    var at = double3.Dot(off, way) / square;
                    var on = Math.Clamp(at, 0, 1);
                    off -= way * on;
                    var away = off.Length() * Radius;
                    if (away > most)
                    {
                        continue;
                    }

                    // Of two pieces as near, which share the place between them, the one more to the side of it knows on which side that is.
                    var side = double3.Dot(double3.Cross(way, off), place) * (Radius / length);
                    ref var near = ref _near[index];
                    if (near.IsThere && (away > near.Away * (1 + 1e-9) || (away > near.Away * (1 - 1e-9) && Math.Abs(side) <= near.Side)))
                    {
                        continue;
                    }

                    if (!near.IsThere)
                    {
                        _touched.Add(index);
                    }

                    var past = (isSpring ? Math.Max(0, -at) : 0) + (isLast ? Math.Max(0, at - 1) : 0);
                    near = new Near(true, away, Math.Abs(side), side < 0, width + ((widthTo - width) * on), past * length * Radius, along + ((alongTo - along) * on));
                }
            }
        }

        /// <summary>A river is laid: what it is to each sample near it counts among the others there.</summary>
        internal void EndRiver()
        {
            Put(isLast: false);
            _hasLast = false;
            var (most, both) = (Keeps * Grid, Both * Grid);
            foreach (var index in _touched)
            {
                ref var near = ref _near[index];
                var full = near.Width;
                near.IsThere = false;
                if (full < 0.5 * _least * Grid)
                {
                    continue;
                }

                var share = IsShown ? ShareOf(full, Grid, _least) : 0;
                var width = share > 0 ? (full * share) - (2 * near.Past) : -4;
                var pick = new Pick((float)(near.IsRight ? -near.Away : near.Away), (float)(width == 0 ? -4 : width), (float)full, River);
                if (near.Along <= both)
                {
                    Add(index, pick, share > 0, most);
                }

                if (near.Along >= -both)
                {
                    Add(SurfaceChunk.TileLength + index, pick, share > 0, most);
                }
            }

            _touched.Clear();
        }

        /// <summary>Lets samples go by no river where they would show a line between two and their own river's line doesn't reach them.</summary>
        /// <remarks>Not on the Node's edge, where the next one's would have to do the same and each knows only its own side.</remarks>
        internal void DropStrays()
        {
            var step = (int)Math.Round(Grid / _spacing);
            foreach (var at in _told)
            {
                var (i, j) = ((at % SurfaceChunk.TileLength % SurfaceChunk.Stride) - SurfaceChunk.Border, (at % SurfaceChunk.TileLength / SurfaceChunk.Stride) - SurfaceChunk.Border);
                if (i > 0 && j > 0 && i < SurfaceChunk.Quads && j < SurfaceChunk.Quads && i % step == 0 && j % step == 0 && IsStray(at, step))
                {
                    _dropped.Add(at);
                }
            }

            foreach (var at in _dropped)
            {
                _lines[at] = default;
            }

            _dropped.Clear();
            _told.Clear();
        }

        private bool IsStray(int at, int step)
        {
            ref readonly var own = ref _lines[at];
            if (own.Width <= 0)
            {
                return false;
            }

            // The corners of the triangles around it: every square is cut from its lowest corner to the one across.
            ReadOnlySpan<int> around = [step, -step, step * SurfaceChunk.Stride, -step * SurfaceChunk.Stride, step * (SurfaceChunk.Stride + 1), -step * (SurfaceChunk.Stride + 1)];
            var isStray = false;
            for (var k = 0; k < around.Length; k++)
            {
                ref readonly var other = ref _lines[at + around[k]];
                var isAcross = own.Across > 0 != other.Across > 0;
                if (other.River == own.River && !other.IsNone)
                {
                    // Its line runs between the two, or so near that it is as wide.
                    if (isAcross || Math.Min(Math.Abs(own.Across), Math.Abs(other.Across)) < own.Width / 2)
                    {
                        return false;
                    }
                }
                else if (other.Width > 0)
                {
                    isStray |= isAcross && Math.Abs(own.Across) + Math.Abs(other.Across) < Steep * Grid * (k < 4 ? 1 : Math.Sqrt(2));
                }
            }

            return isStray;
        }

        // In any order the same is left.
        private void Add(int at, in Pick pick, bool isDrawn, double most)
        {
            if (_lines[at].IsNone)
            {
                _told.Add(at);
            }

            if (_lines[at].IsNone || pick.IsBefore(_lines[at], most))
            {
                _lines[at] = pick;
            }

            if (isDrawn)
            {
                _narrow[at] = _narrow[at].IsNone || (pick.Full, Math.Abs(pick.Across)).CompareTo((_narrow[at].Full, Math.Abs(_narrow[at].Across))) < 0 ? pick : _narrow[at];
                _count[at] = (byte)Math.Min(2, _count[at] + 1);
            }
        }

        /// <summary>How a sample lies to the rivers, in place of what it knows itself.</summary>
        /// <param name="index">The sample's (<see cref="SurfaceChunk.IndexOf"/>).</param>
        /// <param name="height">The ground there, in metres.</param>
        /// <param name="water">What it knows.</param>
        [HotPath]
        public void Tell(int index, double height, ref RiverWater water)
        {
            ref readonly var through = ref _lines[index];
            ref readonly var joining = ref _lines[SurfaceChunk.TileLength + index];
            if (through.IsNone && joining.IsNone && water.Width == 0)
            {
                // No river here, as most places.
                return;
            }

            // A sample that happens to lie in a river's bed would show it as a pond, where the river itself is a line or too narrow for one. And where no sea says
            // how high water stands, a line needs a level to be drawn at all: one that no ground comes near.
            var level = water.Width > 0 && water.Width < 2 * Grid && water.Level > height ? height - UnderGround
                : water.Level == RiverField.Dry && !_hasSea && (through.Width > 0 || joining.Width > 0) ? height - FarUnder : water.Level;
            water = water with
            {
                Level = level,
                Across = through.Across,
                Width = through.Width,
                IsJoining = false,
                OtherAcross = joining.Across,
                OtherWidth = joining.Width,
                Narrow = _narrow[index].Side,
                OtherNarrow = _narrow[SurfaceChunk.TileLength + index].Side,
                IsCrowded = _count[index] > 1,
                IsOtherCrowded = _count[SurfaceChunk.TileLength + index] > 1,
                Inside = 0,
                OtherInside = 0,
            };
        }

        // Where a direction lies on the Node's grid, also beside it; false on the cube's far side.
        private bool TryPlace(double3 direction, out double i, out double j)
        {
            (i, j) = (0, 0);
            var deep = double3.Dot(direction, _out);
            if (deep < Aside)
            {
                return false;
            }

            var size = (double)((long)SurfaceChunk.Quads << Node.Level);
            i = (Along(double3.Dot(direction, _right) / deep) * size) - ((double)Node.X * SurfaceChunk.Quads);
            j = (Along(double3.Dot(direction, _up) / deep) * size) - ((double)Node.Y * SurfaceChunk.Quads);
            return true;

            static double Along(double u) => u >= 0 ? 0.5 * Math.Sqrt(1 + (3 * u)) : 1 - (0.5 * Math.Sqrt(1 - (3 * u)));
        }

        private record struct Near(bool IsThere, double Away, double Side, bool IsRight, double Width, double Past, double Along);

        // Across, the width there, the river's own, which doesn't run out at its end, and which river it is of those laid.
        private readonly record struct Pick(float Across, float Width, float Full, int River)
        {
            public bool IsNone => Width == 0;

            public RiverSide Side => new(Across, Width);

            // The widest near enough that samples of one triangle may go by it and another; else the nearest. One that has ended comes last.
            public bool IsBefore(in Pick other, double most)
            {
                var (rank, its) = (RankOf(this, most), RankOf(other, most));
                return rank != its ? rank > its
                    : rank == 2 ? (Full, -Math.Abs(Across)).CompareTo((other.Full, -Math.Abs(other.Across))) > 0
                    : Math.Abs(Across) - (Full / 2) < Math.Abs(other.Across) - (other.Full / 2);
            }

            private static int RankOf(in Pick pick, double most) => pick.Width <= 0 ? 0 : Math.Abs(pick.Across) <= most ? 2 : 1;
        }
    }
}
