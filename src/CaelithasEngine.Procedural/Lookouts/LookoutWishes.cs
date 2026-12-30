using System.Collections.Immutable;
namespace CaelithasEngine.Procedural.Lookouts;

/// <summary>Where on a body a <see cref="LookoutSearch"/> looks for places.</summary>
[Flags]
public enum LookoutKinds
{
    /// <summary>Nowhere: not a wish by itself.</summary>
    None = 0,

    /// <summary>Low ground before steep ground.</summary>
    MountainFeet = 1,

    /// <summary>A little above a shore.</summary>
    Coasts = 2,

    /// <summary>Around steep volcanoes, on a body that has any.</summary>
    Volcanoes = 4,

    /// <summary>Spread over all land.</summary>
    Anywhere = 8,

    /// <summary>Along large rivers, on a body that has any.</summary>
    Rivers = 16,

    /// <summary>In Archipelagos, on a body that has any. The map says where one is and not where its islands are.</summary>
    Archipelagos = 32,

    /// <summary>On the rims of large craters, on a body that has any.</summary>
    Craters = 64,

    /// <summary>All of them but rivers, which are laid out later than the map, Archipelagos and craters.</summary>
    Usual = MountainFeet | Coasts | Volcanoes | Anywhere,
}

/// <summary>What a game likes to see from a Lookout, and how long a <see cref="LookoutSearch"/> may look for it. Plain data, to be kept with
/// a body.</summary>
/// <remarks>
/// <para>
/// A place gets points for each part of what is seen, from 0 to the part's weight. What hides the view and light from a poor side take a share
/// of them away. A weight of 0 leaves its part out.
/// </para>
/// <para>
/// <see cref="Least"/> says what a view must show to be what was wished for. Points only order the places: the best of a body's may still show
/// nothing of it, and then <see cref="Lookout.IsAsWished"/> is false.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var landing = LookoutWishes.Volcano;                                                          // what the planet's name promises
/// var alpine = LookoutWishes.HighMountains with { Water = 0, Tries = 8 };
/// var villages = new LookoutWishes { Places = 5, Tries = 12, High = 0, Far = 0, Kinds = LookoutKinds.Coasts };
/// var own = new LookoutWishes { Points = sight => sight.Reach > 30_000 ? 1 - sight.Hidden : 0 };
/// </code>
/// </example>
public sealed record LookoutWishes
{
    /// <summary>Nothing special: mountains, a coast or a wide land in good light. Fitted to the order in which a person put eight views.</summary>
    public static LookoutWishes Default { get; } = new() { LeastPoints = 0.5 };

    /// <summary>High mountains.</summary>
    public static LookoutWishes HighMountains { get; } = new() { Kinds = LookoutKinds.MountainFeet | LookoutKinds.Anywhere, High = 4, Least = new LookoutSight { Stands = 9 * Degree } };

    /// <summary>A steep volcano.</summary>
    public static LookoutWishes Volcano { get; } = new() { Kinds = LookoutKinds.Volcanoes, Volcanoes = 3, Least = new LookoutSight { Volcano = 8 * Degree } };

    /// <summary>Three islands or more across the water, one of them at least high enough to be more than a line at the horizon.</summary>
    public static LookoutWishes ManyIslands { get; } = new() { Kinds = LookoutKinds.Archipelagos | LookoutKinds.Coasts | LookoutKinds.Anywhere, Islands = 3, Water = 1, Least = new LookoutSight { Islands = 3, Stands = 1 * Degree } };

    /// <summary>A large river.</summary>
    public static LookoutWishes LargeRiver { get; } = new() { Kinds = LookoutKinds.Rivers, Rivers = 3, Least = new LookoutSight { River = 0.3 * Degree } };

    /// <summary>A large crater, from its rim: ground that lies deep below for as wide as the picture is, in low light, as shadows show its shape.</summary>
    public static LookoutWishes CraterRim { get; } = new() { Kinds = LookoutKinds.Craters, High = 1, Below = 3, LowestLight = 12 * Degree, HighestLight = 40 * Degree, Least = new LookoutSight { Below = 7 * Degree } };

