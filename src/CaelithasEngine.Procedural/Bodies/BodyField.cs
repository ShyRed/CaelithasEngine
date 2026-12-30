using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Reads a Body Map's <see langword="float"/> layer at any direction, smooth in value and slope over the whole
/// body, with bounds for a Node.</summary>
/// <remarks>
/// <para>
/// <b>A read is a pure function of the direction's bits</b> and of the cells around it, so two Nodes, or two Bake Regions
/// that hold the same cells, read the same bits at a point they share (ADR 0025). <see cref="CubeSphere.FaceOf"/> picks
/// the face, ties included.
/// </para>
/// <para>
/// <b>Inside a face</b> it is the quadratic B-spline of the 3 by 3 cells around: weights are never negative and add up to
/// one, so no read leaves the range of its cells. It smooths, so at a cell's middle it isn't that cell's own value.
/// </para>
/// <para>
/// <b>At a face's edge</b> the cells go on over the edge, but their rows bend there by up to 60°. Read as they lie, the
/// ground would have a crease and stand up to a quarter of a cell from its place. The coordinate along an edge is
/// <c>z / max(x, y)</c>, so within a cell of the edge <c>max</c> gives way to
/// <c>max · (1 + c (h − δ)²)</c>, with <c>δ = 1 − min / max</c>, <c>h</c> a cell and <c>c = 1 / (4h − h²)</c>, which has
/// equal slopes on both sides where <c>x = y</c>. That removes the crease and the offset.
/// </para>
/// <para>
/// <b>At a cube corner</b> three faces meet and the 3 by 3 cells lack one. Within 1.15 cells of it a read is the mean of
/// the cells around, weighted by <c>(1 − r² / R²)²</c> with <c>R</c> 1.8 cells, and goes over to the spline by 2.15
/// cells. Reads there stand up to 0.12 cells from their place, everywhere else within 0.03.
/// </para>
/// <para>
/// Immutable; every member may run on any thread at once. <see cref="Sample(double3, out double3)"/>,
/// <see cref="Range"/> and <see cref="Covers"/> allocate nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var ground = new BodyField(map, "height");
/// var metres = ground.Sample(direction, out var gradient);
/// var slope = gradient * (1 / radius); // metres up per metre along the ground
/// var (lowest, highest) = ground.Range(node);
/// </code>
/// </example>
[Deterministic]
[GameplayOutput]
public sealed class BodyField
{
    // Lengths in cells at a cube corner, where a cell's side is 8√2/9 over the cells along a face.
    private const double CornerCell = 1.2570787221094177;
    private const double CapInner = 1.15;
    private const double CapOuter = 2.15;
    private const double CapReach = 1.8;
    private const double CornerAxis = 0.57735026918962576;

    /// <summary>The most cells <see cref="CellsAt"/> gives: the spline's nine, and those within 1.8 cells of a place near a cube corner.</summary>
    internal const int MostCells = 9 + 20;

    // Cells of each face looked at around a corner, a side. Reads there reach four.
    private const int CapSide = 5;

    // The steepest slope near a cube corner per unit of the cells' range and cell. Worked out from the weights, so for
    // any values: 1.28 at worst over 12,000 places at 16, 64 and 1,024 cells a face; rounded up.
    private const double SteepestSlope = 1.5;

    // Rows around a Node whose cells its reads can use: one for the spline, one for the bend.
    private const int Spread = 2;

    // Ranges are tabled for blocks of 2^2 cells a side and up.
    private const int FirstTable = 2;

    private readonly BodyGrid _grid;
    private readonly float[] _values;
    private readonly int _size;
    private readonly int _log;
    private readonly int _stride;
    private readonly double _band;
    private readonly double _bend;
    private readonly double _inner;
    private readonly double _outer;
    private readonly double _perCap;
    private readonly double _perReach;

    // By corner, one bit an axis that is positive there; null where a window has none of it.
    private readonly CornerCells?[] _corners = new CornerCells?[8];

