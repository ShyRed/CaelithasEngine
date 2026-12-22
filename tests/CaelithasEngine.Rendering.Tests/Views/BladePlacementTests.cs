using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

// Where grass blades stand (BladePlacement, the CPU twin of grass.slang's tile and blade passes): N6b's placement
// properties in the slice's plan. One property test over Seeds, Nodes, tiles, cameras and fields.
public sealed class BladePlacementTests
{
    private const int Side = BladePlacement.FieldSide;
    private const int Samples = BladePlacement.Quads + 1;

    // A Node of ground points on a gentle slope with a dent, any tile, any camera within the far distance's reach, any
    // field of mixed density with some bare texels, and the High prototype's distances or a variant of them.
    private static readonly Gen<Case> Cases = Gen.Select(
        Gen.UInt,
        Gen.Int[0, BladePlacement.Quads - 1],
        Gen.Int[0, BladePlacement.Quads - 1],
        Gen.Float[-30, 30].Array[3],
        Gen.Float[0, 1],
        Gen.Select(Gen.Float[200, 600], Gen.Float[2, 8], Gen.Float[1.5f, 4], Gen.Float[2, 6]),
        (node, x, y, camera, bare, d) =>
        {
            var distances = new BladeDistances(d.Item1, d.Item2, d.Item2 * d.Item3, d.Item2 * d.Item3 * d.Item4);
            var cards = new CardDistances(250, 40, distances.Far * 0.66f, distances.Far * 0.33f);
            return new Case(node, x, y, new float3(camera[0], 1.6f + MathF.Abs(camera[1]), camera[2]), bare, distances, cards);
        });

    [Fact]
    public void Blades_stand_inside_their_tile_on_grass_only_and_thin_with_distance_without_a_far_blade_missing_near()
    {
        var ground = Ground();
        var field = new uint2[Side * Side];
        var kept = new PlacedBlade[BladePlacement.MaxCandidates];
        var nearer = new PlacedBlade[BladePlacement.MaxCandidates];
        var cards = new PlacedCard[BladePlacement.MaxCandidates];
        var nearerCards = new PlacedCard[BladePlacement.MaxCandidates];
        var cardsKept = 0;
        Cases.Sample(
            c =>
            {
                Fill(field, c.Node, c.Bare);
                var tileCamera = Centre(ground, c.X, c.Y) + c.Camera;
                var count = BladePlacement.Place(field, ground, c.Distances, c.Node, c.X, c.Y, tileCamera, kept);
                var candidates = BladePlacement.Candidates(ground, c.Distances, c.X, c.Y);
                var visited = BladePlacement.Visited(ground, c.Distances, c.X, c.Y, tileCamera, candidates);
                for (var b = 0; b < count; b++)
                {
                    var blade = kept[b];

                    // Inside its tile, on the ground the renderer draws, and only where the field grows grass.
                    Assert.InRange(blade.U, 0f, 1f);
                    Assert.InRange(blade.V, 0f, 1f);
                    Assert.True(Distance(blade.Position, OnGround(ground, c.X, c.Y, blade.U, blade.V)) < 1e-4f, $"Blade {blade.Candidate} is off the ground.");
                    Assert.True(blade.Density > 0, $"Blade {blade.Candidate} stands where the field is bare.");

                    // The tile pass visits only the first candidates whose roll can pass at its nearest point.
                    Assert.True(blade.Candidate < visited, $"Blade {blade.Candidate} lies past the {visited} visited.");

                    // Thinned by its own distance: kept only while its roll is under the share there.
                    var share = c.Distances.Share(Distance(blade.Position, tileCamera)) * blade.Density;
                    Assert.True(blade.Roll < share, $"Blade {blade.Candidate} kept with roll {blade.Roll} over share {share}.");
                }

                // A camera halfway nearer keeps every blade the farther one kept: nothing flickers as it walks in.
                var closer = Centre(ground, c.X, c.Y) + (c.Camera * 0.5f);
                var near = BladePlacement.Place(field, ground, c.Distances, c.Node, c.X, c.Y, closer, nearer);
                for (var b = 0; b < count; b++)
                {
                    var found = false;
                    for (var n = 0; n < near && !found; n++)
                    {
                        found = nearer[n].Candidate == kept[b].Candidate;
                    }

                    if (Distance(kept[b].Position, closer) <= Distance(kept[b].Position, tileCamera))
                    {
                        Assert.True(found, $"Blade {kept[b].Candidate} vanished as the camera came nearer.");
                    }
                }

                // Cards come from the candidates the tile pass visits for the blades, so it never drops a tile a card is
                // kept in; they lie inside it, a flower head of a field kind or a fallen leaf; and a camera halfway nearer
                // keeps each one, as it keeps the blades.
                var placed = BladePlacement.PlaceCards(field, ground, c.Distances, c.Cards, c.Node, c.X, c.Y, tileCamera, cards);
                var placedNearer = BladePlacement.PlaceCards(field, ground, c.Distances, c.Cards, c.Node, c.X, c.Y, closer, nearerCards);
                cardsKept += placed;
                for (var k = 0; k < placed; k++)
                {
                    var card = cards[k];
                    Assert.True(card.Candidate < visited, $"Card {card.Candidate} lies past the {visited} visited.");
                    Assert.InRange(card.U, 0f, 1f);
                    Assert.InRange(card.V, 0f, 1f);
                    Assert.InRange(card.Kind, 0, 5);
                    var found = false;
                    for (var n = 0; n < placedNearer && !found; n++)
                    {
                        found = nearerCards[n].Candidate == card.Candidate;
                    }

                    if (Distance(card.Root, closer) <= Distance(card.Root, tileCamera))
                    {
                        Assert.True(found, $"Card {card.Candidate} vanished as the camera came nearer.");
                    }
                }

                // Under full density everywhere and every blade within the full-density radius, the stratified roll
                // keeps all but at most one of the expected count: candidates × density.
                Fill(field, c.Node, bare: -1);
                var inside = Centre(ground, c.X, c.Y) + new float3(0, 0.5f, 0);
                var full = BladePlacement.Place(field, ground, c.Distances, c.Node, c.X, c.Y, inside, kept);
                var expected = candidates * FullDensity;
                Assert.True(MathF.Abs(full - expected) <= 1.0001f, $"Kept {full} of {candidates} at density {FullDensity}, expected {expected}.");
            },
            iter: 2_000,
            threads: 1);
        Assert.True(cardsKept > 100, $"Only {cardsKept} cards kept across the cases.");
    }

