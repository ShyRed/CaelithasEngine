using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The large rivers of a body as a <see cref="RiverNetwork"/>, once for the body: every Bake Region and every Node reads the
/// same ones.</summary>
/// <remarks>
/// <b>Their water is the coarse map's,</b> everywhere: where a river leaves a coarse cell it carries what the coarse map says, and
/// between there and where it came in it grows evenly. So width and level agree at any region's edge, which water routed on fine
/// ground doesn't. What <see cref="HeldWaters"/> calls a river's level is the water's surface: the ground beside it is never cut below
/// that.
/// </remarks>
[Deterministic]
internal static class LargeRivers
{
    /// <summary>Lays the curves over a body's held rivers.</summary>
    /// <param name="waters">The body's waters.</param>
    /// <param name="water">What they carry (<see cref="WaterOf"/>).</param>
    /// <param name="ground">Coarse ground on fine cells.</param>
    /// <param name="grid">The whole body's fine cells.</param>
    /// <param name="shape">How the body's rivers look.</param>
    /// <param name="foot">What they come down to, where the water below lets them.</param>
    /// <param name="least">Narrower rivers are left out, in metres.</param>
    public static RiverNetwork Of(HeldWaters waters, long[] water, FineGround ground, BodyGrid grid, RiverShape shape, HillsFoot foot, double least)
    {
        var cells = new RiverCell[water.Length];
        for (var k = 0; k < cells.Length; k++)
        {
            var (cell, block, level) = waters.RiverAt(k);
            level -= waters.IsInBed(cell) ? 0 : (float)foot.Below(cell, level, change: 0);
            var down = waters.DownOf(cell);
            var river = down < 0 ? -1 : waters.IndexOf(down);
            cells[k] = new RiverCell(cell, river, water[k], level) { Adds = river < 0 || Adds(waters, block, river) };
            if (down >= 0 && river < 0)
            {
                waters.At(down, ground.At(down), out var end);
                cells[k] = cells[k] with { Mouth = down, MouthLevel = end };
            }

            // A river that leaves a lake begins in it. Behind a pond the lake isn't beside it, and then it begins on land.
            var lake = waters.LakeIn(block);
            for (var slot = 0; slot < BodyGrid.Slots && !float.IsNaN(lake) && cells[k].Source < 0; slot++)
            {
                var beside = grid.Neighbour(cell, slot);
                if (beside >= 0 && waters.At(beside, ground.At(beside), out var level2) == Bodies.Water.Lake && level2 == lake)
                {
                    cells[k] = cells[k] with { Source = beside, SourceLevel = level2 };
                }
            }
        }

        return new RiverNetwork(grid, shape, least, cells);
    }

    // A few rivers find no way but into one that isn't theirs. The coarse map counts their water where it wanted them.
    private static bool Adds(HeldWaters waters, int block, int down) => waters.RiverAt(down).Block is var into && (into == block || into == waters.NextOf(block));

    /// <summary>What leaves each of the cells large rivers hold, by <see cref="HeldWaters.RiverAt"/> and in the units of <see cref="HeldWaters.WaterOf"/>.
    /// Where one runs into a river that isn't its own, that one has at least as much from there on.</summary>
    public static long[] WaterOf(HeldWaters waters)
    {
        var water = new long[waters.RiverCells];
        var (joined, comesIn) = (new Dictionary<int, long>(), new HashSet<int>());
        for (var k = 0; k < water.Length; k++)
        {
            var (cell, block, _) = waters.RiverAt(k);
            if (waters.IndexOf(waters.DownOf(cell)) is >= 0 and var down && waters.RiverAt(down).Block is var into && into != block && Adds(waters, block, down))
            {
                joined[into] = joined.GetValueOrDefault(into) + waters.WaterOf(block);
                _ = comesIn.Add(down);
            }
        }

        // The cells of one coarse cell's river follow each other, the lowest first.
        for (var (first, end) = (0, 0); first < water.Length; first = end)
        {
            var block = waters.RiverAt(first).Block;
            for (end = first + 1; end < water.Length && waters.RiverAt(end).Block == block; end++)
            {
            }

            // Where a river begins it has all the water at once that no large one brings: a lake lets it out so, and the streams above have come
            // together already, on a stretch beside which a large one comes in farther down too.
            var rest = waters.WaterOf(block) - joined.GetValueOrDefault(block);
            var start = comesIn.Contains(end - 1) ? 0 : rest;

            var (each, left) = Math.DivRem(rest - start, end - first);
            for (var k = first; k < end; k++)
            {
                water[k] += each + (k - first < left ? 1 : 0) + (k == end - 1 ? start : 0);
            }
        }

        var least = new long[water.Length];
        for (var k = water.Length - 1; k >= 0; k--)
        {
            var (cell, block, _) = waters.RiverAt(k);
            var down = waters.IndexOf(waters.DownOf(cell));
            if (down >= 0 && Adds(waters, block, down))
            {
                (water[down], least[down]) = (water[down] + water[k], Math.Max(least[down], least[k]));
            }
            else if (down >= 0)
            {
                least[down] = Math.Max(least[down], Math.Max(water[k], least[k]));
            }

            water[k] = Math.Max(water[k], least[k]);
        }

        return water;
    }
}
