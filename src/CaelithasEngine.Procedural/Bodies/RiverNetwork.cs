using System.Runtime.CompilerServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Rivers as curves, from their mouths to their sources, each with its water, its width and a surface that never rises
/// on the way down.</summary>
/// <remarks>
/// <para>
/// A river is a run of nodes, one a fine cell, that begins at its mouth. At a confluence the branch with more water goes on as
/// the same river, and the other ends there. <see cref="Reach"/> gives the piece from a node to the next one down.
/// </para>
/// <para>
/// <b>The curve</b> is a cubic B-spline over the nodes. Each stands in its cell, up to a fifth of one aside, by a hash of the
/// cell's number, so that the grid doesn't show. <b>Bends</b> aren't stored: they follow from the same hash, so whoever asks
/// for a reach gets the same bits.
/// </para>
/// <para>Immutable once it is made (<see cref="MeetLakes"/>); every member may run on any thread at once.</para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class RiverNetwork
{
    // Cells by which a node may stand beside its cell's middle, along either axis. More would lead rivers through more hills.
    private const double Aside = 0.2;

    // Up to what depth a river may count as deep as one can get by its banks, in metres.
    private const double Shallow = 3;

    // How far along the next reach a branch may come in at most, how much of the river's own way it takes on before, and how far to a
    // side a river may set out, both against the way straight on.
    private const double Farthest = 0.9;
    private const double Downstream = 0.8;

    // The same as Farthest on a river's last stretch, which ends where it touches the other one, and that is hardly ever before its middle.
    private const double FarthestOnTheLast = 0.4;

    // How far before and after their place branches from the left and the right come in, and the nearest to the node, as shares of the reach: some 300 m
    // of one between two fine cells.
    private const double JointsAside = 0.03, LeastDown = 0.02;
    private const double Bow = 0.7;

    // How many cells on a river that ends on land goes at most for the sea, and how far under the sea's level ground counts as that, in metres.
    private const double OnToTheSea = 0.85;
    internal const double InTheSea = -4;

    private readonly BodyGrid _grid;
    private readonly RiverShape _shape;
    private readonly double _cubicMetres;
    private readonly int[] _cells;
    private readonly long[] _water;
    private readonly float[] _gains;
    private readonly float[] _levels;
    private readonly River[] _rivers;
    private readonly int[] _riverOf;

    // Mouths that lie on a river of another network, and where its curve passes there; by node.
    private readonly Dictionary<int, Joint> _onOthers = [];

    // Where rivers' last nodes stand that would end on land (MeetSea).
    private readonly Dictionary<int, double3> _onTheCoast = [];

    // Last reaches into the sea, whose part in it is known.
    private readonly HashSet<int> _inTheSea = [];

    private readonly bool _isPiece;

    // Of the reaches that begin or end in a lake with water in the ground, how much of them lies in it (RiverReach.InLakes); by node.
    private readonly Dictionary<int, (double First, double Last)> _inLakes = [];
    private readonly List<int> _fromLakes = [];

    // The last nodes of those that go on as a river of the other network: the largest of all that come to its source (RiverCell.GoesOn), or to its mouth with more than it has.
    private readonly HashSet<int> _feeds = [];

    // The side arms of all reaches that have any, and by node which are its own.
    private RiverArm[] _arms = [];
    private RiverReach[] _armReaches = [];
    private int[]? _armsFrom;

    // How uneven the banks are at each node: NaN until somebody asks. Whoever does finds the same.
    private readonly double[] _uneven;

    private readonly (int Joined, int Last)[] _branches;
    private readonly (int Joined, int Last)[] _branchesOnOthers;
    private readonly (int Joined, int Last)[] _mouths;

    /// <param name="grid">The whole body's fine cells.</param>
    /// <param name="shape">How the body's rivers look.</param>
    /// <param name="least">Narrower rivers are left out, in metres.</param>
    /// <param name="isPiece">Whether these are only a piece of the body's rivers. Then a level is taken as it is given, since what raises
    /// it may lie outside.</param>
    /// <param name="cells">The rivers' cells, each after the one its water goes to, which has at least as much of it.</param>
    /// <param name="others">The network a <see cref="RiverCell.Joint"/> lies in.</param>
    public RiverNetwork(BodyGrid grid, RiverShape shape, double least, IReadOnlyList<RiverCell> cells, bool isPiece = false, RiverNetwork? others = null)
    {
        (_grid, _shape, Others, _isPiece) = (grid, shape, others, isPiece);
        _cubicMetres = shape.CubicMetres;
        var enough = RiverShape.DischargeOf(least) / _cubicMetres;

        // Which branch goes on above each cell, and what the branches bring together.
        var (main, brought, nodes) = (new int[cells.Count], new long[cells.Count], 0);
        Array.Fill(main, -1);
        for (var k = 0; k < cells.Count; k++)
        {
            var cell = cells[k];
            if (!(cell.Water >= enough))
            {
                continue;
            }

            if (cell.Down >= 0 && cell.Adds)
            {
                ref var best = ref main[cell.Down];
                best = best < 0 || cell.Water > cells[best].Water || (cell.Water == cells[best].Water && cell.Cell < cells[best].Cell) ? k : best;
                brought[cell.Down] += cell.Water;
            }
        }

        for (var k = 0; k < cells.Count; k++)
        {
            if (cells[k].Water >= enough)
            {
                nodes += 1 + (cells[k].Down < 0 && cells[k].Mouth >= 0 ? 1 : 0) + (main[k] < 0 && cells[k].Source >= 0 ? 1 : 0);
            }
        }

        (_cells, _water, _gains, _levels) = (new int[nodes], new long[nodes], new float[nodes], new float[nodes]);
        var (rivers, nodeOf, count) = (new List<River>(), new int[cells.Count], 0);
        for (var k = 0; k < cells.Count; k++)
        {
            var mouth = cells[k];
            if (!(mouth.Water >= enough) || (mouth.Down >= 0 && main[mouth.Down] == k))
            {
                continue;
            }

            // What it joins came before it, with its level.
            var (first, joins) = (count, mouth.Down < 0 ? -1 : nodeOf[mouth.Down]);
            var level = joins < 0 ? float.NegativeInfinity : _levels[joins];
            if (joins < 0 && mouth.Mouth >= 0)
            {
                if (mouth.Joint is { } on)
                {
                    _onOthers.Add(count, on);
                    if (mouth.GoesOn)
                    {
                        _feeds.Add(count + 1);
                    }
                }

                Add(mouth.Mouth, mouth.Water, 0, mouth.MouthLevel);
            }

            for (var at = k; at >= 0; at = main[at])
            {
                var cell = cells[at];
                nodeOf[at] = count;
                var isFromLake = main[at] < 0 && cell.Source >= 0;
                Add(cell.Cell, cell.Water, isFromLake ? 0 : Math.Max(0, cell.Water - brought[at]), cell.Level);
                if (isFromLake)
                {
                    _fromLakes.Add(count);
                    Add(cell.Source, cell.Water, 0, cell.SourceLevel);
                }
            }

            rivers.Add(new River(first, count - first, joins, mouth.Adds, joins >= 0 || mouth.Joint is not null ? RiverEnd.River : mouth.Mouth >= 0 ? RiverEnd.Water : mouth.IsCut ? RiverEnd.Cut : RiverEnd.DryGround));

            void Add(int cell, long water, long gain, float surface)
            {
                level = isPiece ? surface : Math.Max(level, surface);
                (_cells[count], _water[count], _gains[count], _levels[count]) = (cell, water, gain, level);
                count++;
            }
        }

        _uneven = shape.Unevenness > 0 ? new double[nodes] : [];
        Array.Fill(_uneven, double.NaN);
        _rivers = [.. rivers];
        _riverOf = new int[nodes];
        for (var river = 0; river < _rivers.Length; river++)
        {
            _riverOf.AsSpan(_rivers[river].First, _rivers[river].Count).Fill(river);
        }

        _branches = [.. _rivers.Where(river => river.Joins >= 0).Select(river => (river.Joins, river.First)).Order()];

        // The first node of the others stands on the other river or in the water, so their last reach begins at the next.
        _branchesOnOthers = [.. _onOthers.Select(on => (on.Value.Node, on.Key + 1)).Order()];
        foreach (var group in _branchesOnOthers.GroupBy(on => on.Joined))
        {
            var last = group.MaxBy(on => (_water[on.Last], _cells[on.Last])).Last;
            var isAtNode = others!.PlaceOfJoint(group.Key, grid.Direction(_cells[last]), DischargeOf(last)) == 0;
            if (isAtNode && others.AboveOf(group.Key) >= 0 && DischargeOf(last) > others.DischargeOf(group.Key))
            {
                _feeds.Add(last);
            }
        }

        _mouths = [.. _rivers.Where(river => river.End == RiverEnd.Water).Select(river => (_cells[river.First], river.First + 1)).Order()];
    }

    /// <summary>Lets the rivers that end or begin in lakes with water in the ground have their level from the shore on, and those that come into a dry
    /// basin's bed that one's from its edge on (<see cref="RiverReach.InLakes"/>). By whoever made this, before anybody else reads it.</summary>
    /// <param name="lakesAt">The lakes and beds near a place.</param>
    /// <param name="isNear">Whether one is near a cell: the sea has no shore to look for. Rivers of other cells keep what they have.</param>
    public void MeetLakes(Func<double3, LakeField.Near> lakesAt, Func<int, bool> isNear)
    {
        foreach (var node in _fromLakes)
        {
            if (isNear(_cells[node]))
            {
                _inLakes[node] = (InLake(lakesAt, node, isSource: true), 0);
            }
        }

        foreach (var (mouth, node) in _mouths)
        {
            if (!isNear(mouth) || _inTheSea.Contains(node))
            {
                continue;
            }

            _inLakes[node] = (_inLakes.GetValueOrDefault(node).First, InLake(lakesAt, node, isSource: false));
        }

        // The first reach into a bed; within it a river has the same level at each node.
        for (var node = 0; node < _cells.Length; node++)
        {
            if (DownOf(node) is >= 0 and var down && _levels[node] > _levels[down] && isNear(_cells[down]) && lakesAt(_grid.Direction(_cells[down])).Beds.HoldsAt(_levels[down]))
            {
                _inLakes[node] = (_inLakes.GetValueOrDefault(node).First, InLake(lakesAt, node, isSource: false));
            }
        }
    }

    /// <summary>Lets rivers end where the land ends, and have the sea's level from there on. A river's last cell lies under that by its middle and by coarse
    /// ground; finished ground may still be land there. Then its last node moves on to the nearest sea, ahead of it rather than to the side. From there back
    /// to the last land it lies in the sea. By whoever made this, before anybody else reads it and before <see cref="MeetLakes"/>.</summary>
    /// <param name="landAt">The ground without any river, in metres above the sea.</param>
    /// <param name="isSea">Whether a cell is the sea's.</param>
    /// <returns>How many rivers still end on land or in shallower water.</returns>
    public int MeetSea(Func<double3, double> landAt, Func<int, bool> isSea)
    {
        const int Ways = 24, Steps = 32, Stride = 4;
        var (size, onLand) = (_grid.Size, 0);
        var step = OnToTheSea / Steps * (Math.PI / 2 / size);
        foreach (var (mouth, node) in _mouths)
        {
            if (!isSea(mouth))
            {
                continue;
            }

            var end = EndOf(node);
            if (landAt(end) < InTheSea)
            {
                ComeToTheSea(landAt, node);
                continue;
            }

            var ahead = end - PlaceOf(node);
            ahead -= end * double3.Dot(ahead, end);
            ahead *= 1 / ahead.Length();
            var side = double3.Cross(end, ahead);
            double3 PlaceAt(int k, int far)
            {
                var place = end + (((ahead * DetMath.Cos(AngleOf(k))) + (side * DetMath.Sin(AngleOf(k)))) * (far * step));
                return place * (1 / place.Length());
            }

            // Long steps along every way first, those most nearly ahead before the others, and then the short ones before the nearest two finds. A narrow
            // water that all long steps leap over is only looked for where they find nothing at all.
            Span<(int Way, int Far, double Cost)> nearest = [(-1, 0, double.PositiveInfinity), (-1, 0, double.PositiveInfinity)];
            for (var k = 0; k < Ways; k++)
            {
                for (var far = Stride; far <= Steps && far * DearOf(k) < nearest[1].Cost; far += Stride)
                {
                    if (landAt(PlaceAt(k, far)) < InTheSea)
                    {
                        var found = (k, far, far * DearOf(k));
                        (nearest[0], nearest[1]) = found.Item3 < nearest[0].Cost ? (found, nearest[0]) : (nearest[0], found);
                        break;
                    }
                }
            }

            var (best, least) = (default(double3), double.PositiveInfinity);
            foreach (var (k, last, _) in nearest)
            {
                for (var far = last - Stride + 1; k >= 0 && far <= last && far * DearOf(k) < least; far++)
                {
                    if (far == last || landAt(PlaceAt(k, far)) < InTheSea)
                    {
                        (best, least) = (PlaceAt(k, far), far * DearOf(k));
                    }
                }
            }

            for (var k = 0; k < Ways && nearest[0].Way < 0; k++)
            {
                for (var far = 1; far <= Steps && far * DearOf(k) < least; far++)
                {
                    if (far % Stride != 0 && landAt(PlaceAt(k, far)) < InTheSea)
                    {
                        (best, least) = (PlaceAt(k, far), far * DearOf(k));
                    }
                }
            }

            if (double.IsPositiveInfinity(least))
            {
                onLand++;
            }
            else
            {
                // Space is bent there, so the node goes to where that brings it to the place.
                var goes = PlaceOf(node - 1);
                for (var k = 0; k < 4; k++)
                {
                    goes += best - EndOf(node);
                    goes *= 1 / goes.Length();
                    _onTheCoast[node - 1] = goes;
                    if (_uneven.Length > 0)
                    {
                        _uneven[node - 1] = double.NaN;
                    }

                }

                onLand += landAt(EndOf(node)) < InTheSea ? 0 : 1;
                ComeToTheSea(landAt, node);
            }
        }

        return onLand;

        // From straight ahead to both sides in turn, up to straight back, which counts as four times as far.
        static double AngleOf(int k) => ((k & 1) == 0 ? k / 2 : -(k + 1) / 2) * 2 * Math.PI / Ways;

        static double DearOf(int k) => 1 + (1.5 * (1 - DetMath.Cos(AngleOf(k))));

        double3 EndOf(int last)
        {
            Span<double3> places = stackalloc double3[1];
            Reach(last).Lay([1.0], places);
            return places[0] * (1 / places[0].Length());
        }
    }

    // From its last reach upwards: how much of each lies in the sea, to the first that comes from land. Of a piece of the body's rivers only the last one,
    // which every region that has it knows to be that.
    private void ComeToTheSea(Func<double3, double> landAt, int node)
    {
        const int Steps = 40;
        _inTheSea.Add(node);
        Span<double> parts = stackalloc double[Steps];
        Span<double3> places = stackalloc double3[Steps];
        for (var k = 0; k < Steps; k++)
        {
            parts[k] = 1 - ((k + 1.0) / Steps);
        }

        for (var at = node; at >= 0; at = AboveOf(at))
        {
            Reach(at).Lay(parts, places);
            var far = 0;
            while (far < Steps && landAt(places[far]) < InTheSea)
            {
                far++;
            }

            if (far < Steps || _isPiece)
            {
                // A bit of it at least: a river that came down to the level only at its last point would stand over the sea there, as water is a mean over
                // some of its way.
                _inLakes[at] = (_inLakes.GetValueOrDefault(at).First, Math.Clamp((double)far / Steps, 1.0 / Steps, 0.95));
                return;
            }

            // All of it: what comes from above has the sea's level there already.
            _levels[at] = _levels[at - 1];
        }
    }

    // How much of a reach lies beyond the shore of the lake it begins or ends in: up to the farthest place from there that has its level.
    private double InLake(Func<double3, LakeField.Near> lakesAt, int node, bool isSource)
    {
        // Then three times a ninth of the last step: to a metre and less.
        const int Steps = 64, Few = 8, Rounds = 3;
        var (reach, level) = (Reach(node), _levels[isSource ? node : DownOf(node)]);
        Span<double> parts = stackalloc double[Steps];
        Span<double3> places = stackalloc double3[Steps];
        for (var k = 0; k < Steps; k++)
        {
            parts[k] = isSource ? (k + 1.0) / Steps : 1 - ((k + 1.0) / Steps);
        }

        reach.Lay(parts, places);
        var far = Steps;
        while (far > 0 && !HasLevel(places[far - 1]))
        {
            far--;
        }

        // Between that one and the next, which has it no more.
        var (inside, outside) = ((double)far / Steps, (double)(far + 1) / Steps);
        for (var round = 0; round < Rounds && far is > 0 and < Steps; round++)
        {
            for (var k = 0; k < Few; k++)
            {
                parts[k] = inside + ((outside - inside) * (k + 1) / (Few + 1));
                parts[k] = isSource ? parts[k] : 1 - parts[k];
            }

            reach.Lay(parts[..Few], places);
            var held = 0;
            while (held < Few && HasLevel(places[held]))
            {
                held++;
            }

            (inside, outside) = (inside + ((outside - inside) * held / (Few + 1)), inside + ((outside - inside) * (held + 1) / (Few + 1)));
        }

        return far == 0 ? 0 : Math.Min(inside, 0.95);

        bool HasLevel(double3 place) => lakesAt(place).HoldsAt(level);
    }

    /// <summary>Whether the reach from a node leads into another river and ends beside it. One that goes on as the other, from its source, doesn't.</summary>
    /// <remarks>It says nothing of what comes farther down, which nobody may know yet: every region that has the reach says the same.</remarks>
    public bool Joins(int node) => !_feeds.Contains(node) && _rivers[_riverOf[node]] is var river && (river.Joins >= 0 ? node == river.First : node == river.First + 1 && _onOthers.ContainsKey(river.First));

    /// <summary>The place on a river's reach into another one from which on it is drawn as a side river (<see cref="LiquidSample.IsJoining"/>): halfway
    /// between the last place where it may take in side rivers of its own and its end.</summary>
    /// <param name="end">Where the reach ends (<see cref="RiverReach.End"/>).</param>
    public static double TurnsAt(double end) => (Math.Min(FarthestOnTheLast, end / 2) + end) / 2;

    /// <summary>How wide the river is that a node's river joins, there; 0 where it ends in no other.</summary>
    public double IntoOf(int node)
    {
        var river = _rivers[_riverOf[node]];
        return river.Joins >= 0 ? RiverShape.WidthOf(DischargeOf(river.Joins)) : _onOthers.TryGetValue(river.First, out var on) ? RiverShape.WidthOf(Others!.DischargeOf(on.Node)) : 0;
    }

    /// <summary>All rivers, each after the one it ends in.</summary>
    public ReadOnlySpan<River> Rivers => _rivers;

    /// <summary>The network its rivers may join; null for none.</summary>
    public RiverNetwork? Others { get; }

    /// <summary>The side rivers' last nodes (<see cref="LastOf"/>) by the node they join, in order.</summary>
    public ReadOnlyMemory<(int Joined, int Last)> Branches => _branches;

    /// <summary>The same of those that join a river of <see cref="Others"/>, by its node.</summary>
    public ReadOnlyMemory<(int Joined, int Last)> BranchesOnOthers => _branchesOnOthers;

    /// <summary>The same of rivers that end in a lake or the sea, by the cell of it.</summary>
    public ReadOnlyMemory<(int Joined, int Last)> Mouths => _mouths;

    /// <summary>How many nodes all rivers have.</summary>
    public int Nodes => _cells.Length;

    /// <summary>What it keeps in memory.</summary>
    public long Bytes => (_cells.Length * (long)((3 * sizeof(int)) + sizeof(long) + sizeof(float))) + (_rivers.Length * (long)Unsafe.SizeOf<River>()) + (_onOthers.Count * (long)(sizeof(int) + Unsafe.SizeOf<Joint>())) + (_feeds.Count * (long)sizeof(int)) + (_inLakes.Count * 32L)
        + ((_branches.Length + _branchesOnOthers.Length + _mouths.Length) * 2L * sizeof(int))
        + (_uneven.Length * (long)sizeof(double)) + ((_armsFrom?.Length ?? 0) * (long)sizeof(int)) + (_arms.Length * (long)(Unsafe.SizeOf<RiverArm>() + Unsafe.SizeOf<RiverReach>()));

    /// <summary>The fine cell a node stands in, by its number on the body.</summary>
    public int CellOf(int node) => _cells[node];

    /// <summary>What flows there, in cubic metres a second.</summary>
    public double DischargeOf(int node) => _water[node] * _cubicMetres;

    /// <summary>What flows in the reach from a node to the next one where it has most (<see cref="RiverReach.Most"/>).</summary>
    /// <param name="node">A node that isn't a mouth.</param>
    public double MostOf(int node)
    {
        var (from, to) = WatersOf(node, DownOf(node));
        return Math.Max(from, to);
    }

    /// <summary>The same in the units of <see cref="HeldWaters.WaterOf"/>.</summary>
    public long WaterOf(int node) => _water[node];

    /// <summary>The water's surface, in metres above the sea.</summary>
    public float LevelOf(int node) => _levels[node];

    /// <summary>Whether a river leaves a lake there: its source is the next node up, in the lake.</summary>
    public bool IsFromLake(int node) => _fromLakes.BinarySearch(node + 1) >= 0;

    /// <summary>Whether a river goes on as one of <see cref="Others"/> at the end of its reach from there, as wide as that one is.</summary>
    public bool GoesOn(int node) => _feeds.Contains(node);

    /// <summary>The river a node belongs to, by its place in <see cref="Rivers"/>.</summary>
    [HotPath]
    public int RiverOf(int node)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)node, (uint)_cells.Length, nameof(node));
        return _riverOf[node];
    }

    /// <summary>The node a node's water goes to, over a confluence too; −1 at a mouth.</summary>
    [HotPath]
    public int DownOf(int node)
    {
        var river = _rivers[RiverOf(node)];
        return node == river.First ? river.Joins : node - 1;
    }

    /// <summary>The node above on the same river; −1 at its source.</summary>
    [HotPath]
    public int AboveOf(int node)
    {
        var river = _rivers[RiverOf(node)];
        return node + 1 < river.First + river.Count ? node + 1 : -1;
    }

    /// <summary>The piece of river from a node to the one its water goes to. A side river's may touch the river it joins before it gets
    /// there: <see cref="RiverEnds"/>.</summary>
    /// <param name="node">A node that isn't a mouth.</param>
    /// <exception cref="ArgumentException">The node is a mouth: no water leaves it.</exception>
    [HotPath]
    public RiverReach Reach(int node)
    {
        var (from, to) = (KnotOf(node), DownOf(node));
        if (to < 0)
        {
            throw new ArgumentException($"Node {node} is the mouth of its river, so no reach begins there: take the nodes for which DownOf isn't -1.", nameof(node));
        }

        var end = KnotOf(to);
        var third = (end.Place - from.Place) * (1.0 / 3);
        var (own, water) = (_shape.Seed.At((ulong)_cells[node]), DischargeOf(node));

        // At its source a river may set out to either side.
        var above = AboveOf(node);
        var isSource = above < 0;
        var aside = isSource ? double3.Cross(from.Place, third) * (Bow * ((2 * own.At(5).ToUnitDouble()) - 1)) : default;

        var waters = WatersOf(node, to);
        Joint? comesIn = _onOthers.TryGetValue(to, out var other) ? other : to != node - 1 ? JointAt(to, _grid.Direction(_cells[node]), water) : null;
        if (comesIn is { } joint)
        {
            // Rivers come together at an acute angle, downstream.
            var way = third + (joint.Along * (Downstream * third.Length()));
            way *= third.Length() / way.Length();
            return new RiverReach(_shape, own, from.Curve, from.Place + third + aside, joint.Place - way, joint.Place, (_levels[node], joint.Level), waters, (from.Swing, end.Swing), (from.Bent, joint.Bent), joins: true)
            {
                Banks = _shape.BanksOf((UnevenAt(node, from.Place), _cells[node]), (UnevenAt(to, end.Place), _cells[to])),
                IsFirst = isSource,
                IsLast = true,
            };
        }

        return new RiverReach(
            _shape,
            own,
            from.Curve,
            from.Place + third + aside,
            end.Place - third,
            end.Curve,
            (_levels[node], _levels[to]),
            waters,
            (from.Swing, end.Swing),
            (from.Bent, end.Bent))
        {
            Banks = _shape.BanksOf((UnevenAt(node, from.Place), _cells[node]), (UnevenAt(to, end.Place), _cells[to])),
            IsFirst = isSource,
            IsLast = DownOf(to) < 0,
            InLakes = _inLakes.GetValueOrDefault(node),
            Arms = ArmsOf(node) is > 0 and var arms ? _arms.AsMemory(_armsFrom![node], arms) : default,
        };
    }

    /// <summary>Lets rivers split. By whoever made this, before anybody else reads it and after their ways are settled.</summary>
    /// <param name="arms">Which split, and how.</param>
    /// <param name="slopeOf">How far the land falls along the reach from a node, metres down a metre.</param>
    /// <param name="isFree">Whether nothing else is near that reach that an arm might run into.</param>
    /// <returns>How many arms there are.</returns>
    public int Split(in RiverArms arms, Func<int, double> slopeOf, Func<int, bool> isFree)
    {
        var (all, from, seeds) = (new List<RiverArm>(), new int[Nodes + 1], _shape.Seed.Derive("arms"));
        for (var node = 0; node < Nodes; from[++node] = all.Count)
        {
            // Not where it begins or ends, nor right before that: there an arm would have no river to come back to.
            if (DownOf(node) is not (>= 0 and var down) || down != node - 1 || DownOf(down) != down - 1 || AboveOf(node) < 0 || _inLakes.ContainsKey(node))
            {
                continue;
            }

            var waters = WatersOf(node, down);
            var often = arms.OftenAt((waters.From * 0.5) + (waters.To * 0.5), slopeOf(node), _shape.LivelyAt(_grid.Direction(_cells[node])));
            if (often <= 0)
            {
                continue;
            }

            var reach = Reach(node);
            arms.AddTo(all, reach, seeds.At((ulong)_cells[node]), (reach.WithoutBends(1) - reach.WithoutBends(0)).Length() * _shape.Radius, often);

            // Few reaches have any, and what is near one takes long to find out.
            if (all.Count > from[node] && !isFree(node))
            {
                all.RemoveRange(from[node], all.Count - from[node]);
            }
        }

        (_arms, _armsFrom, _armReaches) = ([.. all], all.Count > 0 ? from : null, new RiverReach[all.Count]);
        for (var node = 0; node < Nodes; node++)
        {
            if (ArmsOf(node) == 0)
            {
                continue;
            }

            var main = Reach(node);
            for (var number = from[node]; number < from[node + 1]; number++)
            {
                _armReaches[number] = Lay(main, _arms[number], _cells[node]);
            }
        }

        return all.Count;
    }

    /// <summary>How many side arms the reach from a node has.</summary>
    [HotPath]
    public int ArmsOf(int node) => _armsFrom is { } from ? from[node + 1] - from[node] : 0;

    /// <summary>A side arm's number among all of them.</summary>
    [HotPath]
    public int NumberOf(int node, int number) => _armsFrom![node] + number;

    /// <summary>A side arm, a river of its own from where it leaves the main one to where it comes back.</summary>
    /// <param name="node">Where the reach begins that has it.</param>
    /// <param name="number">Which of <see cref="ArmsOf"/>.</param>
    [HotPath]
    public RiverReach Arm(int node, int number) => _armReaches[NumberOf(node, number)];

    private RiverReach Lay(in RiverReach main, in RiverArm arm, int cell)
    {
        var (from, to) = (main.BeforeBending(arm.From), main.BeforeBending(arm.To));
        var way = to - from;
        var middle = (from + to) * 0.5;

        // Beside the main arm wherever that leads, and farthest from it in the middle: a curve comes to three quarters of what leads it aside.
        var along = main.WithoutBends((arm.From + arm.To) / 2) - middle;
        var left = double3.Cross(middle, way);
        var aside = ((left * (arm.Aside / _shape.Radius / left.Length())) + along) * (4.0 / 3);

        // What is missing in the main one there.
        var water = main.DischargeAt((arm.From + arm.To) / 2) * (arm.Share / (1 - arm.Share));
        var place = middle * (1 / middle.Length());

        // It winds only where there is room for some bends: a single one on so short a way would be a corner.
        var bends = way.Length() * _shape.Radius / (RiverShape.BendWidths * RiverShape.WidthOf(water));
        var swing = Math.Clamp((bends - 1.5) / 2, 0, 1) * _shape.SwingOf(place, arm.Own.Value, RiverShape.WidthOf(water), main.Fall / Math.Max(way.Length() * _shape.Radius, 1));
        return new RiverReach(
            _shape,
            arm.Own,
            from,
            from + (way * 0.44) + aside,
            to - (way * 0.44) + aside,
            to,
            (main.LevelAt(arm.From), main.LevelAt(arm.To)),
            (water, water),
            (swing, swing),
            (main.BentAt(arm.From), main.BentAt(arm.To)))
        {
            Banks = _shape.BanksOfArm(arm.Own, place, cell),
        };
    }

    /// <summary>How many times as wide as its water asks for a river may be.</summary>
    public double MostSwell => _shape.Deepest;

    /// <summary>How deep the bed of a reach and those of its side arms are at most, in metres.</summary>
    /// <param name="node">A node that isn't a mouth.</param>
    public double DeepestOf(int node)
    {
        // For small ones a metre more doesn't matter.
        var usual = 1.5 * RiverShape.DepthOf(MostOf(node));
        if (usual < Shallow)
        {
            return usual * _shape.Deepest;
        }

        var deepest = Reach(node).Deepest;
        for (var arm = ArmsOf(node) - 1; arm >= 0; arm--)
        {
            deepest = Math.Max(deepest, Arm(node, arm).Deepest);
        }

        return deepest;
    }

    /// <summary>The node from which a river's last reach goes: into the river it joins, or into the water it ends in.</summary>
    /// <param name="river">Its place in <see cref="Rivers"/>.</param>
    public int LastOf(int river) => _rivers[river].Joins >= 0 ? _rivers[river].First : _rivers[river].First + 1;

    /// <summary>Where a node stands on a river of <see cref="Others"/>, if it does.</summary>
    public bool TryGetJoint(int node, out Joint joint) => _onOthers.TryGetValue(node, out joint);

    /// <summary>Where along the reach below it a node's river takes in a branch: 0 at the node to 1 at the next one. All at the node would make a
    /// star, and two side by side can't both be drawn whole on a coarse grid (<see cref="RiverField"/>). So one that comes from farther down
    /// comes in farther down, and one from the left a little before one from the right: no two from different cells at one place, and none across
    /// another's way.</summary>
    /// <param name="node">The node the branch runs to.</param>
    /// <param name="from">The middle of the branch's last cell.</param>
    /// <param name="discharge">What it brings, in cubic metres a second. What brings more than half to a river that begins at the node comes in right there,
    /// and so does what goes on as that river: infinity for that.</param>
    [HotPath]
    public double PlaceOfJoint(int node, double3 from, double discharge)
    {
        // A mouth has nothing below it.
        var (river, down) = (_rivers[RiverOf(node)], DownOf(node));
        if (down < 0 || (AboveOf(node) < 0 && 2 * discharge > DischargeOf(node)))
        {
            return 0;
        }

        var here = _grid.Direction(_cells[node]);
        var way = _grid.Direction(_cells[down]) - here;
        var off = from - here;
        var (ahead, square) = (double3.Dot(off, way), double3.Dot(way, way));
        var isLeft = double3.Dot(double3.Cross(way, off), here) > 0;
        var most = node == river.First ? FarthestOnTheLast : Farthest;
        double along, aside;
        if (_isPiece)
        {
            // From one of the cells around, by the angle to the way: from straight behind, at 0, to beside the next cell, in steps of 45 degrees.
            var cosine = Math.Clamp(ahead / Math.Sqrt(square * double3.Dot(off, off)), -1, 1);
            var angle = cosine <= -1 ? Math.PI : 2 * DetMath.Atan(Math.Sqrt((1 - cosine) / (1 + cosine)));
            (along, aside) = (Math.Clamp((Math.PI - angle) / (0.75 * Math.PI), 0, 1), JointsAside);
        }
        else
        {
            // From one of many smaller cells: by where it lies along the way, and of two abreast by how far from it.
            (along, aside) = (Math.Clamp(0.5 + (0.42 * ahead / square), 0, 1), JointsAside + (0.06 * Math.Sqrt(Math.Max((double3.Dot(off, off) / square) - (ahead / square * ahead / square), 0))));
        }

        return Math.Clamp(LeastDown + JointsAside + ((most - LeastDown - JointsAside) * along) + (isLeft ? -aside : aside), LeastDown, 0.98);
    }

    /// <summary>The same for one of these rivers that joins another of them.</summary>
    /// <param name="node">The node it runs to.</param>
    /// <param name="last">Its last node.</param>
    public double PlaceOfJoint(int node, int last) => PlaceOfJoint(node, _grid.Direction(_cells[last]), DischargeOf(last));

    /// <summary>The place itself, the way the river takes there and its level.</summary>
    /// <param name="node">As for <see cref="PlaceOfJoint(int, double3, double)"/>, as are the others.</param>
    /// <param name="from">The middle of the branch's last cell.</param>
    /// <param name="discharge">What it brings.</param>
    [HotPath]
    public Joint JointAt(int node, double3 from, double discharge)
    {
        if (DownOf(node) < 0)
        {
            // In a lake or the sea, or on dry ground, it has no way on.
            var end = KnotOf(node);
            return new Joint(end.Curve, default, _levels[node], node, end.Bent);
        }

        var (reach, t) = (Reach(node), PlaceOfJoint(node, from, discharge));
        return new Joint(reach.BeforeBending(t), reach.AlongAt(t), reach.LevelAt(t), node, reach.BentAt(t));
    }

    // What flows from a node to the next one, at both ends. What side rivers bring at the node widens it on the way, and what it loses there, as
    // where a region's own way leaves the coarse map's, narrows it: at the node itself either would be a step in its banks. What goes on as another
    // network's river comes to it as wide as that one is there.
    private (double From, double To) WatersOf(int node, int to)
    {
        var (above, water) = (AboveOf(node), DischargeOf(node));
        var from = above < 0 ? water : DischargeOf(above) + (_gains[node] * _cubicMetres);
        return (from, to != node - 1 || _onOthers.ContainsKey(to) ? _feeds.Contains(node) ? Others!.DischargeOf(_onOthers[to].Node) : water : water + (_gains[to] * _cubicMetres));
    }

    private double UnevenAt(int node, double3 place)
    {
        if (_uneven.Length == 0)
        {
            return 0;
        }

        var uneven = _uneven[node];
        return double.IsNaN(uneven) ? _uneven[node] = _shape.UnevenAt(place, _cells[node]) : uneven;
    }

    // A node's own place, where the curve passes it, and how far bends swing out there.
    private Knot KnotOf(int node)
    {
        var river = _rivers[RiverOf(node)];
        var down = node == river.First ? river.Joins : node - 1;
        var up = node + 1 < river.First + river.Count ? node + 1 : -1;
        if (_onOthers.TryGetValue(node, out var on))
        {
            // It bends right up to the other river, as every river does: where it first touches that one it ends.
            var last = PlaceOf(up) - on.Place;
            var falls = (_levels[up] - _levels[node]) / Math.Max(last.Length() * _shape.Radius, 1);
            return new Knot(on.Place, on.Place, _shape.SwingOf(on.Place, (ulong)_cells[node], RiverShape.WidthOf(DischargeOf(up)), falls), on.Bent);
        }

        var place = PlaceOf(node);

        // At its ends the curve goes through the node itself.
        var below = down >= 0 ? PlaceOf(down) : place;
        var above = up >= 0 ? PlaceOf(up) : place + (place - below);
        below = down >= 0 ? below : place + (place - above);
        var way = (below - place).Length() + (above - place).Length();
        var fall = _levels[up >= 0 ? up : node] - _levels[down >= 0 ? down : node];
        var share = up >= 0 && down >= 0 ? 1 : 0.5;
        var slope = way > 0 ? fall / (way * share * _shape.Radius) : 0;
        var width = RiverShape.WidthOf(DischargeOf(node));
        return new Knot(place, (above + (4 * place) + below) * (1.0 / 6), _shape.SwingOf(place, (ulong)_cells[node], width, slope), _shape.BentAt(place, width));
    }

    private double3 PlaceOf(int node)
    {
        if (_onTheCoast.TryGetValue(node, out var coast))
        {
            return coast;
        }

        if (_onOthers.TryGetValue(node, out var on))
        {
            return on.Place;
        }

        var (face, x, y) = _grid.Place(_cells[node]);
        var own = _shape.Seed.At((ulong)_cells[node]);
        var (aside, along) = (own.At(0).ToUnitDouble(), own.At(1).ToUnitDouble());
        return CubeSphere.Direction(face, (x + 0.5 + (Aside * ((2 * aside) - 1))) / _grid.Size, (y + 0.5 + (Aside * ((2 * along) - 1))) / _grid.Size);
    }

    private readonly record struct Knot(double3 Place, double3 Curve, double Swing, double Bent);
}

