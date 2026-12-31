using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How far the sea reaches into what a body's coarse map calls land.</summary>
/// <remarks>The map's cells are 39 km wide on Earth, and finer ground between two of them may lie under the sea's level: a bay, a strait, a hollow with a
/// gap. What hangs together with the sea under that level is the sea. Low ground alone isn't: between mountains it may lie far below and dry. Only ground
/// along the sea is asked, so a body without one pays nothing.</remarks>
[Deterministic]
internal static class SeaReach
{
    /// <summary>The fine cells that the sea reaches from others, over finished ground.</summary>
    /// <param name="fine">The body's fine cells.</param>
    /// <param name="starts">The sea's own cells along the land.</param>
    /// <param name="isSea">Whether a cell is the map's sea, which needs no asking.</param>
    /// <param name="landAt">The ground without any river, in metres above the sea.</param>
    /// <returns>Each once, those nearer to the sea first.</returns>
    public static List<int> From(BodyGrid fine, List<int> starts, Func<int, bool> isSea, Func<double3, double> landAt)
    {
        var (open, isLow, reached) = (new Queue<int>(starts), new Dictionary<int, bool>(), new List<int>());
        var isTaken = new HashSet<int>(starts);
        while (open.TryDequeue(out var cell))
        {
            var here = fine.Direction(cell);
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (fine.Neighbour(cell, slot) is not (>= 0 and var other) || isTaken.Contains(other))
                {
                    continue;
                }

                var there = fine.Direction(other);
                if (!isLow.TryGetValue(other, out var low))
                {
                    low = !isSea(other) && landAt(SphereWays.Unit(there)) < RiverNetwork.InTheSea;
                    isLow.Add(other, low);
                }

                if (low && landAt(SphereWays.Unit(here + there)) < 0)
                {
                    isTaken.Add(other);
                    reached.Add(other);
                    open.Enqueue(other);
                }
            }
        }

        return reached;
    }

    /// <summary>Whether finished ground lies under the sea at a cell's middle or halfway to any cell around it.</summary>
    /// <param name="fine">The body's fine cells.</param>
    /// <param name="cell">One of them.</param>
    /// <param name="landAt">The ground without any river, in metres above the sea.</param>
    public static bool IsAnyIn(BodyGrid fine, int cell, Func<double3, double> landAt)
    {
        var here = fine.Direction(cell);
        if (landAt(SphereWays.Unit(here)) < RiverNetwork.InTheSea)
        {
            return true;
        }

        for (var slot = 0; slot < BodyGrid.Slots; slot++)
        {
            if (fine.Neighbour(cell, slot) is >= 0 and var other && landAt(SphereWays.Unit(here + fine.Direction(other))) < RiverNetwork.InTheSea)
            {
                return true;
            }
        }

        return false;
    }
}
