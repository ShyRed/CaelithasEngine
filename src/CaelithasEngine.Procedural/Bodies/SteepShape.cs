using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What one of the <see cref="SteepVolcanoes"/> looks like up close: hollow flanks, gullies from near the rim to the foot, and a crater.</summary>
/// <remarks>Lengths are chords. They are said in metres of a body like Earth and shrink with a small one, as its heights do.</remarks>
[Deterministic]
internal sealed class SteepShape
{
    /// <summary>Metres of a body like Earth to a chord.</summary>
    public const double Metres = 6_371_000;

    // How far gullies wander aside, and how often they bend on the way down (the maintainer's choice of three, 2026-12-28): with more they
    // looked drawn.
    private const double Aside = 0.25;
    private const double Bends = 0.5;

    // A gully's depth, of the height, where it is deepest: 0.05 by its share of 1.3 at most, on the whole flank 1.4 of that.
    private const double DeepestGully = 0.05 * 1.3 * 1.4;

    // A grid this fine shows the shape as it is, in metres of a body like Earth. On coarser ones a gully as narrow as it is would show as teeth, so
    // there it is rounder with every step of the grid: its floor by the first, its upper edges by the second, up to the third, and past
    // that it only gets shallower. The lesser ones between go once a step is so much of their width.
    private const double FineGrid = 15;
    private const double FloorPerStep = 13.4;
    private const double EdgePerStep = 18.8;
    private const double RoundestEdge = 1.2;
    private const double LesserFrom = 0.25;
    private const double LesserOver = 0.35;

    // What gullies and the crater's walls add at most to how steep the bare flank is at its top, in metres a metre. Of 1,200 pins up to
    // the steepest allowed the roughest took 2.3 of it (docs/plans/worlds-results-craters.md).
    private const double Rough = 3;

    private readonly Fbm _bend;
    private readonly NoiseKey _gully;

    /// <param name="seed">All of the body's have their gullies from one noise, each at a place of its own in it.</param>
    public SteepShape(Seed seed) => (_bend, _gully) = (new Fbm(seed.Derive("bend"), 3, 1_000, 1), NoiseKey.From(seed.Derive("gully")));

    /// <summary>One of them with what its shape needs at every place.</summary>
    public readonly record struct Placed
    {
        /// <param name="cone">In metres before the body's scale.</param>
        /// <param name="scale">The body's.</param>
        /// <param name="radius">The body's, in metres.</param>
        public Placed(in SteepVolcanoes.Cone cone, double scale, double radius)
        {
            (Place, Reach, Height, Power, Turn) = (cone.Place, cone.Reach, cone.Height * scale, cone.Power, cone.Turn);
            var axis = new double3(0.1, 0.2, 0.97);
            var east = double3.Cross(Math.Abs(double3.Dot(axis, Place)) < 0.98 ? axis : new double3(1, 0, 0), Place);
            East = SphereWays.Unit(east);
            North = double3.Cross(Place, East);
            Tall = Math.Min(1, radius / Metres);
            Fine = Math.Max(FineGrid / Metres, SurfaceScatter.MaxNodeSide / SurfaceChunk.Quads / radius);
            Round = (0.022 + (0.02 * Turn)) * Reach;
            Top = Height * Profile(new Height(Round / Reach), Power).Value;
            Steepest = (Power * Height / (Reach * radius)) + Rough;
        }

        public double3 Place { get; }

        public double Reach { get; }

        /// <summary>In metres.</summary>
        public double Height { get; }

        public double Power { get; }

        public double Turn { get; }

        public double3 East { get; }

        public double3 North { get; }

        /// <summary>Metres here to a metre on Earth.</summary>
        public double Tall { get; }

        /// <summary>The coarsest grid that shows the shape as it is, as a chord: no finer than that of the level things are placed on.</summary>
        public double Fine { get; }

        /// <summary>From the middle to the crater's rim, before it wobbles.</summary>
        public double Round { get; }

        /// <summary>The rim's height, before it is uneven.</summary>
        public double Top { get; }

        /// <summary>No steeper than so many metres a metre anywhere, on whichever grid it is shown.</summary>
        public double Steepest { get; }
    }

    /// <summary>How much of the noise a place keeps: a tenth on the upper flank, all of it at the foot.</summary>
    /// <param name="away">From the middle, 1 at the foot.</param>
    public static T Kept<T>(T away)
        where T : struct, ISloped<T> => away.Value >= 1 ? T.Of(1) : (away * away * (3 - (away * 2)) * 0.9) + 0.1;

