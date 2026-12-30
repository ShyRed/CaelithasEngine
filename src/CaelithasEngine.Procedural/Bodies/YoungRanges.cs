using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using static CaelithasEngine.Procedural.Bodies.HillNoise;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What mountain land that still rises has over its hills (<see cref="Landforms.YoungRanges"/>): crests that join into long lines, walls
/// down from them and up from the rivers, and ribs on the walls whose ends make the crests' teeth.</summary>
/// <remarks>
/// <para>
/// A crest lies where a noise passes nought, so crests join, and how far one is follows from the noise and its slope. A wall falls from there as
/// it rises from the nearest river, whichever is lower: so rivers keep their floors. Ribs run down whatever slope the wall has.
/// </para>
/// <para>
/// It only looks at how high the hills are, and they go to nothing towards the sea's level: so no shore moves. Lengths and heights are metres on a
/// body of Earth's cells, as in <see cref="ValleyShape"/>.
/// </para>
/// </remarks>
[Deterministic]
internal static class YoungRanges
{
    /// <summary>From what height of hills on land counts as mountains, and from which in full.</summary>
    public const double From = 150, To = 600;

    // How much of the hills goes under mountains.
    private const double HillsLess = 0.7;

    // From one crest to the next; how much a second noise bends them, and its size.
    private const double Wide = 7_000, Bend = 0.2, BendWide = 0.41 * Wide;

    // How high crests stand over the hills, how that varies far along them, and from peak to saddle: a summit's height, how fast a
    // crest falls from it and how blunt it is.
    private const double Deep = 1_300, Swing = 0.35, SwingWide = 1.9 * Wide, Tops = 0.45, TopsWide = 3_400, Peak = 0.5, Fold = 1.25, Blunt = 0.03;

    // The walls' steepness, how round a crest is and how near to it no rib but the widest comes, over what height a wall begins at its foot, and how hollow it is.
    private const double Steep = 0.38, Round = 12, Clear = 35, Foot = 250, Hollow = 0.35;

    // The ribs: the widest, how steep, how much narrower each next one is, how sharp, and how much they vary along a wall.
    private const double Rib = 1_600, RibSteep = 0.45, RibNarrower = 0.48, Sharp = 0.15, Gap = 0.04, Edge = 0.25, Vary = 0.35, VaryWide = 5_300;

    // How much of them comes and goes, so that some end half way, and over what way; how far a rib's slope turns the finer ones aside:
    // in full they curl; how much shallower they are where it is steep; and over what share of a wall they begin at its foot.
    private const double Ends = 0.25, EndsWide = 2_100, Aside = 0.6, SteepLess = 0.3, Begins = 0.15;
    private const uint Ribs = 5;

    // From how far on ribs stand in full beside a river, as its valley's gullies do. Up to where a river alone holds the walls down, and from where on it no longer does: over a long way, or its reach would end in a cliff.
    private const double RibsFrom = 160, RiverHolds = 500, RiverEnds = 0.98 * ValleyShape.Reach;

    // Makes the noise's values about −1 to 1.
    private const double Loud = 1.478;
    private const uint Own = 0x51;

    // The noise's slope under which no crest has a way of its own.
    private const double Flat = 0.35 / Wide;

    // The highest crest for an amount of 1, and how much ribs of all sizes add to it for a steepness of 1.
    private const double HighestCrest = Deep * (1 + (1.7 * Swing) + Tops) * 1.4, HighestRib = 1.36 * (1 + Vary) * (1 + (0.6 * Ends)) * RibSteep / Steep * Rib / (2 * Math.PI) * 1.87;

    private static readonly Vector512<double> PerSize = Vector512.Create(1 / Wide, 1 / BendWide, 1 / SwingWide, 1 / TopsWide, 1 / VaryWide, 1 / EndsWide, 2 / EndsWide, 4 / EndsWide);

    // Metres by which single precision puts a place on a wall off: no finer grid lies nearer.
    private const double Rounding = 0.008;

    // By how far apart the points lie, from 4.9 km on, each next one half as far, the smooth ground's own error in it: the most of four regions each on
    // three planets, a tenth more, and half as much again for the farthest. One of 1,000 points, not of 10,000 as for hills: with those few edges in it
    // the Tile Pool ran short in every valley, and then all ground is drawn coarser. The farthest found lies three times as far off,
    // and on grids of 1.2 and 0.6 m six times, where the edge of a steep wall lies between two points (docs/design/body-ranges.md).
    private static readonly double[] Usual = [1_700, 1_210, 670, 320, 131, 59, 30, 15.8, 7.4, 3.4, 1.77, 1.3, 0.2, 0.05, 0.014];
    private static readonly double[] Most = [3_200, 2_500, 1_550, 1_240, 510, 180, 97, 57, 25, 14, 7.5, 5.6, 1.75, 0.35, 0.06];

