using System.Runtime.CompilerServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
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
/// <para>Immutable; every member may run on any thread at once.</para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class RiverNetwork
{
    // Cells by which a node may stand beside its cell's middle, along either axis. More would lead rivers through more hills.
    private const double Aside = 0.2;

    // How far along the next reach a branch may come in at most, how much of the river's own way it takes on before, and how far to a
    // side a river may set out, both against the way straight on.
    private const double Farthest = 0.9;
    private const double Downstream = 0.8;
    private const double Bow = 0.7;

    private readonly BodyGrid _grid;
    private readonly RiverShape _shape;
    private readonly double _cubicMetres;
    private readonly int[] _cells;
    private readonly long[] _water;
    private readonly float[] _gains;
    private readonly float[] _levels;
    private readonly River[] _rivers;

    // Mouths that lie on a river of another network, and where its curve passes there; by node.
    private readonly Dictionary<int, Joint> _onOthers = [];
    private readonly RiverNetwork? _others;

    // The last nodes of side rivers by the node they join, of this network or of the other one, and those of rivers that end in a lake or
    // the sea by the cell of it, in order.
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
        (_grid, _shape, _others) = (grid, shape, others);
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

        _rivers = [.. rivers];
        _branches = [.. _rivers.Where(river => river.Joins >= 0).Select(river => (river.Joins, river.First)).Order()];

        // The first node of the others stands on the other river or in the water, so their last reach begins at the next.
        _branchesOnOthers = [.. _onOthers.Select(on => (on.Value.Node, on.Key + 1)).Order()];
        _mouths = [.. _rivers.Where(river => river.End == RiverEnd.Water).Select(river => (_cells[river.First], river.First + 1)).Order()];
    }

    /// <summary>All rivers, each after the one it ends in.</summary>
    public ReadOnlySpan<River> Rivers => _rivers;

    /// <summary>How many nodes all rivers have.</summary>
    public int Nodes => _cells.Length;

    /// <summary>What it keeps in memory.</summary>
    public long Bytes => (_cells.Length * (long)((2 * sizeof(int)) + sizeof(long) + sizeof(float))) + (_rivers.Length * (long)Unsafe.SizeOf<River>()) + (_onOthers.Count * (long)(sizeof(int) + Unsafe.SizeOf<Joint>()))
        + ((_branches.Length + _branchesOnOthers.Length + _mouths.Length) * 2L * sizeof(int));

    /// <summary>The fine cell a node stands in, by its number on the body.</summary>
    public int CellOf(int node) => _cells[node];

    /// <summary>What flows there, in cubic metres a second.</summary>
    public double DischargeOf(int node) => _water[node] * _cubicMetres;

    /// <summary>The same in the units of <see cref="HeldWaters.WaterOf"/>.</summary>
    public long WaterOf(int node) => _water[node];

    /// <summary>The water's surface, in metres above the sea.</summary>
    public float LevelOf(int node) => _levels[node];

    /// <summary>The river a node belongs to, by its place in <see cref="Rivers"/>.</summary>
    [HotPath]
    public int RiverOf(int node)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)node, (uint)_cells.Length, nameof(node));
        var (low, high) = (0, _rivers.Length - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            (low, high) = _rivers[middle].First <= node ? (middle, high) : (low, middle - 1);
        }

        return low;
    }

    /// <summary>The node a node's water goes to, over a confluence too; −1 at a mouth.</summary>
    [HotPath]
    public int DownOf(int node)
    {
        var river = _rivers[RiverOf(node)];
        return node == river.First ? river.Joins : node - 1;
    }

    /// <summary>The piece of river from a node to the one its water goes to. A side river's may touch the river it joins before it gets
    /// there: <see cref="Ended"/>.</summary>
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
        var isSource = node + 1 == _rivers[RiverOf(node)].First + _rivers[RiverOf(node)].Count;
        var aside = isSource ? double3.Cross(from.Place, third) * (Bow * ((2 * own.At(5).ToUnitDouble()) - 1)) : default;
        Joint? comesIn = _onOthers.TryGetValue(to, out var other) ? other : to != node - 1 ? JointAt(to, _cells[node], water) : null;
        if (comesIn is { } joint)
        {
            // Rivers come together at an acute angle, downstream.
            var way = third + (joint.Along * (Downstream * third.Length()));
            way *= third.Length() / way.Length();
            return new RiverReach(_shape, own, from.Curve, from.Place + third + aside, joint.Place - way, joint.Place, (_levels[node], joint.Level), (water, water), (from.Swing, end.Swing), (from.Bent, joint.Bent), joins: true);
        }

        return new RiverReach(
            _shape,
            own,
            from.Curve,
            from.Place + third + aside,
            end.Place - third,
            end.Curve,
            (_levels[node], _levels[to]),
            (water, water + (_gains[to] * _cubicMetres)),
            (from.Swing, end.Swing),
            (from.Bent, end.Bent));
    }

    /// <summary>The same as <see cref="Reach"/>, but a side river's water ends where it first touches the river it joins, or a larger side
    /// river on its way there, at the height that has there. So does one that touches a larger river on its way into the same cell of a
    /// lake or the sea.</summary>
    /// <remarks>All of them wind, so nearly each touches somewhat before the place it was going to, and a few long before. This works out
    /// their bends, so keep what it gives. It reads the nodes beside the one that is joined.</remarks>
    /// <param name="node">A node that isn't a mouth.</param>
    /// <exception cref="ArgumentException">As for <see cref="Reach"/>.</exception>
    public RiverReach Ended(int node)
    {
        var courses = new List<RiverContact>();
        return TakeJoined(node, courses) ? EndedAmong(node, courses) : Reach(node);
    }

    // What a side river may touch: the river it joins, a node up and down from there, and where that ends itself, what it may touch in
    // turn; then the side rivers that come in at the same node before this one. False if it is none.
    private bool TakeJoined(int node, List<RiverContact> courses)
    {
        var to = DownOf(node);
        var isOnOther = _onOthers.TryGetValue(to, out var on);
        if (!isOnOther && (to < 0 || to == node - 1))
        {
            var own = to < 0 ? default : _rivers[RiverOf(to)];
            if (to < 0 || to != own.First || own.End != RiverEnd.Water)
            {
                return false;
            }

            TakeBranches(_mouths, _cells[to], node, courses);
            return courses.Count > 0;
        }

        var (network, joined) = isOnOther ? (_others!, on.Node) : (this, to);
        var river = network._rivers[network.RiverOf(joined)];
        for (var near = Math.Max(river.First, joined - 1); near <= Math.Min(river.First + river.Count - 1, joined + 1); near++)
        {
            if (network.DownOf(near) >= 0)
            {
                courses.Add(new RiverContact(network.TakeJoined(near, courses) ? network.EndedAmong(near, courses) : network.Reach(near), _shape.Radius));
            }
        }

        // The other network's own side rivers know nothing of this one's, so they come first.
        if (isOnOther)
        {
            network.TakeBranches(network._branches, joined, before: -1, courses);
        }

        TakeBranches(isOnOther ? _branchesOnOthers : _branches, joined, node, courses);
        return true;
    }

    // Side rivers that come in at a node, the ones with more water first, up to one of them. Each ends in what came before it.
    private void TakeBranches((int Joined, int Last)[] all, int joined, int before, List<RiverContact> courses)
    {
        var branches = new List<int>();
        for (var k = ~Array.BinarySearch(all, (joined, -1)); k < all.Length && all[k].Joined == joined; k++)
        {
            branches.Add(all[k].Last);
        }

        branches.Sort((one, two) => (_water[two], _cells[one]).CompareTo((_water[one], _cells[two])));
        foreach (var branch in branches)
        {
            if (branch == before)
            {
                return;
            }

            courses.Add(new RiverContact(EndedAmong(branch, courses), _shape.Radius));
        }
    }

    private RiverReach EndedAmong(int node, List<RiverContact> courses)
    {
        var reach = Reach(node);
        return RiverContact.TryFind(new RiverContact(reach, _shape.Radius), courses, out var end, out var level) ? reach.EndedAt(end, level) : reach;
    }

    /// <summary>Where along the reach below it a node's river takes in a branch: 0 at the node to 1 at the next one. Many branches at one
    /// node would make a star, so small ones come in farther down.</summary>
    /// <param name="node">The node the branch runs to.</param>
    /// <param name="cell">The branch's last cell.</param>
    /// <param name="discharge">What it brings, in cubic metres a second.</param>
    [HotPath]
    public double PlaceOfJoint(int node, int cell, double discharge)
    {
        // Below its last node a branch goes another's way, and a mouth has nothing below it.
        var river = _rivers[RiverOf(node)];
        return node == river.First ? 0 : Farthest * _shape.Seed.At((ulong)cell).At(4).ToUnitDouble() * Math.Clamp(1 - (3 * discharge / DischargeOf(node)), 0, 1);
    }

    /// <summary>The place itself, the way the river takes there and its level.</summary>
    /// <param name="node">As for <see cref="PlaceOfJoint"/>, as are the others.</param>
    /// <param name="cell">The branch's last cell.</param>
    /// <param name="discharge">What it brings.</param>
    [HotPath]
    public Joint JointAt(int node, int cell, double discharge)
    {
        if (node == _rivers[RiverOf(node)].First)
        {
            // Where a river ends on dry ground it has no way on.
            var way = DownOf(node) is >= 0 and var down ? PlaceOf(down) - PlaceOf(node) : default;
            var end = KnotOf(node);
            return new Joint(end.Curve, way * (1 / Math.Max(way.Length(), 1e-12)), _levels[node], node, end.Bent);
        }

        var (reach, t) = (Reach(node), PlaceOfJoint(node, cell, discharge));
        return new Joint(reach.BeforeBending(t), reach.AlongAt(t), reach.LevelAt(t), node, reach.BentAt(t));
    }

    // A node's own place, where the curve passes it, and how far bends swing out there.
    private Knot KnotOf(int node)
    {
        var river = _rivers[RiverOf(node)];
        var down = node == river.First ? river.Joins : node - 1;
        var up = node + 1 < river.First + river.Count ? node + 1 : -1;
        if (_onOthers.TryGetValue(node, out var on))
        {
            return new Knot(on.Place, on.Place, 0, on.Bent);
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
        return new Knot(place, (above + (4 * place) + below) * (1.0 / 6), _shape.SwingOf(place, (ulong)_cells[node], RiverShape.WidthOf(DischargeOf(node)), slope), _shape.BentAt(place));
    }

    private double3 PlaceOf(int node)
    {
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
