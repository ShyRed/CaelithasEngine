using CaelithasEngine.Core.Analysis;

namespace WBakeCost;

/// <summary>A body cut into regions of whole coarse cells. Every coarse cell has exactly one.</summary>
[Deterministic]
internal sealed class Regions
{
    private Regions(string shape, int[] of)
    {
        Shape = shape;
        Of = of;
        var count = 0;
        foreach (var r in of)
        {
            count = Math.Max(count, r + 1);
        }

        var sizes = new int[count];
        foreach (var r in of)
        {
            sizes[r]++;
        }

        Cells = new int[count][];
        for (var r = 0; r < count; r++)
        {
            Cells[r] = new int[sizes[r]];
            sizes[r] = 0;
        }

        for (var c = 0; c < of.Length; c++)
        {
            Cells[of[c]][sizes[of[c]]++] = c;
        }
    }

    public string Shape { get; }

    public int Count => Cells.Length;

    /// <summary>The region of each coarse cell.</summary>
    public int[] Of { get; }

    /// <summary>The coarse cells of each region, ascending.</summary>
    public int[][] Cells { get; }

    /// <summary>Squares, 8 × 8 a face. Shifted by half a square both ways they are the control: ground without the edges
    /// of the others.</summary>
    public static Regions Squares(CoarseMap map, bool shifted = false)
    {
        var of = new int[map.Cells];
        for (var c = 0; c < of.Length; c++)
        {
            of[c] = Square(map, c, shifted);
        }

        return new Regions(shifted ? "shifted" : "squares", of);
    }

    private static int Square(CoarseMap map, int cell, bool shifted)
    {
        var side = map.Lattice.N / 8;
        var shift = shifted ? side / 2 : 0;
        var across = shifted ? 9 : 8;
        return (((map.Lattice.Face(cell) * across) + ((map.Lattice.Row(cell) + shift) / side)) * across) + ((map.Lattice.Column(cell) + shift) / side);
    }

    /// <summary>Regions that follow the coarse rivers: whole branches of the river tree, none over
    /// <paramref name="most"/> cells of land, and coastal catchments under <paramref name="least"/> cells together by the
    /// square their mouth is in.</summary>
    public static Regions Watersheds(CoarseMap map, int most, int least)
    {
        var n = map.Cells;
        var waiting = new int[n];
        for (var c = 0; c < n; c++)
        {
            if (!map.Sea[c] && !map.Sea[map.Receiver[c]])
            {
                waiting[map.Receiver[c]]++;
            }
        }

        // From the sources down. What a cell keeps of its branches never depends on the order they are visited in.
        var order = new List<int>(n);
        for (var c = 0; c < n; c++)
        {
            if (!map.Sea[c] && waiting[c] == 0)
            {
                order.Add(c);
            }
        }

        var kept = new int[n];
        var root = new bool[n];
        for (var at = 0; at < order.Count; at++)
        {
            var c = order[at];
            var total = 1;
            for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
            {
                total += IsBranch(map, map.Neighbour[k], c) ? kept[map.Neighbour[k]] : 0;
            }

            while (total > most)
            {
                var largest = -1;
                for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
                {
                    var b = map.Neighbour[k];
                    if (IsBranch(map, b, c) && !root[b] && (largest < 0 || kept[b] > kept[largest] || (kept[b] == kept[largest] && b < largest)))
                    {
                        largest = b;
                    }
                }

                root[largest] = true;
                total -= kept[largest];
            }

            kept[c] = total;
            var r = map.Receiver[c];
            if (map.Sea[r])
            {
                root[c] = true;
            }
            else if (--waiting[r] == 0)
            {
                order.Add(r);
            }
        }

        // Number them: roots ascending, small catchments sharing a number while they fit.
        var of = new int[n];
        Array.Fill(of, -1);
        var count = 0;
        var group = new int[6 * 64];
        var room = new int[6 * 64];
        for (var c = 0; c < n; c++)
        {
            if (!root[c])
            {
                continue;
            }

            if (kept[c] >= least || !map.Sea[map.Receiver[c]])
            {
                of[c] = count++;
                continue;
            }

            var square = Square(map, c, false);
            if (room[square] < kept[c])
            {
                group[square] = count++;
                room[square] = most;
            }

            room[square] -= kept[c];
            of[c] = group[square];
        }

        for (var at = order.Count - 1; at >= 0; at--)
        {
            var c = order[at];
            of[c] = of[c] >= 0 ? of[c] : of[map.Receiver[c]];
        }

        // Sea beside land goes with that land, as the fine coast may lie in it; the rest by squares.
        var land = count;
        Array.Fill(group, -1);
        for (var c = 0; c < n; c++)
        {
            if (!map.Sea[c])
            {
                continue;
            }

            var beside = int.MaxValue;
            for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
            {
                var b = map.Neighbour[k];
                beside = b >= 0 && !map.Sea[b] ? Math.Min(beside, of[b]) : beside;
            }

            if (beside < land)
            {
                of[c] = beside;
                continue;
            }

            var square = Square(map, c, false);
            group[square] = group[square] < 0 ? count++ : group[square];
            of[c] = group[square];
        }

        return new Regions("watersheds", of);
    }

