using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Tests.Views;

// The Ground Cover map's scroll (GroundCover.BandsOf, with the twin's toroidal sums and resolve): after a move of its
// centre, the map redrawn only in the band that enters holds what a whole redraw holds, texel for texel.
public sealed class GroundCoverTests
{
    private const int Side = GroundCover.Side;
    private const int Plane = Side * Side;

    // Sums that depend only on a texel's place on the anchor's lattice, as the splat's do, a third of the texels empty so
    // the resolve falls back on their neighbours. The moves: each axis alone, both, back, and one near half the side.
    [Theory]
    [InlineData(8, 0)]
    [InlineData(0, -8)]
    [InlineData(-16, 8)]
    [InlineData(248, -256)]
    public void A_move_redraws_only_the_band_that_enters_and_the_map_then_matches_a_whole_redraw(int dx, int dy)
    {
        var from = new int2(40, -24);
        var move = new int2(dx, dy);
        var to = from + move;
        var before = SumsAt(from);
        var after = SumsAt(to);
        var (a, b, resolve) = GroundCover.BandsOf(move);

        // The bands are the texels whose ground was off the map before, each once.
        var scrolled = (uint[])before.Clone();
        for (var y = 0; y < Side; y++)
        {
            for (var x = 0; x < Side; x++)
            {
                var at = new int2(x, y);
                var lattice = at + to - from;
                var entered = lattice.X < 0 || lattice.Y < 0 || lattice.X >= Side || lattice.Y >= Side;
                var inA = Inside(at, a);
                var inB = Inside(at, b);
                Assert.False(inA && inB, $"Texel ({x}, {y}) lies in both bands.");
                Assert.Equal(entered, inA || inB);
                if (inA || inB)
                {
                    var t = GroundCover.PhysicalOf(at, to);
                    for (var c = 0; c < GroundCover.Planes; c++)
                    {
                        scrolled[(c * Plane) + t] = after[(c * Plane) + t];
                    }
                }
            }
        }

        // Each texel the bands resolve again holds the whole redraw's; every other kept what it was resolved to before,
        // at its place then, which must be the whole redraw's too. Checked near every band's and the map's edges, and on
        // a grid between.
        var resolved = 0;
        for (var y = 0; y < Side; y++)
        {
            for (var x = 0; x < Side; x++)
            {
                var at = new int2(x, y);
                var again = Inside(at, resolve.First) || Inside(at, resolve.Second) || Inside(at, resolve.Third) || Inside(at, resolve.Fourth);
                resolved += again ? 1 : 0;
                if (!Near(x, dx) && !Near(y, dy) && (x % 5 != 0 || y % 5 != 0))
                {
                    continue;
                }

                var expected = GroundCover.TwinResolve(after, x, y, to);
                var actual = again ? GroundCover.TwinResolve(scrolled, x, y, to) : GroundCover.TwinResolve(before, x + dx, y + dy, from);
                Assert.True(expected == actual, $"Texel ({x}, {y}) after a move of ({dx}, {dy}) holds {actual}, a whole redraw {expected}.");
            }
        }

        // No more than the bands with a ring and the edges left behind.
        var band = (Math.Abs(dx) + 2) * Side + ((Math.Abs(dy) + 2) * Side);
        Assert.InRange(resolved, 1, band);
    }

    // Within three texels of an edge of the map or of a band along an axis moved by d.
    private static bool Near(int v, int d) =>
        Math.Min(v, Side - 1 - v) <= 3 || Math.Abs(v - Math.Abs(d)) <= 3 || Math.Abs(v - (Side - Math.Abs(d))) <= 3;

    private static bool Inside(int2 at, int4 band) => at.X >= band.X && at.Y >= band.Y && at.X < band.Z && at.Y < band.W;

    // Toroidal sums for a centre shift texels from the anchor: each texel's from a hash of its place on the lattice.
    private static uint[] SumsAt(int2 shift)
    {
        var sums = new uint[GroundCover.Planes * Plane];
        for (var y = 0; y < Side; y++)
        {
            for (var x = 0; x < Side; x++)
            {
                var lattice = new int2(x, y) + shift;
                var h = Hash((uint)lattice.X, (uint)lattice.Y);
                var t = GroundCover.PhysicalOf(new int2(x, y), shift);
                var samples = h % 3 == 0 ? 0u : 1 + (h >> 28);
                for (var c = 0; c < GroundCover.Planes - 1; c++)
                {
                    sums[(c * Plane) + t] = samples == 0 ? 0 : samples * (Hash(h, (uint)c) % 60_000);
                }

                sums[((GroundCover.Planes - 1) * Plane) + t] = samples;
            }
        }

        return sums;
    }

    private static uint Hash(uint a, uint b)
    {
        var h = (a * 0x9E3779B1u) ^ (b * 0x85EBCA77u);
        h ^= h >> 15;
        h *= 0x2C1B3C6Du;
        h ^= h >> 12;
        return h;
    }
}
