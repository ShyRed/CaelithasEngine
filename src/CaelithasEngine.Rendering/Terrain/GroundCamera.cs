using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

/// <summary>
/// Walks a <see cref="Camera"/> over a Surface: its eye stays <see cref="EyeHeight"/> above the ground below it, or above
/// the liquid where that is higher, with no physics.
/// </summary>
/// <remarks>
/// <para>
/// It stands on the body at a unit <see cref="Direction"/> from the body's centre, facing a <see cref="Heading"/> along
/// the ground, in the body-fixed frame of <see cref="Centre"/>. <see cref="Walk"/> moves along a great circle by arc
/// length on the Surface's reference sphere, carrying the heading with it, so walking a distance and back returns to the start.
/// The camera's +Y is the way up from the body's centre when <see cref="Pitch"/> is 0, as glTF cameras look down −Z.
/// A large <see cref="EyeHeight"/> flies: from orbit down to the ground is lowering it.
/// </para>
/// <para>Owned by the main thread. Every change re-samples the ground and moves <see cref="Camera"/>; a sample costs
/// about a microsecond on the terrain Surface.</para>
/// </remarks>
public sealed class GroundCamera
{
    private ISurface _surface;
    private UniversePosition _centre;
    private double3 _direction;
    private double3 _heading;
    private double _eyeHeight = 1.7;
    private double _pitch;

    /// <summary>A camera standing on <paramref name="surface"/>.</summary>
    /// <param name="surface">The ground it walks.</param>
    /// <param name="centre">The body's centre, in the body-fixed frame the Surface is in.</param>
    /// <param name="direction">Where it stands: a direction from the body's centre, normalised.</param>
    /// <param name="heading">Which way it faces: any direction not along <paramref name="direction"/>, projected onto the
    /// ground.</param>
    /// <exception cref="ArgumentException">A direction is zero or not finite, or the heading is along the
    /// direction.</exception>
    public GroundCamera(ISurface surface, UniversePosition centre, double3 direction, double3 heading)
    {
        ArgumentNullException.ThrowIfNull(surface);
        _surface = surface;
        _centre = centre;
        _direction = Unit(direction, nameof(direction));
        _heading = Unit(heading - (_direction * Dot(heading, _direction)), nameof(heading));
        Update();
    }

    /// <summary>The camera it moves. Add it to a View with <see cref="Renderer.AddView"/>.</summary>
    public Camera Camera { get; } = new();

