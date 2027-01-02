using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>What stops a <see cref="FollowCamera"/> on its way.</summary>
/// <param name="Distance">How far a ball gets along the way before it touches it, in metres; 0 when it begins inside.</param>
/// <param name="MayPass">Whether it may stand between the camera and whom it follows for a moment, as a trunk one walks past; false for
/// ground.</param>
public readonly record struct CameraObstacle(double Distance, bool MayPass);

/// <summary>Sends a ball along a way for a <see cref="FollowCamera"/>, and says what it meets first; null for nothing.</summary>
/// <remarks>Asked up to three times a Frame, on the thread that updates the camera.</remarks>
/// <param name="from">Where the ball's middle begins.</param>
/// <param name="way">Which way and how far, in metres.</param>
/// <param name="radius">The ball's, in metres.</param>
public delegate CameraObstacle? CameraCast(in UniversePosition from, double3 way, double radius);

/// <summary>Where a <see cref="FollowCamera"/> stands, and how it moves: what a game chooses, and may put among the player's
/// settings.</summary>
public sealed record FollowSettings
{
    /// <summary>The nearest a player can choose, in metres.</summary>
    public double MinDistance { get; init; } = 1.5;

    /// <summary>The farthest a player can choose, in metres.</summary>
    public double MaxDistance { get; init; } = 6;

    /// <summary>How far it stands to the right of whom it follows, in metres; to the left below 0.</summary>
    public double Side { get; init; } = 0.4;

    /// <summary>How far below the eyes the point is that it stands behind, in metres: about the shoulder. At eye height it would touch the
    /// lintel of a low door.</summary>
    public double Drop { get; init; } = 0.15;

    /// <summary>How far below that point it sinks at most when the eyes look up, in metres. Farther down it would look through the grass.</summary>
    public double MostSink { get; init; } = 0.25;

    /// <summary>How far it keeps from what is solid, in metres. The near plane's corners have to lie inside: 0.2 m for
    /// <see cref="Camera.Near"/> as it is.</summary>
    public double Clearance { get; init; } = 0.2;

    /// <summary>The time in which it eases back most of the way once nothing is in the way any more, in seconds.</summary>
    public double ReturnSeconds { get; init; } = 0.4;

    /// <summary>How long something thin may stand between before the camera comes in front of it, in seconds; 0 for not at all.</summary>
    public double PassSeconds { get; init; } = 0.3;

    /// <summary>What counts as thin, in metres along the view.</summary>
    public double PassThickness { get; init; } = 1;

    /// <summary>The time between the eyes and behind, in seconds.</summary>
    public double SwitchSeconds { get; init; } = 0.25;

    /// <summary>Nearer than this it would show the inside of a head: <see cref="FollowCamera.HidesBody"/> is then set.</summary>
    public double HideDistance { get; init; } = 0.6;
}

/// <summary>A <see cref="Views.Camera"/> behind somebody: it hangs on the <see cref="EyeCamera"/> at their eyes, looks where that looks,
/// and keeps out of walls, trunks and the ground.</summary>
/// <remarks>
/// <para>
/// Mouse, stick, steps and turning are the eyes' own. This one only stands behind them, so with <see cref="IsBehind"/> off it is at the
/// eyes exactly, and a game can draw it all the time. It follows anything that has a place and an up: somebody on foot, a boat, a
/// glider.
/// </para>
/// <para>
/// What is in the way is the game's to say (<see cref="CameraCast"/>), mostly from its Physics Scene. Against something thick, or when
/// it would stand in something, the camera comes nearer at once and eases back. Something thin that only passes between doesn't tug at
/// it. Looking up, it sinks a little and then comes nearer, so that one can always look straight up.
/// </para>
/// <para>Owned by the main thread. <see cref="Update"/> allocates nothing.</para>
/// </remarks>
/// <example>
/// <code>
/// var behind = new FollowCamera(eyes)
/// {
///     Cast = (in from, way, radius) => scene.CastSphere(from, way, radius) is { } hit
///         ? new CameraObstacle(hit.Distance, MayPass: hit.Layers != Layers.Ground) : null,
/// };
/// view.Camera = behind.Camera;
///
/// // Each Frame, after the eyes have followed the body:
/// behind.Zoom(input.Value(Wheel));
/// behind.Update(seconds);
/// </code>
/// </example>
public sealed class FollowCamera
{
    // Farther than this in a Frame is a jump of the place, and then the camera jumps too.
    private const double LongestStep = 2;

    // The side leaves this much more room, or the ball would graze the wall all the way back.
    private const double Slack = 0.01;

    // How much of the way one step of the wheel goes.
    private const double ZoomStep = 1.15;