    /// <summary>A coast.</summary>
    public static LookoutWishes Coast { get; } = new() { Kinds = LookoutKinds.Coasts, Water = 1.5, Least = new LookoutSight { Water = 1 * Degree } };

    private const double Degree = Math.PI / 180;

    /// <summary>Where to look.</summary>
    public LookoutKinds Kinds { get; init; } = LookoutKinds.Usual;

    /// <summary>The Surface Classes it may lie on, by name, such as a forest's; none, the default, for any. The map says where to look, but for rivers, volcanoes and
    /// craters, and exact ground whether a place really is of them; one that isn't gets a fifth of its points and is not as wished.</summary>
    /// <remarks>Where no land in the light is of these, any will do: some place is better than none.</remarks>
    public ImmutableArray<string> Grounds { get; init; } = [];

    /// <summary>The weight of what stands high over the horizon.</summary>
    public double High { get; init; } = 3;

    /// <summary>The weight of the one highest thing in view, near or far, such as a wall beside a valley (<see cref="LookoutSight.Tallest"/>).</summary>
    public double Tall { get; init; }

    /// <summary>The weight of land seen far away.</summary>
    public double Far { get; init; } = 0.05;

    /// <summary>The weight of land that lies deep below, as from a crater's rim or the edge of a canyon.</summary>
    public double Below { get; init; }

    /// <summary>The weight of water in view: all of it where water fills a good part of the picture, less for a line of it.</summary>
    public double Water { get; init; } = 0.3;

    /// <summary>The weight of a steep volcano, besides what it gets for its height.</summary>
    public double Volcanoes { get; init; }

    /// <summary>The weight of a large river.</summary>
    public double Rivers { get; init; }

    /// <summary>The weight of separate pieces of land across the water.</summary>
    public double Islands { get; init; }

    /// <summary>What a view must show at least to be as wished; nothing by default.</summary>
    /// <remarks>Its height and what hides it aren't compared.</remarks>
    public LookoutSight Least { get; init; }

    /// <summary>The points a place needs at least to be as wished.</summary>
    public double LeastPoints { get; init; }

    /// <summary>The share of the points that ground close by takes away where it hides everything, from 0 to 1.</summary>
    public double Hidden { get; init; } = 0.8;

    /// <summary>The share that light from straight ahead takes away, from 0 to 1. Light from the side takes nothing.</summary>
    public double AgainstLight { get; init; } = 0.7;

    /// <summary>The share that light from straight behind takes away, from 0 to 1.</summary>
    public double WithLight { get; init; } = 0.35;

    /// <summary>The share that being shut in takes away, from 0 to 1: ground that stands high all round, as in a crater.</summary>
    public double ShutIn { get; init; } = 0.7;

    /// <summary>The steepest ground to stand on, in radians, over 20 m as over 100 m. A steeper place is only given where nothing else is.</summary>
    public double SteepestGround { get; init; } = 20 * Degree;

    /// <summary>How high a light has to stand, in radians. Where no land has it so, a place where it comes nearest to that is given.</summary>
    public double LowestLight { get; init; } = 15 * Degree;

    /// <summary>How high it may stand, in radians: above, the ground looks flat.</summary>
    public double HighestLight { get; init; } = 60 * Degree;

    /// <summary>Points of the game's own in place of all weights above: more is better, 0 or less for no use. Null for the weights.</summary>
    /// <remarks>It runs on several threads at once and some hundred thousand times. Give the same points for the same sight, or the same
    /// body gives another place each time.</remarks>
    public Func<LookoutSight, double>? Points { get; init; }

    /// <summary>How many places to find.</summary>
    public int Places { get; init; } = 1;

    /// <summary>How many places are looked at on exact ground at most. Each takes its Bake Region, which is most of a search's time.</summary>
    /// <remarks>The search ends by this number and never by a clock, so that it finds the same on a slow machine.</remarks>
    public int Tries { get; init; } = 4;

    /// <summary>How many cells of the coarse map are looked at for each of <see cref="Kinds"/>.</summary>
    public int Cells { get; init; } = 100;

    /// <summary>When a place will do: its points are at least this share of what the next one promises on the coarse map. Infinite to look at all
    /// <see cref="Tries"/> and take the best, for wishes the map can't judge, such as walls: then their ground is made side by side.</summary>
    public double Enough { get; init; } = 0.75;