/// <summary>A cell of a river, as a <see cref="RiverNetwork"/> is made from.</summary>
/// <param name="Cell">The fine cell's number on the body.</param>
/// <param name="Down">Where in the list the cell stands that its water goes to; −1 where the river ends.</param>
/// <param name="Water">What leaves the cell, in the units of <see cref="HeldWaters.WaterOf"/>: at least what cells above add.</param>
/// <param name="Level">The water's surface, in metres above the sea.</param>
internal readonly record struct RiverCell(int Cell, int Down, long Water, float Level)
{
    /// <summary>Whether its water is counted where it goes to. Otherwise the river ends there, as the coarse map has counted that water
    /// already.</summary>
    public bool Adds { get; init; } = true;

    /// <summary>The cell of a lake or the sea it ends in; −1 where it ends on dry ground or in a river.</summary>
    public int Mouth { get; init; } = -1;

    /// <summary>How high the water stands there.</summary>
    public float MouthLevel { get; init; }

    /// <summary>Where it comes into a river of another network, if it ends in one.</summary>
    public Joint? Joint { get; init; }

    /// <summary>Whether its river goes on as the one <see cref="Joint"/> lies on, from that one's source.</summary>
    public bool GoesOn { get; init; }

    /// <summary>Whether it ends only because the piece of the body does that was looked at.</summary>
    public bool IsCut { get; init; }

    /// <summary>The cell of the lake it leaves; −1 for none.</summary>
    public int Source { get; init; } = -1;

    /// <summary>How high the water stands there.</summary>
    public float SourceLevel { get; init; }
}