    // (min, max) by table level, then block. A window's cover its inner square.
    private readonly (float Min, float Max)[][] _tables;

    /// <summary>Makes a layer readable. Looks at every cell a few times, so make it once and keep it.</summary>
    /// <param name="map">The map.</param>
    /// <param name="layer">The name of a <see langword="float"/> layer.</param>
    /// <exception cref="ArgumentException">The map has no such layer, or a value isn't finite.</exception>
    public BodyField(BodyMap map, string layer)
        : this(map, layer, unfinished: false)
    {
    }

    /// <param name="map">The map.</param>
    /// <param name="layer">The layer's name.</param>
    /// <param name="unfinished">Whether cells may be NaN, for "not final": a read or range that uses one is NaN too.</param>
    /// <param name="isForSamples">Whether only samples will be read: without the tables of ranges it takes a tenth of the time.</param>
    internal BodyField(BodyMap map, string layer, bool unfinished, bool isForSamples = false)
    {
        ArgumentNullException.ThrowIfNull(map);
        _grid = map.Grid;
        _values = map.Layer<float>(layer).Floats;
        for (var cell = 0; cell < _values.Length; cell++)
        {
            if (!float.IsFinite(_values[cell]) && !(unfinished && float.IsNaN(_values[cell])))
            {
                throw new ArgumentException($"Layer '{layer}' holds {_values[cell]} at cell {cell}: only finite values can be read smoothly.", nameof(layer));
            }
        }

        _size = _grid.Size;
        _log = BitOperations.Log2((uint)_size);
        _stride = _grid.IsWhole ? _size : _grid.Side;

        // A cell at the edge in cube coordinates: their slope against face coordinates is 8/3 there.
        _band = 8.0 / 3.0 / _size;
        _bend = 1 / ((4 * _band) - (_band * _band));
        var cellLength = CornerCell / _size;
        _inner = CapInner * CapInner * cellLength * cellLength;
        _outer = CapOuter * CapOuter * cellLength * cellLength;
        _perCap = 1 / (_outer - _inner);
        _perReach = 1 / (CapReach * CapReach * cellLength * cellLength);
        for (var corner = 0; corner < 8; corner++)
        {
            _corners[corner] = CornerCells.Find(_grid, _values, corner);
        }

        // Nearly all of the time.
        _tables = isForSamples ? [] : MakeTables();
    }

    /// <summary>The layer's value at a direction.</summary>
    /// <param name="direction">A unit direction in the body-fixed frame.</param>
    /// <exception cref="ArgumentException">The map is a Bake Region that doesn't reach there.</exception>
    [HotPath]
    public double Sample(double3 direction) => Sample(direction, out _);

    /// <summary>The layer's value at a direction, with its slope.</summary>
    /// <param name="direction">A unit direction in the body-fixed frame.</param>
    /// <param name="gradient">The value's change per radian, along the ground: divide by the body's radius for the change
    /// per metre.</param>
    /// <exception cref="ArgumentException">The map is a Bake Region that doesn't reach there.</exception>
    [HotPath]
    public double Sample(double3 direction, out double3 gradient)
    {
        var fromCorner = FromCorner(direction, out var corner);
        if (fromCorner >= _outer)
        {
            return Spline(direction, out gradient);
        }

        var mean = CornerMean(direction, corner, out gradient);
        if (fromCorner <= _inner)
        {
            return mean;
        }

        // From the mean to the spline, both of them smooth functions of the direction.
        var spline = Spline(direction, out var splineGradient);
        var t = (fromCorner - _inner) * _perCap;
        var share = t * t * (3 - (2 * t));
        var outward = (direction - Corner(corner)) * (2 * _perCap * 6 * t * (1 - t) * (spline - mean));
        gradient = (gradient * (1 - share)) + (splineGradient * share) + AlongGround(outward, direction);
        return (mean * (1 - share)) + (spline * share);
    }

