using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>How mouse and stick turn an <see cref="EyeCamera"/>: what a game puts among the player's settings.</summary>
/// <remarks>In degrees, as players see them. A mouse turns by how far it moved, whatever the Frame rate, and a stick by how long it is
/// held.</remarks>
public sealed record LookSettings
{
    /// <summary>How far one pixel of the mouse turns, in degrees.</summary>
    public double MouseDegreesPerPixel { get; init; } = 0.08;

    /// <summary>How fast a stick or keys turn at full tilt, in degrees per second.</summary>
    public double TurnDegreesPerSecond { get; init; } = 120;

    /// <summary>How fast a stick or keys look up and down at full tilt, in degrees per second.</summary>
    public double PitchDegreesPerSecond { get; init; } = 80;

    /// <summary>Whether moving the mouse away from the player looks down.</summary>
    public bool IsMouseInverted { get; init; }

    /// <summary>Whether pushing the stick up looks down.</summary>
    public bool IsStickInverted { get; init; }

    /// <summary>How far up and down one can look, in degrees, below 90.</summary>
    public double MaxPitchDegrees { get; init; } = 85;
}

/// <summary>A <see cref="Views.Camera"/> at somebody's eyes, turned by mouse and stick: it follows a body's feet, whatever moves
/// that.</summary>
/// <remarks>
/// <para>
/// Up may change with every step, as around a small body: what it faces is a vector along the ground that is carried along, never an
/// angle from a fixed north.
/// </para>
/// <para>
/// A step up a stair takes a body's feet there at once. On the ground the eyes make up for it with a short delay, so the picture
/// glides. What the ground's own slope explains is no step: up and down a hill, and in the air, they don't lag.
/// </para>
/// <para>Owned by the main thread. It allocates nothing.</para>
/// </remarks>
/// <example>
/// <code>
/// var eyes = new EyeCamera(spawn, player.Up, heading) { Look = settings.Look };
/// eyes.Camera.VerticalFieldOfView = settings.FieldOfViewDegrees * Math.PI / 180;
/// window.IsMouseHeld = true;
///
/// // Each Frame:
/// eyes.LookBy(input.Value(MouseLook), input.Value(StickLook), seconds);
/// player.Input = new CharacterInput { Move = eyes.WayOf(input.Value(Move)) };
/// scene.Advance(elapsed);
/// eyes.Follow(player.ViewPosition, player.Up, player.Footing == Footing.Ground ? player.GroundNormal : null, seconds);
/// </code>
/// </example>
public sealed class EyeCamera
{
    // The time in which the eyes make up for most of a step, in seconds.
    private const double StepSeconds = 0.08;

    // No step of a body is higher. What is more is a jump of the place, and then the eyes jump too.
    private const double HighestStep = 1;

    private const double Degree = Math.PI / 180;

    private UniversePosition _feet;

    // The unit normal of the ground they last stood on, or null.
    private double3? _ground;
    private double _eyeHeight = 1.7;
    private double _pitch;
    private double _lag;
    private LookSettings _look = new();

    // How long nobody has turned it, in seconds, and how fast it comes round by itself, in radians a second.
    private double _untouched;
    private double _comes;

    /// <summary>Eyes above some feet.</summary>
    /// <param name="feet">Where the body stands.</param>
    /// <param name="up">The way up there; any length.</param>
    /// <param name="heading">Which way it faces: any direction but straight up or down.</param>
    /// <exception cref="ArgumentException">A direction is zero or not finite, or the heading is along the way up.</exception>
    public EyeCamera(in UniversePosition feet, double3 up, double3 heading)
    {
        _feet = feet;
        Up = Unit(up, nameof(up));
        Heading = Unit(heading - (Up * double3.Dot(heading, Up)), nameof(heading));
        Update();
    }

    /// <summary>The camera it moves. Add it to a View with <see cref="Renderer.AddView"/>.</summary>
    public Camera Camera { get; } = new();

    /// <summary>The unit way up.</summary>
    public double3 Up { get; private set; }