    /// <summary>How far a place is in mountains, 0 to 1.</summary>
    /// <param name="hills">How high its hills are.</param>
    [HotPath]
    public static double In(double hills) => Ease((hills - From) / (To - From));

    /// <summary>How much of the hills is left where mountains stand, which are made of walls instead.</summary>
    /// <param name="hills">How high they were.</param>
    /// <param name="young">How much of these mountains there is.</param>
    [HotPath]
    public static double HillsKept(double hills, in Here young) => 1 - (HillsLess * Taken(hills, young));

    /// <summary>How far they take the place of hills, 0 to 1.</summary>
    [HotPath]
    public static double Taken(double hills, in Here young) => Math.Min(1, young.Amount) * young.Share * In(hills);

    /// <summary>The most they add, for an amount.</summary>
    /// <param name="amount">As <see cref="Landforms.YoungRanges"/>.</param>
    /// <param name="hills">How high the hills are at most.</param>
    public static double Highest(double amount, double hills)
    {
        var much = In(hills) * amount;
        return much == 0 ? 0 : (HighestCrest * much) + (HighestRib * SteepOf(amount) * In(hills));
    }

    /// <summary>How far a grid drawn over them and the ground they stand on lies off, in metres: but at one of 1,000 points, or at most. Found as <see cref="ValleyLimits"/>'s
    /// are, for an amount of 1. With less, walls and ribs lose less than their height does, and it's they that a grid cuts off.</summary>
    /// <param name="spacing">How far apart its points lie.</param>
    /// <param name="hills">How high the hills are at most.</param>
    /// <param name="amount">As <see cref="Landforms.YoungRanges"/>.</param>
    /// <param name="isUsual">For the first of the two.</param>
    [HotPath]
    public static double Off(double spacing, double hills, double amount, bool isUsual)
    {
        var taken = amount == 0 ? 0 : In(hills) * Math.Max(amount, SteepOf(amount) / Steep);
        if (taken == 0)
        {
            return 0;
        }

        var column = ValleyLimits.ColumnOf(spacing);
        var table = isUsual ? Usual : Most;
        return taken * Math.Max(table[column] * Math.Min(1, spacing / ValleyLimits.SpacingOf(column)), Rounding);
    }

