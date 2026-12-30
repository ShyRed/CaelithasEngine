using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>A cross-section of a <see cref="Loft"/>: where its middle lies, which way is up there, and how far the skin reaches.</summary>
/// <param name="Centre">Its middle.</param>
/// <param name="Up">Which way is up in it. Of any length. The cross-section lies as it is drawn: where up isn't square to the Loft, it leans.</param>
/// <param name="Above">How far the skin lies from the middle upwards, in metres.</param>
/// <param name="Below">How far downwards.</param>
/// <param name="Side">How far to either side.</param>
/// <param name="Squareness">From 0, an oval, to 1, nearly a box with round corners.</param>
public readonly record struct Station(Vector3 Centre, Vector3 Up, float Above, float Below, float Side, float Squareness = 0)
{
    /// <summary>A round one.</summary>
    /// <param name="centre">Its middle.</param>
    /// <param name="radius">Its radius, in metres.</param>
    /// <param name="up">
    /// Where <see cref="PartShare.Around"/> starts to count. By default it is carried along the Loft without a twist: from the next Station that
    /// has one, or from +Y at the first, and +X for a Loft that sets out along Y.
    /// </param>
    public static Station Round(Vector3 centre, float radius, Vector3 up = default) => new(centre, up, radius, radius, radius);
}

/// <summary>How a <see cref="Loft"/> ends past its first and last <see cref="Station"/>.</summary>
public enum LoftEnds
{
    /// <summary>With a cap as long as the Station is thin: a leg, a snout, a handle.</summary>
    Round,

    /// <summary>Cut off square at the Station, with a small round edge: the foot of a jug, a post.</summary>
    Flat,
}

/// <summary>How the sizes of a <see cref="Loft"/> run between its Stations.</summary>
public enum LoftLine
{
    /// <summary>Never past the two Stations beside a place: for limbs and whatever has given measures. A widest place gets a soft edge.</summary>
    Held,

    /// <summary>One flowing line, as a potter draws it: for bellies and necks. It may pass a Station's size a little on its way.</summary>
    Flowing,
}

/// <summary>
/// A solid through a row of <see cref="Station"/>s, smooth between them: a trunk, a leg, a root, a jug's body. With one Station it is a
/// ball or an egg.
/// </summary>
/// <remarks>
/// The path bends smoothly through the Stations; between them every size follows a monotone cubic, which never bulges past the two beside it, or one flowing line (<see cref="LoftLine"/>). The field measures within the
/// cross-section a point lies in: right at the skin, and off it only as long as the sizes change gently. Beside a thin stem under a wide head
/// it doesn't see the head, and says more than there is. The mesher knows that and goes by a bound of its own.
/// Immutable; sampling allocates nothing and takes exact arithmetic only.
/// </remarks>
/// <example>
/// <code>
/// var vase = new Loft([Station.Round(new(0, 0, 0), 0.05f), Station.Round(new(0, 0.12f, 0), 0.09f), Station.Round(new(0, 0.25f, 0), 0.04f)], LoftEnds.Flat);
/// </code>
/// </example>
[Deterministic]
public sealed class Loft : IShapeField, IShapeClearance
{
    /// <summary>The most Stations a Loft has.</summary>
    public const int MaxStations = 64;

    // Straight pieces a span is searched in, before the place is refined on the curve itself.
    private const int Steps = 4;

    // Per Station: its middle, its up, above, below, side and squareness; and how each changes there per metre.
    private const int Values = 10;

    private readonly double[] _values;
    private readonly double[] _slopes;
    private readonly double[] _lengths;
    private readonly int _stations;
    private readonly bool _isFlat;
    private readonly double _edge;
    private readonly bool _isFlowing;

    // The ends of the straight pieces: where each lies, the mean reach of the skin there, the way square to the cross-section, and
    // how far its farthest corner reaches.
    private const int PathValues = 8;
    private readonly double[] _path;
    private readonly int _pieces;