    private static bool IsBranch(CoarseMap map, int cell, int of) => cell >= 0 && map.Receiver[cell] == of;
}

/// <summary>What a region holds at a fine cell beside its edge. Both sides must get the same bits.</summary>
/// <param name="Height">Ground, or the level of a large river.</param>
/// <param name="River">Whether a large river stands here.</param>
/// <param name="Inflow">Water that enters here from another region, whole units.</param>
/// <param name="Exit">Whether a coarse cell's water leaves its region here.</param>
internal readonly record struct EdgeCell(double Height, bool River, long Inflow, bool Exit);

/// <summary>A region's edge as the region works it out alone: two rows of cells inside, two outside.</summary>
[Deterministic]
internal static class RegionEdge
{
    public static List<(int Cell, EdgeCell Value)> Rows(Regions regions, Crossings crossings, int region)
    {
        var map = crossings.Map;
        var rows = new List<(int, EdgeCell)>();
        var outside = new SortedSet<int>();
        foreach (var coarse in regions.Cells[region])
        {
            var rim = false;
            for (var k = coarse * Grid.Slots; k < (coarse + 1) * Grid.Slots; k++)
            {
                var beside = map.Neighbour[k];
                if (beside >= 0 && regions.Of[beside] != region)
                {
                    rim = true;
                    outside.Add(beside);
                }
            }

            if (rim)
            {
                AddNear(regions, crossings, coarse, region, inside: true, rows);
            }
        }

        foreach (var coarse in outside)
        {
            AddNear(regions, crossings, coarse, region, inside: false, rows);
        }

        return rows;
    }

    private static void AddNear(Regions regions, Crossings crossings, int coarse, int region, bool inside, List<(int, EdgeCell)> rows)
    {
        var ground = crossings.Ground;
        for (var k = 0; k < ground.Ratio * ground.Ratio; k++)
        {
            // Inside, cells near anything that isn't the region; outside, cells near the region.
            var cell = ground.FineOf(coarse, k % ground.Ratio, k / ground.Ratio);
            if (Near(regions, crossings, cell, region, within: !inside))
            {
                rows.Add((cell, At(regions, crossings, cell)));
            }
        }
    }

    /// <summary>Whether a cell of the region (or, if not <paramref name="within"/>, one of another) lies at most two
    /// cells away.</summary>
    public static bool Near(Regions regions, Crossings crossings, int cell, int region, bool within)
    {
        for (var a = 0; a < Grid.Slots; a++)
        {
            var n = crossings.Fine.Neighbour(cell, a);
            if (n < 0)
            {
                continue;
            }

            if ((regions.Of[crossings.Ground.CoarseOf(n)] == region) == within)
            {
                return true;
            }

            for (var b = 0; b < Grid.Slots; b++)
            {
                var m = crossings.Fine.Neighbour(n, b);
                if (m >= 0 && (regions.Of[crossings.Ground.CoarseOf(m)] == region) == within)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>A cell beside an edge. Asks which regions lie around it, never which one is asking.</summary>
    public static EdgeCell At(Regions regions, Crossings crossings, int cell)
    {
        var map = crossings.Map;
        var coarse = crossings.Ground.CoarseOf(cell);
        var height = crossings.HeightAt(cell, out var river);
        var exit = false;
        if (!map.Sea[coarse] && regions.Of[map.Receiver[coarse]] != regions.Of[coarse])
        {
            var leaves = crossings.Leaves(coarse);
            exit = leaves.From == cell;
            if (exit && !river)
            {
                // A stream leaves over the higher of the two cells, so it falls to the other side.
                height = Math.Max(height, crossings.HeightAt(leaves.To, out _));
            }
        }

        long inflow = 0;
        for (var k = coarse * Grid.Slots; k < (coarse + 1) * Grid.Slots; k++)
        {
            var from = map.Neighbour[k];
            if (from >= 0 && map.Receiver[from] == coarse && regions.Of[from] != regions.Of[coarse] && crossings.Leaves(from).To == cell)
            {
                inflow += map.Upstream[from];
            }
        }

        return new EdgeCell(height, river, inflow, exit);
    }
}
