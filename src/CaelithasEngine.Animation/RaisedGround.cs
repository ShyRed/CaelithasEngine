using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation;

/// <summary>Where a body stands, and on what.</summary>
/// <param name="Position">Where its feet are, from the middle of the Surface's body, in metres.</param>
/// <param name="Normal">Which way that faces that carries it, of length 1.</param>
/// <param name="IsCarried">Whether anything carries it: not in a leap or a fall.</param>
public readonly record struct FootPlace(double3 Position, double3 Normal, bool IsCarried);

/// <summary>The ground for the feet of a body that may stand on something that is no Surface: a wall, a rock, a cart, a floor.</summary>
/// <remarks>
/// <para>
/// A <see cref="GaitDriver"/> and <see cref="FeetOnGround"/> know only an <see cref="ISurface"/>, and would put the feet of somebody on a wall on the ground inside it. The game knows what its body stands on, as from the
/// physics' contact. While that is higher than the Surface, this is the plane the body stands on.
/// </para>
/// <para>
/// Give a gait what <see cref="Under"/> returns, not this itself: it is the Surface as long as that carries the body. A gait sets its feet anew on ground it didn't have before, so they come up onto a wall though somebody stands still
/// there. One for each body, owned by one thread. <see cref="Under"/> allocates nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var ground = new RaisedGround(surface);
///
/// // Each Frame, with a Character of the physics:
/// var feet = new FootPlace(guard.ViewPosition.Offset, guard.GroundNormal, guard.Footing == Footing.Ground);
/// driver.Advance(ground.Under(feet, seconds), motion, seconds);
/// </code>
/// </example>
public sealed class RaisedGround : ISurface
{
    // How quickly the plane tilts, a second. A wall's stones and a rock's bumps would make it flicker.
    private const double Tilts = 10;

    private readonly ISurface _surface;
    private double _leastHeight = 0.15;
    private double _leastUp = Math.Cos(32 * Math.PI / 180);
    private bool _isRaised;
    private double3 _at;
    private double3 _normal;

    /// <summary>Over a Surface.</summary>
    /// <param name="surface">The ground, exact.</param>
    public RaisedGround(ISurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        _surface = surface;
    }

    /// <summary>The ground below.</summary>
    public ISurface Surface => _surface;

    /// <summary>From how far over the Surface on something else carries a body, in metres: 0.15 by default. Lower than that it is a step, and a body stands some centimetres off a steep Surface itself.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It isn't above 0, or not finite.</exception>
    public double LeastHeight
    {
        get => _leastHeight;
        set => _leastHeight = value > 0 && double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Something else than the Surface carries a body from more than 0 m on.");
    }

    /// <summary>How far the plane tilts at most, in radians: 0.56 by default, which is 32 degrees. What is steeper is an edge the body touches, and the plane stays level.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It isn't from 0 to less than a right angle.</exception>
    public double MostTilt
    {
        get => Math.Acos(_leastUp);
        set => _leastUp = value is >= 0 and < Math.PI / 2 ? Math.Cos(value) : throw new ArgumentOutOfRangeException(nameof(value), value, "A plane tilts by 0 to less than a right angle, in radians.");
    }

    /// <inheritdoc/>
    public double Radius => _surface.Radius;

    /// <inheritdoc/>
    public bool IsForLookingOnly => _surface.IsForLookingOnly;

    /// <summary>What the feet of a body stand on now. Ask once a Frame.</summary>
    /// <param name="feet">Where the body stands.</param>
    /// <param name="seconds">The time since the last call.</param>
    /// <returns>This, as the plane the body stands on, or the Surface where that carries it. In a leap off something it stays there until the body is below it.</returns>
    [HotPath]
    public ISurface Under(in FootPlace feet, double seconds)
    {
        var height = feet.Position.Length();
        var up = feet.Position * (1 / height);
        if (!feet.IsCarried)
        {
            _isRaised = _isRaised && height > _at.Length() - _leastHeight;
            return _isRaised ? this : _surface;
        }

        var faces = double3.Dot(feet.Normal, up) >= _leastUp ? feet.Normal : up;
        var isNew = !_isRaised;
        _isRaised = height - Radius - _surface.Sample(up).Height > _leastHeight;
        _at = feet.Position;
        _normal = isNew ? faces : _normal + ((faces - _normal) * (1 - Math.Exp(-Tilts * seconds)));
        _normal *= 1 / _normal.Length();
        return _isRaised ? this : _surface;
    }

    /// <inheritdoc/>
    /// <remarks>Of the plane while the body stands on one, else of the Surface.</remarks>
    [HotPath]
    public SurfaceSample Sample(double3 direction) => _isRaised ? new SurfaceSample((double3.Dot(_at, _normal) / double3.Dot(direction, _normal)) - Radius, _normal) : _surface.Sample(direction);

    /// <inheritdoc/>
    public LiquidSample SampleLiquid(double3 direction) => _surface.SampleLiquid(direction);

    /// <inheritdoc/>
    public HeightRange Bounds(NodeId node) => _surface.Bounds(node);

    /// <inheritdoc/>
    public SurfaceEstimate Estimate(NodeId node) => _surface.Estimate(node);

    /// <inheritdoc/>
    public void Build(NodeId node, SurfaceChunk chunk) => _surface.Build(node, chunk);
}