    private const uint FullByte = 200;
    private const float FullDensity = FullByte / 255f;

    // The lists the blades and cards are kept in (GrassLists): High's as N6c-2 sized them, which its walks never
    // overflowed; the blades' lists follow the blades' density and the cards' their own, where Rho0 cancels; each
    // Quality's card lists hold, against High's, at least the share of cards the twin keeps (PlaceCards) on a drift, a
    // drift so dense it takes every candidate, and a litter floor; every Quality within a memory budget per View.
    [Fact]
    public void Grass_lists_keep_Highs_sizes_size_blades_by_their_density_and_cards_by_theirs_within_their_budgets()
    {
        Assert.Equal(GrassLists.High, Lists(ScatterQuality.High));
        var medium = BladeDistances.Of(ScatterQuality.Medium);
        var full = GrassLists.Of(medium, CardDistances.Of(ScatterQuality.Medium));
        var sparse = GrassLists.Of(medium with { Rho0 = medium.Rho0 / 2 }, CardDistances.Of(ScatterQuality.Medium));
        Assert.True(sparse.Near < full.Near && sparse.Far < full.Far && sparse.Items < full.Items, $"Half the blades kept {sparse}, against {full}.");
        Assert.Equal((full.Stemmed, full.Quads), (sparse.Stemmed, sparse.Quads));

        var ground = Ground();
        var field = new uint2[Side * Side];
        var placed = new PlacedCard[BladePlacement.MaxCandidates];
        foreach (var (flowers, density, litter) in new[] { (102u, 200u, 0u), (255u, 200u, 0u), (0u, 50u, 255u) })
        {
            Array.Fill(field, new uint2(density | (40u << 8) | (flowers << 16) | (1u << 24), 255u | (litter << 24)));
            var high = Kept(ScatterQuality.High);
            foreach (var quality in new[] { ScatterQuality.Low, ScatterQuality.Medium, ScatterQuality.Ultra })
            {
                var kept = Kept(quality);
                var lists = Lists(quality);
                Assert.True(
                    (float)lists.Stemmed / GrassLists.High.Stemmed >= 0.97f * kept.Stemmed / Math.Max(high.Stemmed, 1)
                    && (float)lists.Quads / GrassLists.High.Quads >= 0.97f * kept.Quads / Math.Max(high.Quads, 1),
                    $"{quality}'s card lists {lists} hold less of High's than the {kept} cards it keeps of High's {high} (flowers {flowers}, litter {litter}).");
            }
        }

        // Megabytes per View, for both frame slots: before, every Quality took High's twice, 35 MB.
        Assert.InRange(Lists(ScatterQuality.Low).Bytes / 1e6, 1, 7);
        Assert.InRange(Lists(ScatterQuality.Medium).Bytes / 1e6, 7, 15);
        Assert.InRange(Lists(ScatterQuality.High).Bytes / 1e6, 17, 18);
        Assert.InRange(Lists(ScatterQuality.Ultra).Bytes / 1e6, 35, 64);

        static GrassLists Lists(ScatterQuality quality) => GrassLists.Of(BladeDistances.Of(quality), CardDistances.Of(quality));

        // The cards a camera at the Node's corner keeps over a quarter of the ground to 52 m, every other tile: heads on
        // stems within grass.slang's StemFar, then the quads.
        (int Stemmed, int Quads) Kept(ScatterQuality quality)
        {
            var distances = BladeDistances.Of(quality);
            var cards = CardDistances.Of(quality);
            var camera = ground[0] + new float3(0, 1.6f, 0);
            var (stemmed, quads) = (0, 0);
            for (var y = 0; y < BladePlacement.Quads; y += 2)
            {
                for (var x = 0; x < BladePlacement.Quads; x += 2)
                {
                    if (Distance(Centre(ground, x, y), camera) > 52)
                    {
                        continue;
                    }

                    var count = BladePlacement.PlaceCards(field, ground, distances, cards, 7, x, y, camera, placed);
                    for (var k = 0; k < count; k++)
                    {
                        var onStem = placed[k].Kind < 4 && Distance(placed[k].Root, camera) < 10;
                        (stemmed, quads) = onStem ? (stemmed + 1, quads) : (stemmed, quads + 1);
                    }
                }
            }

            return (stemmed, quads);
        }
    }

