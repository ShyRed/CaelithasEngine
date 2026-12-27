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

    // Metres on ground of Earth's heights by which a reach falls that has a waterfall.
    private const double Falls = 400;

    private readonly NoiseKey _broad;
    private readonly NoiseKey _near;
    private readonly double _cells;

    /// <param name="seed">The body's.</param>
    /// <param name="radius">The body's, in metres.</param>
    /// <param name="size">Fine cells along a face.</param>
    /// <param name="scale">Its heights against Earth's (<see cref="HeightLimits.Scale"/>).</param>
    public RiverShape(Seed seed, double radius, int size, double scale)
    {
        (Scale, Waterfall) = (scale, Falls * scale);
        (Seed, Radius) = (seed.Derive("rivers"), radius);
        (_broad, _near) = (NoiseKey.From(Seed.Derive("winding-broad")), NoiseKey.From(Seed.Derive("winding")));
        _cells = size * (2 / Math.PI);
    }

    /// <summary>Picks what differs from river to river.</summary>
    public Seed Seed { get; }

    /// <summary>The body's radius, in metres.</summary>
    public double Radius { get; }

    /// <summary>The body's heights against Earth's (<see cref="HeightLimits.Scale"/>).</summary>
    public double Scale { get; }

    /// <summary>Cubic metres a second for one unit of <see cref="HeldWaters.WaterOf"/>.</summary>
    public double CubicMetres => Radius * Radius / (Erosion.UnitsPerMetre * (1L << 40) * RainStage.Year);

    /// <summary>How far a reach with a waterfall falls at least, in metres.</summary>
    public double Waterfall { get; }

    /// <summary>A cell's side, in metres.</summary>
    public double Cell => Radius / _cells;

    /// <summary>A river's width in metres for cubic metres a second (Moody and Troutman 2002).</summary>
    public static double WidthOf(double discharge) => 7.2 * Math.Sqrt(discharge);

    /// <summary>The cubic metres a second of a river so many metres wide.</summary>
    public static double DischargeOf(double width) => width / 7.2 * (width / 7.2);

    /// <summary>A river's mean depth in metres for cubic metres a second.</summary>
    public static double DepthOf(double discharge) => discharge > 0 ? 0.27 * DetMath.Pow(discharge, 0.4) : 0;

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
    /// <summary>From bank to bank, in metres.</summary>
    public double Width => RiverShape.WidthOf(Discharge);

    /// <summary>In metres, on average over the width.</summary>
    public double Depth => RiverShape.DepthOf(Discharge);

    /// <summary>The river's bed, in metres above the sea.</summary>
    public double Bed => Level - Depth;
}

/// <summary>A piece of river from one node to the next one down, bends and all.</summary>
/// <remarks>
/// Between two nodes a river makes a whole number of bends. Each half has a size and a length of its own by a hash, and they lean, so
/// that strong ones close into loops. At a node the river is on its curve again and passes it with a slant that both reaches there
/// know, so the river is smooth and a reach needs nothing of the one before.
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

    private readonly RiverShape _shape;
    private readonly Seed _seed;
    private readonly double3 _a;
    private readonly double3 _b;
    private readonly double3 _c;
    private readonly double3 _d;
    private readonly (double From, double To) _level;
    private readonly (double From, double To) _discharge;
    private readonly (double From, double To) _swing;

    internal RiverReach(RiverShape shape, Seed seed, double3 a, double3 b, double3 c, double3 d, (double From, double To) level, (double From, double To) discharge, (double From, double To) swing)
    {
        (_shape, _seed, _a, _b, _c, _d) = (shape, seed, a, b, c, d);
        (_level, _discharge, _swing) = (level, discharge, swing);
        var width = RiverShape.WidthOf((discharge.From + discharge.To) / 2);
        var length = RiverShape.BendWidths * DetMath.Exp(BendSpread * ((2 * seed.At(3).ToUnitDouble()) - 1)) * Math.Max(width, 1e-3);
        Bends = Math.Max(1, (int)Math.Round((d - a).Length() * shape.Radius / length));
    }

    /// <summary>How many whole bends it has, one to each side.</summary>
    public int Bends { get; }

    /// <summary>How far the water falls, in metres.</summary>
    public double Fall => _level.From - _level.To;

    /// <summary>Whether it falls so far that some of it is a waterfall.</summary>
    public bool IsWaterfall => Fall > 0 && Fall >= _shape.Waterfall;

    /// <summary>The way the river takes at a place, without its bends, as a unit vector.</summary>
    /// <param name="t">As for <see cref="At"/>.</param>
    public double3 AlongAt(double t)
    {
        var along = Speed(t);
        return along.Length() is > 0 and var length ? along * (1 / length) : default;
    }

    /// <summary>A place on the river.</summary>
    /// <param name="t">0 at the upper node to 1 at the lower one. Even steps are not quite even lengths.</param>
    public RiverPoint At(double t)
    {
        t = Math.Clamp(t, 0, 1);
        var s = 1 - t;
        var curve = (s * s * s * _a) + (3 * s * s * t * _b) + (3 * s * t * t * _c) + (t * t * t * _d);
        var along = Speed(t);
        var speed = along.Length();
        if (speed > 0)
        {
            // In halves of bends. Both spreads are 0 at the nodes.
            var place = 2 * Bends * t;
            var half = Math.Min((int)place, (2 * Bends) - 1);
            var part = place - half;
            var ease = part * part * (3 - (2 * part));
            var phase = Math.PI * (place + (LengthSpread * Between(half, 0, ease)));
            var swing = ((_swing.From * s) + (_swing.To * t)) * (1 + (SizeSpread * Between(half, 1, ease)));

            // To the side as a sine, and twice as fast forth and back.
            var length = speed / Bends;
            var (side, back) = (length * swing * DetMath.Sin(phase), length * swing * Lean * DetMath.Sin(2 * phase));
            curve += (double3.Cross(curve, along) * (side / (speed * curve.Length()))) - (along * (back / speed));
        }

        return new RiverPoint(curve * (1 / curve.Length()), _level.From - ((_level.From - _level.To) * t), (_discharge.From * s) + (_discharge.To * t));
    }

    private double3 Speed(double t) => 3 * (((1 - t) * (1 - t) * (_b - _a)) + (2 * (1 - t) * t * (_c - _b)) + (t * t * (_d - _c)));

    // From one half's number to the next one's, each between −1 and 1 and 0 at the reach's ends.
    private double Between(int half, int what, double ease)
    {
        var (one, two) = (Of(_seed, half, 2 * Bends, what), Of(_seed, half + 1, 2 * Bends, what));
        return one + ((two - one) * ease);

        static double Of(Seed seed, int at, int last, int what) => at == 0 || at == last ? 0 : (2 * seed.At((ulong)((2 * at) + 4 + what)).ToUnitDouble()) - 1;
    }
}