    /// <summary>Its height over the ground it stands on, in metres; 0 past its foot.</summary>
    /// <param name="cone">Which.</param>
    /// <param name="place">A unit direction.</param>
    /// <param name="grid">Between the points of the grid it is for, as a chord; 0 for the ground itself.</param>
    /// <param name="kept">How much of the noise stays there.</param>
    [HotPath]
    public T Rise<T>(in Placed cone, double3 place, double grid, out T kept)
        where T : struct, ISloped<T>
    {
        var away = place - cone.Place;
        var (e, n) = (T.Of(double3.Dot(away, cone.East), 1, 0), T.Of(double3.Dot(away, cone.North), 0, 1));
        var far = T.Root((e * e) + (n * n));
        if (far.Value >= cone.Reach)
        {
            kept = T.Of(1);
            return T.Of(0);
        }

        var x = far * (1 / cone.Reach);
        kept = Kept(x);
        var coarse = Math.Max(0, grid - cone.Fine);
        var (ce, cn) = far.Value > 1e-12 ? (e / far, n / far) : (T.Of(1), T.Of(0));

        // Round, but not from the compass: its foot bends a little.
        var bend = T.Sample(_bend, place, cone.East, cone.North);
        var rise = Profile(Least(1, x * ((x * (1 - x) * bend * 0.6) + 1)), cone.Power) * cone.Height;
        var rim = ((T.Noise(_gully, (ce * 1.2) + 7, cn * 1.2, T.Of(cone.Turn * 30)) * 0.3) + 1) * cone.Round;

        var below = Within(((far / rim) + -1.2) * (1 / 1.5));
        if (below.Value > 0)
        {
            rise -= Gully(cone, x, far, ce, cn, coarse) * below;
        }

        return far.Value < rim.Value * 2 ? Crater(cone, rise, far, rim, ce, cn, bend, coarse) : rise;
    }

    /// <summary>Bounds on its height between two distances from its middle.</summary>
    /// <param name="cone">Which.</param>
    /// <param name="near">As a share of its reach.</param>
    /// <param name="far">As <paramref name="near"/>.</param>
    public (double Low, double High) Range(in Placed cone, double near, double far)
    {
        if (near >= 1)
        {
            return (0, 0);
        }

        // The foot bends by so much of the distance.
        var bent = 0.6 * 0.25 * _bend.Bound;
        var uneven = 0.02 * cone.Height * GradientNoise.MaxValue;
        var high = (cone.Height * Profile(new Height(Math.Min(1, near * (1 - bent))), cone.Power).Value) + uneven;
        var low = cone.Height * Profile(new Height(Math.Min(1, far * (1 + bent))), cone.Power).Value;
        low -= DeepestGully * cone.Height * Math.Min(1, 4 * (1 - near)) * (1 - near);
        if (near * cone.Reach < 2.7 * cone.Round)
        {
            low = Math.Min(low, cone.Top - uneven - Deep(cone) - (0.05 * _bend.Bound * cone.Tall) - (0.03 * cone.Round * Metres * cone.Tall));
        }

        return (low, high);
    }

    /// <summary>How far a grid can miss it, in metres.</summary>
    /// <param name="cone">Which.</param>
    /// <param name="near">Where the grid is nearest to its middle, as a share of its reach.</param>
    /// <param name="spacing">Between the grid's points, as a chord.</param>
    public static double ErrorOf(in Placed cone, double near, double spacing)
    {
        // Measured on 180 of them: a crease lies up to 0.7 times the spacing off, and shows as teeth long before that. Grids of 60 m and less
        // follow it.
        var metres = spacing * Metres;
        var fine = Math.Min(1, metres / 60);
        var gullies = near < 1 ? Math.Min(0.1 * cone.Height, 2.2 * metres * cone.Tall) * fine * fine * Math.Min(1, 3 * (1 - near)) : 0;
        return gullies + (near < 1 ? Math.Min(cone.Height, 0.375 * cone.Height * SphereWays.Km * SphereWays.Km * metres * metres / (cone.Reach * cone.Reach * 1e6)) : 0);
    }

    private static T Profile<T>(T away, double power)
        where T : struct, ISloped<T>
    {
        var rest = 1 - away;
        return rest.Value <= 0 ? T.Of(0) : T.Power(rest, power);
    }

