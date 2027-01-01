namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How far hills and valleys (<see cref="RiverField"/>) lie off a grid drawn over them.</summary>
/// <remarks>
/// Found by a search over many Seeds, not proven: on paper one factor alone, how fast the mean distance to many rivers can change, makes it
/// ten to a hundred times as much. By how far apart the grid's points lie and by how high the hills are, half as much again as found. The
/// test that holds them runs on other Seeds.
/// </remarks>
internal static class ValleyLimits
{
    /// <summary>What the values found are taken times.</summary>
    public const double Margin = 1.5;

    // How far apart the points of the first column's grid lie, in metres of a body of Earth's cells; each next one's half as far.
    private const double Widest = 4_886.5;

    // Up to what height of hills a row counts, in metres.
    private static readonly double[] HillsTo = [40, 90, 180, 320, 520, 1_300, double.PositiveInfinity];

    // Metres a grid is off beyond what the smooth ground makes: no more at all but one of 10,000 points.
    private static readonly double[][] Usual =
    [
        [0.00127, 0.00127, 0.00127, 0.00127, 0.00127, 0.00127, 0.00127, 0.00127, 0.00127, 0.00127, 0.00127, 0.000581, 0.000165, 3.79e-05, 2.07e-05],
        [0.25, 0.25, 0.25, 0.25, 0.25, 0.25, 0.25, 0.25, 0.142, 0.0356, 0.012, 0.00301, 0.000858, 0.000244, 7.58e-05],
        [1.3, 1.3, 1.3, 1.3, 1.3, 1.3, 1.3, 0.738, 0.339, 0.12, 0.0356, 0.0097, 0.00265, 0.000581, 0.00018],
        [8, 8, 8, 8, 8, 8, 5.66, 2.38, 0.841, 0.31, 0.0884, 0.0263, 0.00686, 0.00157, 0.000429],
        [19.9, 19.9, 19.9, 19.9, 19.9, 16.7, 9.11, 4.18, 1.61, 0.545, 0.185, 0.0482, 0.0131, 0.00328, 0.000935],
        [56.2, 56.2, 56.2, 56.2, 47.3, 30.6, 16.7, 7.66, 3.22, 1.09, 0.369, 0.101, 0.0274, 0.00716, 0.00187],
        [56.2, 56.2, 56.2, 56.2, 47.3, 30.6, 20.7, 13.5, 7.66, 3.36, 1.3, 0.42, 0.115, 0.0326, 0.00716],
    ];

    // The same where cells are four times as wide as Earth's and rivers as far apart, up to some 20 m between points; finer grids lie no
    // farther off than on Earth. In between and beyond it goes by how wide they are.
    private static readonly double[][] UsualOfWide =
    [
        [0.522, 0.522, 0.522, 0.522, 0.522, 0.386, 0.169, 0.0776, 0.0388],
        [5.91, 5.91, 5.91, 5.91, 3.83, 2.09, 0.917, 0.403, 0.131],
        [20.7, 20.7, 20.7, 19, 11.8, 6.17, 2.83, 1.09, 0.386],
        [58.7, 58.7, 58.7, 38.1, 22.6, 11.8, 5.66, 2.48, 0.771],
        [112, 112, 112, 64, 32, 19.9, 9.11, 4, 1.68],
        [395, 395, 318, 173, 79.5, 36.4, 17.4, 7.34, 2.59],
        [395, 395, 318, 173, 79.5, 36.4, 17.4, 7.34, 2.59],
    ];

    private const double Wide = 4;

    // The farthest found anywhere.
    private static readonly double[][] Most =
    [
        [5.19, 5.19, 5.19, 5.19, 5.19, 5.19, 5.19, 2.83, 1.24, 0.805, 0.677, 0.105, 0.0712, 0.0573, 0.0299],
        [20.7, 20.7, 20.7, 20.7, 20.7, 20.7, 14.1, 6.17, 2.83, 1.14, 0.677, 0.369, 0.369, 0.0776, 0.0299],
        [51.5, 51.5, 51.5, 51.5, 51.5, 47.3, 16.7, 6.17, 3.22, 1.14, 0.677, 0.42, 0.369, 0.105, 0.0299],
        [159, 159, 159, 159, 90.5, 47.3, 38.1, 8.72, 4.76, 4.76, 0.738, 0.545, 0.545, 0.105, 0.0356],
        [173, 173, 173, 159, 128, 117, 79.5, 36.4, 36.4, 4.76, 1.61, 0.545, 0.545, 0.105, 0.0356],
        [756, 756, 756, 512, 206, 206, 79.5, 36.4, 36.4, 8.72, 8.72, 2.59, 0.545, 0.261, 0.0356],
        [1961, 1961, 1961, 1579, 861, 431, 245, 58.7, 36.4, 30.6, 15.3, 3.36, 2, 0.522, 0.162],
    ];

