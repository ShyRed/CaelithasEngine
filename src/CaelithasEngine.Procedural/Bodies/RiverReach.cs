using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How the rivers of a body look for the water they carry: how wide, how deep, and how much they wind.</summary>
/// <remarks>Fitted to Earth's rivers (<c>docs/research/river-shapes.md</c>).</remarks>
[Deterministic]
internal sealed class RiverShape
{
    /// <summary>Widths from one bend to the next on the same side, on average.</summary>
    public const double BendWidths = 12.5;

    // Winding beyond a straight line, times the width in metres, on ground that falls by the middling slope.
    private const double Winding = 29;
    private const double Narrowest = 115;
    private const double MiddlingSlope = 25e-5;
    private const double MostBeyond = 1.4;

    // How much of the difference between stretches lies some 30 cells apart, some 3, and from cell to cell.
    private const double BroadShare = 2.2;
    private const double NearShare = 1.8;
    private const double OwnShare = 1.4;

    // Over how many cells it changes how readily a river splits, and how much.
    private const double LivelyCells = 5;
    private const double LivelySpread = 2.2;

    // The same for how much banks stray, as a power of e, and the most that comes to.
    private const double UnevenSpread = 0.7;
    private const double MostUneven = 2.5;

    // Metres on ground of Earth's heights by which a reach falls that has a waterfall.
    private const double Falls = 400;

    // Metres of the ground's noise from which on it is rugged, and what is left of the bending where there is none: for a wide river, which
    // cuts through, and for a brook, which goes around each hill. In between by width, in metres.
    private const double Rugged = 250;
    private const double LeastBent = 0.12;
    private const double RuggedForABrook = 60;
    private const double LeastBentBrook = 0.6;
    private const double Brook = 30;
    private const double NoBrook = 120;

    private readonly NoiseKey _broad;
    private readonly NoiseKey _near;
    private readonly NoiseKey _unevenBroad;
    private readonly NoiseKey _lively;
    private readonly NoiseKey _unevenNear;
    private readonly Seed _banks;
    private readonly BodyField _strength;
    private readonly double _cells;

    /// <param name="seed">The body's.</param>
    /// <param name="radius">The body's, in metres.</param>
    /// <param name="size">Fine cells along a face.</param>
    /// <param name="scale">Its heights against Earth's (<see cref="HeightLimits.Scale"/>).</param>
    /// <param name="strength">How strong the ground's noise is, in metres: rivers wind more between hills.</param>
    /// <param name="unevenness">As <see cref="Rivers.Unevenness"/>.</param>
    public RiverShape(Seed seed, double radius, int size, double scale, BodyField strength, double unevenness = 0)
    {
        (Scale, Waterfall) = (scale, Falls * scale);
        (Seed, Radius) = (seed.Derive("rivers"), radius);
        (_broad, _near) = (NoiseKey.From(Seed.Derive("winding-broad")), NoiseKey.From(Seed.Derive("winding")));
        _lively = NoiseKey.From(Seed.Derive("lively"));
        (_unevenBroad, _unevenNear) = (NoiseKey.From(Seed.Derive("uneven-broad")), NoiseKey.From(Seed.Derive("uneven")));
        (_banks, Unevenness) = (Seed.Derive("banks"), unevenness);
        _cells = size * (2 / Math.PI);
        (_strength, Bending) = (strength, new SpaceBending(Seed.Derive("bent"), radius, Cell));
    }

    /// <summary>As <see cref="Rivers.Unevenness"/>.</summary>
    public double Unevenness { get; }

    /// <summary>How many times as deep as usual a river is where it is narrowest, at most.</summary>
    public double Deepest => Unevenness > 0 ? RiverBanks.Most : 1;

    /// <summary>Picks what differs from river to river.</summary>
    public Seed Seed { get; }

    /// <summary>The body's radius, in metres.</summary>
    public double Radius { get; }

    /// <summary>The body's heights against Earth's (<see cref="HeightLimits.Scale"/>).</summary>
    public double Scale { get; }

