using System.Runtime.CompilerServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Climate;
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

    private readonly BodyGrid _grid;
    private readonly RiverShape _shape;
    private readonly double _cubicMetres;
    private readonly int[] _cells;
    private readonly long[] _water;
    private readonly float[] _gains;
    private readonly float[] _levels;
    private readonly River[] _rivers;

    /// <param name="grid">The whole body's fine cells.</param>
    /// <param name="shape">How the body's rivers look.</param>
    /// <param name="least">Narrower rivers are left out, in metres.</param>
    /// <param name="cells">The rivers' cells, each after the one its water goes to, which has at least as much of it.</param>
    public RiverNetwork(BodyGrid grid, RiverShape shape, double least, IReadOnlyList<RiverCell> cells)
    {
        (_grid, _shape) = (grid, shape);
        _cubicMetres = shape.Radius * shape.Radius / (Erosion.UnitsPerMetre * (1L << 40) * RainStage.Year);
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

            rivers.Add(new River(first, count - first, joins, mouth.Adds, joins >= 0 ? RiverEnd.River : mouth.Mouth >= 0 ? RiverEnd.Water : RiverEnd.DryGround));

            void Add(int cell, long water, long gain, float surface)
            {
                level = Math.Max(level, surface);
                (_cells[count], _water[count], _gains[count], _levels[count]) = (cell, water, gain, level);
                count++;
            }
        }

        _rivers = [.. rivers];
    }

    /// <summary>All rivers, each after the one it ends in.</summary>
    public ReadOnlySpan<River> Rivers => _rivers;

    /// <summary>How many nodes all rivers have.</summary>
    public int Nodes => _cells.Length;

    /// <summary>What it keeps in memory.</summary>
    public long Bytes => (_cells.Length * (long)((2 * sizeof(int)) + sizeof(long) + sizeof(float))) + (_rivers.Length * (long)Unsafe.SizeOf<River>());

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

    /// <summary>The piece of river from a node to the one its water goes to.</summary>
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

        // A branch comes in the way its last step leads, and what it joins flows on past it.
        var (end, isBranch) = (KnotOf(to), to != node - 1);
        var third = (end.Place - from.Place) * (1.0 / 3);
        var (start, stop) = (from.Curve, end.Curve);
        return new RiverReach(
            _shape,
            _shape.Seed.At((ulong)_cells[node]),
            start,
            from.Place + third,
            isBranch ? stop - third : end.Place - third,
            stop,
            (_levels[node], _levels[to]),
            (DischargeOf(node), isBranch ? DischargeOf(node) : DischargeOf(node) + (_gains[to] * _cubicMetres)),
            (from.Swing, end.Swing));
    }

    // A node's own place, where the curve passes it, and how far bends swing out there.
    private Knot KnotOf(int node)
    {
        var river = _rivers[RiverOf(node)];
        var down = node == river.First ? river.Joins : node - 1;
        var up = node + 1 < river.First + river.Count ? node + 1 : -1;
        var place = PlaceOf(node);

        // At its ends the curve goes through the node itself.
        var below = down >= 0 ? PlaceOf(down) : place;
        var above = up >= 0 ? PlaceOf(up) : place + (place - below);
        below = down >= 0 ? below : place + (place - above);
        var way = (below - place).Length() + (above - place).Length();
        var fall = _levels[up >= 0 ? up : node] - _levels[down >= 0 ? down : node];
        var share = up >= 0 && down >= 0 ? 1 : 0.5;
        var slope = way > 0 ? fall / (way * share * _shape.Radius) : 0;
        return new Knot(place, (above + (4 * place) + below) * (1.0 / 6), _shape.SwingOf(place, (ulong)_cells[node], RiverShape.WidthOf(DischargeOf(node)), slope));
    }

    private double3 PlaceOf(int node)
    {
        var (face, x, y) = _grid.Place(_cells[node]);
        var own = _shape.Seed.At((ulong)_cells[node]);
        var (aside, along) = (own.At(0).ToUnitDouble(), own.At(1).ToUnitDouble());
        return CubeSphere.Direction(face, (x + 0.5 + (Aside * ((2 * aside) - 1))) / _grid.Size, (y + 0.5 + (Aside * ((2 * along) - 1))) / _grid.Size);
    }

    private readonly record struct Knot(double3 Place, double3 Curve, double Swing);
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

    /// <summary>The cell of the lake it leaves; −1 for none.</summary>
    public int Source { get; init; } = -1;

    /// <summary>How high the water stands there.</summary>
    public float SourceLevel { get; init; }
}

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
}
