using System.Globalization;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Gameplay.Movement;
using CaelithasEngine.Physics;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// One place of a ride, on the map around the start, and how fast the horse goes on the way there, in m/s.
internal readonly record struct RidePlace(double2 At, float Speed)
{
    // Where the horse stands by the tower: a ride that begins there.
    public static RidePlace Tower => new(default, 0);
}

// Where a run sends the saddled horse (--ride): along a list of places, by itself or with the traveller on it, who then steers it there by its paces. And a camera that watches it. Owned by the main thread; a Frame allocates nothing.
internal sealed class HorseRide
{
    // It is at a place once it is this near, in metres: a canter's bend is 7 m wide.
    private const double IsNear = 4;

    private FlatMap? _map;
    private double3 _looksAt;
    private double3 _behind;
    private int _next = 1;

    // Where it is sent. Empty for nowhere: it stands by the tower.
    public RidePlace[] Places { get; set { (field, _next, Goes) = (value, 1, false); } } = [];

    // Whether it goes: until then it stands at its first place.
    public bool Goes { get; set; }

    // Whether it has been everywhere.
    public bool IsOver => _next >= Places.Length;

    // From where one looks at it: how far round from straight behind it, in radians to its left, how far off and how high, in metres; null for the player's own view.
    public (double Round, double Off, double Up)? Watch { get; set; }

    public Camera Camera { get; } = new();

    // Puts the horse at the first place, facing the next one. middle: what the places are around.
    public void Begin(SaddledHorse horse, double3 middle, ISurface ground)
    {
        _map ??= new FlatMap(middle, ground.Radius);
        _behind = default;
        if (Places.Length > 1 && Places[0] != RidePlace.Tower)
        {
            var (from, to) = (_map.DirectionAt(Places[0].At), _map.DirectionAt(Places[1].At));
            horse.PutAt(from * (ground.Radius + ground.Sample(from).Height + 0.05), to - from);
        }
    }

    // Where it is told to go in this Frame, and how fast; no speed for to stand.
    [HotPath]
    public LongBodyInput Word(SaddledHorse horse)
    {
        if (!Goes || IsOver)
        {
            return default;
        }

        var place = horse.Place;
        var goal = _map!.DirectionAt(Places[_next].At) * place.Length();
        var word = new LongBodyInput { Way = goal - place, Speed = Places[_next].Speed };
        _next += double3.Distance(goal, place) < IsNear ? 1 : 0;
        return word;
    }

    // Comes round after the horse softly, and looks at its withers.
    [HotPath]
    public void Look(SaddledHorse horse, FrameId frame, double fieldOfView, double seconds)
    {
        if (Watch is not { } watch)
        {
            return;
        }

        var place = horse.Place;
        var up = place * (1 / place.Length());
        var (sin, cos) = Math.SinCos(watch.Round);
        var back = horse.Heading * -1;
        var wanted = (back * cos) - (double3.Cross(up, back) * sin);
        var breast = 0.7 * horse.Kind.Kind.Height;
        var withers = place + (up * breast);
        var isFirst = _behind == default;
        var part = 1 - Math.Exp(-seconds / 0.7);
        _behind = isFirst ? wanted : _behind + ((wanted - _behind) * part);
        _behind *= 1 / _behind.Length();
        _looksAt = isFirst ? withers : withers + ((_looksAt - withers) * Math.Exp(-seconds / 0.15));
        var eye = _looksAt + (_behind * watch.Off) + (up * (watch.Up - breast));
        var ahead = _looksAt - eye;
        Camera.Position = new UniversePosition(frame, eye);
        Camera.Orientation = Along(ahead * (1 / ahead.Length()), up);
        Camera.VerticalFieldOfView = fieldOfView;
    }

    // A camera looks down its own −Z.
    private static doubleQuat Along(double3 ahead, double3 up)
    {
        var right = double3.Cross(ahead, up);
        right *= 1 / right.Length();
        var over = double3.Cross(right, ahead);
        var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            (float)right.X, (float)right.Y, (float)right.Z, 0,
            (float)over.X, (float)over.Y, (float)over.Z, 0,
            -(float)ahead.X, -(float)ahead.Y, -(float)ahead.Z, 0,
            0, 0, 0, 1));
        return new doubleQuat(turn.X, turn.Y, turn.Z, turn.W);
    }
}

// --ride 80:12,60:30:3.3,45:50:4.5: a horse stands at the first place, a bearing in degrees from north over east and metres from the start, and waits. --ride go: it goes on to the others, each with how fast it goes
// there, in m/s; with the traveller on it as well. --ride over: the same, and waits until it has been everywhere. --ride tower, alone or in place of the first one: from where it stands as one plays. --ride beside: it stands at the player's right, on any world, for --use saddle. Needs --on-foot before it, as the player's Physics Scene is what it goes in.
internal sealed class RideStep : IScriptedStep
{
    private const string Example = "--ride 80:12,60:30:3.3,45:50:4.5";
    private readonly DawnScene _scene;
    private readonly RidePlace[]? _places;
    private readonly bool _waits;
    private readonly bool _isBeside;
    private bool _hasBegun;

