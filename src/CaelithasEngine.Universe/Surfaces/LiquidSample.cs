using Brutal.Numerics;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>The liquid at one direction: how high it stands, what it is and how it flows. <c>default</c> is none.</summary>
/// <remarks>
/// <para>
/// A level doesn't mean the place is wet: a sea answers its level under mountains too, so that a consumer finds the
/// shoreline where level and ground cross. Liquid shows exactly where the level is above the ground
/// (<see cref="DepthAt"/> is above 0).
/// </para>
/// <para>
/// Without liquid <see cref="Level"/> is negative infinity, so comparing it, <see cref="DepthAt"/> and
/// <c>Math.Max(height, Level)</c> need no special case. Any other arithmetic, such as blending two levels, tests
/// <see cref="Kind"/> first.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var ground = surface.Sample(direction).Height;
/// var liquid = surface.SampleLiquid(direction);
/// var depth = liquid.DepthAt(ground);               // 0 on dry land, and on a body without liquid
/// var standOn = Math.Max(ground, liquid.Level);     // the ground or the liquid's surface, whichever is higher
/// </code>
/// </example>
public readonly record struct LiquidSample
{
    private readonly double _level;

    /// <summary>A liquid's surface at a level.</summary>
    /// <param name="kind">What the liquid is.</param>
    /// <param name="level">Its surface, in metres above the Surface's radius.</param>
    /// <param name="flow">Its velocity, in m/s along the ground in the body-fixed frame; zero for still liquid. It is not
    /// checked.</param>
    /// <exception cref="ArgumentNullException"><paramref name="kind"/> is null. Use <see cref="None"/> for no
    /// liquid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is not finite.</exception>
    public LiquidSample(LiquidKind kind, double level, double3 flow = default)
    {
        ArgumentNullException.ThrowIfNull(kind);
        if (!double.IsFinite(level))
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "Expected a finite level. Use LiquidSample.None for no liquid.");
        }

        Kind = kind;
        _level = level;
        Flow = flow;
    }

    /// <summary>No liquid.</summary>
    public static LiquidSample None => default;

    /// <summary>What the liquid is; null without liquid.</summary>
    public LiquidKind? Kind { get; }

    /// <summary>The liquid's surface, in metres above the Surface's radius; negative infinity without liquid.</summary>
    public double Level => Kind is null ? double.NegativeInfinity : _level;

    /// <summary>The liquid's velocity, in m/s along the ground in the body-fixed frame; zero for still liquid.</summary>
    public double3 Flow { get; }

    /// <summary>How far the place lies from the middle of the nearest river, in metres, above 0 on its left; it says nothing where
    /// <see cref="RiverWidth"/> is 0.</summary>
    /// <remarks>Between two places beside a river it changes as the way does, however far apart they are. So who draws a river tells its water by
    /// it where the places lie too far apart to find the bed.</remarks>
    public float Across { get; init; }

    /// <summary>How wide that river is, in metres; 0 where none is near. Past its first or last place it runs out, on to below 0.</summary>
    public float RiverWidth { get; init; }

    /// <summary>Whether the liquid is that river's, and not a sea's that stands higher.</summary>
    public bool IsRiver { get; init; }

    /// <summary>Whether the liquid is a lake's: it stands at one level, and that goes on under its shore.</summary>
    public bool IsLake { get; init; }

    /// <summary>For how much of the year a lake is colder than fresh water freezes at, 0 to 1: at 1 it is ice all year. 0 where nobody knows, as of a sea
    /// or a river.</summary>
    /// <remarks>It says nothing of today: who draws or walks on ice asks the body's Climate for the season.</remarks>
    public float FrozenShare { get; init; }

    /// <summary>How thick the ice is that lies on the liquid there all year and carries, in metres; 0 for open liquid and on land.</summary>
    /// <remarks>
    /// The ice's top is the ground there (<see cref="ISurface.Sample"/>). It stands over the <see cref="Level"/>, as ice floats, so the place counts as dry; away from
    /// the ice's edge the level counts as lower than the liquid stands, so that no water is drawn right below the ice. At its edge it goes down into
    /// the liquid, and is the ground below that. Who walks, collides or draws needs none of this: to them it is ground like any other, with a <see cref="SurfaceClass"/> of its own. Ice
    /// too thin to carry isn't there at all.
    /// </remarks>
    public float Ice { get; init; }

    /// <summary>How far inside a lake's bed the place lies: 0 at its edge, 1 from some 15 km inside on (less on a small body), below 0 outside. A dry
    /// basin's bed reaches as far as water once did, also where none is today; another lake's is the ground under its water. Null where none is near.</summary>
    public float? LakeBed { get; init; }

    /// <summary>Whether that river is on its last way into another one: a kind of its own, so where two join they always differ.</summary>
    public bool IsJoining { get; init; }

    /// <summary>As <see cref="Across"/>, for the nearest river of the other kind (<see cref="IsJoining"/>): the one this one joins, or one that joins
    /// it. Some way before a joint a river goes over from the one kind to the other, and there it is of both, so both say the same. So who draws rivers by lines draws each of the two right into the other. Only from <see cref="ISurface.BuildLiquid"/>.</summary>
    public float OtherAcross { get; init; }

    /// <summary>How wide that one is, as <see cref="RiverWidth"/>; 0 where none is near.</summary>
    public float OtherWidth { get; init; }

    /// <summary>How far inside a bend of its river it lies: 1 inside a strong one, 0 beside a straight stretch, −1 outside a strong one. A river leaves
    /// its mud inside its bends.</summary>
    public float Inside { get; init; }

    /// <summary>The same of the other river.</summary>
    public float OtherInside { get; init; }

    /// <summary>The narrowest river near of each kind, the first being those that aren't <see cref="IsJoining"/>, where two or more of the kind are
    /// near: none of the two above can be all of them, so who draws rivers by lines draws this one by itself. Where only one is near it is that
    /// one. Only from <see cref="ISurface.BuildLiquid"/>.</summary>
    public (RiverSide Through, RiverSide Joining) Narrowest { get; init; }

    /// <summary>Whether two or more of either kind are near, so that <see cref="Narrowest"/> says more than the others.</summary>
    public (bool Through, bool Joining) IsCrowded { get; init; }

    /// <summary>How deep a height lies under the liquid's surface, in metres; 0 above it and without liquid.</summary>
    /// <param name="height">Metres above the Surface's radius: the ground's, or a hull's or a swimmer's.</param>
    public double DepthAt(double height) => Math.Max(0, Level - height);

    /// <summary>The most that ice of a thickness carries, in kilograms, with care: Gold's formula at its low end, 3.5 kg/cm² times the thickness squared.</summary>
    /// <remarks>For clear ice on fresh water and a load that keeps moving. For a game's own rule, such as a loaded sledge that breaks in.</remarks>
    /// <param name="thickness">In metres.</param>
    public static double LoadOn(double thickness) => 35_000 * thickness * thickness;
}