    /// <summary>A Loft through these Stations.</summary>
    /// <param name="stations">One to <see cref="MaxStations"/> Stations, in order.</param>
    /// <param name="ends">How it ends.</param>
    /// <param name="line">How its sizes run between the Stations.</param>
    /// <param name="edge">
    /// How round the edges of flat ends are, in metres; a tenth of the thinner end's reach by default. An edge sharper than half a Cell comes out ragged.
    /// </param>
    /// <exception cref="ArgumentException">There are none or too many, two lie in one place, or an up runs along the Loft.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A size is not above zero, or a squareness not from 0 to 1.</exception>
    public Loft(ReadOnlySpan<Station> stations, LoftEnds ends = LoftEnds.Round, LoftLine line = LoftLine.Held, float? edge = null)
    {
        if (stations.Length is 0 or > MaxStations)
        {
            throw new ArgumentException($"A Loft has 1 to {MaxStations} Stations, not {stations.Length}.", nameof(stations));
        }

        (_stations, _isFlat, _isFlowing) = (stations.Length, ends == LoftEnds.Flat, line == LoftLine.Flowing);
        _values = new double[_stations * Values];
        for (var i = 0; i < _stations; i++)
        {
            ref readonly var s = ref stations[i];
            if (!(s.Above > 0 && s.Below > 0 && s.Side > 0) || !float.IsFinite(s.Above + s.Below + s.Side + s.Centre.X + s.Centre.Y + s.Centre.Z + s.Up.X + s.Up.Y + s.Up.Z))
            {
                throw new ArgumentOutOfRangeException(nameof(stations), s, $"Station {i}: Above, Below and Side are above zero, and everything is finite. For a point, end with a small size.");
            }

            if (!(s.Squareness >= 0 && s.Squareness <= 1))
            {
                throw new ArgumentOutOfRangeException(nameof(stations), s.Squareness, $"Station {i}: Squareness is 0, an oval, to 1, nearly a box.");
            }

            var v = _values.AsSpan(i * Values, Values);
            (v[0], v[1], v[2]) = (s.Centre.X, s.Centre.Y, s.Centre.Z);
            (v[6], v[7], v[8], v[9]) = (s.Above, s.Below, s.Side, s.Squareness);
        }

        if (edge is { } given && !(given >= 0 && float.IsFinite(given)))
        {
            throw new ArgumentOutOfRangeException(nameof(edge), edge, "How round an edge is, is 0 or more, in metres.");
        }

        var thinner = Math.Min(Least(stations[0]), Least(stations[^1]));
        if (edge > thinner)
        {
            throw new ArgumentOutOfRangeException(nameof(edge), edge, $"An edge is at most as round as the thinner end reaches, {thinner} m.");
        }

        _edge = edge ?? (0.1 * thinner);
        _lengths = new double[Math.Max(_stations - 1, 1)];
        for (var i = 0; i + 1 < _stations; i++)
        {
            var a = _values.AsSpan(i * Values, 3);
            var b = _values.AsSpan((i + 1) * Values, 3);
            _lengths[i] = Length(b[0] - a[0], b[1] - a[1], b[2] - a[2]);
            if (!(_lengths[i] > 1e-6))
            {
                throw new ArgumentException($"Stations {i} and {i + 1} lie in one place; move them apart or leave one out.", nameof(stations));
            }
        }

        _slopes = new double[_stations * Values];
        for (var k = 0; k < 3; k++)
        {
            Slopes(k);
        }

        // Each up at unit length; then how it turns. It lies in the cross-section as given, so the section leans if it does. Where none is
        // given it is carried along from a neighbour that has one: chosen for each Station by itself, two could look opposite ways.
        var own = 0;
        while (own < _stations && stations[own].Up == default)
        {
            own++;
        }

        var from = own == _stations ? 0 : own;
        for (var i = from; i < _stations; i++)
        {
            SetUp(i, stations[i].Up, i == from ? -1 : i - 1);
        }

        for (var i = from - 1; i >= 0; i--)
        {
            SetUp(i, default, i + 1);
        }

        for (var k = 3; k < Values; k++)
        {
            Slopes(k);
        }

        _pieces = Math.Max(1, (_stations - 1) * Steps);
        _path = new double[(_pieces + 1) * PathValues];
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        Span<double> at = stackalloc double[Values];
        Span<double> slope = stackalloc double[Values];
        var margin = 0.0;
        for (var i = 0; i <= _pieces; i++)
        {
            At(_stations == 1 ? 0 : i / (double)Steps, at, slope);
            var node = _path.AsSpan(i * PathValues, PathValues);

            // Looked at here too, as between two Stations an up can swing through the Loft's own way, or two that look apart cancel out.
            var (tall, straight) = (Length(at[3], at[4], at[5]), Length(slope[0], slope[1], slope[2]));
            var lean = _stations == 1 ? at[5] / tall : ((at[3] * slope[0]) + (at[4] * slope[1]) + (at[5] * slope[2])) / (tall * straight);
            if (!(tall > 0.3 && Math.Abs(lean) < 0.95))
            {
                throw new ArgumentException($"Between Stations {i / Steps} and {Math.Min((i / Steps) + 1, _stations - 1)} the up runs along the Loft or turns over. Point it across at both, alike, or leave it out at all of them.", nameof(stations));
            }

            (node[0], node[1], node[2], node[3]) = (at[0], at[1], at[2], ((0.5 * (at[6] + at[7])) + at[8]) / 2);
            (node[4], node[5], node[6]) = Ahead(at, slope);
            var most = Math.Max(at[8], Math.Max(at[6], at[7]));
            if (!(Math.Min(at[8], Math.Min(at[6], at[7])) > 0))
            {
                throw new ArgumentException($"The flowing line drops to nothing after Station {i / Steps}: put a Station more there, or hold the line.", nameof(stations));
            }

            // The curve leaves its straight pieces by far less than an eighth of one.
            margin = i == 0 ? 0 : Length(at[0] - _path[(i - 1) * PathValues], at[1] - _path[((i - 1) * PathValues) + 1], at[2] - _path[((i - 1) * PathValues) + 2]) / 8;
            node[7] = most * (1 + (0.2 * at[9])) * 1.05;
            var reach = (float)(node[7] + margin);
            var centre = new Vector3((float)at[0], (float)at[1], (float)at[2]);
            (min, max) = (Vector3.Min(min, centre - new Vector3(reach)), Vector3.Max(max, centre + new Vector3(reach)));
        }

        Bounds = (min, max);
    }

