using Brutal.Numerics;

namespace CaelithasEngine.Procedural.Lookouts;

/// <summary>A place on a body with something to see, and the way to look. From a <see cref="LookoutSearch"/>.</summary>
/// <param name="Place">Its direction from the body's centre, in the body's own axes.</param>
/// <param name="Heading">Which way to look: level, of length 1.</param>
/// <param name="Sight">What is seen there.</param>
/// <param name="Points">How well that fits the wishes.</param>
public readonly record struct Lookout(double3 Place, double3 Heading, LookoutSight Sight, double Points)
{
    /// <summary>Whether it shows what was wished for: <see cref="LookoutWishes.Least"/> and <see cref="LookoutWishes.LeastPoints"/>. If not, the
    /// search found nothing better, and the game decides whether that will do.</summary>
    public bool IsAsWished { get; init; }

    /// <summary>Whether all within 8 km was exact ground. False where some of it couldn't be made, or where the map alone was looked at: such a
    /// place may turn out to be under water.</summary>
    public bool IsExact { get; init; }
}

/// <summary>What somebody of a person's height sees from a place, a quarter of the way round. Angles are in radians.</summary>
public readonly record struct LookoutSight
{
    // Where more makes no difference any more.
    internal const double VeryHigh = 15 * Math.PI / 180;
    internal const double VeryTall = 25 * Math.PI / 180;
    internal const double VeryDeep = 8 * Math.PI / 180;
    internal const double VeryFar = 60_000;
    internal const double MuchWater = 6 * Math.PI / 180;
    internal const double MuchRiver = 1.5 * Math.PI / 180;
    internal const double ManyIslands = 6;
    internal const double AllHidden = 8 * Math.PI / 180;
    internal const double AllShutIn = 5 * Math.PI / 180;

    /// <summary>Whether the place is dry land. If not, only its height, its slope and its light are told.</summary>
    public bool IsDry { get; init; }

    /// <summary>The ground's height there, in metres.</summary>
    public double Height { get; init; }

    /// <summary>The Surface Class one stands on, by name; null where only the map is known, or the body has no classes.</summary>
    public string? Ground { get; init; }

    /// <summary>How steep the ground is one stands on: over 20 m or over 100 m, whichever is more.</summary>
    public double Slope { get; init; }

    /// <summary>How high land beyond 4 km stands over the horizon and over what is closer.</summary>
    public double Stands { get; init; }

    /// <summary>How high the highest land beyond 1.5 km stands over the horizon, at any one side of the picture, where nothing closer hides it.</summary>
    /// <remarks>A wall that towers beside the view counts here in full, and not in <see cref="Stands"/>, which goes by all of the picture or what stands
    /// in its middle, and only by what is far.</remarks>
    public double Tallest { get; init; }

    /// <summary>How high a steep volcano beyond 4 km stands, in the same way; 0 with none in view.</summary>
    public double Volcano { get; init; }

    /// <summary>How deep land beyond 4 km lies below eye level where it lies deepest: 0 on a plain, 5 to 6 degrees from a high hill, 9 to 13 from a large crater's rim. What falls away close by is only a slope.</summary>
    public double Below { get; init; }

    /// <summary>How far away the farthest land in view is, in metres.</summary>
    public double Reach { get; init; }

    /// <summary>How much water is in view, from its near edge to its far one.</summary>
    public double Water { get; init; }

    /// <summary>How much of that is a large river's.</summary>
    public double River { get; init; }

    /// <summary>How many separate pieces of land show across water, the land one stands on not counted. Small ones close to each other may
    /// count as one.</summary>
    public int Islands { get; init; }

    /// <summary>How high ground within 4 km stands before the view.</summary>
    public double Hidden { get; init; }

    /// <summary>How high ground stands even where it is lowest, all round: 0 where the view is open to some side.</summary>
    public double ShutIn { get; init; }

    /// <summary>Whether the light stands as high as the wishes ask, at every moment asked for.</summary>
    public bool IsLit { get; init; }

    /// <summary>How good the light is, up to 1 for light from the side, at the worst of the moments asked for. Next to nothing unless
    /// <see cref="IsLit"/>, but more by day than by night.</summary>
    public double Light { get; init; }

    /// <summary>Whether it has at least as much of everything as another. Its height, its slope and what hides it or shuts it in
    /// don't count.</summary>
    public bool ShowsAll(in LookoutSight least) =>
        (IsDry || !least.IsDry) && Stands >= least.Stands && Tallest >= least.Tallest && Volcano >= least.Volcano && Below >= least.Below && Reach >= least.Reach && Water >= least.Water
        && River >= least.River && Islands >= least.Islands && Light >= least.Light;
}
