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

    // A 76 m Node's lattice on a 5% slope with a 0.5 m dent in the middle.
    // The lists the blades and cards are kept in (GrassLists): High's as N6c-2 sized them, which its walks never
    // overflowed, and every Quality's larger as it stands more and further, within a memory budget per View.
    [Fact]
    public void Grass_lists_keep_Highs_sizes_and_grow_with_each_Qualitys_reach_within_their_budgets()
    {
        Assert.Equal(GrassLists.High, Lists(ScatterQuality.High));
        var qualities = new[] { ScatterQuality.Low, ScatterQuality.Medium, ScatterQuality.High, ScatterQuality.Ultra };
        for (var q = 1; q < qualities.Length; q++)
        {
            var (less, more) = (Lists(qualities[q - 1]), Lists(qualities[q]));
            Assert.True(
                less.Near <= more.Near && less.Far < more.Far && less.Items < more.Items && less.Stemmed <= more.Stemmed && less.Quads < more.Quads,
                $"{qualities[q - 1]}'s lists {less} are not within {qualities[q]}'s {more}.");
        }

        // Megabytes per View, for both frame slots: before, every Quality took High's twice, 35 MB.
        Assert.InRange(Lists(ScatterQuality.Low).Bytes / 1e6, 1, 6);
        Assert.InRange(Lists(ScatterQuality.Medium).Bytes / 1e6, 6, 14);
        Assert.InRange(Lists(ScatterQuality.High).Bytes / 1e6, 17, 18);
        Assert.InRange(Lists(ScatterQuality.Ultra).Bytes / 1e6, 35, 64);

        static GrassLists Lists(ScatterQuality quality) => GrassLists.Of(BladeDistances.Of(quality), CardDistances.Of(quality));
    }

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
