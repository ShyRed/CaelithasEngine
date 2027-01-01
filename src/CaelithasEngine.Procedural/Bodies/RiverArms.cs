using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A side arm of a river: where on a reach it leaves and comes back, and how much of the water it takes. What lies between it and the main arm is
/// an island.</summary>
/// <param name="From">Where it leaves, as for <see cref="RiverReach.At"/>.</param>
/// <param name="To">Where it comes back.</param>
/// <param name="Share">How much of the river's water runs in it, 0 to 1.</param>
/// <param name="Aside">How far from the main arm it leads at most, in metres, to the left; below 0 to the right.</param>
/// <param name="Own">Its own numbers.</param>
[Deterministic]
[GameplayOutput]
internal readonly record struct RiverArm(double From, double To, double Share, double Aside, Seed Own)
{
    // Over how much of its length at both ends the water goes over from the one to the other.
    private const double Over = 0.12;

    // How much of the way between the two the main arm gives, so that the river divides around the island and doesn't only have a loop beside it.
    public const double MainGives = 0.4;

    /// <summary>How far the main arm leads to the other side at a place on the reach, in metres to the left of its course.</summary>
    /// <param name="t">As for <see cref="RiverReach.At"/>.</param>
    public double GivesAt(double t)
    {
        var part = Math.Clamp((t - From) / (To - From), 0, 1);
        var bow = 4 * part * (1 - part);
        return -MainGives * Aside * bow * bow;
    }

    /// <summary>The most of that, to either side.</summary>
    public double MostGiven => MainGives * Math.Abs(Aside);

    /// <summary>How much of the water it has taken from the main arm at a place on the reach.</summary>
    /// <param name="t">As for <see cref="RiverReach.At"/>.</param>
    public double TakenAt(double t)
    {
        var part = Math.Clamp(Math.Min(t - From, To - t) / (Over * (To - From)), 0, 1);
        return Share * part * part * (3 - (2 * part));
    }
}