    public RideStep(DawnScene scene, string value)
    {
        _scene = scene;
        if (value == "beside")
        {
            _isBeside = true;
            return;
        }

        if (value is "go" or "over" or "tower")
        {
            (_places, _waits) = (value == "tower" ? [RidePlace.Tower] : null, value == "over");
            return;
        }

        var parts = value.Split(',');
        _places = new RidePlace[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (i == 0 && parts[0] == "tower")
            {
                _places[0] = RidePlace.Tower;
                continue;
            }

            Span<double> numbers = [0, 0, 1.5];
            var texts = parts[i].Split(':');
            var isRead = texts.Length is 2 or 3 && parts.Length > 1;
            for (var k = 0; k < texts.Length && isRead; k++)
            {
                isRead = double.TryParse(texts[k], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[k]) && double.IsFinite(numbers[k]);
            }

            if (!isRead || numbers[1] is < 0 or > 300 || numbers[2] is <= 0 or > 10)
            {
                throw new ArgumentException($"--ride needs two places or more, each a bearing in degrees, metres from the start up to 300 and, if wanted, m/s up to 10, such as {Example}, or tower, beside, go or over, not '{value}'.", nameof(value));
            }

            var (sin, cos) = Math.SinCos(numbers[0] * Math.PI / 180);
            _places[i] = new RidePlace(new double2(sin, cos) * numbers[1], (float)numbers[2]);
        }
    }

    public StepStatus Advance()
    {
        if (_scene is { IsActive: false, IsStarting: true })
        {
            return StepStatus.Waiting;
        }

        if (_isBeside)
        {
            return !_scene.IsOnFoot ? StepStatus.Failed("--ride beside needs the player on their feet: --on-foot before it.")
                : _scene.SaddleBeside() switch { { IsReady: true } => StepStatus.Done, { IsMade: true } => StepStatus.Running, _ => StepStatus.Waiting };
        }

        if (!_scene.IsOnFoot || !_scene.IsAtHome)
        {
            return StepStatus.Failed("--ride needs the player on their feet at home: --on-foot before it.");
        }

        if (_places is null)
        {
            if (_scene.Ride is not { } ride)
            {
                return StepStatus.Failed($"--ride go needs a horse first, such as {Example}.");
            }

            ride.Goes = true;
            return _waits && !ride.IsOver ? StepStatus.Running : StepStatus.Done;
        }

        if (_scene.Saddle() is not { } horse)
        {
            return StepStatus.Failed("--ride needs the tower the horse stands by: add --structures.");
        }

        if (!_hasBegun)
        {
            _hasBegun = true;
            (_scene.Ride ??= new HorseRide()).Places = _places;
            _scene.BeginRide();
        }

        // Made by workers, which takes as long as the machine needs; then it only has to come to stand, which takes Frames.
        return horse.IsReady ? StepStatus.Done : horse.IsMade ? StepStatus.Running : StepStatus.Waiting;
    }
}

// --watch 40:6:1.8: looks at the ride's horse from 40 degrees to its left of straight behind it, 6 m off and 1.8 m up, and comes along; --watch off goes back to the player.
internal sealed class WatchStep : IScriptedStep
{
    private readonly DawnScene _scene;
    private readonly (double, double, double)? _watch;

    public WatchStep(DawnScene scene, string value)
    {
        _scene = scene;
        if (value == "off")
        {
            return;
        }

        var texts = value.Split(':');
        if (texts.Length != 3 || !double.TryParse(texts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var degrees) || !double.IsFinite(degrees)
            || !double.TryParse(texts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var off) || off is not (>= 1 and <= 100)
            || !double.TryParse(texts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var up) || up is not (>= 0 and <= 100))
        {
            throw new ArgumentException($"--watch needs degrees round from behind the horse, metres off and metres up, such as --watch 40:6:1.8, or off, not '{value}'.", nameof(value));
        }

        _watch = (degrees * Math.PI / 180, off, up);
    }

    public StepStatus Advance()
    {
        if (_scene.Ride is not { } ride)
        {
            return StepStatus.Failed("--watch needs a horse to look at: --ride before it.");
        }

        ride.Watch = _watch;
        _scene.View!.Cut();
        return StepStatus.Done;
    }
}

// --use saddle: presses the key for using things, and waits until the traveller sits there: saddle, bench, or feet for getting up from either. --walk 52:72: they walk to a place, a bearing in degrees and metres from the start, or --walk horse, to its side.
internal sealed class SeatStep(DawnScene scene, string value) : IScriptedStep
{
    private readonly string _where = value is "saddle" or "bench" or "feet" ? value : throw new ArgumentException($"--use needs saddle, bench or feet, where the traveller is to be afterwards, not '{value}'.", nameof(value));
    private bool _asked;

    public StepStatus Advance()
    {
        if (!scene.IsOnFoot)
        {
            return StepStatus.Failed("--use needs the player on their feet: --on-foot before it.");
        }

        if (!_asked)
        {
            _asked = true;
            scene.Use();
            return StepStatus.Running;
        }

        return scene.SitsOn == _where ? StepStatus.Done : StepStatus.Running;
    }
}

internal sealed class WalkStep : IScriptedStep
{
    private readonly DawnScene _scene;
    private readonly double2? _to;
    private bool _asked;

    public WalkStep(DawnScene scene, string value)
    {
        if (value == "horse")
        {
            _scene = scene;
            return;
        }

        var parts = value.Split(':');
        if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var bearing) || !double.IsFinite(bearing)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var metres) || metres is not (>= 0 and <= 300))
        {
            throw new ArgumentException($"--walk needs a bearing in degrees and metres from the start up to 300, such as --walk 52:72, or horse, not '{value}'.", nameof(value));
        }

        var (sin, cos) = Math.SinCos(bearing * Math.PI / 180);
        (_scene, _to) = (scene, new double2(sin, cos) * metres);
    }

    public StepStatus Advance()
    {
        if (!_scene.IsOnFoot)
        {
            return StepStatus.Failed("--walk needs the player on their feet: --on-foot before it.");
        }

        if (!_asked)
        {
            (_asked, _scene.WalksTo) = (true, _to ?? _scene.BesideHorse);
        }

        return _scene.WalksTo is null ? StepStatus.Done : StepStatus.Running;
    }
}
