namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The numbers of the hills and valleys rivers make (<see cref="RiverField"/>), all in one place.</summary>
/// <remarks>
/// Fitted to 46,000 profiles across real rivers. Lengths and heights are metres on a body of Earth's cells; on a smaller one all of
/// them shrink together, so slopes stay.
/// </remarks>
internal static class ValleyShape
{
    /// <summary>How far from a river its valley reaches, and over how much of that the open land takes over.</summary>
    public const double Reach = 3_300, Ends = 1_500;

    /// <summary>Over what difference in distance stretches count together: a part, and a share of the distance.</summary>
    public const double Together = 4.5 * 130, TogetherShare = 4.5 * 0.25;

    /// <summary>What averaging adds to the distance, as shares of the same two.</summary>
    public const double Added = 0.6 * 130, AddedShare = 0.6 * 0.25;

    /// <summary>The valley's floor to one side: a share of the river's width and a part.</summary>
    public const double FloorShare = 0.5, Floor = 10;

    /// <summary>How the floor's edge changes: by the noise of 700 m and of 310 m, by the river's turn, and by metres of finer noise.</summary>
    public const double EdgeBroad = 0.45, EdgeNear = 0.3, EdgeTurn = 0.7, EdgeFine = 0.5;

    /// <summary>Over how many metres the hills' foot begins.</summary>
    public const double Begins = 40;

    /// <summary>How wide a slope is: a part, a share of the river's width, or a share of the hills' height if that is more.</summary>
    public const double Span = 300, SpanShare = 0.2, SpanOfHills = 1.1;

    /// <summary>How the hills' height is made up: at the slope's top, by the crests between the rivers, and by the noise.</summary>
    public const double Base = 0.28, Crest = 0.5, Own = 0.62;

    /// <summary>What is left of the hills beside a river that lies higher than their foot: they reach up as high as the land around, and at least
    /// this share of their height over the river. Over what width the two limits go over into the rest, squared.</summary>
    public const double LeastStands = 0.15, StandsRound = 0.01, StandsRoundTop = 0.004;

    /// <summary>How far from a river the crests stand.</summary>
    public const double CrestWay = 2_100;

    /// <summary>How far apart a Node's points may lie at most for small rivers to be in its ground: as far as crests stand from a river. Farther apart
    /// they can't hold a valley and the crests beside it, only a dent here and there, and laying out all rivers between them is dear.</summary>
    public const double Holds = CrestWay;

    /// <summary>How far the smooth ground lies below the hills' middle, as a share of their height, and over what way from a river it is
    /// reached: at least, and as a share of how high that is.</summary>
    public const double Low = 0.6, Lift = 1_500, LeastLift = 400, LiftOfDepth = 1.5;

    /// <summary>How steep slopes are against <see cref="Span"/>, how much that and the floor differ along a river, how much from side to side,
    /// over how many metres, and from what height of hills on less.</summary>
    public const double Steep = 0.9, SteepVaries = 6, FloorVaries = 5, SideVaries = 0.3, VaryWay = 5_000, FloorVaryWay = 3_500, Calm = 600;

    /// <summary>How much steeper and higher the hills beside a wide river in high land are, and from what width and height on in full.</summary>
    public const double WideSteep = 1, WideTall = 0.6, Wide = 200, WideHills = 350;

    /// <summary>Between two rivers so near that the mean way to them is short no hill rises: up to this distance from them, over so many
    /// metres more.</summary>
    public const double Thin = 60, ThinWay = 300;

    /// <summary>How far the first gullies push the hills' foot to and fro, and how wide they are.</summary>
    public const double Push = 110, FirstGully = 1_300;

    /// <summary>How high the noise makes a hill, about 1: by its size of 2,600 m, by that of 1,100 m, and what is taken off; and how round tops and
    /// dry valleys are for each.</summary>
    public const double TopBroad = 1.5, TopNear = 0.6, TopLess = 0.35, RoundBroad = 0.012, RoundNear = 0.02;

    /// <summary>The fine noise, by its sizes of 118, 57, 27 and 13 m, as shares of the hills' height; how much of that counts, up to what
    /// height; and what is left of it on a valley's floor and comes back up the slope.</summary>
    public const double Fine118 = 0.005, Fine57 = 0.0021, Fine27 = 0.0011, Fine13 = 0.0006, FineOfHills = 1.5, FineHills = 700, FineOnFloor = 0.08, FineOnSlope = 0.9;

    /// <summary>The finer gullies: the widest, how much narrower each next one is, how deep, how much less deep each next one is.</summary>
    public const double Gully = 640, GullyNarrower = 0.47, GullyDeep = 1.45 * 0.8, GullyLess = 0.78;

    /// <summary>Of how many bends in a reach its valley follows them in full, and from how many on not at all. What isn't followed counts as
    /// river for this share. How far the widest of its bends swings, of what they may.</summary>
    public const double Follows = 5, FollowsNone = 9, Belt = 0.1, Swung = 0.6;

    /// <summary>How far from the water a bank shapes the ground: a part and so many widths of the river, up to a most. It fades over all but its
    /// first <see cref="BankWhole"/>.</summary>
    public const double Bank = 60, BankWidths = 4, BankMost = 260, BankWhole = 60.0 / 260;

    /// <summary>The hills' height as a share of the strength of the ground's noise.</summary>
    public const double OfStrength = 0.7;

    /// <summary>Towards what height that levels off, in metres. An Earth hardly comes near it; a small body, whose noise is as strong on hills a
    /// quarter as wide, would have walls without it.</summary>
    public const double Highest = 2_600;

    /// <summary>How far the banks of a river so wide shape the ground.</summary>
    public static double BankOf(double width) => Math.Min(BankMost, Bank + (BankWidths * width));

    /// <summary>The height of the hills for a strength of the ground's noise.</summary>
    public static double Hills(double strength)
    {
        var (hills, share) = (OfStrength * strength, OfStrength * strength / Highest);
        return hills / Math.Sqrt(1 + (share * share));
    }

    /// <summary>The same where the smooth ground lies so high: near the sea's level hills are lower.</summary>
    public static double Tall(double strength, double smooth)
    {
        var tall = Hills(strength);
        var room = Math.Abs(smooth) + 8;
        return tall * (room / (room + (0.5 * tall)));
    }

    /// <summary>What hills so tall stand on away from any river.</summary>
    public static double Foot(double smooth, double tall) => smooth - (Low * tall);
}