    /// <inheritdoc/>
    public (Vector3 Min, Vector3 Max) Bounds { get; }

    /// <summary>How long it is from its first Station to its last, in metres, measured straight from one to the next.</summary>
    internal double LengthInMetres
    {
        get
        {
            var sum = 0.0;
            for (var i = 0; i + 1 < _stations; i++)
            {
                sum += _lengths[i];
            }

            return sum;
        }
    }

    /// <inheritdoc/>
    public double Distance(double x, double y, double z)
    {
        if (_stations == 1)
        {
            return ToSkin(0, x, y, z);
        }

        // The cross-section the point lies in: ahead of one, behind the next. Where a bend is tighter than the Loft is thick, sections cross
        // and it may lie in several; then the one counts whose skin is nearest. Where it only comes close to lying in one, that one counts by how
        // close, or the skin would jump where two sections part.
        var best = double.MaxValue;
        var nearest = double.MaxValue;
        var (before, here) = (0.0, ToNode(0, x, y, z, ref nearest));
        if (here < 0)
        {
            best = ToSkin(0, x, y, z);
        }

        for (var i = 1; i <= _pieces; i++)
        {
            var next = ToNode(i, x, y, z, ref nearest);
            if (here >= 0 && next < 0)
            {
                best = Math.Min(best, ToSkin(Foot((i - 1 + (here / (here - next))) / Steps, x, y, z), x, y, z));
            }
            else if (i > 1 && before * here > 0 && here * next > 0 && Math.Abs(here) <= Math.Abs(before) && Math.Abs(here) <= Math.Abs(next))
            {
                // The lowest place of the parabola through the three.
                var bend = before - (2 * here) + next;
                var off = bend * here > 0 ? Math.Clamp((before - next) / (2 * bend), -1, 1) : 0;
                best = Math.Min(best, ToSkin((i - 1 + off) / Steps, x, y, z));
            }

            (before, here) = (here, next);
        }

        if (here >= 0)
        {
            best = Math.Min(best, ToSkin(_stations - 1, x, y, z));
        }

        // The skin is never farther than the path.
        return Math.Min(best, nearest);
    }

    /// <inheritdoc/>
    /// <remarks>Each piece lies in a ball about its middle.</remarks>
    double IShapeClearance.Clear(double x, double y, double z)
    {
        var clear = double.MaxValue;
        for (var i = 0; i < _pieces; i++)
        {
            var (a, b) = (i * PathValues, (_stations == 1 ? i : i + 1) * PathValues);
            var (hx, hy, hz) = ((_path[b] - _path[a]) / 2, (_path[b + 1] - _path[a + 1]) / 2, (_path[b + 2] - _path[a + 2]) / 2);
            var half = Length(hx, hy, hz);
            clear = Math.Min(clear, Length(x - _path[a] - hx, y - _path[a + 1] - hy, z - _path[a + 2] - hz) - (1.25 * half) - Math.Max(_path[a + 7], _path[b + 7]));
        }

        return clear;
    }