    /// <summary>The ground it walks. Set it when a terrain's ground has changed (<see cref="TerrainInstance.ChangeTo"/>): the
    /// eye keeps its height over it.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public ISurface Surface
    {
        get => _surface;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _surface = value;
            Update();
        }
    }

    /// <summary>The body's centre in its body-fixed frame.</summary>
    public UniversePosition Centre
    {
        get => _centre;
        set
        {
            _centre = value;
            Update();
        }
    }

    /// <summary>Where it stands: the unit direction from the body's centre, in the body-fixed frame.</summary>
    public double3 Direction => _direction;

    /// <summary>Which way it faces: a unit vector along the ground, at right angles to <see cref="Direction"/>.</summary>
    public double3 Heading => _heading;

    /// <summary>The ground's height below it, in metres above the Surface's radius, from the last sample.</summary>
    public double GroundHeight { get; private set; }

    /// <summary>What it stands on, in metres above the Surface's radius: <see cref="GroundHeight"/>, or the liquid's level
    /// where that is higher, so walking into a sea keeps the eye above it.</summary>
    public double StandHeight { get; private set; }

    /// <summary>How far above <see cref="StandHeight"/> the eye is, in metres: 1.7 by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive and finite.</exception>
    public double EyeHeight
    {
        get => _eyeHeight;
        set
        {
            if (!(value > 0 && double.IsFinite(value)))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The eye height is a positive number of metres above the ground, such as 1.7.");
            }

            _eyeHeight = value;
            Update();
        }
    }

    /// <summary>How far the camera looks above the horizon, in radians, from −π/2 (straight down) to π/2.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside −π/2 to π/2.</exception>
    public double Pitch
    {
        get => _pitch;
        set
        {
            if (!(Math.Abs(value) <= Math.PI / 2))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The pitch is in radians from -π/2, straight down, to π/2, straight up.");
            }

            _pitch = value;
            Update();
        }
    }

    /// <summary>Walks along the ground: <paramref name="forward"/> metres along the heading and
    /// <paramref name="right"/> metres to its right, as one straight step on a great circle.</summary>
    public void Walk(double forward, double right)
    {
        if (!double.IsFinite(forward) || !double.IsFinite(right))
        {
            throw new ArgumentOutOfRangeException(nameof(forward), (forward, right), "A step is a finite number of metres.");
        }

        var step = (_heading * forward) + (Right * right);
        var length = Math.Sqrt(Dot(step, step));
        if (length == 0)
        {
            return;
        }

        // The great circle through here along the step turns about up × step, by arc length on the reference sphere, so a
        // step back undoes it whatever the ground's height.
        var axis = Cross(_direction, step) * (1 / length);
        var angle = length / _surface.Radius;
        _direction = Normalize(Rotate(_direction, axis, angle));
        var heading = Rotate(_heading, axis, angle);
        _heading = Normalize(heading - (_direction * Dot(heading, _direction)));
        Update();
    }

    /// <summary>Turns the heading by <paramref name="angle"/> radians, counter-clockwise seen from above: to the
    /// left.</summary>
    public void Turn(double angle)
    {
        if (!double.IsFinite(angle))
        {
            throw new ArgumentOutOfRangeException(nameof(angle), angle, "An angle is a finite number of radians.");
        }

        _heading = Normalize(Rotate(_heading, _direction, angle));
        Update();
    }

    // The camera's +X: forward × up, so +Y is up and it looks down −Z.
    private double3 Right => Cross(_heading, _direction);

    // Samples the ground and moves the camera: up is the direction, its axes the heading turned up by the pitch. A
    // sample that is not finite keeps the last good height, so a broken Surface never makes a NaN camera.
    private void Update()
    {
        var height = _surface.Sample(_direction).Height;
        if (double.IsFinite(height))
        {
            GroundHeight = height;
            StandHeight = Math.Max(height, _surface.SampleLiquid(_direction).Level);
        }

        var position = _centre.Offset + (_direction * (_surface.Radius + StandHeight + _eyeHeight));
        Camera.Position = new UniversePosition(_centre.Frame, _centre.Sector, position);
        var (sin, cos) = Math.SinCos(_pitch);
        var forward = (_heading * cos) + (_direction * sin);
        var up = (_direction * cos) - (_heading * sin);
        Camera.Orientation = FromAxes(Right, up, forward * -1);
    }

    // The unit quaternion turning the unit axes onto x, y and z (Shepperd's method, from the largest diagonal term).
    private static doubleQuat FromAxes(double3 x, double3 y, double3 z)
    {
        var trace = x.X + y.Y + z.Z;
        if (trace > 0)
        {
            var s = Math.Sqrt(trace + 1) * 2;
            return new doubleQuat((y.Z - z.Y) / s, (z.X - x.Z) / s, (x.Y - y.X) / s, s / 4);
        }

        if (x.X > y.Y && x.X > z.Z)
        {
            var s = Math.Sqrt(1 + x.X - y.Y - z.Z) * 2;
            return new doubleQuat(s / 4, (y.X + x.Y) / s, (z.X + x.Z) / s, (y.Z - z.Y) / s);
        }

        if (y.Y > z.Z)
        {
            var s = Math.Sqrt(1 + y.Y - x.X - z.Z) * 2;
            return new doubleQuat((y.X + x.Y) / s, s / 4, (z.Y + y.Z) / s, (z.X - x.Z) / s);
        }

        var t = Math.Sqrt(1 + z.Z - x.X - y.Y) * 2;
        return new doubleQuat((z.X + x.Z) / t, (z.Y + y.Z) / t, t / 4, (x.Y - y.X) / t);
    }

    // Rodrigues: v turned by angle about a unit axis.
    private static double3 Rotate(double3 v, double3 axis, double angle)
    {
        var (sin, cos) = Math.SinCos(angle);
        return (v * cos) + (Cross(axis, v) * sin) + (axis * (Dot(axis, v) * (1 - cos)));
    }

    private static double3 Unit(double3 v, string name)
    {
        var length = Math.Sqrt(Dot(v, v));
        if (!(length > 1e-12 && double.IsFinite(length)))
        {
            throw new ArgumentException($"Expected a finite direction away from zero and from the way up, not {v}.", name);
        }

        return v * (1 / length);
    }

    private static double3 Normalize(double3 v) => v * (1 / Math.Sqrt(Dot(v, v)));

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
}