    // The body shows again only once the camera is this much farther than where it hides, and has been for so long, or it would flicker.
    private const double ShowsAgain = 1.8;
    private const double ShowSeconds = 0.5;

    private readonly EyeCamera _eyes;
    private FollowSettings _settings = new();
    private UniversePosition _eye;
    private double _distance = 3.5;

    // 0 at the eyes, 1 behind; below 0 before the first Update, which begins where IsBehind says.
    private double _behind = -1;

    // The distance, eased; and how far back it stands once it is all the way behind, at once down to what is free.
    private double _far;
    private double _arm;
    private double _side;
    private double _passing;
    private double _shows;

    /// <summary>A camera behind some eyes, at 3.5 m. It takes its place with the first <see cref="Update"/>.</summary>
    /// <param name="eyes">The eyes it hangs on, which the game goes on turning and moving.</param>
    public FollowCamera(EyeCamera eyes)
    {
        ArgumentNullException.ThrowIfNull(eyes);
        _eyes = eyes;
        _eye = eyes.Camera.Position;
        Copy();
    }

    /// <summary>The camera it moves. Add it to a View with <see cref="Renderer.AddView"/>.</summary>
    /// <remarks>Its field of view and near plane are those of the eyes' camera.</remarks>
    public Camera Camera { get; } = new();

    /// <summary>What is in its way; null where nothing ever is.</summary>
    public CameraCast? Cast { get; set; }

    /// <summary>Whether it stands behind, or goes to the eyes.</summary>
    public bool IsBehind { get; set; } = true;

    /// <summary>How far behind it wants to stand, in metres; kept between <see cref="FollowSettings.MinDistance"/> and
    /// <see cref="FollowSettings.MaxDistance"/>. 3.5 at first.</summary>
    public double Distance
    {
        get => _distance;
        set => _distance = double.IsNaN(value) ? _distance : Math.Clamp(value, _settings.MinDistance, _settings.MaxDistance);
    }

    /// <summary>How far round to the right of straight behind it stands, in radians, still looking past whom it follows; to the left below 0, and 0 at first. Behind a horse, whose tail hides its legs, 0.2 shows how it goes.</summary>
    /// <remarks>The eyes go on facing ahead, so what a player steers by them stays straight. It follows at once: ease it in the game.</remarks>
    public double Round { get; set => field = double.IsFinite(value) ? value : field; }

    /// <summary>How far behind it stands now, in metres: 0 at the eyes.</summary>
    public double Reach { get; private set; }

    /// <summary>Whether it is so near that the body it follows shouldn't be drawn for it.</summary>
    public bool HidesBody { get; private set; }