    /// <summary>Cubic metres a second for one unit of <see cref="HeldWaters.WaterOf"/>.</summary>
    public double CubicMetres => CubicMetresOn(Radius);

    /// <summary>How far a reach with a waterfall falls at least, in metres.</summary>
    public double Waterfall { get; }

    /// <summary>The bending of space that takes every river along, so that valleys wind over some kilometres.</summary>
    public SpaceBending Bending { get; }

    /// <summary>A cell's side, in metres.</summary>
    public double Cell => Radius / _cells;

    /// <summary>How much of <see cref="Bending"/> a river takes along at a place: all of it between hills, less on even land. A brook takes more than a
    /// wide river does: of real valleys of brooks less than half run nearly straight for 5 km.</summary>
    /// <param name="place">A unit direction.</param>
    /// <param name="width">The river's, in metres.</param>
    public double BentAt(double3 place, double width)
    {
        var strength = _strength.Sample(place);
        var (wide, brook) = (Math.Clamp(strength / Rugged, LeastBent, 1), Math.Clamp(strength / RuggedForABrook, LeastBentBrook, 1));
        return brook + ((wide - brook) * Math.Clamp((width - Brook) / (NoBrook - Brook), 0, 1));
    }

    /// <summary>From which width on a river is one of the body's large ones (<see cref="HeldWaters"/>), and no region has any of its own to add: 100 m on
    /// Earth.</summary>
    /// <param name="radius">The body's radius, in metres.</param>
    /// <param name="cells">Its coarse cells.</param>
    public static double LargeFrom(double radius, int cells) => WidthOf(Erosion.LargeRiver(cells) * CubicMetresOn(radius));

    private static double CubicMetresOn(double radius) => radius * radius / (Erosion.UnitsPerMetre * (1L << 40) * RainStage.Year);

    /// <summary>A river's width in metres for cubic metres a second (Moody and Troutman 2002).</summary>
    public static double WidthOf(double discharge) => 7.2 * Math.Sqrt(discharge);

    /// <summary>The cubic metres a second of a river so many metres wide.</summary>
    public static double DischargeOf(double width) => width / 7.2 * (width / 7.2);

    /// <summary>A river's mean depth in metres for cubic metres a second.</summary>
    public static double DepthOf(double discharge) => discharge > 0 ? 0.27 * DetMath.Pow(discharge, 0.4) : 0;

    /// <summary>The discharge that is so deep: the other way round.</summary>
    public static double DischargeOfDepth(double depth) => depth > 0 ? DetMath.Pow(depth / 0.27, 2.5) : 0;

    /// <summary>How many times as deep as on average it is where it is deepest, without uneven banks.</summary>
    public const double DeepestPerDepth = 1.5;

    /// <summary>How high its banks stand over the water, by its depth.</summary>
    public static double BanksOf(double depth) => 0.4 + (0.25 * depth);

    /// <summary>How a river's banks stray between two nodes.</summary>
    /// <param name="from">How uneven they are at the upper one (<see cref="UnevenAt"/>), and its fine cell's number.</param>
    /// <param name="to">The lower one's.</param>
    public RiverBanks BanksOf((double Much, int Cell) from, (double Much, int Cell) to) =>
        Unevenness > 0 ? new RiverBanks(_banks.At((ulong)from.Cell), _banks.At((ulong)to.Cell), (from.Much, to.Much)) : default;

    /// <summary>Banks of a side arm, by its own numbers.</summary>
    public RiverBanks BanksOfArm(Seed own, double3 place, int cell) => Unevenness > 0 && UnevenAt(place, cell) is var much ? new RiverBanks(own.At(1), own.At(2), (much, much)) : default;