    /// <summary>The points of a sight.</summary>
    public double PointsOf(in LookoutSight sight)
    {
        if (!sight.IsDry)
        {
            return 0;
        }

        if (Points is { } own)
        {
            return own(sight);
        }

        // Water that fills a third of what lies before the feet is best; with nothing else there is less to see.
        var wet = Math.Min(sight.Water / LookoutSight.MuchWater, 1);
        var water = Math.Min(wet / 0.35, 1) * (1 - (0.5 * Math.Max(0, wet - 0.6) / 0.4));
        var seen = (High * Math.Min(sight.Stands / LookoutSight.VeryHigh, 1)) + (Tall * Math.Min(sight.Tallest / LookoutSight.VeryTall, 1)) + (Far * Math.Min(sight.Reach / LookoutSight.VeryFar, 1)) + (Water * water)
            + (Volcanoes * Math.Min(sight.Volcano / LookoutSight.VeryHigh, 1)) + (Rivers * Math.Min(sight.River / LookoutSight.MuchRiver, 1)) + (Islands * Math.Min(sight.Islands / LookoutSight.ManyIslands, 1))
            + (Below * Math.Min(sight.Below / LookoutSight.VeryDeep, 1));
        return seen * (1 - (Hidden * Math.Min(sight.Hidden / LookoutSight.AllHidden, 1))) * (1 - (ShutIn * Math.Min(sight.ShutIn / LookoutSight.AllShutIn, 1))) * sight.Light * (IsOnIts(sight) ? 1 : 0.2);
    }

    private bool IsOnIts(in LookoutSight sight) => sight.Ground is null || Grounds.Length == 0 || Grounds.Contains(sight.Ground);

    internal bool AsksForIslands => Islands > 0 || Least.Islands > 0;

    internal Lookout Rate(in Lookout look)
    {
        var points = PointsOf(look.Sight);
        return look with { Points = points, IsAsWished = look.Sight.IsDry && look.Sight.IsLit && look.Sight.Slope <= SteepestGround && points >= LeastPoints && IsOnIts(look.Sight) && look.Sight.ShowsAll(Least) };
    }

    internal LookoutWishes Checked()
    {
        ThrowIfNoWeight(High, nameof(High), double.MaxValue);
        ThrowIfNoWeight(Tall, nameof(Tall), double.MaxValue);
        ThrowIfNoWeight(Far, nameof(Far), double.MaxValue);
        ThrowIfNoWeight(Below, nameof(Below), double.MaxValue);
        ThrowIfNoWeight(Water, nameof(Water), double.MaxValue);
        ThrowIfNoWeight(Volcanoes, nameof(Volcanoes), double.MaxValue);
        ThrowIfNoWeight(Rivers, nameof(Rivers), double.MaxValue);
        ThrowIfNoWeight(Islands, nameof(Islands), double.MaxValue);
        ThrowIfNoWeight(Hidden, nameof(Hidden), 1);
        ThrowIfNoWeight(ShutIn, nameof(ShutIn), 1);
        ThrowIfNoWeight(SteepestGround, nameof(SteepestGround), Math.PI / 2);
        ThrowIfNoWeight(AgainstLight, nameof(AgainstLight), 1);
        ThrowIfNoWeight(WithLight, nameof(WithLight), 1);
        ThrowIfNoWeight(Enough, nameof(Enough), double.PositiveInfinity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Places, nameof(Places));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Tries, nameof(Tries));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Cells, nameof(Cells));
        return (Kinds & (LookoutKinds.Usual | LookoutKinds.Rivers | LookoutKinds.Archipelagos | LookoutKinds.Craters)) != 0 && LowestLight < HighestLight
            ? this
            : throw new ArgumentException($"No place can fit these wishes: Kinds is {Kinds}, and light may stand from {LowestLight} to {HighestLight} radians high. Name a kind of place and a range.");
    }

    private static void ThrowIfNoWeight(double value, string name, double most)
    {
        if (!(value >= 0 && value <= most))
        {
            throw new ArgumentOutOfRangeException(name, value, most > 1 ? "Expected a weight of 0 or more." : "Expected a share from 0 to 1.");
        }
    }
}