    /// <summary>A place on its skin, or a little off it: where a <see cref="Sheet"/> is laid as a garment, a band or bark.</summary>
    /// <param name="along">Which cross-section, in Stations: 2.5 is halfway between the third and the fourth. Past an end it is that end.</param>
    /// <param name="around">Where round it, in radians from up towards the side: as <see cref="PartShare.Around"/>.</param>
    /// <param name="outside">How far outside the skin, in metres, measured within the cross-section; below 0 inside.</param>
    /// <exception cref="ArgumentOutOfRangeException">It lies deeper inside than the Loft is thick there.</exception>
    public Vector3 Skin(float along, float around, float outside = 0)
    {
        Span<double> v = stackalloc double[Values];
        Span<double> slope = stackalloc double[Values];
        At(Math.Clamp((double)along, 0, _stations - 1), v, slope);
        var (nx, ny, nz) = Ahead(v, slope);
        var (ux, uy, uz) = Unit(v[3], v[4], v[5]);
        var (wx, wy, wz) = ((ny * uz) - (nz * uy), (nz * ux) - (nx * uz), (nx * uy) - (ny * ux));
        var (up, side) = (DetMath.Cos(around), DetMath.Sin(around));
        var (a, b) = ((up >= 0 ? v[6] : v[7]) + outside, v[8] + outside);
        if (!(a > 0 && b > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(outside), outside, $"The Loft is only {Math.Min(a, b) - outside} m thick at along {along}.");
        }

        // The form of a cross-section grows evenly from its middle, so how far the skin lies that way is one over what it gives at one metre.
        var (x2, y2) = (up * up / (a * a), side * side / (b * b));
        var oval = Math.Sqrt(x2 + y2);
        var far = 1 / (oval + ((Math.Sqrt(Math.Sqrt((x2 * x2) + (y2 * y2))) - oval) * v[9]));
        (up, side) = (up * far, side * far);
        return new Vector3((float)(v[0] + (up * ux) + (side * wx)), (float)(v[1] + (up * uy) + (side * wy)), (float)(v[2] + (up * uz) + (side * wz)));
    }

    /// <summary>Where along and around it a point lies: along in Stations, so 2.5 is halfway between the third and the fourth.</summary>
    /// <remarks>
    /// On the inner side of a bend two places are equally near, and the nearest one jumps from one to the other. So all places count
    /// that lie within a third of its thickness of being nearest, the nearer the more.
    /// </remarks>
    internal (double Along, double Around) Place(double x, double y, double z)
    {
        Span<double> at = stackalloc double[Values];
        Span<double> slope = stackalloc double[Values];
        var (along, around, _) = Place(x, y, z, at, slope);
        return (along, around);
    }

    /// <summary>The same place in metres: how far along, past an end too; around, in radians; how far the skin lies from the path there on average; and the way it runs.</summary>
    internal (float Metres, float Around, float Reach, Vector3 Ahead) Lies(double x, double y, double z)
    {
        Span<double> at = stackalloc double[Values];
        Span<double> slope = stackalloc double[Values];
        var (t, around, past) = Place(x, y, z, at, slope);
        var metres = past;
        for (var i = 0; i + 1 < _stations && i < t; i++)
        {
            metres += Math.Min(t - i, 1) * _lengths[i];
        }

        var (nx, ny, nz) = Ahead(at, slope);
        return ((float)metres, (float)around, (float)(((0.5 * (at[6] + at[7])) + at[8]) / 2), new Vector3((float)nx, (float)ny, (float)nz));
    }

