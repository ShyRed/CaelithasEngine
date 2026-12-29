using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Physics;

/// <summary>What pulls in a Physics Scene, and so which way is up: an Orbital Body's own mass, or the same pull everywhere.</summary>
/// <remarks>Positions are in the scene's frame, as <see cref="PhysicsScene.Origin"/> is. Below the body's radius the pull
/// stays what it is at the radius, so a valley or a mine is no lighter.</remarks>
/// <example>
/// <code>
/// var home = Gravity.OnSurface(radius: 6_371_000, acceleration: 9.81);
/// var hall = Gravity.Uniform(new double3(0, -9.81, 0));
/// </code>
/// </example>
public readonly record struct Gravity
{
    private readonly double3 _uniform;
    private readonly double3 _centre;
    private readonly double _surface;
    private readonly double _radius;

    private Gravity(double3 uniform, double3 centre, double surface, double radius) =>
        (_uniform, _centre, _surface, _radius) = (uniform, centre, surface, radius);

    /// <summary>No pull. A Character keeps the up it last had.</summary>
    public static Gravity None => default;

    /// <summary>The pull of a round body, which gets weaker with the square of the distance.</summary>
    /// <param name="radius">Its radius in metres.</param>
    /// <param name="acceleration">The pull at that radius, in m/s².</param>
    /// <param name="centre">Its centre in the scene's frame: zero in the body's own.</param>
    /// <exception cref="ArgumentOutOfRangeException">The radius isn't above 0, or the pull is negative or not finite.</exception>
    public static Gravity OnSurface(double radius, double acceleration, double3 centre = default)
    {
        if (!(radius > 0 && double.IsFinite(radius)))
        {
            throw new ArgumentOutOfRangeException(nameof(radius), radius, "A body's radius is a finite number of metres above 0.");
        }

        if (!(acceleration >= 0 && double.IsFinite(acceleration)))
        {
            throw new ArgumentOutOfRangeException(nameof(acceleration), acceleration, "The pull is 0 or more, in m/s²; it points to the centre.");
        }

        return new Gravity(default, centre, acceleration, radius);
    }

    /// <summary>The same pull everywhere, as in a hall or on a ship.</summary>
    /// <param name="acceleration">In m/s², pointing down.</param>
    /// <exception cref="ArgumentOutOfRangeException">It isn't finite.</exception>
    public static Gravity Uniform(double3 acceleration) => double.IsFinite(acceleration.Length())
        ? new Gravity(acceleration, default, 0, 0)
        : throw new ArgumentOutOfRangeException(nameof(acceleration), acceleration, "The pull must be finite.");

    /// <summary>The acceleration at a place in the scene's frame, in m/s².</summary>
    [HotPath]
    public double3 At(double3 place)
    {
        if (_radius == 0)
        {
            return _uniform;
        }

        var from = place - _centre;
        var distance = from.Length();
        if (distance == 0)
        {
            return default;
        }

        var ratio = _radius / Math.Max(distance, _radius);
        return from * (-_surface * ratio * ratio / distance);
    }
}
