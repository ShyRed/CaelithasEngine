using System.Runtime.CompilerServices;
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
    private static ReadOnlySpan<double> Apart => [24, 8, 3, 1.6];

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
    /// <param name="last">What was found for this reach last.</param>
    [HotPath]
    public void WideAt(ReadOnlySpan<double> at, double length, int steps, Span<double> wide, ref Knots last)
    {
        Add(at, length, steps, wide, other: 1, ref last);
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
    /// <param name="last">What was found for this reach last.</param>
    [HotPath]
    public void AsideAt(ReadOnlySpan<double> at, double length, int steps, Span<double> aside, ref Knots last)
    {
        Add(at, length, steps, aside, other: -1, ref last);
        for (var k = 0; k < at.Length; k++)
        {
            aside[k] = Held(aside[k] * MuchAt(at[k])) / 2;
        }
    }

    /// <summary>How far either bank lies beyond where an even one would, on each of some stretches of the same length: no less than anywhere on it, in
    /// usual widths.</summary>
    /// <param name="length">The reach's, in widths.</param>
    /// <param name="steps">The fewest straight pieces it is laid out in.</param>
    /// <param name="most">Gets one for each stretch.</param>
    [HotPath]
    public void MostAt(double length, int steps, Span<double> most)
    {
        Span<double> wide = stackalloc double[most.Length], aside = stackalloc double[most.Length];
        Bound(length, steps, 1, wide, aside);
        for (var k = 0; k < most.Length; k++)
        {
            most[k] = ((DetMath.Exp(Held(Math.Max(0, wide[k]))) - 1) / 2) + (Held(aside[k]) / 2) + 1e-6;
        }
    }

    /// <summary>How many times as deep as usual the river is where it is narrowest, no less than anywhere on it.</summary>
    /// <param name="length">The reach's, in widths.</param>
    /// <param name="steps">The fewest straight pieces it is laid out in.</param>
    public double DeepestOf(double length, int steps)
    {
        const int Stretches = 16;
        Span<double> narrow = stackalloc double[Stretches], aside = stackalloc double[Stretches];
        Bound(length, steps, -1, narrow, aside);
        var (most, much) = (0.0, Math.Max(Much.Upper, Much.Lower));
        foreach (var power in narrow)
        {
            most = Math.Max(most, power);
        }

        return DetMath.Exp(Held(most + (Mean * much * much))) + 1e-6;
    }

    // By stretch the most of what both banks have together, that so many times, and of what they differ by. Between two knots a wave has no more than
    // at one of them.
    private void Bound(double length, int steps, int times, Span<double> wide, Span<double> aside)
    {
        wide.Clear();
        aside.Clear();
        var much = Math.Max(Much.Upper, Much.Lower);
        for (var wave = 0; wave < Waves; wave++)
        {
            var knots = KnotsOf(wave, length, steps);
            if (knots < 0)
            {
                break;
            }

            // With more knots than stretches each of them has about as much as there can be.
            var strong = Strong[wave] / 2 * much;
            if (knots > wide.Length)
            {
                for (var k = 0; k < wide.Length; k++)
                {
                    (wide[k], aside[k]) = (wide[k] + (2 * strong), aside[k] + (2 * strong));
                }

                continue;
            }

            var last = default(Knot);
            for (var k = 0; k < wide.Length; k++)
            {
                var (together, apart) = (-2.0, 0.0);
                for (var knot = k * knots / wide.Length; knot < knots && knot * wide.Length <= (k + 1) * knots; knot++)
                {
                    MoveTo(ref last, wave, knot, knots);
                    together = Math.Max(together, Math.Max(times * (last.Here.Left + last.Here.Right), times * (last.There.Left + last.There.Right)));
                    apart = Math.Max(apart, Math.Max(Math.Abs(last.Here.Left - last.Here.Right), Math.Abs(last.There.Left - last.There.Right)));
                }

                (wide[k], aside[k]) = (wide[k] + (strong * together), aside[k] + (strong * apart));
            }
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
    private void Add(ReadOnlySpan<double> at, double length, int steps, Span<double> sums, int other, ref Knots lasts)
    {
        sums[..at.Length].Clear();
        for (var wave = 0; wave < Waves; wave++)
        {
            ref var last = ref lasts[wave];
            var knots = last.Of;
            if (knots == 0)
            {
                knots = KnotsOf(wave, length, steps);
                last = last with { Of = knots };
            }

            if (knots < 0)
            {
                break;
            }

            // From piece to piece a river mostly stays between the same two knots, and its width and its place ask for the same.
            var strong = Strong[wave] / 2;
            for (var k = 0; k < at.Length; k++)
            {
                var place = at[k] * knots;
                var knot = Math.Min((int)place, knots - 1);
                MoveTo(ref last, wave, knot, knots);
                var part = place - knot;
                part = part * part * (3 - (2 * part));
                sums[k] += strong * (((last.Here.Left + (other * last.Here.Right)) * (1 - part)) + ((last.There.Left + (other * last.There.Right)) * part));
            }
        }
    }

    // −1 for a wave that is left out, and so are all shorter ones.
    private static int KnotsOf(int wave, double length, int steps) =>
        Math.Max(1, (int)Math.Round(length / Apart[wave])) is var knots && wave >= Short && 2 * knots > steps ? -1 : knots;

    private void MoveTo(ref Knot last, int wave, int knot, int knots)
    {
        if (knot + 1 != last.Next)
        {
            var here = last.Next == knot && knot > 0 ? last.There : (Of(wave, 0, knot, knots), Of(wave, 1, knot, knots));
            last = new Knot(knots, knot + 1, here, (Of(wave, 0, knot + 1, knots), Of(wave, 1, knot + 1, knots)));
        }
    }

    /// <summary>Of each wave the two knots that were asked for last. Of one reach only: <c>default</c> for another.</summary>
    [InlineArray(Waves)]
    internal struct Knots
    {
        private Knot _first;
    }

    /// <summary>What both banks have at a knot and at the next one, which has this number; 0 for none. The first is how many the wave has on the reach, 0
    /// while nobody has asked.</summary>
    internal readonly record struct Knot(int Of, int Next, (double Left, double Right) Here, (double Left, double Right) There);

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