    // Where it lies, with the cross-section there, and how far ahead of that it is: 0 but for the last step's error, and past an end.
    private (double Along, double Around, double Past) Place(double x, double y, double z, Span<double> at, Span<double> slope)
    {
        var (best, thick) = (double.MaxValue, 0.0);
        for (var i = 0; i < _pieces; i++)
        {
            var (d, along) = ToPiece(i, x, y, z);
            if (d < best)
            {
                (best, thick) = (d, _path[(i * PathValues) + 3] + (_stations == 1 ? 0 : along * (_path[((i + 1) * PathValues) + 3] - _path[(i * PathValues) + 3])));
            }
        }

        var (sum, places) = (0.0, 0.0);
        for (var i = 0; _stations > 1 && i < _pieces; i++)
        {
            var (d, along) = ToPiece(i, x, y, z);
            var share = ShapeMaths.Smooth(1 - ((d - best) / (0.35 * thick))) * _lengths[i / Steps];
            (sum, places) = (sum + share, places + (share * (i + along) / Steps));
        }

        var t = sum > 0 ? places / sum : 0;
        At(t, at, slope);
        if (_stations > 1)
        {
            // One step towards the cross-section it lies in, which matters where that leans. More would jump again in a bend.
            t = Nearer(t, at, slope, x, y, z);
            At(t, at, slope);
        }

        var (up, side, past) = Across(at, slope, x, y, z);
        return (t, DetMath.Atan2(side, up), past);
    }

    /// <summary>How thick it is at its thinnest, more than <paramref name="end"/> metres from either end, and at which place along it.</summary>
    /// <param name="end">How much of each end to leave out.</param>
    /// <param name="swell">How much thicker something else makes it at a place on its path.</param>
    /// <param name="isBuried">Whether a place on its path lies so deep in something else that it doesn't matter there.</param>
    internal (double Thickness, double Along) Thinnest(double end, Func<double3, double> swell, Func<double3, bool> isBuried)
    {
        var (least, at, from, length) = (double.MaxValue, 0.0, 0.0, LengthInMetres);
        Span<double> v = stackalloc double[Values];
        for (var i = 0; i <= _pieces; i++)
        {
            var t = _stations == 1 ? 0 : i / (double)Steps;
            At(t, v, default);
            var place = new double3(v[0], v[1], v[2]);
            var thick = Math.Min(v[6] + v[7], 2 * v[8]) + swell(place);
            if (thick < least && (length <= 2 * end || (from >= end && length - from >= end)) && !isBuried(place))
            {
                (least, at) = (thick, t);
            }

            from += _stations == 1 ? 0 : _lengths[Math.Min(i / Steps, _stations - 2)] / Steps;
        }

        // One with flat ends may be a disc, thinner along than across.
        At(0.5 * (_stations - 1), v, default);
        var middle = new double3(v[0], v[1], v[2]);
        return _isFlat && _stations > 1 && length + swell(middle) < least && !isBuried(middle) ? (length + swell(middle), 0.5 * (_stations - 1)) : (least, at);
    }

    // How far a point lies ahead of the cross-section at a piece's end; and whether that end is the nearest so far.
    private double ToNode(int i, double x, double y, double z, ref double nearest)
    {
        var p = _path.AsSpan(i * PathValues, PathValues);
        var (rx, ry, rz) = (x - p[0], y - p[1], z - p[2]);
        nearest = Math.Min(nearest, Length(rx, ry, rz));
        return (rx * p[4]) + (ry * p[5]) + (rz * p[6]);
    }

    // How far a straight piece of the path lies, and how far along the piece.
    private (double Distance, double Along) ToPiece(int i, double x, double y, double z)
    {
        var p = _path.AsSpan(i * PathValues, _stations == 1 ? PathValues : 2 * PathValues);
        var (rx, ry, rz) = (x - p[0], y - p[1], z - p[2]);
        if (_stations == 1)
        {
            return (Length(rx, ry, rz), 0);
        }

        var (dx, dy, dz) = (p[PathValues] - p[0], p[PathValues + 1] - p[1], p[PathValues + 2] - p[2]);
        var t = Math.Clamp(((rx * dx) + (ry * dy) + (rz * dz)) / ((dx * dx) + (dy * dy) + (dz * dz)), 0, 1);
        return (Length(rx - (t * dx), ry - (t * dy), rz - (t * dz)), t);
    }

    // The place whose cross-section a point lies in, from a place close by: Newton's method on how far the point lies ahead of it.
    private double Foot(double t, double x, double y, double z)
    {
        // Only the path and the up.
        Span<double> at = stackalloc double[6];
        Span<double> slope = stackalloc double[6];
        for (var k = 0; k < 10; k++)
        {
            At(t, at, slope);
            var next = Nearer(t, at, slope, x, y, z);
            if (Math.Abs(next - t) < 1e-6)
            {
                break;
            }

            t = next;
        }

        return t;
    }