    /// <summary>Bounds on every read in a Node: no lower and no higher value is found in it. They close in as the Node
    /// gets smaller.</summary>
    /// <exception cref="ArgumentException">The map is a Bake Region that doesn't <see cref="Covers">cover</see> the Node.</exception>
    [HotPath]
    public (double Min, double Max) Range(NodeId node)
    {
        if (!Covers(node))
        {
            throw new ArgumentException($"{node} lies outside this map, which covers {_grid}. Ask Covers first.", nameof(node));
        }

        var finer = node.Level - _log;
        double min;
        double max;
        if (finer > 0)
        {
            (min, max) = InsideACell(node, finer);
        }
        else if (-finer >= FirstTable && InTables(node, -finer, out var block))
        {
            (min, max) = _tables[-finer - FirstTable][block];
        }
        else
        {
            (min, max) = Cells(node.Face, node.X << -finer, node.Y << -finer, 1 << -finer);
        }

        // Rounding: of the weighted sums, and of a direction on the Node's edge that lands a hair beyond it.
        var slack = (1e-12 * Math.Max(Math.Abs(min), Math.Abs(max))) + (1e-11 * (max - min));
        return (min - slack, max + slack);
    }

    /// <summary>Whether every read a Surface Chunk of this Node makes, its border samples included, lies in the map. Always
    /// so for a whole body.</summary>
    [HotPath]
    public bool Covers(NodeId node)
    {
        if (_grid.IsWhole)
        {
            return true;
        }

        var (x, y, side) = CellsOf(node, _log);
        var reach = Reach(side);
        return node.Face == _grid.Face && x - reach >= _grid.Left && y - reach >= _grid.Bottom
            && x + side + reach <= _grid.Left + _grid.Side && y + side + reach <= _grid.Bottom + _grid.Side;
    }

    /// <summary>Cells around a Node that the reads of its Surface Chunk can use: what the border samples lie beyond the
    /// Node, and what a read reaches from there.</summary>
    internal static int Reach(int cellsAcross) => Spread + 1 + ((cellsAcross + SurfaceChunk.Quads - 1) / SurfaceChunk.Quads);

    /// <summary>The square of whole cells a Node lies in, on a face of 2^<paramref name="log"/> cells a side.</summary>
    internal static (int X, int Y, int Side) CellsOf(NodeId node, int log)
    {
        var finer = node.Level - log;
        return finer >= 0 ? (node.X >> finer, node.Y >> finer, 1) : (node.X << -finer, node.Y << -finer, 1 << -finer);
    }

    /// <summary>The cells a read at a direction uses and how much each counts: <see cref="Sample(double3)"/> is their values' sum by these weights. For
    /// what is known of a few cells only, or isn't a number.</summary>
    /// <param name="grid">A whole body's cells.</param>
    /// <param name="direction">A unit direction in the body-fixed frame.</param>
    /// <param name="cells">Takes their numbers; one may come twice. Room for <see cref="MostCells"/>.</param>
    /// <param name="weights">Takes the weights, none negative, together 1.</param>
    /// <returns>How many.</returns>
    [HotPath]
    internal static int CellsAt(BodyGrid grid, double3 direction, Span<int> cells, Span<double> weights)
    {
        var size = grid.Size;
        var fromCorner = FromCorner(direction, out var corner);
        var cell = CornerCell / size;
        var (inner, outer, count, share) = (CapInner * CapInner * cell * cell, CapOuter * CapOuter * cell * cell, 0, 1.0);
        if (fromCorner < outer)
        {
            var t = Math.Clamp((fromCorner - inner) / (outer - inner), 0, 1);
            share = t * t * (3 - (2 * t));
            count = CellsAtCorner(grid, direction, corner, 1 - share, cells, weights);
        }

        if (share == 0)
        {
            return count;
        }

        var face = CubeSphere.FaceOf(direction, out var s, out var v);
        var (alongU, alongV, outward) = Axes(face);
        var major = 1 / Dot(direction, outward);
        var (a, b) = (Dot(direction, alongU) * major, Dot(direction, alongV) * major);
        var band = 8.0 / 3.0 / size;
        var bend = 1 / ((4 * band) - (band * band));
        var (toA, toB) = (1 - Math.Abs(a), 1 - Math.Abs(b));
        s = toB < band ? ToFace(a / (1 + (bend * (band - toB) * (band - toB)))) : s;
        v = toA < band ? ToFace(b / (1 + (bend * (band - toA) * (band - toA)))) : v;
        var (x, y) = (s * size, v * size);
        var (i, j) = (Math.Clamp((int)x, 0, size - 1), Math.Clamp((int)y, 0, size - 1));
        (x, y) = (x - i - 0.5, y - j - 0.5);
        for (var k = 0; k < 9; k++)
        {
            // The one cell a corner lacks is only asked for where the corner's mean has all the weight.
            var body = BodyGrid.Number(face, i + (k % 3) - 1, j + (k / 3) - 1, size);
            (cells[count], weights[count++]) = (body < 0 ? BodyGrid.Number(face, i, j, size) : body, share * Weight(k % 3, x) * Weight(k / 3, y));
        }

        return count;

        static double Weight(int k, double x) => k switch { 0 => 0.5 * (0.5 - x) * (0.5 - x), 1 => 0.75 - (x * x), _ => 0.5 * (0.5 + x) * (0.5 + x) };
    }

