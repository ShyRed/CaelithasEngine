using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Where the water of a body's dry basins stands on fine cells, and what its full lakes lose, for what holds its waters
/// (<see cref="HeldWaters"/>).</summary>
/// <remarks>A coarse cell is larger than most lakes that don't run over. So of their bed's fine cells the lowest are filled, until the air takes from
/// them what comes.</remarks>
[Deterministic]
internal static class DryBasins
{
    /// <summary>A lake smaller than this share of a fine cell is none: its river ends on the bed.</summary>
    public const double Least = 0.1;

    /// <summary>What each lake loses, by its number, in the units of <see cref="HeldWaters.WaterOf"/>.</summary>
    /// <param name="map">The coarse map.</param>
    /// <param name="water">What its cells lose.</param>
    /// <param name="lakes">Its lakes.</param>
    public static Dictionary<int, long> LossOf(BodyMap map, OpenWater water, IEnumerable<Lake> lakes)
    {
        var loss = lakes.Where(lake => !lake.IsClosed).ToDictionary(lake => lake.Id, _ => 0L);
        var layer = map.Layer<int>(DrainageStage.Lake);
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            if (layer[cell] >= 0 && loss.TryGetValue(layer[cell], out var before))
            {
                loss[layer[cell]] = before + (water.UnitsIn(cell) * map.Grid.Area(cell));
            }
        }

        return loss;
    }

    /// <summary>So far over its water, or its lowest ground, a dry basin's flat bed reaches at most, in metres on ground of Earth's heights. Where wetter times
    /// had far more water, in a deep basin, that left terraces up its slopes, and the floor is as wide as what it washed down has filled.</summary>
    public const double Filled = 60;

    /// <summary>The fine cells that may have a dry basin's water, the lowest first: how high each lies, in metres above the sea, and what it would
    /// lose.</summary>
    /// <param name="coarse">The map's cells.</param>
    /// <param name="bed">Those of its bed.</param>
    /// <param name="water">What cells lose under it.</param>
    /// <param name="waters">Knows the fine cells of a coarse one.</param>
    /// <param name="ground">Coarse ground on fine cells.</param>
    public static (float[] Heights, double[] Losses) CellsOf(BodyGrid coarse, List<int> bed, OpenWater water, HeldWaters waters, FineGround ground)
    {
        var fine = BodyGrid.Whole(coarse.Size * BakeRegions.Fineness);
        var cells = new List<(float Height, int Cell, double Loss)>();
        foreach (var block in bed)
        {
            var (loss, first) = (water.LossIn(block) * Erosion.UnitsPerMetre, fine.Place(waters.FirstCellOf(block)));
            for (var k = 0; k < BakeRegions.Fineness * BakeRegions.Fineness; k++)
            {
                var cell = BodyGrid.Number(first.Face, first.X + (k % BakeRegions.Fineness), first.Y + (k / BakeRegions.Fineness), fine.Size);
                if (waters.MayBeWet(cell, block))
                {
                    cells.Add((ground.At(cell), cell, loss * fine.Area(cell)));
                }
            }
        }

        cells.Sort();
        return ([.. cells.Select(cell => cell.Height)], [.. cells.Select(cell => cell.Loss)]);
    }

    /// <summary>How high water stands on some ground when the air takes as much as comes. A cell is under water where it lies below.</summary>
    /// <param name="heights">The ground's cells, rising.</param>
    /// <param name="losses">What each loses under water.</param>
    /// <param name="comes">The water, in the same units.</param>
    /// <returns>The level, no higher than the highest cell; NaN for less water than <see cref="Least"/> of the lowest cell loses.</returns>
    public static double LevelOf(ReadOnlySpan<float> heights, ReadOnlySpan<double> losses, double comes)
    {
        if (heights.Length == 0 || comes <= 0 || comes < Least * losses[0])
        {
            return double.NaN;
        }

        var wet = 0;
        while (wet < heights.Length && losses[wet] <= comes)
        {
            comes -= losses[wet++];
        }

        if (wet == heights.Length)
        {
            return heights[^1];
        }

        // Between the last cell that is all under water and the next, by how much of that one's loss is left. Never as low as the first of them, as
        // that one is wet. A lake smaller than a cell still has the lowest.
        var share = comes / losses[wet];
        wet = Math.Max(wet, 1);
        return wet == heights.Length ? heights[^1] : heights[wet - 1] + (((double)heights[wet] - heights[wet - 1]) * (0.05 + (0.9 * share)));
    }
}