    /// <summary>How far a grid lies off the hills, but at one of 10,000 points: what a level's error is about, as a rare crest shown somewhat
    /// late costs less than finer ground everywhere.</summary>
    /// <param name="spacing">How far apart its points lie, in metres of a body of Earth's cells.</param>
    /// <param name="hills">How high the hills are, in the same.</param>
    /// <param name="width">How wide the body's cells are, in Earth's.</param>
    public static double UsuallyOff(double spacing, double hills, double width)
    {
        var off = Of(Usual, spacing, hills);

        // Earth's own are a hair wider than 1, by rounding.
        if (width > 1.01 && ColumnOf(spacing) < UsualOfWide[0].Length)
        {
            off = Math.Max(off, Of(UsualOfWide, spacing, hills) * width / Wide);
        }

        return Margin * off;
    }

    /// <summary>How far it lies off them at most: what bounds hold by.</summary>
    /// <param name="spacing">As for <see cref="UsuallyOff"/>.</param>
    /// <param name="hills">As for <see cref="UsuallyOff"/>.</param>
    /// <param name="width">As for <see cref="UsuallyOff"/>.</param>
    public static double MostOff(double spacing, double hills, double width) => Margin * Of(Most, spacing, hills) * Math.Max(1, width / Wide);

    // Up to what height of a body's highest hills its rivers count by themselves, in metres: higher ones hide them, as the search behind the tables found.
    private const double Flat = 320;

    // How far a grid lies off the kink at the water's edge, as a share of how far apart its points are.
    private const double Kink = 0.2;

    /// <summary>Whether a body's hills are so low that the tables say too little beside its rivers: a river's bed, its banks and the steps of its floor
    /// don't go by the hills.</summary>
    /// <param name="hills">How high its highest hills are, in metres of a body of Earth's cells.</param>
    public static bool IsFlat(double hills) => hills <= Flat;

    /// <summary>How far a river's floor and banks lie over its water at most, in metres: as <see cref="RiverField"/> makes them.</summary>
    /// <param name="deepest">How deep the river is, which says how wide it is too; 0 for none.</param>
    /// <param name="size">Metres of the body for one of a body of Earth's cells.</param>
    public static double OverWater(double deepest, double size)
    {
        if (deepest <= 0)
        {
            return 0;
        }

        var (depth, width) = (deepest / RiverShape.DeepestPerDepth, RiverShape.WidthOf(RiverShape.DischargeOfDepth(deepest / RiverShape.DeepestPerDepth)));
        return (1.6 * RiverShape.BanksOf(depth)) + (0.01 * width) + (((0.004 * 1_500) + 1) * size);
    }

    /// <summary>How far a grid lies off a river's bed and banks on flat land, in metres: no more than all of them, nor than the kink at the water's edge.</summary>
    /// <param name="spacing">How far apart its points lie, in metres.</param>
    /// <param name="deepest">As for <see cref="OverWater"/>.</param>
    /// <param name="size">As for <see cref="OverWater"/>.</param>
    public static double RiverOff(double spacing, double deepest, double size) => Math.Min(Kink * spacing, deepest + OverWater(deepest, size));

    /// <summary>Which column a spacing is looked up in, the coarser one of two.</summary>
    public static int ColumnOf(double spacing)
    {
        var column = 0;
        while (column < Usual[0].Length - 1 && spacing <= Widest / (1 << (column + 1)))
        {
            column++;
        }

        return column;
    }

    /// <summary>How far apart the points of a column's grid lie at most.</summary>
    public static double SpacingOf(int column) => Widest / (1 << column);

    /// <summary>Which row a height of hills is looked up in.</summary>
    public static int RowOf(double hills)
    {
        var row = 0;
        while (hills > HillsTo[row])
        {
            row++;
        }

        return row;
    }

    // Past the last column it goes on halving, as ground so close is as good as flat.
    private static double Of(double[][] table, double spacing, double hills)
    {
        var column = ColumnOf(spacing);
        return table[RowOf(hills)][column] * Math.Min(1, spacing / (Widest / (1 << column)));
    }
}