    private static int CellsAtCorner(BodyGrid grid, double3 direction, int corner, double share, Span<int> cells, Span<double> weights)
    {
        var (size, towards, count, all) = (grid.Size, Corner(corner), 0, 0.0);
        var reach = CapReach * CornerCell / size;
        for (var face = 0; face < 6; face++)
        {
            var (u, v, outward) = Axes(face);
            if (Dot(outward, towards) < 0)
            {
                continue;
            }

            // Closer to the corner than CapOuter plus CapReach, so the first four of each side are enough.
            var (x, y) = (Dot(u, towards) > 0 ? size - CapSide : 0, Dot(v, towards) > 0 ? size - CapSide : 0);
            for (var k = 0; k < CapSide * CapSide; k++)
            {
                var number = BodyGrid.Number(face, x + (k % CapSide), y + (k / CapSide), size);
                var away = direction - grid.Direction(number);
                var near = 1 - (Dot(away, away) / (reach * reach));
                if (near > 0)
                {
                    (cells[count], weights[count++], all) = (number, near * near, all + (near * near));
                }
            }
        }

        for (var k = 0; k < count; k++)
        {
            weights[k] *= share / all;
        }

        return count;
    }

    private double Spline(double3 direction, out double3 gradient)
    {
        var face = CubeSphere.FaceOf(direction, out var s, out var t);
        var (alongU, alongV, outward) = Axes(face);
        var perMajor = 1 / Dot(direction, outward);
        var u = Dot(direction, alongU) * perMajor;
        var v = Dot(direction, alongV) * perMajor;

        // How each bent coordinate changes with its own axis, and near an edge with the other one.
        var (uu, uv, vu, vv) = (1.0, 0.0, 0.0, 1.0);
        var toU = 1 - Math.Abs(u);
        var toV = 1 - Math.Abs(v);
        if (toV < _band)
        {
            uu = Shrink(toV);
            uv = -2 * _bend * (_band - toV) * Math.Sign(v) * u * uu * uu;
            s = ToFace(u * uu);
        }

        if (toU < _band)
        {
            vv = Shrink(toU);
            vu = -2 * _bend * (_band - toU) * Math.Sign(u) * v * vv * vv;
            t = ToFace(v * vv);
        }

        var x = s * _size;
        var y = t * _size;
        var i = Math.Clamp((int)x, 0, _size - 1);
        var j = Math.Clamp((int)y, 0, _size - 1);
        x -= i + 0.5;
        y -= j + 0.5;
        Span<double> cells = stackalloc double[9];
        Gather(face, i, j, cells);

        var (x0, x1, x2) = (0.5 * (0.5 - x) * (0.5 - x), 0.75 - (x * x), 0.5 * (0.5 + x) * (0.5 + x));
        var (y0, y1, y2) = (0.5 * (0.5 - y) * (0.5 - y), 0.75 - (y * y), 0.5 * (0.5 + y) * (0.5 + y));
        var row0 = (x0 * cells[0]) + (x1 * cells[1]) + (x2 * cells[2]);
        var row1 = (x0 * cells[3]) + (x1 * cells[4]) + (x2 * cells[5]);
        var row2 = (x0 * cells[6]) + (x1 * cells[7]) + (x2 * cells[8]);
        var value = (y0 * row0) + (y1 * row1) + (y2 * row2);

        // The same with one direction's weights differentiated: x − ½, −2x, x + ½.
        var (d0, d1, d2) = (x - 0.5, -2 * x, x + 0.5);
        var byX = (y0 * ((d0 * cells[0]) + (d1 * cells[1]) + (d2 * cells[2])))
            + (y1 * ((d0 * cells[3]) + (d1 * cells[4]) + (d2 * cells[5])))
            + (y2 * ((d0 * cells[6]) + (d1 * cells[7]) + (d2 * cells[8])));
        var byY = ((y - 0.5) * row0) - (2 * y * row1) + ((y + 0.5) * row2);

        // Face coordinates change with the cube's by 3/8 over s, measured from the farther side.
        byX *= _size * 0.375 / Math.Max(s, 1 - s);
        byY *= _size * 0.375 / Math.Max(t, 1 - t);
        var byU = (byX * uu) + (byY * vu);
        var byV = (byX * uv) + (byY * vv);
        gradient = ((alongU * byU) + (alongV * byV) - (outward * ((u * byU) + (v * byV)))) * perMajor;
        return value;
    }