/// <summary>Where one river comes into another.</summary>
/// <param name="Place">The unit direction of the middle of the other, before space is bent (<see cref="RiverShape.Bending"/>).</param>
/// <param name="Along">The way that one takes there, without its bends, as a unit vector.</param>
/// <param name="Level">Its level there.</param>
/// <param name="Node">The other's node above it.</param>
/// <param name="Bent">How much of the bending of space the other takes along there (<see cref="RiverShape.BentAt"/>).</param>
internal readonly record struct Joint(double3 Place, double3 Along, double Level, int Node, double Bent);

/// <summary>A river's nodes, from its mouth up.</summary>
/// <param name="First">Its lowest node: in the lake or the sea it ends in, or the last one before it joins another river.</param>
/// <param name="Count">How many it has.</param>
/// <param name="Joins">The node of another river it runs to; −1 for none.</param>
/// <param name="Adds">Whether the river it joins counts its water from there on.</param>
/// <param name="End">What it ends in.</param>
internal readonly record struct River(int First, int Count, int Joins, bool Adds, RiverEnd End);

/// <summary>What a river ends in.</summary>
internal enum RiverEnd
{
    /// <summary>A lake or the sea.</summary>
    Water,

    /// <summary>Another river.</summary>
    River,

    /// <summary>A dry basin.</summary>
    DryGround,

    /// <summary>Nothing yet: it goes on outside the region this network is about.</summary>
    Cut,
}
