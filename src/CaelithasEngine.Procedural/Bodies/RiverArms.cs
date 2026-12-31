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
    /// <summary>The most arms a reach has. Planets have 13 and room for 30, but a river that loses nearly all its water on the way would have room for hundreds.</summary>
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

    // The way from one arm's middle to the next one's and an arm's length, in widths of the river, and how much of a reach one may take.
    private const double Apart = 5;
    private const double Shortest = 3;
    private const double Longest = 9;
    private const double MostOfReach = 0.96;

    // An island's length against its width, and against the arm's. How far an arm may lead away against its length, or it would leave at a right angle. And
    // how wide an island has to be against how far the river's own bends swing, or they would lead over it.
    private const double Broadest = 2.6;
    private const double Slimmest = 5;
    private const double IslandOfArm = 0.75;
    private const double MostAside = 0.31;
    private const double OverBends = 1;
    private const double OftenWide = 1.3;

    // An arm's width against the main one's.
    private const double Narrowest = 0.22;
    private const double Widest = 0.85;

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

    /// <summary>Adds the arms of a reach, at most one at a place.</summary>
    /// <param name="reach">The reach, without any yet.</param>
    /// <param name="own">Its cell's own numbers for arms.</param>
    /// <param name="length">Its length in metres.</param>
    /// <param name="slope">As for <see cref="SplitOf"/>.</param>
    /// <param name="arms">Gets them, down the river.</param>
    public void AddTo(List<RiverArm> arms, in RiverReach reach, Seed own, double length, double slope)
    {
        var (discharge, width) = (reach.DischargeAt(0.5), RiverShape.WidthOf(reach.DischargeAt(0.5)));
        var split = SplitOf(discharge, slope);
        if (Often <= 0 || split <= 0)
        {
            return;
        }

        var places = (int)Math.Clamp(Math.Round(length / (Apart * width)), 1, Most);
        for (var place = 0; place < places; place++)
        {
            var seed = own.At((ulong)place);
            if (seed.At(0).ToUnitDouble() >= Often * (0.5 + (0.45 * split)))
            {
                continue;
            }

            // The most of them short, a few long ones.
            var most = Math.Min(MostOfReach / places, Longest * width / length);
            var least = Math.Min(most, Shortest * width / length);
            var long1 = least + ((most - least) * seed.At(1).ToUnitDouble());
            var middle = (place + 0.5 + ((seed.At(2).ToUnitDouble() - 0.5) * (1 - (long1 * places)))) / places;
            var side = seed.At(3).ToUnitDouble() < 0.5 ? -1 : 1;
            var thin = seed.At(4).ToUnitDouble();
            var wide = Narrowest + ((Widest - Narrowest) * thin);
            var share = wide * wide / (1 + (wide * wide));

            // As far aside as the island between asks for, with half of both arms: the main one as wide as it is right there, the other as wide as one often is.
            var island = IslandOfArm * long1 * length / (Broadest + ((Slimmest - Broadest) * seed.At(5).ToUnitDouble()));
            var aside = (island + (width / 2 * ((OftenWide * Math.Sqrt(share)) + (Math.Sqrt(1 - share) * Math.Max(1, reach.SwellAt(middle)))))) / (1 + RiverArm.MainGives);
            if (aside < MostAside * long1 * length && island > OverBends * reach.Swings)
            {
                arms.Add(new RiverArm(middle - (long1 / 2), middle + (long1 / 2), share, side * aside, seed.At(6)));
            }
        }
    }
}