    // The 3 by 3 cells around one, row by row.
    private void Gather(int face, int i, int j, Span<double> cells)
    {
        var last = _size - 1;
        int at;
        if (_grid.IsWhole)
        {
            if (i == 0 || j == 0 || i == last || j == last)
            {
                GatherFolded(face, i, j, cells);
                return;
            }

            at = (((face * _size) + j) * _size) + i;
        }
        else
        {
            var x = i - _grid.Left;
            var y = j - _grid.Bottom;
            if (face != _grid.Face || i == 0 || j == 0 || i == last || j == last || x < 1 || y < 1 || x >= _stride - 1 || y >= _stride - 1)
            {
                GatherFolded(face, i, j, cells);
                return;
            }

            at = (y * _stride) + x;
        }

        var values = _values;
        cells[0] = values[at - _stride - 1];
        cells[1] = values[at - _stride];
        cells[2] = values[at - _stride + 1];
        cells[3] = values[at - 1];
        cells[4] = values[at];
        cells[5] = values[at + 1];
        cells[6] = values[at + _stride - 1];
        cells[7] = values[at + _stride];
        cells[8] = values[at + _stride + 1];
    }

    private void GatherFolded(int face, int i, int j, Span<double> cells)
    {
        for (var k = 0; k < 9; k++)
        {
            var body = BodyGrid.Number(face, i + (k % 3) - 1, j + (k / 3) - 1, _size);

            // The one cell a corner lacks is only asked for where the corner's mean has all the weight.
            body = body < 0 ? BodyGrid.Number(face, i, j, _size) : body;
            var at = _grid.IndexOfBody(body);
            if (at < 0)
            {
                throw Outside();
            }

            cells[k] = _values[at];
        }
    }

    private ArgumentException Outside() => new($"The direction lies outside this map, which covers {_grid}. Ask Covers first.");

    // The mean of the cells around a cube corner, by their distance.
    private double CornerMean(double3 direction, int corner, out double3 gradient)
    {
        var cells = _corners[corner] ?? throw Outside();
        var sum = 0.0;
        var all = 0.0;
        var sumChange = new double3(0, 0, 0);
        var allChange = new double3(0, 0, 0);
        var directions = cells.Directions;
        for (var k = 0; k < directions.Length; k++)
        {
            var away = direction - directions[k];
            var near = 1 - (Dot(away, away) * _perReach);
            if (near <= 0)
            {
                continue;
            }

            var weight = near * near;
            var change = away * (-4 * near * _perReach);
            sum += weight * cells.Values[k];
            all += weight;
            sumChange += change * cells.Values[k];
            allChange += change;
        }

        var mean = sum / all;
        gradient = AlongGround((sumChange - (allChange * mean)) * (1 / all), direction);
        return mean;
    }