    /// <summary>How uneven banks are at a node. As with bends a river has even and uneven parts longer than a cell, so this too changes slowly over the
    /// body.</summary>
    /// <param name="place">Where the node stands.</param>
    /// <param name="cell">Its fine cell's number.</param>
    public double UnevenAt(double3 place, int cell)
    {
        var broad = GradientNoise.Sample(_unevenBroad, place * (_cells / 30));
        var near = GradientNoise.Sample(_unevenNear, place * (_cells / 3));
        var own = (2 * _banks.At((ulong)cell).At(ulong.MaxValue).ToUnitDouble()) - 1;
        return Unevenness * Math.Min(DetMath.Exp(UnevenSpread * ((BroadShare * broad) + (NearShare * near) + (OwnShare * own))), MostUneven);
    }

    /// <summary>How readily a large river splits at a place, 0 to 1. Real ones have calm and lively parts of some tens of kilometres, so this changes over some
    /// cells.</summary>
    /// <param name="place">A unit direction.</param>
    public double LivelyAt(double3 place) => Math.Clamp(0.5 + (LivelySpread * GradientNoise.Sample(_lively, place * (_cells / LivelyCells))), 0, 1);

    /// <summary>How far bends swing out to either side at a place, in lengths of a bend. Straight and winding parts of a river are
    /// longer than a cell, so this changes slowly over the body.</summary>
    /// <param name="place">A unit direction.</param>
    /// <param name="cell">The fine cell's number.</param>
    /// <param name="width">The river's, in metres.</param>
    /// <param name="slope">Metres down a metre.</param>
    public double SwingOf(double3 place, ulong cell, double width, double slope)
    {
        var broad = GradientNoise.Sample(_broad, place * (_cells / 30));
        var near = GradientNoise.Sample(_near, place * (_cells / 3));
        var own = (2 * Seed.At(cell).At(2).ToUnitDouble()) - 1;
        var chance = (BroadShare * broad) + (NearShare * near) + (OwnShare * own);
        var steep = Math.Sqrt(Math.Sqrt(MiddlingSlope / Math.Max(slope, MiddlingSlope / 6)));
        var beyond = Math.Min(Winding / Math.Max(width, Narrowest) * steep * DetMath.Exp(chance), MostBeyond);

        // Of a river too wide for a bend in a cell only the course itself winds.
        var fits = Math.Clamp(2 - (BendWidths * width / Cell), 0, 1);
        return fits * Math.Sqrt(2 * beyond * (2 + beyond)) / (2 * Math.PI);
    }
}

/// <summary>A place on a river.</summary>
/// <param name="Direction">The unit direction of the middle of the river.</param>
/// <param name="Level">The water's surface, in metres above the sea.</param>
/// <param name="Discharge">In cubic metres a second.</param>
internal readonly record struct RiverPoint(double3 Direction, double Level, double Discharge)
{
    /// <summary>How many times as wide as its water asks for the river is there (<see cref="RiverBanks"/>), and as many times shallower.</summary>
    public double Swell { get; init; } = 1;

    /// <summary>From bank to bank, in metres.</summary>
    public double Width => RiverShape.WidthOf(Discharge) * Swell;

    /// <summary>In metres, on average over the width.</summary>
    public double Depth => RiverShape.DepthOf(Discharge) / Swell;

    /// <summary>The river's bed, in metres above the sea.</summary>
    public double Bed => Level - Depth;
}