    // One step of it, no longer than a piece.
    private double Nearer(double t, ReadOnlySpan<double> at, ReadOnlySpan<double> slope, double x, double y, double z)
    {
        const double Step = 1.0 / Steps;
        var (nx, ny, nz) = Ahead(at, slope);
        var speed = (slope[0] * nx) + (slope[1] * ny) + (slope[2] * nz);
        if (!(speed > 1e-9))
        {
            return t;
        }

        var ahead = ((x - at[0]) * nx) + ((y - at[1]) * ny) + ((z - at[2]) * nz);
        return Math.Clamp(t + Math.Clamp(ahead / (speed * _lengths[Math.Min((int)t, _stations - 2)]), -Step, Step), 0, _stations - 1);
    }

    // How far the skin lies from a point whose place along the Loft is known: right to first order at the skin.
    private double ToSkin(double t, double x, double y, double z)
    {
        Span<double> v = stackalloc double[Values];
        Span<double> slope = stackalloc double[Values];
        At(t, v, slope);
        var (up, side, along) = Across(v, slope, x, y, z);
        var isAbove = up >= 0;
        var (a, b) = (isAbove ? v[6] : v[7], v[8]);
        var least = Math.Min(Math.Min(v[6], v[7]), b);

        // Past an end the point lies ahead of its place, and a round end is an egg; a flat one has a lid. Elsewhere it lies ahead only where it
        // is in no cross-section but close to one, which then is a lens a quarter as thick: the round edge of a fold.
        var isPast = _stations == 1 || (t <= 0 && along < 0) || (t >= _stations - 1 && along > 0);
        var deep = isPast ? least : 0.25 * least;
        var (px, py, pz) = (up / a, side / b, isPast && _isFlat ? 0 : along / deep);
        var (x2, y2, z2) = (px * px, py * py, pz * pz);
        var oval = Math.Sqrt(x2 + y2 + z2);
        if (oval < 1e-9)
        {
            // On the path itself.
            return _isFlat && _stations > 1 ? WithLids(-least, t, x, y, z) : -least;
        }

        var box = Math.Sqrt(Math.Sqrt((x2 * x2) + (y2 * y2) + (z2 * z2)));
        var square = v[9];
        var out_ = oval + ((box - oval) * square);

        // How fast that grows per metre: across, and along where the Loft widens.
        var ovalAcross = Length(px / a, py / b, pz / deep) / oval;
        var cube = box * box * box;
        var boxAcross = Length(px * x2 / a, py * y2 / b, pz * z2 / deep) / cube;
        var across = ovalAcross + ((boxAcross - ovalAcross) * square);
        // The latter fades past an end; were it left out there at once, the distance would jump at the end's plane, away from the skin.
        var lengthwise = (isPast ? ShapeMaths.Smooth(1 - (Math.Abs(along) / least)) : 1) * ((x2 * slope[isAbove ? 6 : 7] / a) + (y2 * slope[8] / b)) / oval;
        var d = Math.Max((out_ - 1) / Math.Sqrt((across * across) + (lengthwise * lengthwise)), -least);
        return _isFlat && _stations > 1 ? WithLids(d, t, x, y, z) : d;
    }

    // A flat end cuts off what lies ahead of it. Only near an end: a Loft that turns back on itself passes its own end's plane further on.
    private double WithLids(double d, double t, double x, double y, double z)
    {
        var lid = double.MinValue;
        lid = t <= 1 ? Math.Max(lid, -ToEnd(0, x, y, z)) : lid;
        lid = t >= _stations - 2 ? Math.Max(lid, ToEnd(_stations - 1, x, y, z)) : lid;
        if (d > 0 && lid > 0)
        {
            return Math.Sqrt((d * d) + (lid * lid));
        }

        // The round edge lies inside both, so it is taken off there and fades out before the open air.
        var most = Math.Max(d, lid);
        return _edge > 0 ? most + (ShapeMaths.Fillet(d - lid, _edge) * ShapeMaths.Smooth(1 - (most / _edge))) : most;
    }

    // How far a point lies ahead of an end's Station.
    private double ToEnd(int station, double x, double y, double z)
    {
        Span<double> v = stackalloc double[Values];
        Span<double> slope = stackalloc double[Values];
        At(station, v, slope);
        return Across(v, slope, x, y, z).Along;
    }