    private (double Min, double Max) InsideACell(NodeId node, int finer)
    {
        var (x, y) = (node.X >> finer, node.Y >> finer);
        var scale = 1.0 / (1L << node.Level);
        if (NearCorner(x) && NearCorner(y))
        {
            var centre = CubeSphere.Direction(node.Face, (node.X + 0.5) * scale, (node.Y + 0.5) * scale);
            var reach = 0.0;
            for (var k = 0; k < 4; k++)
            {
                var chord = CubeSphere.LatticeDirection(node, k & 1, k >> 1, 1) - centre;
                reach = Math.Max(reach, Dot(chord, chord));
            }

            reach = Math.Sqrt(reach);
            if (Math.Sqrt(Math.Max(0, FromCorner(centre, out _))) - reach < Math.Sqrt(_outer))
            {
                // No read lies farther from the centre's than the steepest slope takes it.
                var (low, high) = Cells(node.Face, x, y, 1);
                var value = Sample(centre);
                var far = SteepestSlope * (high - low) * reach * _size / CornerCell;
                return (Math.Max(low, value - far), Math.Min(high, value + far));
            }
        }

        // The Node as a rectangle of the cells' own coordinates. The bend is monotone in both coordinates, so the Node's
        // corners bound it. A hair more on each side takes in directions that round to the next Node.
        var (s0, s1) = (node.X * scale, (node.X + 1) * scale);
        var (t0, t1) = (node.Y * scale, (node.Y + 1) * scale);
        var (left, right) = Bent(s0, s1, t0, t1);
        var (bottom, top) = Bent(t0, t1, s0, s1);
        const double Hair = 1e-9;
        left = Math.Max(0, (left * _size) - Hair);
        right = Math.Min(_size, (right * _size) + Hair);
        bottom = Math.Max(0, (bottom * _size) - Hair);
        top = Math.Min(_size, (top * _size) + Hair);
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        Span<double> cells = stackalloc double[9];
        for (var j = (int)bottom; j <= Math.Min((int)top, _size - 1); j++)
        {
            for (var i = (int)left; i <= Math.Min((int)right, _size - 1); i++)
            {
                // The rectangle may lie over the border of two cells, and each has a spline of its own.
                Gather(node.Face, i, j, cells);
                Hull(
                    cells,
                    Math.Max(left - i, 0) - 0.5,
                    Math.Min(right - i, 1) - 0.5,
                    Math.Max(bottom - j, 0) - 0.5,
                    Math.Min(top - j, 1) - 0.5,
                    ref min,
                    ref max);
            }
        }

        return (min, max);
    }

    // The least and greatest face coordinate a read uses for one from a0 to a1, with the other one from b0 to b1.
    private (double Min, double Max) Bent(double a0, double a1, double b0, double b1)
    {
        var toEdge0 = 1 - Math.Abs(ToCube(b0));
        var toEdge1 = 1 - Math.Abs(ToCube(b1));
        if (Math.Min(toEdge0, toEdge1) >= _band)
        {
            return (a0, a1);
        }

        // The nearer to an edge, the more the coordinate is drawn to the face's middle.
        var most = Shrink(Math.Min(toEdge0, toEdge1));
        var least = Shrink(Math.Max(toEdge0, toEdge1));
        var u0 = ToCube(a0);
        var u1 = ToCube(a1);
        return (ToFace(Math.Min(u0 * most, u0 * least)), ToFace(Math.Max(u1 * most, u1 * least)));
    }

    private double Shrink(double toEdge) => toEdge >= _band ? 1 : 1 / (1 + (_bend * (_band - toEdge) * (_band - toEdge)));