/// <summary>A piece of river from one node to the next one down, bends and all.</summary>
/// <remarks>
/// Between two nodes a river makes a whole number of bends. Each half has a size and a length of its own by a hash, and they lean, so
/// that strong ones close into loops. At a node the river is on its curve again and passes it with a slant that both reaches there
/// know, so the river is smooth and a reach needs nothing of the one before.
/// <para>
/// <b>A side river</b> falls steeply first and flatly last, as real ones do, so that it comes in on the other's valley floor and not on a
/// dam above it. Its bends may touch the other river before they come to the place where it joins: there it <see cref="End">ends</see>.
/// </para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal readonly struct RiverReach
{
    // How far a bend reaches back over itself against how far it swings out.
    private const double Lean = 0.3;

    // By how much bends of one reach are longer or shorter than another's: a power of e.
    private const double BendSpread = 0.6;

    // Shares by which halves of bends differ in size and in length.
    private const double SizeSpread = 0.6;
    private const double LengthSpread = 0.3;

    private const int StepsABend = 12;
    private const int Lanes = 8;

    // Not the shape itself: it has the body's strength of noise with it, and a thread keeps reaches it has laid out for longer than a body is there.
    private readonly SpaceBending _bending;
    private readonly double _radius;
    private readonly double _waterfall;
    private readonly Seed _seed;
    private readonly double3 _a;
    private readonly double3 _b;
    private readonly double3 _c;
    private readonly double3 _d;
    private readonly (double From, double To) _discharge;
    private readonly (double From, double To) _swing;
    private readonly (double From, double To) _bent;
    private readonly bool _joins;

    internal RiverReach(RiverShape shape, Seed seed, double3 a, double3 b, double3 c, double3 d, (double From, double To) level, (double From, double To) discharge, (double From, double To) swing, (double From, double To) bent, bool joins = false)
    {
        (_bending, _radius, _waterfall) = (shape.Bending, shape.Radius, shape.Waterfall);
        (_seed, _a, _b, _c, _d) = (seed, a, b, c, d);
        (Levels, _discharge, _swing, _bent, _joins, End) = (level, discharge, swing, bent, joins, 1);
        var width = RiverShape.WidthOf((discharge.From + discharge.To) / 2);
        var length = RiverShape.BendWidths * DetMath.Exp(BendSpread * ((2 * seed.At(3).ToUnitDouble()) - 1)) * Math.Max(width, 1e-3);
        Bends = Math.Max(1, (int)Math.Round((d - a).Length() * shape.Radius / length));
    }

    /// <summary>Its side arms, down the river (<see cref="RiverNetwork.Arm"/>). What they take is missing in the main one, which this is.</summary>
    internal ReadOnlyMemory<RiverArm> Arms { get; init; }

    /// <summary>How its banks stray.</summary>
    internal RiverBanks Banks { get; init; }

    /// <summary>How far its water may reach beyond where it would with even banks, in metres: by its width and by where its middle lies.</summary>
    public double Strays => LedAside + (Banks.IsAny ? RiverShape.WidthOf(Most) * ((RiverBanks.Most - 1) / 2) : 0);

    /// <summary>How far uneven banks and its arms may lead its middle aside, in metres.</summary>
    public double LedAside
    {
        get
        {
            var most = 0.0;
            foreach (ref readonly var arm in Arms.Span)
            {
                most = Math.Max(most, arm.MostGiven);
            }

            return most + (Banks.IsAny ? RiverShape.WidthOf(Most) * RiverBanks.MostAside : 0);
        }
    }

    /// <summary>The same for each of some stretches of the same length, no less than anywhere on it.</summary>
    [HotPath]
    internal void StraysAt(Span<double> most)
    {
        most.Clear();
        if (Banks.IsAny)
        {
            var width = RiverShape.WidthOf(Most);
            Banks.MostAt(InWidths, Steps, most);
            foreach (ref var stray in most)
            {
                stray *= width;
            }
        }

        foreach (ref readonly var arm in Arms.Span)
        {
            for (var k = (int)(arm.From * most.Length); k < most.Length && k < arm.To * most.Length; k++)
            {
                most[k] += arm.MostGiven;
            }
        }
    }

    /// <summary>How deep its bed is at most, in metres.</summary>
    internal double Deepest => RiverShape.DeepestPerDepth * RiverShape.DepthOf(Most) * (Banks.IsAny ? Banks.DeepestOf(InWidths, Steps) : 1);

    /// <summary>How many whole bends it has, one to each side.</summary>
    public int Bends { get; }

    /// <summary>In so many even steps no straight one leaves its course by more than some metres: short against its bends and against
    /// those of space.</summary>
    public int Steps => Math.Max(StepsABend * Bends, (int)Math.Ceiling((_d - _a).Length() * _radius / _bending.Step));

    /// <summary>How far along it has water, as for <see cref="At"/>: 1 but for a side river that touches the other one before
    /// (<see cref="RiverEnds"/>). Beyond there is no river.</summary>
    public double End { get; private init; }

    /// <summary>For how much of it the water stands at the level of a lake: from its beginning in one, and up to its end in one. In between it falls. So a
    /// river has come down to a lake at the shore, and one that leaves a lake goes down from there.</summary>
    internal (double First, double Last) InLakes { get; init; }

    /// <summary>Whether no river comes from above it.</summary>
    public bool IsFirst { get; init; }

    /// <summary>Whether its river goes no further: it ends there, or in another one.</summary>
    public bool IsLast { get; init; }

    /// <summary>How far the water falls, in metres.</summary>
    public double Fall => Levels.From - Levels.To;

    /// <summary>How far its bends swing from <see cref="WithoutBends"/> at most, in metres.</summary>
    public double Swings => 3 * Math.Max((_b - _a).Length(), Math.Max((_c - _b).Length(), (_d - _c).Length())) / Bends
        * Math.Max(_swing.From, _swing.To) * (1 + SizeSpread) * (1 + Lean) * _radius;

    private (double From, double To) Levels { get; init; }

    /// <summary>Whether it falls so far that some of it is a waterfall.</summary>
    public bool IsWaterfall => Fall > 0 && Fall >= _waterfall;

    /// <summary>A ball all of it lies in, bends included: its middle, close to the ground, and its radius in metres.</summary>
    public (double3 Middle, double Radius) Ball
    {
        get
        {
            // The curve lies among its four guiding points. The bends and the bending of space lead it off by no more than so much.
            var middle = (_a + _d) * 0.5;
            var most = Math.Max(Math.Max((_a - middle).Length(), (_b - middle).Length()), Math.Max((_c - middle).Length(), (_d - middle).Length()));
            return (middle, (most * _radius) + Swings + Strays + (Math.Max(_bent.From, _bent.To) * _bending.Farthest));
        }
    }

    /// <summary>The way the river takes at a place, without its bends, as a unit vector.</summary>
    /// <param name="t">As for <see cref="At"/>.</param>
    public double3 AlongAt(double t)
    {
        var along = Speed(t);
        return along.Length() is > 0 and var length ? along * (1 / length) : default;
    }

    /// <summary>The same reach with its water ending somewhere on its way.</summary>
    /// <param name="end">Where, as for <see cref="At"/>.</param>
    /// <param name="level">How high the water stands there, no higher than at its beginning.</param>
    internal RiverReach EndedAt(double end, double level) => this with { End = end, Levels = (Levels.From, Math.Min(level, Levels.From)) };

    /// <summary>A place on the river.</summary>
    /// <param name="t">0 at the upper node to 1 at the lower one. Even steps are not quite even lengths.</param>
    public RiverPoint At(double t)
    {
        t = Math.Clamp(t, 0, 1);
        Span<double> at = [t];
        Span<double3> place = stackalloc double3[1];
        Lay(at, place);
        return new RiverPoint(place[0], LevelAt(t), DischargeAt(t)) { Swell = SwellAt(t) };
    }

    /// <summary>How many times as wide as its water asks for it is at a place.</summary>
    /// <param name="t">As for <see cref="At"/>.</param>
    public double SwellAt(double t)
    {
        Span<double> swell = [1];
        Swell([t], swell);
        return swell[0];
    }

    /// <summary>The same at several places.</summary>
    /// <param name="at">Where, each as for <see cref="At"/>, rising.</param>
    /// <param name="swells">Gets as many.</param>
    [HotPath]
    public void Swell(ReadOnlySpan<double> at, Span<double> swells)
    {
        var last = default(RiverBanks.Knots);
        Swell(at, swells, ref last);
    }

    /// <summary>The same, for who asks for one piece after the other.</summary>
    /// <param name="at">As above.</param>
    /// <param name="swells">As above.</param>
    /// <param name="last">What was found for this reach last; <c>default</c> at first.</param>
    [HotPath]
    public void Swell(ReadOnlySpan<double> at, Span<double> swells, ref RiverBanks.Knots last)
    {
        if (!Banks.IsAny)
        {
            swells[..at.Length].Fill(1);
            return;
        }

        Banks.WideAt(at, InWidths, Steps, swells, ref last);
    }

    private double InWidths => (_d - _a).Length() * _radius / Math.Max(RiverShape.WidthOf((_discharge.From + _discharge.To) / 2), 1e-3);

    /// <summary>Places on the river, with the same bits as <see cref="At"/> and many times as fast.</summary>
    /// <param name="at">Where, each as for <see cref="At"/>, 0 to 1.</param>
    /// <param name="places">Gets as many unit directions.</param>
    [HotPath]
    public void Lay(ReadOnlySpan<double> at, Span<double3> places)
    {
        var last = default(RiverBanks.Knots);
        Lay(at, places, ref last);
    }

    /// <summary>The same, for who asks for one piece after the other.</summary>
    /// <param name="at">As above.</param>
    /// <param name="places">As above.</param>
    /// <param name="last">What was found for this reach last; <c>default</c> at first.</param>
    [HotPath]
    public void Lay(ReadOnlySpan<double> at, Span<double3> places, ref RiverBanks.Knots last)
    {
        for (var from = 0; from < at.Length; from += Lanes)
        {
            Eight(at[from..], out var x, out var y, out var z, ref last);
            _bending.Bend(ref x, ref y, ref z, ShareAt(Load(at[from..])));
            for (var lane = 0; lane < Math.Min(Lanes, at.Length - from); lane++)
            {
                places[from + lane] = new double3(x[lane], y[lane], z[lane]);
            }
        }
    }

    /// <summary>Its course without its bends at as many places as asked for.</summary>
    /// <param name="at">As for <see cref="At"/>, rising.</param>
    /// <param name="places">Where they are, as unit directions.</param>
    [HotPath]
    public void LayCourse(ReadOnlySpan<double> at, Span<double3> places)
    {
        for (var from = 0; from < at.Length; from += Lanes)
        {
            var t = Load(at[from..]);
            var (x, y, z) = Course(t);
            _bending.Bend(ref x, ref y, ref z, ShareAt(t));
            for (var lane = 0; lane < Math.Min(Lanes, at.Length - from); lane++)
            {
                places[from + lane] = new double3(x[lane], y[lane], z[lane]);
            }
        }
    }

    /// <summary>How much of the bending of space it takes along at a place (<see cref="RiverShape.BentAt"/>).</summary>
    /// <param name="t">As for <see cref="At"/>.</param>
    internal double BentAt(double t)
    {
        var eased = t * t * (3 - (2 * t));
        return (_bent.From * (1 - eased)) + (_bent.To * eased);
    }

    /// <summary>What flows where it has most: at one of its ends, as a river may also lose water on its way.</summary>
    public double Most => Math.Max(_discharge.From, _discharge.To);

    /// <summary>What flows at a place, in cubic metres a second. What side rivers bring at its upper node comes in bit by bit, so that a river
    /// goes on as wide as it came. Beside a side arm it is what the main one keeps.</summary>
    /// <param name="t">As for <see cref="At"/>.</param>
    public double DischargeAt(double t)
    {
        var all = (_discharge.From * (1 - t)) + (_discharge.To * t);
        foreach (ref readonly var arm in Arms.Span)
        {
            all *= 1 - arm.TakenAt(t);
        }

        return all;
    }

    /// <summary>The water's surface at a place, in metres above the sea.</summary>
    /// <param name="t">As for <see cref="At"/>.</param>
    public double LevelAt(double t)
    {
        var (first, last) = InLakes;
        var left = first + last == 0 ? 1 - Math.Min(1, t / End) : 1 - Math.Clamp((t - first) / Math.Max(End - last - first, 1e-6), 0, 1);
        return Levels.To + (Fall * left * (_joins ? left : 1));
    }

    /// <summary>Its course as if space weren't bent and it had no bends: what is near it there is near it on the ground.</summary>
    /// <param name="t">As for <see cref="At"/>.</param>
    internal double3 WithoutBends(double t)
    {
        var s = 1 - t;
        return (s * s * s * _a) + (3 * s * s * t * _b) + (3 * s * t * t * _c) + (t * t * t * _d);
    }

    /// <summary>Its course with its bends, as if space weren't bent: where another river may come in.</summary>
    /// <param name="t">As for <see cref="At"/>.</param>
    internal double3 BeforeBending(double t)
    {
        Span<double> at = [t];
        var last = default(RiverBanks.Knots);
        Eight(at, out var x, out var y, out var z, ref last);
        return new double3(x[0], y[0], z[0]);
    }

    // The same as BentAt, bit by bit: two reaches that meet must be bent alike there, or rounding pulls them apart by up to a millimetre. Eased
    // in and out, or the river would have a slight corner at each node.
    private Vector256<float> ShareAt(Vector512<double> t)
    {
        var eased = t * t * (Vector512.Create(3.0) - (2 * t));
        return SpaceBending.Single((_bent.From * (Vector512<double>.One - eased)) + (_bent.To * eased));
    }

    private static Vector512<double> Load(ReadOnlySpan<double> at)
    {
        // Past the last one it stands again.
        Span<double> lanes = stackalloc double[Lanes];
        lanes.Fill(at[Math.Min(at.Length, Lanes) - 1]);
        at[..Math.Min(at.Length, Lanes)].CopyTo(lanes);
        return Vector512.Create<double>(lanes);
    }

    private (Vector512<double> X, Vector512<double> Y, Vector512<double> Z) Course(Vector512<double> t)
    {
        var s = Vector512<double>.One - t;
        var (a, b, c, d) = (s * s * s, s * s * t * 3, s * t * t * 3, t * t * t);
        return ((a * _a.X) + (b * _b.X) + (c * _c.X) + (d * _d.X), (a * _a.Y) + (b * _b.Y) + (c * _c.Y) + (d * _d.Y), (a * _a.Z) + (b * _b.Z) + (c * _c.Z) + (d * _d.Z));
    }

    private void Eight(ReadOnlySpan<double> at, out Vector512<double> x, out Vector512<double> y, out Vector512<double> z, ref RiverBanks.Knots knots)
    {
        var one = Vector512<double>.One;
        var t = Load(at);
        var s = one - t;
        (x, y, z) = Course(t);

        // Which half of a bend, and how far in it.
        var halves = 2 * Bends;
        var place = t * halves;
        var half = Vector512.Min(Vector512.Floor(place), Vector512.Create(halves - 1.0));
        var part = SpaceBending.Single(place - half);
        var ease = part * part * (Vector256.Create(3f) - (part + part));

        // From one half's numbers to the next one's, each between −1 and 1 and 0 at the reach's ends.
        Span<float> long1 = stackalloc float[Lanes], long2 = stackalloc float[Lanes], wide1 = stackalloc float[Lanes], wide2 = stackalloc float[Lanes];
        for (int lane = 0, last = -1; lane < Lanes; lane++)
        {
            var own = (int)half[lane];
            if (own == last)
            {
                (long1[lane], long2[lane], wide1[lane], wide2[lane]) = (long1[lane - 1], long2[lane - 1], wide1[lane - 1], wide2[lane - 1]);
                continue;
            }

            (long1[lane], wide1[lane]) = own == 0 ? (0, 0) : (Of(own, 0), Of(own, 1));
            (long2[lane], wide2[lane]) = own + 1 == halves ? (0, 0) : (Of(own + 1, 0), Of(own + 1, 1));
            last = own;
        }

        var longer = Vector256.Create<float>(long1) + ((Vector256.Create<float>(long2) - Vector256.Create<float>(long1)) * ease);
        var wider = Vector256.Create<float>(wide1) + ((Vector256.Create<float>(wide2) - Vector256.Create<float>(wide1)) * ease);

        // To the side as a sine, and twice as fast forth and back. In halves, of which two are a turn.
        var turns = Vector256.Create((float)LengthSpread) * longer;
        turns += SpaceBending.Single(half - (Vector512.Floor(half * 0.5) * 2)) + part;
        var swing = (Vector256.Create((float)_swing.From) + (Vector256.Create((float)(_swing.To - _swing.From)) * SpaceBending.Single(t)))
            * (Vector256<float>.One + (wider * (float)SizeSpread)) * (1f / Bends);
        var (side, back) = (SpaceBending.Double(swing * Sine(turns)), SpaceBending.Double(swing * Sine(turns + turns) * (float)Lean));
        var (p, q, r) = (s * s * 3, s * t * 6, t * t * 3);
        var (sx, sy, sz) = (
            (p * (_b.X - _a.X)) + (q * (_c.X - _b.X)) + (r * (_d.X - _c.X)),
            (p * (_b.Y - _a.Y)) + (q * (_c.Y - _b.Y)) + (r * (_d.Y - _c.Y)),
            (p * (_b.Z - _a.Z)) + (q * (_c.Z - _b.Z)) + (r * (_d.Z - _c.Z)));
        if (Banks.IsAny || !Arms.IsEmpty)
        {
            side += Aside(t, Vector512.Sqrt((sx * sx) + (sy * sy) + (sz * sz)), ref knots);
        }

        side /= Vector512.Sqrt((x * x) + (y * y) + (z * z));
        (x, y, z) = (
            x + (((y * sz) - (z * sy)) * side) - (sx * back),
            y + (((z * sx) - (x * sz)) * side) - (sy * back),
            z + (((x * sy) - (y * sx)) * side) - (sz * back));
        var length = one / Vector512.Sqrt((x * x) + (y * y) + (z * z));
        (x, y, z) = (x * length, y * length, z * length);
    }

    // How far uneven banks and its arms lead its middle to the left, by how fast the course goes on there.
    private Vector512<double> Aside(Vector512<double> t, Vector512<double> speed, ref RiverBanks.Knots knots)
    {
        Span<double> at = stackalloc double[Lanes], aside = stackalloc double[Lanes];
        t.CopyTo(at);
        aside.Clear();
        if (Banks.IsAny)
        {
            Banks.AsideAt(at, InWidths, Steps, aside, ref knots);
        }

        for (var lane = 0; lane < Lanes; lane++)
        {
            aside[lane] *= RiverShape.WidthOf(DischargeAt(at[lane]));
            foreach (ref readonly var arm in Arms.Span)
            {
                aside[lane] += arm.GivesAt(at[lane]);
            }

            aside[lane] /= _radius;
        }

        return Vector512.Create<double>(aside) / Vector512.Max(speed, Vector512.Create(1e-12));
    }

    private float Of(int half, int what) => (float)((2 * _seed.At((ulong)((2 * half) + 4 + what)).ToUnitDouble()) - 1);

    // Of half turns, to seven digits.
    private static Vector256<float> Sine(Vector256<float> halves)
    {
        var whole = Vector256.Floor(halves + Vector256.Create(0.5f));
        var x = halves - whole;
        var square = x * x;
        var value = x * (Vector256.Create(3.1415925f) + (square * (Vector256.Create(-5.1677060f) + (square * (Vector256.Create(2.5500570f) + (square * (Vector256.Create(-0.5987260f) + (square * Vector256.Create(0.0777580f)))))))));

        // Every other one is upside down.
        var isOdd = Vector256.ConvertToInt32(whole) << 31;
        return (value.AsInt32() ^ isOdd).AsSingle();
    }

    private double3 Speed(double t) => 3 * (((1 - t) * (1 - t) * (_b - _a)) + (2 * (1 - t) * t * (_c - _b)) + (t * t * (_d - _c)));
}