    // Gullies run from the rim to the foot, none narrower than the ground can show nor steeper than rubble lies: so few and shallow near the
    // rim, and the small ones between them only further down. They wander on the way, start and end where they like, and some are far deeper
    // than others.
    private T Gully<T>(in Placed cone, T x, T far, T ce, T cn, double coarse)
        where T : struct, ISloped<T>
    {
        var metres = far * Metres;
        var turn = cone.Turn;
        var aside = T.Noise(_gully, (ce * 2.2) + (turn * 60), (cn * 2.2) + 5, x * 4.5) * x * Aside;
        var (de, dn) = (ce - (aside * cn), cn + (aside * ce));
        var across = T.Noise(_gully, (de * 6) + (turn * 40), dn * 6, x * (3.4 * Bends));
        var small = Within((metres + -3_000) * (1 / 4_000.0));

        // The grid's step in the noise's own measure, which goes round the cone.
        var step = coarse > 0 ? T.Of(coarse) / far : default;
        if (coarse > 0)
        {
            small *= 1 - Within(((step * 14) + -LesserFrom) * (1 / LesserOver));
        }

        if (small.Value > 0)
        {
            across += T.Noise(_gully, (de * 14) + (turn * 90), (dn * 14) + 9, x * (6 * Bends)) * small * 0.45;
        }

        var share = Least(1.3, Most(0.25, (T.Noise(_gully, (ce * 2.6) + (turn * 20), (cn * 2.6) + 3, x * 2) * 1.6) + 0.8));
        var rest = 1 - x;
        var deep = Least(1, rest * 4) * rest * (0.05 * cone.Height);
        var slide = metres * (0.035 * cone.Tall);
        var round = (across * across * 5) + 0.04;
        if (coarse > 0)
        {
            round += step * step * (FloorPerStep * FloorPerStep);
        }

        across = Least(1, T.Root(round));
        if (coarse > 0)
        {
            var (floor, edge) = (T.Root(round), Least(RoundestEdge, step * EdgePerStep));
            var apart = 1 - floor;
            across = (floor + 1 - T.Root((apart * apart) + (edge * edge))) * 0.5;
        }

        return share * (deep.Value < slide.Value ? deep : slide) * (1 - across) * (1.4 - (across * 0.4));
    }

    // A floor of one height, walls as steep as rubble and rock stand, and an uneven rim, rounded over some tens of metres.
    private T Crater<T>(in Placed cone, T rise, T far, T rim, T ce, T cn, T bend, double coarse)
        where T : struct, ISloped<T>
    {
        var t = far / rim;
        var uneven = T.Noise(_gully, ce * 1.6, cn * 1.6, T.Of(cone.Turn * 50)) * (0.02 * cone.Height);
        T above;

        // A crater narrower than a few steps of the grid gets shallower, and its rim rounder.
        var deep = Deep(cone) * (1 - Math.Clamp(((coarse / cone.Round) - 0.3) * 2, 0, 1));
        if (t.Value < 1)
        {
            var wall = Within((t + -0.35) * (1 / 0.65));
            var high = wall * wall;
            above = (uneven * high) - ((1 - high) * deep) + (bend * (1 - wall) * (0.05 * cone.Tall)) + cone.Top;
        }
        else
        {
            above = uneven + ((far - rim) * (0.6 * Metres * cone.Tall)) + cone.Top;
        }

        var soft = Least(1, (2 - t) * 2) * Math.Min(Deep(cone), (0.03 * cone.Round * Metres * cone.Tall) + (0.4 * coarse * Metres * cone.Tall));
        var apart = rise - above;
        return (rise + above - T.Root((apart * apart) + (soft * soft))) * 0.5;
    }

    // Never deeper than a pinned low one is high.
    private static double Deep(in Placed cone) => Math.Min(0.3 * cone.Round * Metres * cone.Tall, 0.3 * cone.Height);

    private static T Least<T>(double a, T b)
        where T : struct, ISloped<T> => a < b.Value ? T.Of(a) : b;

    private static T Most<T>(double a, T b)
        where T : struct, ISloped<T> => a > b.Value ? T.Of(a) : b;

    private static T Within<T>(T a)
        where T : struct, ISloped<T> => a.Value <= 0 ? T.Of(0) : a.Value >= 1 ? T.Of(1) : a;
}