    // Bounds the spline over part of a cell: a read there is a mean of nine control values, each the spline with every
    // square in its weights taken apart into two factors, one at either end.
    private static void Hull(ReadOnlySpan<double> cells, double x0, double x1, double y0, double y1, ref double min, ref double max)
    {
        for (var q = 0; q < 3; q++)
        {
            var (c, d) = (q == 2 ? y1 : y0, q == 0 ? y0 : y1);
            var (w0, w1, w2) = (0.5 * (0.5 - c) * (0.5 - d), 0.75 - (c * d), 0.5 * (0.5 + c) * (0.5 + d));
            for (var p = 0; p < 3; p++)
            {
                var (a, b) = (p == 2 ? x1 : x0, p == 0 ? x0 : x1);
                var (v0, v1, v2) = (0.5 * (0.5 - a) * (0.5 - b), 0.75 - (a * b), 0.5 * (0.5 + a) * (0.5 + b));
                var control = (w0 * ((v0 * cells[0]) + (v1 * cells[1]) + (v2 * cells[2])))
                    + (w1 * ((v0 * cells[3]) + (v1 * cells[4]) + (v2 * cells[5])))
                    + (w2 * ((v0 * cells[6]) + (v1 * cells[7]) + (v2 * cells[8])));
                min = Math.Min(min, control);
                max = Math.Max(max, control);
            }
        }
    }

    private bool NearCorner(int cell) => cell < 4 || cell >= _size - 4;

    // The lowest and highest value of a square of cells and the rows around it that its reads can use.
    private (float Min, float Max) Cells(int face, int x, int y, int side)
    {
        var min = float.PositiveInfinity;
        var max = float.NegativeInfinity;
        for (var j = y - Spread; j < y + side + Spread; j++)
        {
            for (var i = x - Spread; i < x + side + Spread; i++)
            {
                var body = BodyGrid.Number(face, i, j, _size);
                if (body >= 0)
                {
                    var value = _values[_grid.IndexOfBody(body)];
                    min = Math.Min(min, value);
                    max = Math.Max(max, value);
                }
            }
        }

        return (min, max);
    }

    private (float Min, float Max)[][] MakeTables()
    {
        // Squares the tables cover: the six faces, or what a window is about.
        var (squares, side) = _grid.IsWhole ? (6, _size) : (1, _grid.Side - (2 * _grid.Rows));
        if (!_grid.IsWhole && (!BitOperations.IsPow2(side) || side < 1 << FirstTable || _grid.Rows < Spread))
        {
            return [];
        }

        var tables = new (float Min, float Max)[BitOperations.Log2((uint)side) - FirstTable + 1][];
        for (var level = 0; level < tables.Length; level++)
        {
            var block = 1 << (FirstTable + level);
            var across = side / block;
            var table = tables[level] = new (float Min, float Max)[squares * across * across];
            for (var k = 0; k < table.Length; k++)
            {
                var (square, row, column) = (k / (across * across), k / across % across, k % across);
                if (level == 0)
                {
                    var (face, left, bottom) = _grid.IsWhole ? (square, 0, 0) : (_grid.Face, _grid.Left + _grid.Rows, _grid.Bottom + _grid.Rows);
                    table[k] = Cells(face, left + (column * block), bottom + (row * block), block);
                    continue;
                }

                var below = tables[level - 1];
                var first = (((square * 2 * across) + (2 * row)) * 2 * across) + (2 * column);
                var (a, b, c, d) = (below[first], below[first + 1], below[first + (2 * across)], below[first + (2 * across) + 1]);
                table[k] = (Math.Min(Math.Min(a.Min, b.Min), Math.Min(c.Min, d.Min)), Math.Max(Math.Max(a.Max, b.Max), Math.Max(c.Max, d.Max)));
            }
        }

        return tables;
    }