    // A point as seen from a cross-section: up in it, to its side (ahead × up) and ahead of it.
    private (double Up, double Side, double Along) Across(ReadOnlySpan<double> v, ReadOnlySpan<double> slope, double x, double y, double z)
    {
        var (rx, ry, rz) = (x - v[0], y - v[1], z - v[2]);
        var (nx, ny, nz) = Ahead(v, slope);
        var (ux, uy, uz) = Unit(v[3], v[4], v[5]);
        var (wx, wy, wz) = ((ny * uz) - (nz * uy), (nz * ux) - (nx * uz), (nx * uy) - (ny * ux));
        return ((rx * ux) + (ry * uy) + (rz * uz), (rx * wx) + (ry * wy) + (rz * wz), (rx * nx) + (ry * ny) + (rz * nz));
    }

    // Square to a cross-section: the way the Loft runs there, less what of it runs along up.
    private (double X, double Y, double Z) Ahead(ReadOnlySpan<double> v, ReadOnlySpan<double> slope)
    {
        var (tx, ty, tz) = _stations == 1 ? (0, 0, 1) : (slope[0], slope[1], slope[2]);
        var (ux, uy, uz) = Unit(v[3], v[4], v[5]);
        var lean = (tx * ux) + (ty * uy) + (tz * uz);
        return Unit(tx - (lean * ux), ty - (lean * uy), tz - (lean * uz));
    }

    // As many values at a place as there is room for, by cubic Hermite, and how they change per metre there.
    private void At(double t, Span<double> values, Span<double> slopes)
    {
        if (_stations == 1)
        {
            _values.CopyTo(values);
            slopes.Clear();
            return;
        }

        var i = Math.Min((int)t, _stations - 2);
        var (s, length) = (t - i, _lengths[i]);
        var (s2, s3) = (s * s, s * s * s);
        var (h00, h10, h01, h11) = ((2 * s3) - (3 * s2) + 1, (s3 - (2 * s2) + s) * length, (3 * s2) - (2 * s3), (s3 - s2) * length);
        var (d00, d10, d11) = (6 * (s2 - s) / length, (3 * s2) - (4 * s) + 1, (3 * s2) - (2 * s));
        var p = _values.AsSpan(i * Values, Values);
        var q = _values.AsSpan((i + 1) * Values, Values);
        var m = _slopes.AsSpan(i * Values, Values);
        var n = _slopes.AsSpan((i + 1) * Values, Values);
        for (var k = 0; k < values.Length; k++)
        {
            values[k] = (h00 * p[k]) + (h10 * m[k]) + (h01 * q[k]) + (h11 * n[k]);
        }

        for (var k = 0; k < slopes.Length; k++)
        {
            slopes[k] = (d00 * (p[k] - q[k])) + (d10 * m[k]) + (d11 * n[k]);
        }
    }

    // One Station's up: as given, or carried from a neighbour, or for the very first one square to the Loft from +Y, from +X for one along Y.
    private void SetUp(int station, Vector3 up, int from)
    {
        var (tx, ty, tz) = Way(station);
        var (ux, uy, uz) = Unit(up.X, up.Y, up.Z);
        if (up == default)
        {
            if (from >= 0)
            {
                // Wang, Jüttler, Zheng and Liu (2008), "Computation of rotation minimizing frames": two reflections.
                var (a, b) = (from * Values, station * Values);
                (ux, uy, uz) = (_values[a + 3], _values[a + 4], _values[a + 5]);
                var way = Way(from);
                (ux, uy, uz, way.X, way.Y, way.Z) = Reflect(ux, uy, uz, way.X, way.Y, way.Z, _values[b] - _values[a], _values[b + 1] - _values[a + 1], _values[b + 2] - _values[a + 2]);
                (ux, uy, uz, _, _, _) = Reflect(ux, uy, uz, way.X, way.Y, way.Z, tx - way.X, ty - way.Y, tz - way.Z);
            }
            else
            {
                (ux, uy, uz) = Math.Abs(ty) > 0.9 ? (1.0, 0.0, 0.0) : (0.0, 1.0, 0.0);
            }

            var lean = (ux * tx) + (uy * ty) + (uz * tz);
            (ux, uy, uz) = Unit(ux - (lean * tx), uy - (lean * ty), uz - (lean * tz));
        }

        (_values[(station * Values) + 3], _values[(station * Values) + 4], _values[(station * Values) + 5]) = (ux, uy, uz);

        (double X, double Y, double Z) Way(int i) => _stations == 1 ? (0, 0, 1) : Unit(_slopes[i * Values], _slopes[(i * Values) + 1], _slopes[(i * Values) + 2]);

        // Two vectors mirrored on the plane square to a third.
        static (double, double, double, double, double, double) Reflect(double ux, double uy, double uz, double tx, double ty, double tz, double x, double y, double z)
        {
            var square = (x * x) + (y * y) + (z * z);
            if (square < 1e-18)
            {
                return (ux, uy, uz, tx, ty, tz);
            }

            var (u, t) = (2 * ((ux * x) + (uy * y) + (uz * z)) / square, 2 * ((tx * x) + (ty * y) + (tz * z)) / square);
            return (ux - (u * x), uy - (u * y), uz - (u * z), tx - (t * x), ty - (t * y), tz - (t * z));
        }
    }

