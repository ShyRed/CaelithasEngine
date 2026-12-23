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

    /// <summary>How deep a height lies under the liquid's surface, in metres; 0 above it and without liquid.</summary>
    /// <param name="height">Metres above the Surface's radius: the ground's, or a hull's or a swimmer's.</param>
    public double DepthAt(double height) => Math.Max(0, Level - height);
}