    // Whether a Node of 2^log cells a side is a block of the tables, and which.
    private bool InTables(NodeId node, int log, out int block)
    {
        block = 0;
        if (_grid.IsWhole)
        {
            block = (((node.Face << node.Level) + node.Y) << node.Level) + node.X;
            return true;
        }

        var side = _grid.Side - (2 * _grid.Rows);
        var x = (node.X << log) - _grid.Left - _grid.Rows;
        var y = (node.Y << log) - _grid.Bottom - _grid.Rows;
        if (log - FirstTable >= _tables.Length || x < 0 || y < 0 || x >= side || y >= side || ((x | y) & ((1 << log) - 1)) != 0)
        {
            return false;
        }

        block = ((y >> log) * (side >> log)) + (x >> log);
        return true;
    }

    // The squared distance to the nearest cube corner, and which one it is.
    private static double FromCorner(double3 direction, out int corner)
    {
        corner = (direction.X >= 0 ? 1 : 0) | (direction.Y >= 0 ? 2 : 0) | (direction.Z >= 0 ? 4 : 0);
        return 2 - (2 * CornerAxis * (Math.Abs(direction.X) + Math.Abs(direction.Y) + Math.Abs(direction.Z)));
    }

    private static double3 Corner(int corner) =>
        new((corner & 1) != 0 ? CornerAxis : -CornerAxis, (corner & 2) != 0 ? CornerAxis : -CornerAxis, (corner & 4) != 0 ? CornerAxis : -CornerAxis);

    // CubeSphere's faces: their two axes and the way out.
    private static (double3 U, double3 V, double3 Out) Axes(int face) => face switch
    {
        0 => (new double3(0, 1, 0), new double3(0, 0, 1), new double3(1, 0, 0)),
        1 => (new double3(-1, 0, 0), new double3(0, 0, 1), new double3(0, 1, 0)),
        2 => (new double3(-1, 0, 0), new double3(0, -1, 0), new double3(0, 0, 1)),
        3 => (new double3(0, 0, -1), new double3(0, -1, 0), new double3(-1, 0, 0)),
        4 => (new double3(0, 0, -1), new double3(1, 0, 0), new double3(0, -1, 0)),
        _ => (new double3(0, 1, 0), new double3(1, 0, 0), new double3(0, 0, -1)),
    };

    // CubeSphere's projection from a cube coordinate to a face coordinate, and back.
    private static double ToFace(double u) => u >= 0 ? 0.5 * Math.Sqrt(1 + (3 * u)) : 1 - (0.5 * Math.Sqrt(1 - (3 * u)));

    private static double ToCube(double s) => s >= 0.5 ? ((4 * s * s) - 1) * (1.0 / 3.0) : (1 - (4 * (1 - s) * (1 - s))) * (1.0 / 3.0);

    private static double3 AlongGround(double3 vector, double3 direction) => vector - (direction * Dot(vector, direction));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    /// <summary>The cells around one cube corner, in the order of their numbers on the body, so that every map that holds
    /// them adds them up alike.</summary>
    private sealed class CornerCells(double3[] directions, double[] values)
    {
        public double3[] Directions { get; } = directions;

        public double[] Values { get; } = values;

        public static CornerCells? Find(BodyGrid grid, float[] layer, int corner)
        {
            var directions = new double3[3 * CapSide * CapSide];
            var values = new double[directions.Length];
            var towards = Corner(corner);
            var found = 0;
            for (var face = 0; face < 6; face++)
            {
                var (u, v, outward) = Axes(face);
                if (Dot(outward, towards) < 0)
                {
                    continue;
                }

                var (x, y) = (Dot(u, towards) > 0 ? grid.Size - CapSide : 0, Dot(v, towards) > 0 ? grid.Size - CapSide : 0);
                for (var k = 0; k < CapSide * CapSide; k++)
                {
                    var at = grid.IndexOf(face, x + (k % CapSide), y + (k / CapSide));
                    if (at < 0)
                    {
                        return null;
                    }

                    directions[found] = grid.Direction(at);
                    values[found++] = layer[at];
                }
            }

            return new CornerCells(directions, values);
        }
    }
}