    /// <summary>Where it stands and how it moves.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A distance or time is negative or not finite, or the nearest is beyond the
    /// farthest.</exception>
    public FollowSettings Settings
    {
        get => _settings;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Check(value.MinDistance, nameof(value.MinDistance));
            Check(value.MaxDistance - value.MinDistance, nameof(value.MaxDistance));
            Check(Math.Abs(value.Side), nameof(value.Side));
            Check(value.Drop, nameof(value.Drop));
            Check(value.MostSink, nameof(value.MostSink));
            Check(value.Clearance - 0.01, nameof(value.Clearance));
            Check(value.ReturnSeconds, nameof(value.ReturnSeconds));
            Check(value.PassSeconds, nameof(value.PassSeconds));
            Check(value.PassThickness, nameof(value.PassThickness));
            Check(value.SwitchSeconds, nameof(value.SwitchSeconds));
            Check(value.HideDistance, nameof(value.HideDistance));
            _settings = value;
            Distance = _distance;
        }
    }

    /// <summary>Moves it nearer or farther, as a mouse wheel does.</summary>
    /// <param name="steps">How many notches of the wheel: nearer above 0.</param>
    [HotPath]
    public void Zoom(double steps) => Distance = double.IsFinite(steps) ? _distance * Math.Pow(ZoomStep, -steps) : _distance;

    /// <summary>Takes its place behind the eyes for this Frame. Call it after <see cref="EyeCamera.Follow"/>.</summary>
    /// <param name="seconds">The Frame's time.</param>
    [HotPath]
    public void Update(double seconds)
    {
        seconds = double.IsFinite(seconds) ? Math.Max(seconds, 0) : 0;
        var eye = _eyes.Camera.Position;
        var isFirst = _behind < 0;
        var jumped = isFirst || eye.Frame != _eye.Frame || (eye.Offset - _eye.Offset).Length() > LongestStep;
        _eye = eye;
        _behind = isFirst ? (IsBehind ? 1 : 0) : Math.Clamp(_behind + ((IsBehind ? 1 : -1) * (_settings.SwitchSeconds > 0 ? seconds / _settings.SwitchSeconds : 1)), 0, 1);
        var share = Smooth(_behind);
        var ease = jumped ? 1 : 1 - Math.Exp(-seconds / Math.Max(_settings.ReturnSeconds, 1e-6));

        // To the side first, then back from there: in a doorway the side shrinks to what there is.
        var (aside, along) = Math.SinCos(Round * share);
        var ahead = (_eyes.Heading * along) - (double3.Cross(_eyes.Heading, _eyes.Up) * aside);
        var right = double3.Cross(ahead, _eyes.Up);
        var middle = eye with { Offset = eye.Offset - (_eyes.Up * (_settings.Drop * share)) };
        var wantedSide = _settings.Side * share;
        var freeSide = Math.Abs(wantedSide) > 1e-6 ? Math.Max(Free(middle, right * wantedSide, out _) - Slack, 0) : 0;
        _side = Math.Sign(wantedSide) * Math.Min(Math.Abs(_side) + ((Math.Abs(wantedSide) - Math.Abs(_side)) * ease), freeSide);
        var shoulder = middle with { Offset = middle.Offset + (right * _side) };

        var (sin, cos) = Math.SinCos(_eyes.Pitch);
        var looks = (ahead * cos) + (_eyes.Up * sin);
        var back = looks * -1;
        _far += (_distance - _far) * ease;
        back *= _far;
        back += _eyes.Up * Math.Max(-double3.Dot(back, _eyes.Up) - _settings.MostSink, 0);
        var length = back.Length();
        back *= 1 / Math.Max(length, 1e-9);
        _arm = Math.Min(_arm + ((length - _arm) * ease), length);
        var reach = _arm * share;
        var free = reach > 1e-6 ? Free(shoulder, back * reach, out var mayPass) : Nothing(out mayPass);
        if (reach > free)
        {
            // Something is between. Where the camera would stand must be free, and what is between thin.
            _passing += seconds;
            if (!mayPass || jumped || _passing > _settings.PassSeconds || !IsThin(shoulder, back, reach, free))
            {
                (reach, _arm) = (free, Math.Min(_arm, free / share));
            }
        }
        else
        {
            _passing = 0;
        }

        Reach = reach;
        var place = shoulder with { Offset = shoulder.Offset + (back * reach) };
        Copy();
        if (aside != 0)
        {
            Camera.Orientation = CameraAxes.ToOrientation(right, (_eyes.Up * cos) - (ahead * sin), looks * -1);
        }

        Camera.Position = place;
        Hide(seconds);
    }

    // Everything of the eyes' camera.
    private void Copy()
    {
        Camera.Position = _eyes.Camera.Position;
        Camera.Orientation = _eyes.Camera.Orientation;
        Camera.VerticalFieldOfView = _eyes.Camera.VerticalFieldOfView;
        Camera.Near = _eyes.Camera.Near;
    }

    // How far along a way a ball gets, in metres.
    private double Free(in UniversePosition from, double3 way, out bool mayPass)
    {
        if (Cast?.Invoke(from, way, _settings.Clearance) is { } obstacle)
        {
            mayPass = obstacle.MayPass;
            return Math.Max(obstacle.Distance, 0);
        }

        mayPass = false;
        return double.PositiveInfinity;
    }

    private static double Nothing(out bool mayPass)
    {
        mayPass = false;
        return double.PositiveInfinity;
    }

    // Seen back from where the camera would stand: free there, and the far side of what is between not far behind its near side.
    private bool IsThin(in UniversePosition shoulder, double3 back, double arm, double free)
    {
        var behind = shoulder with { Offset = shoulder.Offset + (back * arm) };
        var clear = Free(behind, back * -arm, out var mayPass);
        return mayPass && clear > 0 && arm - clear - free - (2 * _settings.Clearance) <= _settings.PassThickness;
    }

    private void Hide(double seconds)
    {
        _shows = Reach > ShowsAgain * _settings.HideDistance ? _shows + seconds : 0;
        if (Reach < _settings.HideDistance)
        {
            HidesBody = true;
        }
        else if (_shows > ShowSeconds)
        {
            HidesBody = false;
        }
    }

    private static double Smooth(double x) => x * x * (3 - (2 * x));

    private static void Check(double value, string name)
    {
        if (!(value >= 0 && double.IsFinite(value)))
        {
            throw new ArgumentOutOfRangeException(name, value, $"A camera's {name} is out of range: distances and times are finite and not negative, the farthest is not nearer than the nearest, and the clearance is at least 0.01 m.");
        }
    }
}
