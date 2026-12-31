using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How a river's two banks stray on its way from one node to the next, so that it swells, narrows and leans to one side.</summary>
/// <remarks>
/// <para>
/// Four waves on each bank, some 24, 8, 3 and 1.6 widths from knot to knot. A shorter one made round bulbs, as both banks turned aside within a width. What a bank has at a node is that cell's own, and between two nodes the upper
/// cell's: so it is the same for every region and machine that asks, and goes on over a node without a step or a corner. A length counted from the
/// mouth would say no more, and nobody knows it who has only a piece of the river.
/// </para>
/// <para>
/// Fitted to the large rivers of Earth: over 30 km their width differs by 0.20 of its mean in the middle of all stretches, by 0.10 on a tenth of them
/// and by 0.4 on another, for all widths from 90 m up (<c>docs/research/river-shapes.md</c>).
/// </para>
/// </remarks>
/// <param name="From">The upper node's own numbers.</param>
/// <param name="To">The lower one's.</param>
/// <param name="Much">How strong all of it is at both; 0 at both for even banks.</param>
[Deterministic]
[GameplayOutput]
internal readonly record struct RiverBanks(Seed From, Seed To, (double Upper, double Lower) Much)
{
    private const int Waves = 4;

    // The first that a reach may be too coarse for. From it on they are nought at every node, as the next reach may have them or not.
    private const int Short = 2;

    // The power of e by which a river is wider or narrower than its water asks for at most.
    private const double Farthest = 0.65;

    // What is taken off so that a river has its usual width in the mean: half the square of how much that power varies.
    private const double Mean = 0.03;

    // Widths from knot to knot, and how strong each wave is.
    private static ReadOnlySpan<double> Knots => [24, 8, 3, 1.6];

    private static ReadOnlySpan<double> Strong => [0.34, 0.34, 0.42, 0.3];

    /// <summary>How many times its usual width a river has at most, and as many times its usual depth where it is narrowest.</summary>
    public static double Most { get; } = DetMath.Exp(Farthest);

    /// <summary>How far its middle may stray from its course at most, in widths.</summary>
    public const double MostAside = Farthest / 2;

    /// <summary>Whether they stray at all.</summary>
    public bool IsAny => Much.Upper + Much.Lower > 0;

    /// <summary>How many times as wide as usual the river is at some places.</summary>
    /// <param name="at">Along the reach, 0 to 1, rising.</param>
    /// <param name="length">The reach's, in widths.</param>
    /// <param name="steps">The fewest straight pieces it is laid out in: a short wave with more than one knot for two of them is left out, as only corners
    /// would be left of it.</param>
    /// <param name="wide">Gets one for each place.</param>
    [HotPath]
    public void WideAt(ReadOnlySpan<double> at, double length, int steps, Span<double> wide)
    {
        Add(at, length, steps, wide, other: 1);
        for (var k = 0; k < at.Length; k++)
        {
            var much = MuchAt(at[k]);
            wide[k] = DetMath.Exp(Held((wide[k] * much) - (Mean * much * much)));
        }
    }

    /// <summary>How far the river's middle lies to the left of its course at some places, in usual widths.</summary>
    /// <param name="at">As for <see cref="WideAt"/>, and so are <paramref name="length"/> and <paramref name="steps"/>.</param>
    /// <param name="length">The reach's, in widths.</param>
    /// <param name="steps">The fewest straight pieces it is laid out in.</param>
    /// <param name="aside">Gets one for each place.</param>
    [HotPath]
    public void AsideAt(ReadOnlySpan<double> at, double length, int steps, Span<double> aside)
    {
        Add(at, length, steps, aside, other: -1);
        for (var k = 0; k < at.Length; k++)
        {
            aside[k] = Held(aside[k] * MuchAt(at[k])) / 2;
        }
    }

    // To the bit what the node has at both ends.
    private double MuchAt(double at)
    {
        var eased = at * at * (3 - (2 * at));
        return (Much.Upper * (1 - eased)) + (Much.Lower * eased);
    }

    // Over to the farthest without a corner.
    private static double Held(double power) => power / Math.Sqrt(1 + (power * power / (Farthest * Farthest)));

    // All waves of one bank and the other's so many times, halved.
    private void Add(ReadOnlySpan<double> at, double length, int steps, Span<double> sums, int other)
    {
        sums[..at.Length].Clear();
        for (var wave = 0; wave < Waves; wave++)
        {
            var knots = Math.Max(1, (int)Math.Round(length / Knots[wave]));
            if (wave >= Short && 2 * knots > steps)
            {
                break;
            }

            var (last, here, next, strong) = (-1, 0.0, 0.0, Strong[wave] / 2);
            for (var k = 0; k < at.Length; k++)
            {
                var place = at[k] * knots;
                var knot = Math.Min((int)place, knots - 1);
                if (knot != last)
                {
                    here = last >= 0 && knot == last + 1 ? next : Of(wave, 0, knot, knots) + (other * Of(wave, 1, knot, knots));
                    next = Of(wave, 0, knot + 1, knots) + (other * Of(wave, 1, knot + 1, knots));
                    last = knot;
                }

                var part = place - knot;
                part = part * part * (3 - (2 * part));
                sums[k] += strong * ((here * (1 - part)) + (next * part));
            }
        }
    }

    // A bank's number at a knot, −1 to 1. The first eight of a node are its own ones.
    private double Of(int wave, int bank, int knot, int knots)
    {
        if (wave >= Short && (knot == 0 || knot == knots))
        {
            return 0;
        }

        // At a node both have the same, so that the river's middle lies on its course there and two reaches meet to the bit.
        var own = (2 * wave) + (knot == 0 || knot == knots ? 0 : bank);
        var seed = knot == 0 ? From.At((ulong)own) : knot == knots ? To.At((ulong)own) : From.At((ulong)((2 * Waves * knot) + own));
        return (2 * seed.ToUnitDouble()) - 1;
    }
}