    /// <summary>How high they stand over the hills at a place.</summary>
    /// <param name="direction">The place, a unit direction.</param>
    /// <param name="at">The same in metres from the body's middle.</param>
    /// <param name="young">How much of them there is, and any.</param>
    /// <param name="hills">How high the hills are there, which must be over <see cref="From"/>.</param>
    /// <param name="river">How far the nearest river is; <see cref="double.MaxValue"/> for none.</param>
    /// <param name="half">Half its width.</param>
    /// <param name="away">The mean unit way from the rivers.</param>
    /// <param name="key">The body's own.</param>
    [HotPath]
    public static double Height(double3 direction, double3 at, in Here young, double hills, double river, double half, double3 away, uint key)
    {
        var (amount, much) = (young.Amount, In(hills) * young.Share);
        var noise = EightOf(at, PerSize, Wide, BendWide, key ^ Own, out var slopes);
        var crossing = (noise[0] + (Bend * noise[1])) * Loud;
        var way = (slopes.First + (slopes.Second * Bend)) * Loud;
        way -= direction * double3.Dot(way, direction);

        // How far the nearest crest is. Where the noise is flat no crest is near, and none has a way of its own.
        var square = double3.Dot(way, way);
        var length = Math.Sqrt(square + (Flat * Flat));
        var far = crossing / length;
        var near = Math.Sqrt((far * far) + (Round * Round));

        // Walls of one steepness: down from the crest and up from the river. Out of a river's reach nothing holds them down any more.
        var steep = SteepOf(amount) * much;

        // Folded, not a wave: a summit is a point where another ridge crosses the crest, not a dome.
        var peak = Loud * noise[3];
        var tops = Math.Max(Peak - (Fold * Math.Sqrt((peak * peak) + (Blunt * Blunt))), -1);
        var crest = Deep * amount * much * (1 + (Swing * Loud * noise[2]) + (Tops * tops));
        var down = crest - (steep * near);

        // The foot goes with them: at the mountains' edge nothing stands.
        var foot = Foot * much;
        var climb = steep * 1.05 * Math.Max(0, river - 40 - half);
        climb += Math.Max(0, down + (2 * foot) - climb) * Ease((river - RiverHolds) / (RiverEnds - RiverHolds));
        var apart = (climb - down) / foot;
        var fromCrest = Ease(0.5 + (0.5 * apart));
        var round = Math.Max(0, 1 - Math.Abs(apart));
        var side = Math.Min(climb, down) - (foot * 0.25 * round * round);
        var lift = 0.5 * (side + Math.Sqrt((side * side) + (foot * foot * 0.25)));
        var stands = lift / (lift + (0.5 * foot));
        lift = Math.Max(0, lift - (0.25 * foot * (1 - stands)));

        // Hollow: gentle at the foot, steepest towards the crest.
        var share = Math.Min(lift / Math.Max(crest, 1), 4);
        var bow = (share + Hollow) / (1 + Hollow);
        var ofWall = steep * stands * (bow + (share / (1 + Hollow)));
        lift *= bow;

        // The widest ribs run down from the crest on its side, by a way that keeps its full length up to the crest and whose sign they don't see, and
        // up from the river on the river's. Where the two meet both fade into each other, so neither has to turn round.
        var lead = ((way * (-(far / near) * fromCrest / length)) + (away * (1 - fromCrest))) * ofWall;
        var own = square / (length * length);
        var varies = Vary * Math.Clamp(1.6 * Loud * noise[4], -1, 1);
        var begins = Ease(share / Begins);
        var before = lead;
        var (keep, width, strong, sum) = (stands * begins, Rib, RibSteep * steep / Steep, 0.0);
        for (var k = 0u; k < Ribs; k++)
        {
            lead -= direction * double3.Dot(lead, direction);
            var (wave, rise, size) = (0.0, default(double3), strong * (1 + ((k & 1) == 0 ? varies : -varies)) * width / (2 * Math.PI));
            if (k == 0)
            {
                if (fromCrest > 0 && square > 0)
                {
                    wave = Stripes(at, double3.Cross(direction, way * (1 / Math.Sqrt(square))), width, 11, key, isEven: true, out rise) * (fromCrest * own * own);
                    rise *= fromCrest * own * own;
                }

                if (fromCrest < 1)
                {
                    // Between rivers there is no way from them, and in the middle of one it turns round at once.
                    var up = away - (direction * double3.Dot(away, direction));
                    var fromThem = up.Length();
                    var fades = (1 - fromCrest) * Ease(1.5 * fromThem) * Ease(river / RibsFrom);
                    if (fades > 0)
                    {
                        wave += Stripes(at, double3.Cross(direction, up * (1 / fromThem)), width, 10, key, isEven: true, out var other) * fades;
                        rise += other * fades;
                    }
                }
            }
            else
            {
                // The finest follow the slope before the last rib was on it: on their own scale that one turns too fast, and they'd be spikes.
                var runs = k < 3 ? lead : before - (direction * double3.Dot(before, direction));
                var slope = runs.Length();
                if (slope < 1e-5)
                {
                    break;
                }

                // A finer one turns with the slope, so there is none where that turns fast: on a crest, and on a rib before it.
                keep = Math.Min(keep, stands * begins * Ease((near - Clear) / (Edge * width)));
                var fourth = slope * slope * slope * slope;
                size *= fourth / (fourth + 0.002);
                wave = Stripes(at, double3.Cross(direction, runs * (1 / slope)), width, 11 + k, key, isEven: true, out rise);
            }

            wave = Math.Clamp(wave, -1, 1);
            var over = k == 0 ? 0 : lead.Length() / 0.75;
            size *= keep * (1 + (Ends * (Math.Clamp(0.5 + (1.6 * Loud * noise[5 + (int)Math.Min(k, 2)]), 0, 1.6) - 1))) / (1 + (SteepLess * over * over * over * over));
            var bent = 1 / Math.Sqrt(1.05 - (wave * wave));
            sum += size * Bent(wave);
            var turns = Ease((1 - Gap - Math.Abs(wave)) / Sharp);
            keep *= turns;
            rise *= size * bent * turns;
            before = lead;
            lead += rise * Aside;
            width *= RibNarrower;
        }

        return Math.Max(0, lift + sum);
    }

    /// <summary>How much of them there is at a place.</summary>
    /// <param name="Amount">As <see cref="Landforms.YoungRanges"/>, for the whole body: how high and steep they are.</param>
    /// <param name="Share">0 to 1: how far they stand there at all. Towards 0 they end on the hills without a step.</param>
    public readonly record struct Here(double Amount, double Share)
    {
        /// <summary>Whether there are any.</summary>
        public bool IsAny => Amount > 0 && Share > 0;
    }

    // Less of them is lower and a little gentler, more is higher and steeper.
    private static double SteepOf(double amount) => Steep * (amount < 1 ? 0.5 + (0.5 * amount) : 0.75 + (0.25 * amount));

    // Makes a wave a ridge with straight sides: the arc sine of 0.976 of it, to a hundredth.
    private static double Bent(double wave)
    {
        var square = wave * wave;
        return wave * (0.98322 + (square * (0.01688 + (square * (0.75122 + (square * (-1.21173 + (square * 0.80214))))))));
    }
}