    // A 76 m Node's lattice on a 5% slope with a 0.5 m dent in the middle.

    private static float3[] Ground()
    {
        var ground = new float3[Samples * Samples];
        const float Spacing = 76f / BladePlacement.Quads;
        for (var j = 0; j < Samples; j++)
        {
            for (var i = 0; i < Samples; i++)
            {
                var x = (i - (Samples / 2)) * Spacing;
                var z = (j - (Samples / 2)) * Spacing;
                var dent = -0.5f * MathF.Exp(-((x * x) + (z * z)) / 200f);
                ground[(j * Samples) + i] = new float3(x, (0.05f * x) + dent, z);
            }
        }

        return ground;
    }

    // Texel words as the GPU reads them: density, height, flowers and flower kind in the first, kind weights and litter
    // in the second. A share of texels is bare; a negative share makes every texel full.
    private static void Fill(uint2[] field, uint seed, float bare)
    {
        for (var t = 0; t < field.Length; t++)
        {
            var h = Mix(seed ^ (uint)t);
            var density = bare < 0 ? FullByte : (h & 0xFFFF) < bare * 65536 ? 0u : 40 + ((h >> 16) % 216);
            var height = 30 + ((h >> 8) % 60);
            var flowers = (h >> 3) % 120;
            var kind = (h >> 12) % 4;
            var litter = (h >> 20) % 256;
            field[t] = new uint2(density | (height << 8) | (flowers << 16) | (kind << 24), 255u | (litter << 24));
        }
    }

    private static float3 Centre(float3[] ground, int x, int y) => OnGround(ground, x, y, 0.5f, 0.5f);

    // The ground point at (u, v) inside quad (x, y), on the triangle the renderer draws (scatter.slang's split).
    private static float3 OnGround(float3[] ground, int x, int y, float u, float v)
    {
        var p00 = ground[(y * Samples) + x];
        var p10 = ground[(y * Samples) + x + 1];
        var p01 = ground[((y + 1) * Samples) + x];
        var p11 = ground[((y + 1) * Samples) + x + 1];
        return u >= v ? p00 + ((p10 - p00) * u) + ((p11 - p10) * v) : p00 + ((p11 - p01) * u) + ((p01 - p00) * v);
    }

    private static float Distance(float3 a, float3 b)
    {
        var d = a - b;
        return MathF.Sqrt((d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z));
    }

    private static uint Mix(uint x)
    {
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        return x ^ (x >> 16);
    }

    private readonly record struct Case(uint Node, int X, int Y, float3 Camera, float Bare, BladeDistances Distances, CardDistances Cards);
}
