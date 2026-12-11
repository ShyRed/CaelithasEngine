namespace CaelithasEngine.Bench;

/// <summary>The small amount of statistics the tool needs. Medians and MAD, because one slow sample must not move them.</summary>
internal static class Statistics
{
    /// <summary>The median of <paramref name="values"/>; the mean of the middle two for an even count. Zero for none.</summary>
    public static double Median(ReadOnlySpan<double> values)
    {
        if (values.IsEmpty)
        {
            return 0;
        }

        var sorted = values.ToArray();
        Array.Sort(sorted);
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>
    /// The noise of <paramref name="values"/> as a fraction of their median: the median absolute deviation, scaled by
    /// 1.4826 so it matches a standard deviation for normal data. A fraction of 0.03 means samples typically sit 3%
    /// from the median. Zero when the median is zero.
    /// </summary>
    public static double RelativeNoise(ReadOnlySpan<double> values)
    {
        var median = Median(values);
        if (median == 0)
        {
            return 0;
        }

        var deviations = new double[values.Length];
        for (var i = 0; i < deviations.Length; i++)
        {
            deviations[i] = Math.Abs(values[i] - median);
        }

        return 1.4826 * Median(deviations) / Math.Abs(median);
    }
}