/// <summary>Which rivers split, by how strongly they flow and what they carry, and how their arms lie.</summary>
/// <remarks>
/// <para>
/// A river's power on a metre of its bed against the grain it moves says whether it winds in one bed or splits (Kleinhans and van den Berg 2011). The largest
/// split nearly always, whatever their slope (Latrubesse 2008). Lengths and widths are those of the Paraná (<c>docs/research/river-shapes.md</c>).
/// </para>
/// <para>
/// All of it follows from a reach's own numbers and its cell, so every region and machine finds the same arms.
/// </para>
/// </remarks>
/// <param name="Often">As <see cref="Rivers.Arms"/>.</param>
/// <param name="GrainSize">As <see cref="Rivers.GrainSize"/>.</param>
[Deterministic]
[GameplayOutput]
internal readonly record struct RiverArms(double Often, double GrainSize)
{
    /// <summary>The most arms a reach has. Planets have 16 and room for 36, but a river that loses nearly all its water on the way would have room for hundreds.</summary>
    public const int Most = 64;

    // Watts on a square metre of bed for grain of one metre to the power of 0.42: from the first on a river cuts chutes and has some arms, from the second
    // on it is braided.
    private const double Splits = 285;
    private const double Braids = 900;
    private const double GrainPower = 0.42;

    // What a river's width is taken as for that: so many times the root of its water where its bed is sand, and gravel from two millimetres on.
    private const double SandWidth = 4.7;
    private const double GravelWidth = 3;
    private const double Gravel = 2;
    private const double WaterWeighs = 9_810;

    // Cubic metres a second from which on a river splits whatever its slope, and from which on it does as one that is braided.
    private const double Large = 8_000;
    private const double Largest = 17_000;

    // How far apart arms lie in the mean where a river is braided and lively all along, in its widths. And how much of that a river has that only begins to split.
    private const double Apart = 0.45;
    private const double Least = 0.55;

    // An arm's length in widths of the river. Most are short, some as long as there is room for.
    private const double Shortest = 1.9;
    private const double Short = 4.2;
    private const double Longest = 9;
    private const double Longs = 0.35;
    private const double MostOfReach = 0.97;

    // An island's length against its width beside the thinnest arm and beside the widest, from the fullest to the slimmest: a thin arm far aside looked like the
    // handle of a cup. And an island's length against the arm's.
    private const double FullByThin = 5.4;
    private const double FullByWide = 2.4;
    private const double Slimmer = 1.7;
    private const double IslandOfArm = 0.75;

    // How far an arm may lead away against its length, or it would leave at a right angle. How wide an island has to be against how far the river's own bends
    // swing, or they would lead over it. And how wide an arm often is against what its water asks for.
    private const double MostAside = 0.4;
    private const double OverBends = 1;
    private const double OftenWide = 1.3;

    // An arm's width against the main one's: most are thin, a few as wide as that.
    private const double Narrowest = 0.2;
    private const double Widest = 1;

    /// <summary>How far a river is on the way from one bed, 0, to a braided one, 1.</summary>
    /// <param name="discharge">Cubic metres a second.</param>
    /// <param name="slope">How far the land falls along it, metres down a metre.</param>
    public double SplitOf(double discharge, double slope)
    {
        var power = WaterWeighs * Math.Sqrt(discharge) * slope / (GrainSize < Gravel ? SandWidth : GravelWidth);
        var grain = DetMath.Pow(GrainSize / 1_000, GrainPower);
        var byPower = Math.Clamp((power - (Splits * grain)) / ((Braids - Splits) * grain), 0, 1);
        return Math.Max(byPower, Math.Clamp((discharge - Large) / (Largest - Large), 0, 1));
    }

    /// <summary>How often a river splits: 0 where it never does, 1 where arms lie as close as on a braided one. Nearly free, so ask it before all else.</summary>
    /// <param name="discharge">As for <see cref="SplitOf"/>, in the middle of a reach.</param>
    /// <param name="slope">As for <see cref="SplitOf"/>.</param>
    /// <param name="lively">How lively the river is there, 0 to 1 (<see cref="RiverShape.LivelyAt"/>).</param>
    public double OftenAt(double discharge, double slope, double lively)
    {
        var split = SplitOf(discharge, slope);
        return split <= 0 ? 0 : Often * (Least + ((1 - Least) * split)) * lively / (1.15 - lively);
    }

    /// <summary>Adds the arms of a reach, at most one at a place.</summary>
    /// <param name="reach">The reach, without any yet.</param>
    /// <param name="own">Its cell's own numbers for arms.</param>
    /// <param name="length">Its length in metres.</param>
    /// <param name="often">As <see cref="OftenAt"/> says, above 0.</param>
    /// <param name="arms">Gets them, down the river.</param>
    public void AddTo(List<RiverArm> arms, in RiverReach reach, Seed own, double length, double often)
    {
        var (width, least) = (RiverShape.WidthOf(reach.DischargeAt(0.5)), OverBends * reach.Swings);
        if (IslandOfArm * Longest * width / FullByWide <= least)
        {
            return;
        }

        // From one to the next by a gap of its own and a length of its own. Even steps, and arms all alike, looked like a chain from orbit.
        var (widths, at) = (MostOfReach * length / width, (1 - MostOfReach) * length / width);
        for (var n = 0; n < Most; n++)
        {
            var seed = own.At((ulong)n);
            var gap = seed.At(0).ToUnitDouble();
            gap *= Apart / often / (1.2 - gap);
            var kind = seed.At(1).ToUnitDouble();
            var long1 = kind < Longs ? Short + ((Longest - Short) * (kind / Longs)) : Shortest + ((Short - Shortest) * ((kind - Longs) / (1 - Longs)));
            long1 = Math.Min(long1, widths - at - gap);
            if (long1 < Shortest)
            {
                return;
            }

            var thin = seed.At(4).ToUnitDouble();
            var wide = Narrowest + ((Widest - Narrowest) * thin * thin);
            var share = wide * wide / (1 + (wide * wide));
            var middle = (at + gap + (long1 / 2)) * width / length;
            var side = seed.At(3).ToUnitDouble() < 0.5 ? -1 : 1;

            // As far aside as the island between asks for, with half of both arms: the main one as wide as it is right there, the other as wide as one often is.
            var full = FullByThin + ((FullByWide - FullByThin) * (wide - Narrowest) / (Widest - Narrowest));
            var island = IslandOfArm * long1 * width / (full * (1 + ((Slimmer - 1) * seed.At(5).ToUnitDouble())));
            if (island > least && AsideOf(1) < MostAside * long1 * width && AsideOf(Math.Max(1, reach.SwellAt(middle))) is var aside && aside < MostAside * long1 * width)
            {
                var half = long1 / 2 * width / length;
                arms.Add(new RiverArm(middle - half, middle + half, share, side * aside, seed.At(6)));
                at += gap + long1;
            }

            // How wide the main arm is right there takes long to find out, and no even one is narrower.
            double AsideOf(double swell) => (island + (width / 2 * ((OftenWide * Math.Sqrt(share)) + (Math.Sqrt(1 - share) * swell)))) / (1 + RiverArm.MainGives);
        }
    }
}