    // One value's slope at every Station. A size's is such that the cubic between two never leaves them: Fritsch and Butland's weighted
    // harmonic mean, and at the ends a parabola's slope, held back the same way. The path and the up take the parabola through three
    // Stations everywhere, or a bend would depend on how it lies to the axes.
    private void Slopes(int k)
    {
        if (_stations == 1)
        {
            return;
        }

        double Rise(int i) => (_values[((i + 1) * Values) + k] - _values[(i * Values) + k]) / _lengths[i];
        var isSize = k >= 6;
        if (_stations == 2)
        {
            _slopes[k] = _slopes[Values + k] = Rise(0);
            return;
        }

        if (isSize && _isFlowing && k < 9)
        {
            Flow(k);
            return;
        }

        for (var i = 1; i + 1 < _stations; i++)
        {
            var (a, b, la, lb) = (Rise(i - 1), Rise(i), _lengths[i - 1], _lengths[i]);
            var (wa, wb) = ((2 * lb) + la, lb + (2 * la));
            _slopes[(i * Values) + k] = !isSize ? ((lb * a) + (la * b)) / (la + lb) : a * b <= 0 ? 0 : (wa + wb) / ((wa / a) + (wb / b));
        }

        _slopes[k] = End(Rise(0), Rise(1), _lengths[0], _lengths[1]);
        _slopes[((_stations - 1) * Values) + k] = End(Rise(_stations - 2), Rise(_stations - 3), _lengths[_stations - 2], _lengths[_stations - 3]);

        double End(double near, double next, double nearLength, double nextLength)
        {
            var slope = ((((2 * nearLength) + nextLength) * near) - (nearLength * next)) / (nearLength + nextLength);
            return !isSize ? slope : slope * near <= 0 ? 0 : near * next <= 0 && Math.Abs(slope) > 3 * Math.Abs(near) ? 3 * near : slope;
        }
    }

    // The slopes of the natural cubic spline, whose bend changes nowhere at once: three in a row hang together at every Station, solved from
    // the first to the last and back.
    private void Flow(int k)
    {
        Span<double> upper = stackalloc double[MaxStations];
        double Rise(int i) => (_values[((i + 1) * Values) + k] - _values[(i * Values) + k]) / _lengths[i];
        for (var i = 0; i < _stations; i++)
        {
            var before = i > 0 ? 1 / _lengths[i - 1] : 0;
            var after = i + 1 < _stations ? 1 / _lengths[i] : 0;
            var right = 3 * ((i > 0 ? Rise(i - 1) * before : 0) + (i + 1 < _stations ? Rise(i) * after : 0));
            var pivot = (2 * (before + after)) - (i > 0 ? before * upper[i - 1] : 0);
            upper[i] = after / pivot;
            _slopes[(i * Values) + k] = (right - (i > 0 ? before * _slopes[((i - 1) * Values) + k] : 0)) / pivot;
        }

        for (var i = _stations - 2; i >= 0; i--)
        {
            _slopes[(i * Values) + k] -= upper[i] * _slopes[((i + 1) * Values) + k];
        }
    }

    private static double Least(in Station s) => Math.Min(s.Side, Math.Min(s.Above, s.Below));

    private static double Length(double x, double y, double z) => Math.Sqrt((x * x) + (y * y) + (z * z));

    private static (double X, double Y, double Z) Unit(double x, double y, double z)
    {
        var length = Length(x, y, z);
        return length > 0 ? (x / length, y / length, z / length) : (0, 0, 0);
    }
}
