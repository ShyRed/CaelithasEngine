namespace CaelithasEngine.Rendering.Views;

/// <summary>
/// The sizes of one View's grass lists for a Quality (<see cref="GrassDraw"/>): the near and the far blades, the tile
/// pass's work items, the heads on stems and the quad cards. High's are N6c-2's, which its walks never overflowed;
/// another Quality's are High's scaled by how many its <see cref="BladeDistances"/> and <see cref="CardDistances"/>
/// stand, as their integrals over the ground around the camera: blades by <see cref="BladeDistances.Rho0"/>, cards by
/// their own densities.
/// </summary>
/// <param name="Near">Blades drawn near, over 40 px tall.</param>
/// <param name="Far">Blades drawn far.</param>
/// <param name="Items">The tile pass's work items, 16 candidates each.</param>
/// <param name="Stemmed">Flower heads on their stems, within grass.slang's StemFar.</param>
/// <param name="Quads">Quad cards: the heads past StemFar and the fallen leaves.</param>
internal readonly record struct GrassLists(int Near, int Far, int Items, int Stemmed, int Quads)
{
    /// <summary>High's lists, sized in N6c-2.</summary>
    public static readonly GrassLists High = new(48_000, 160_000, 1 << 17, 48_000, 64_000);

    // A blade record and a work item, grass.slang's Blade and Item.
    public const int BladeBytes = 48;
    public const int ItemBytes = 16;

    // grass.slang's StemFar: heads within it stand on stems.
    private const float StemFar = 10;

    // The tile pass's candidates per work item (grass.slang's ItemCandidates), and a tile's ground, about 1.2 m square.
    private const float ItemCandidates = 16;
    private const float TileArea = 1.44f;

    // Where a blade turns from near to far depends on the screen, not the Quality: each list takes the largest of its
    // ratios to High's over these splits.
    private static readonly float[] Splits = [4, 6, 8, 12, 16];

    /// <summary>The blade records of one View's lists, all four.</summary>
    public int Blades => Near + Far + Stemmed + Quads;

    /// <summary>One View's lists on the GPU, in bytes.</summary>
    public long Bytes => ((long)Blades * BladeBytes) + ((long)Items * ItemBytes);

    /// <summary>The lists for a Quality's distances: High's, scaled by the share of blades, visits and cards its
    /// distances stand to High's, each rounded up to a thousand (the items to 1,024).</summary>
    public static GrassLists Of(BladeDistances blades, CardDistances cards)
    {
        var high = BladeDistances.Of(ScatterQuality.High);
        var highCards = CardDistances.Of(ScatterQuality.High);
        if (blades == high && cards == highCards)
        {
            return High;
        }

        var near = 0.0;
        var far = 0.0;
        foreach (var split in Splits)
        {
            near = Math.Max(near, Stand(blades, 0, split) / Stand(high, 0, split));
            far = Math.Max(far, Stand(blades, split, blades.Far) / Stand(high, split, high.Far));
        }

        var items = Visits(blades) / Visits(high);

        // A card stands where a candidate's roll falls under share × (FlowerRho / Rho0) × flowers (BladePlacement's
        // PlaceCards), so Rho0 cancels: cards scale with FlowerRho or LeafRho, unless a drift takes every candidate,
        // where they scale with Rho0. Each list takes the larger.
        var rho = blades.Rho0 / high.Rho0;
        var flowers = Math.Max(cards.FlowerRho / highCards.FlowerRho, rho);
        var litter = Math.Max(cards.LeafRho / highCards.LeafRho, rho);
        var stemmed = flowers * Share(blades, 0, Math.Min(StemFar, cards.FlowerFar)) / Share(high, 0, StemFar);
        var heads = flowers * Share(blades, StemFar, cards.FlowerFar) / Share(high, StemFar, highCards.FlowerFar);
        var leaves = litter * Share(blades, 0, cards.LeafFar) / Share(high, 0, highCards.LeafFar);
        return new GrassLists(
            Round(High.Near * near, 1_000),
            Round(High.Far * far, 1_000),
            Round(High.Items * items, 1_024),
            Round(High.Stemmed * stemmed, 1_000),
            Round(High.Quads * Math.Max(heads, leaves), 1_000));
    }

    // The blades standing on a ring of ground from r0 to r1 metres, per radian.
    private static double Stand(BladeDistances d, float r0, float r1) => d.Rho0 * Share(d, r0, r1);

    // The integral of the share over r dr from r0 to r1 metres, by the midpoint rule in centimetre steps.
    private static double Share(BladeDistances d, float r0, float r1)
    {
        const double step = 0.01;
        var sum = 0.0;
        for (var r = r0 + (step / 2); r < r1; r += step)
        {
            sum += d.Share((float)r) * r;
        }

        return sum * step;
    }

    // The tile pass's work items to the far distance, per radian: the visited candidates in items of ItemCandidates,
    // with half an item lost to rounding on each tile.
    private static double Visits(BladeDistances d) => (Stand(d, 0, d.Far) / ItemCandidates) + (0.5 * d.Far * d.Far / 2 / TileArea);

    private static int Round(double count, int to) => Math.Max(to, (int)Math.Ceiling(count / to) * to);
}