    /// <summary>Which way it faces along the ground: a unit vector at right angles to <see cref="Up"/>.</summary>
    public double3 Heading { get; private set; }

    /// <summary>How mouse and stick turn it.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="LookSettings.MaxPitchDegrees"/> isn't from 0 to below 90, or a speed
    /// isn't finite.</exception>
    public LookSettings Look
    {
        get => _look;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!(value.MaxPitchDegrees is >= 0 and < 90))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value.MaxPitchDegrees, "One can look up and down by 0 to below 90 degrees, such as 85.");
            }

            if (!double.IsFinite(value.MouseDegreesPerPixel + value.TurnDegreesPerSecond + value.PitchDegreesPerSecond))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The speeds of looking around must be finite.");
            }

            _look = value;
            Pitch = _pitch;
        }
    }

    /// <summary>How far it looks above the horizon, in radians; kept within <see cref="LookSettings.MaxPitchDegrees"/>.</summary>
    public double Pitch
    {
        get => _pitch;
        set
        {
            var most = _look.MaxPitchDegrees * Degree;
            _pitch = double.IsNaN(value) ? _pitch : Math.Clamp(value, -most, most);
            Update();
        }
    }

    /// <summary>How far the eyes are above the feet, in metres: 1.7 at first.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive and finite.</exception>
    public double EyeHeight
    {
        get => _eyeHeight;
        set
        {
            if (!(value > 0 && double.IsFinite(value)))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The eye height is a positive number of metres above the feet, such as 1.7.");
            }

            _eyeHeight = value;
            Update();
        }
    }

    /// <summary>Turns by what mouse and stick did in a Frame.</summary>
    /// <param name="mouse">How far the mouse moved, in pixels, x right and y down: an Action on
    /// <see cref="Core.Actions.DeviceInput.MouseMotion"/> alone, as it is no rate.</param>
    /// <param name="stick">How far a stick or keys are tilted, −1 to 1, x right and y up.</param>
    /// <param name="seconds">The Frame's time, for the stick.</param>
    [HotPath]
    public void LookBy(float2 mouse, float2 stick, double seconds)
    {
        var right = (mouse.X * _look.MouseDegreesPerPixel) + (stick.X * _look.TurnDegreesPerSecond * seconds);
        var byMouse = -mouse.Y * _look.MouseDegreesPerPixel * (_look.IsMouseInverted ? -1 : 1);
        var byStick = stick.Y * _look.PitchDegreesPerSecond * seconds * (_look.IsStickInverted ? -1 : 1);
        if (double.IsFinite(right + byMouse + byStick))
        {
            _untouched = right == 0 && byMouse == 0 && byStick == 0 ? _untouched + Math.Max(seconds, 0) : 0;
            Turn(right * Degree, (byMouse + byStick) * Degree);
        }
    }

    /// <summary>Turns to the right and looks up, by angles in radians.</summary>
    [HotPath]
    public void Turn(double right, double up)
    {
        var (sin, cos) = Math.SinCos(right);
        Heading = double3.Normalize((Heading * cos) + (double3.Cross(Heading, Up) * sin));
        Pitch = _pitch + up;
    }

    /// <summary>Comes round softly to face a way, such as where a horse goes that one rides, once nobody has turned it for a while (<see cref="LookBy"/>). Call it each Frame; it does nothing for somebody who looks elsewhere.</summary>
    /// <param name="heading">The way, along the ground or not, of any length.</param>
    /// <param name="seconds">The Frame's time.</param>
    /// <param name="after">How long it waits after mouse or stick turned it, in seconds; infinite for it to stay as it is.</param>
    /// <param name="takes">How long it takes for most of the way, in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">A time is below 0 or no number, the Frame's or what it takes isn't finite, or it takes none.</exception>
    [HotPath]
    public void ComeRound(double3 heading, double seconds, double after = 1.5, double takes = 0.8)
    {
        if (!(seconds >= 0 && after >= 0 && takes > 0 && double.IsFinite(seconds + takes)))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Coming round takes finite times of 0 seconds or more.");
        }

        var goal = 0.0;
        var along = heading - (Up * double3.Dot(heading, Up));
        if (_untouched >= after && along.Length() > 1e-6)
        {
            goal = Math.Atan2(double3.Dot(along, double3.Cross(Heading, Up)), double3.Dot(along, Heading));
        }

        // A spring that doesn't swing past, worked out exactly, so that it is the same at any rate of Frames. While it waits it comes to rest.
        var pull = 3 / takes;
        var left = Math.Exp(-pull * seconds);
        var sum = -_comes + (pull * goal);
        var stays = (goal + (sum * seconds)) * left;
        _comes = ((pull * (goal + (sum * seconds))) - sum) * left;
        Turn(goal - stays, 0);
    }

    /// <summary>The direction to walk in for a move seen from the eyes, along the ground: at most of length 1.</summary>
    /// <param name="move">x to the right, y ahead, as from WASD or a stick.</param>
    [HotPath]
    public double3 WayOf(float2 move)
    {
        var way = (Heading * move.Y) + (double3.Cross(Heading, Up) * move.X);
        var length = way.Length();
        return length > 1 ? way / length : way;
    }

    /// <summary>Follows the feet to where they are to be seen in this Frame.</summary>
    /// <param name="feet">Where they are, in any frame; a new frame is a jump.</param>
    /// <param name="up">The way up there.</param>
    /// <param name="ground">The normal of the ground they stand on, any length; null when they don't. On ground, a step up or down that
    /// its slope doesn't explain is smoothed.</param>
    /// <param name="seconds">The Frame's time.</param>
    [HotPath]
    public void Follow(in UniversePosition feet, double3 up, double3? ground, double seconds)
    {
        var upBefore = Up;
        var length = up.Length();
        if (length > 1e-12 && double.IsFinite(length))
        {
            Up = up / length;
            var heading = Heading - (Up * double3.Dot(Heading, Up));
            var left = heading.Length();
            Heading = left > 1e-6 ? heading / left : Across(Up);
        }

        var moved = feet.Frame == _feet.Frame ? feet.Offset - _feet.Offset : new double3(double.PositiveInfinity, 0, 0);

        // Along the middle of both ways up: around a body the way bends, and along either one alone that would seem to rise or sink.
        var middle = double3.NormalizeOrZero(upBefore + Up);
        var rose = double3.Dot(moved, middle);
        double3? stands = ground is { } given && given.Length() is > 1e-12 and var size && double.IsFinite(size) ? given / size : null;
        if (!(Math.Abs(rose) <= HighestStep))
        {
            _lag = 0;
        }
        else if (stands is { } now)
        {
            // The ground's normal over the way, not at its end: on a round body or a hill that one leans on already.
            var normal = double3.NormalizeOrZero((_ground ?? now) + now);
            var level = double3.Dot(normal, middle);
            _lag -= level > 0.1 ? rose + (double3.Dot(moved - (middle * rose), normal) / level) : 0;
        }

        _ground = stands;
        _lag = Math.Clamp(_lag * Math.Exp(-Math.Max(seconds, 0) / StepSeconds), -HighestStep, HighestStep);
        _feet = feet;
        Update();
    }

    private void Update()
    {
        Camera.Position = _feet with { Offset = _feet.Offset + (Up * (_eyeHeight + _lag)) };
        var (sin, cos) = Math.SinCos(_pitch);
        var ahead = (Heading * cos) + (Up * sin);
        Camera.Orientation = CameraAxes.ToOrientation(double3.Cross(Heading, Up), (Up * cos) - (Heading * sin), -ahead);
    }

    private static double3 Across(double3 up) =>
        double3.Normalize(double3.Cross(up, Math.Abs(up.Y) < 0.9 ? new double3(0, 1, 0) : new double3(1, 0, 0)));

    private static double3 Unit(double3 v, string name)
    {
        var length = v.Length();
        return length > 1e-12 && double.IsFinite(length)
            ? v / length
            : throw new ArgumentException($"Expected a finite direction away from zero and from the way up, not {v}.", name);
    }
}
