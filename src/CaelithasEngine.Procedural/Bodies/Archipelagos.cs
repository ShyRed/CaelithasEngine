using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using static CaelithasEngine.Procedural.Bodies.SphereWays;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Where a body's archipelagos lie: stretches of its shelves, and where one is pinned.</summary>
/// <remarks>
/// The islands are far smaller than a cell of the coarse map, which only says how much of a cell belongs to an archipelago
/// (<see cref="Layer"/>) and stays sea there: Climate, rivers and regions see the sea, and the ground alone puts the islands into it
/// (<see cref="IslandGround"/>). So no river runs on one, and none is built over that a river would run into.
/// </remarks>
[Deterministic]
internal static class Archipelagos
{
    /// <summary>The layer of how far a cell belongs to one, 0 to 255. Only a body that has any has it.</summary>
    public const string Layer = "drowned";

    /// <summary>From side to side of a pinned one that doesn't say, as a chord.</summary>
    public const double UsualWidth = 150 * Km;

    /// <summary>How deep under the sea the map lies in one, in metres of a body like Earth. The ground there is the islands' own, so it is
    /// only to be well under the sea.</summary>
    public const double Floor = 60;

    // Of Earth's shelves about so much is thick with islands: the Baltic, Norway, Dalmatia, the Aegean, Maine, Labrador, Chile, Ha Long. Our
    // own reckoning, not a source's.
    private const double EarthsShare = 0.05;

    // Metres under the sea, before the scale: a shelf ends at 170, and its slope begins.
    private const double Deepest = 260;

    // Lattice cells of the noise that picks them, about 450 km, and how fast one begins at its side.
    private const double Frequency = 14;
    private const double Side = 0.3;

    // How many cells round one have to be shelf or land for it to count in full, and from what share of them on it counts at all: so islands get
    // fewer towards the open sea.
    private const int Rounds = 3;
    private const double LeastRound = 0.35;
    private const double MostRound = 0.9;

    // So many of the eight cells beside one have to belong to it too.
    private const int LeastBeside = 3;

    /// <summary>Marks the cells and lays their ground well under the sea.</summary>
    /// <param name="grid">The body's.</param>
    /// <param name="asked">What the body asks for.</param>
    /// <param name="scale">What all heights are multiplied by afterwards.</param>
    /// <param name="seed">The body's.</param>
    /// <param name="height">In metres before the scale.</param>
    /// <param name="sea">The sea's level.</param>
    /// <param name="areas">Of each cell.</param>
    /// <returns>Layer <see cref="Layer"/>; null where no cell is one's.</returns>
    public static byte[]? Place(BodyGrid grid, in LandformParameters asked, double scale, Seed seed, float[] height, double sea, ReadOnlySpan<long> areas)
    {
        if (scale <= 0)
        {
            return null;
        }

        var (share, any) = (new double[grid.Count], false);
        if (asked.Archipelagos > 0 && grid.Size >= 256)
        {
            // On the shape they would lie elsewhere than on the coarse map, as old ranges would. Pinned ones are where they are.
            Natural(grid, asked.Archipelagos, seed, height, sea, areas, share);
        }

        var cellSide = Math.PI / 2 / grid.Size;
        foreach (var pin in asked.Pins)
        {
            if (pin.Kind != LandformKind.Archipelago)
            {
                continue;
            }

            var (place, reach) = (PlaceAt(pin.LatitudeDegrees, pin.LongitudeDegrees), (pin.Width / asked.Radius ?? UsualWidth) / 2);
            var home = grid.CellAt(place);
            for (var cell = 0; cell < share.Length; cell++)
            {
                var inside = cell == home ? 1 : ((reach - Math.Sqrt(Square(grid.Direction(cell) - place))) / cellSide) + 0.5;
                share[cell] = Math.Max(share[cell], height[cell] < sea ? Math.Clamp(inside, 0, 1) : 0);
            }
        }

        var (layer, floor) = (new byte[grid.Count], sea - (Floor * IslandGround.SizeOf(asked.Radius) / scale));
        for (var cell = 0; cell < layer.Length; cell++)
        {
            layer[cell] = (byte)Math.Round(255 * share[cell]);
            if (layer[cell] != 0)
            {
                var part = Math.Min(1, layer[cell] / (255.0 * IslandGround.Whole));
                (height[cell], any) = ((float)(height[cell] + ((floor - height[cell]) * part)), true);
            }
        }

        return any ? layer : null;
    }

    // How far from the open sea a cell lies, 0 to 1: means over ever wider rounds of which cells are shelf or land.
    private static float[] Inward(BodyGrid grid, float[] height, double sea)
    {
        var inward = Array.ConvertAll(height, metres => metres > sea - Deepest ? 1f : 0f);
        for (var round = 0; round < Rounds; round++)
        {
            var before = inward.AsSpan().ToArray();
            for (var cell = 0; cell < inward.Length; cell++)
            {
                var (sum, count) = (before[cell], 1);
                for (var slot = 0; slot < BodyGrid.Slots; slot++)
                {
                    if (grid.Neighbour(cell, slot) is >= 0 and var near)
                    {
                        (sum, count) = (sum + before[near], count + 1);
                    }
                }

                inward[cell] = sum / count;
            }
        }

        return Array.ConvertAll(inward, share => (float)HillNoise.Ease((share - LeastRound) / (MostRound - LeastRound)));
    }

    // The stretches of shelf where a broad noise is highest, as many as it takes for the share. A larger share begins lower, so it only adds.
    private static void Natural(BodyGrid grid, double amount, Seed seed, float[] height, double sea, ReadOnlySpan<long> areas, double[] share)
    {
        var noise = PlateModel.Fields.Octaves(seed.Derive("archipelagos"), Frequency, 1, 3, grid.Size);
        var (shelf, all) = (new List<(double Noise, int Cell)>(), 0L);
        for (var cell = 0; cell < height.Length; cell++)
        {
            if (height[cell] < sea && height[cell] > sea - Deepest)
            {
                shelf.Add((noise.Sample(grid.Direction(cell)), cell));
                all += areas[cell];
            }
        }

        shelf.Sort((a, b) => a.Noise != b.Noise ? b.Noise.CompareTo(a.Noise) : a.Cell.CompareTo(b.Cell));
        var (left, last) = (EarthsShare * amount * all, 0);
        while (last < shelf.Count && left > 0)
        {
            left -= areas[shelf[last++].Cell];
        }

        if (last == 0)
        {
            return;
        }

        var (least, inward) = (shelf[last - 1].Noise, Inward(grid, height, sea));
        foreach (var (value, cell) in shelf)
        {
            share[cell] = Math.Clamp((value - least) / Side, 0, 1) * inward[cell];
        }

        // One or two cells by themselves would be half an archipelago, half the sea that was there. Where more are asked for no cell loses a
        // neighbour, so this too only adds.
        var before = share.AsSpan().ToArray();
        foreach (var (_, cell) in shelf)
        {
            var beside = 0;
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                beside += grid.Neighbour(cell, slot) is >= 0 and var near && before[near] > 0 ? 1 : 0;
            }

            share[cell] = beside >= LeastBeside ? share[cell] : 0;
        }
    }
}
