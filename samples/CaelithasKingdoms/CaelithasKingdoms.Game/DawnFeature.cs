using System.Globalization;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.UI.Bodies;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// The morning's Frame System and its Scripted Run steps. Used before UseRendering(), so the morning moves the camera,
// the light and Universe Time before the renderer draws the Frame.
internal sealed partial class DawnFeature(RunSettings run, BodyOption? body, bool hasStructures = false, bool hasGuard = false) : Feature
{
    private const long Minute = 60_000_000;

    // What the --measure-… steps read so far set for the next --measure.
    private MeasurePlan _plan = new();
    private MeasuredSettings? _measured;

    public DawnScene? Scene { get; private set; }

    public override string UseCall => "Use(new DawnFeature(run))";

    public override ProcessRoles Roles => ProcessRoles.Client;

    protected override void Start(GameContext game)
    {
        run.Apply(game.Settings);
        Scene = new DawnScene(game, run, body, hasStructures, hasGuard);
        game.Client.Add(Scene);
        game.Services.Add(Scene);
        _measured = new MeasuredSettings();
        game.Services.Add(_measured);
        var scene = Scene;
        var logger = game.Logging.CreateLogger("CaelithasKingdoms.Dawn");
        if (run.IsSet)
        {
            LogRunSettings(logger, run);
        }

        game.ScriptedRun.AddStep("--settle", () => new SettleStep(game, scene, logger));
        game.ScriptedRun.AddStep("--until", value => new UntilStep(scene, value), example: "moonrise+40m");
        game.ScriptedRun.AddStep("--face", value => new FaceStep(scene, value), example: "255");
        game.ScriptedRun.AddStep("--advance", value => new AdvanceStep(scene, value), example: "150");
        game.ScriptedRun.AddStep("--stop", value => new StopStep(scene, CameraStop.Parse(value, isOnBody: body is not null)), example: "edge");
        game.ScriptedRun.AddStep("--descend", value => new DescendStep(scene, DescendSeconds(value.Split(',', 2)[0]), value.Contains(',', StringComparison.Ordinal) ? CameraStop.ParseLanding(value.Split(',', 2)[1]) : null), example: "20");
        game.ScriptedRun.AddStep("--world", value => HashedWorldStep.Reads(value) ? new HashedWorldStep(scene, value, logger) : Planets.Named(value) is { } planet ? new PlanetStep(scene, planet) : new WorldStep(scene, WorldChoice.Parse(value)), example: "5:frozen");
        game.ScriptedRun.AddStep("--light", value => new LightStep(scene, value), example: "torch");
        game.ScriptedRun.AddStep("--firewood", value => new FirewoodStep(scene, value), example: "3");
        game.ScriptedRun.AddStep("--banner", value => new BannerStep(scene, value), example: "0");
        game.ScriptedRun.AddStep("--cloak", value => new CloakStep(scene, value), example: "off");
        game.ScriptedRun.AddStep("--effect", value => new EffectStep(scene, value), example: "sparks:2");
        game.ScriptedRun.AddStep("--time", value => new TimeStep(scene, value), example: "hold");
        game.ScriptedRun.AddStep("--go", () => new GoStep(scene));
        game.ScriptedRun.AddStep("--tour", value => new TourStep(scene, Tour.Parse(value)), example: "3:go,7:down:15,26:home");
        game.ScriptedRun.AddStep("--home", () => new HomeStep(scene));
        game.ScriptedRun.AddStep("--on-foot", () => new OnFootStep(scene));
        game.ScriptedRun.AddStep("--behind", value => new BehindStep(scene, value), example: "3.5");
        game.ScriptedRun.AddStep("--ride", value => new RideStep(scene, value), example: "80:12,60:30:3.3,45:50:4.5");
        game.ScriptedRun.AddStep("--use", value => new SeatStep(scene, value), example: "saddle");
        game.ScriptedRun.AddStep("--walk", value => new WalkStep(scene, value), example: "52:72");
        game.ScriptedRun.AddStep("--watch", value => new WatchStep(scene, value), example: "40:6:1.8");
        game.ScriptedRun.AddStep("--ground", value => new GroundStep(scene, value), example: "hold");
        game.ScriptedRun.AddStep("--wind", value => new WindStep(scene, WindSpeed(value)), example: "7");
        game.ScriptedRun.AddStep("--turn", value => new TurnStep(scene, TurnDegrees(value)), example: "6");
        game.ScriptedRun.AddStep("--measure", value => Measure(game, scene, value), example: "60:out/forest-walk.json", clock: StepClock.Timed);
        game.ScriptedRun.AddStep("--measure-segment", value => Plan(AddSegment, MeasureSegment.Parse(value)), example: "medium:Quality=Medium");
        game.ScriptedRun.AddStep("--measure-repeat", value => Plan(repeat => _plan.Repeat = repeat, Rounds(value)), example: "2");
        game.ScriptedRun.AddStep("--measure-warm-up", value => Plan(warmUp => _plan.WarmUp = warmUp, WarmUp(value)), example: "10");
        game.ScriptedRun.AddStep("--measure-settle", value => Plan(settle => _plan.SettleSeconds = settle, SettleSeconds(value)), example: "2");
        game.ScriptedRun.AddStep("--measure-frames", PlanFrames);
    }

    // --measure, segmented when --measure-segment, -repeat, -warm-up or -settle came before it (SegmentedMeasure), which
    // then start a new plan for a later --measure.
    private OnceStarted Measure(GameContext game, DawnScene scene, string value)
    {
        _ = ScriptedRun.OutputPath("--measure", MeasureLength.ParseWithPath(value).Path);
        var plan = _plan;
        _plan = new MeasurePlan();
        if (!plan.IsSet)
        {
            plan.Taken = true;
            return new OnceStarted(scene, new MeasureStep(game, scene, value) { WritesFrames = plan.WritesFrames });
        }

        var measure = new SegmentedMeasure(game, scene, value, plan);
        _measured!.Add(measure);
        return new OnceStarted(scene, measure);
    }

    // A step that sets the next --measure's plan while the command line is read. When run it does nothing, or fails the
    // run if no --measure came after it to take the plan.
    private PlannedStep Plan<T>(Action<T> set, T value)
    {
        set(value);
        return new PlannedStep(_plan.Set());
    }

    private PlannedStep PlanFrames()
    {
        _plan.WritesFrames = true;
        return new PlannedStep(_plan);
    }

    private void AddSegment(MeasureSegment segment)
    {
        foreach (var other in _plan.Segments)
        {
            if (other.Name == segment.Name)
            {
                throw new ArgumentException($"--measure-segment {segment.Name} is named twice; each segment's name names its files.", nameof(segment));
            }
        }

        _plan.Segments.Add(segment);
    }

    private static MeasureLength WarmUp(string value)
    {
        var warmUp = MeasureLength.Parse("--measure-warm-up", value);
        return warmUp.Seconds > 0 || warmUp.Frames > 0
            ? warmUp
            : throw new ArgumentException("--measure-warm-up needs a length above zero, such as --measure-warm-up 10.", nameof(value));
    }

    private static int Rounds(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var rounds) && rounds is > 0 and <= 100
            ? rounds
            : throw new ArgumentException($"--measure-repeat needs how many times each segment runs, 1 to 100, such as --measure-repeat 2, not '{value}'.", nameof(value));

    private static double SettleSeconds(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and <= 600
            ? seconds
            : throw new ArgumentException($"--measure-settle needs the least seconds a segment settles before it measures, 0 to 600, such as --measure-settle 2, not '{value}'.", nameof(value));

    // An exposure that never held still, as dappled light under a windy canopy can make it: the step goes on without it.
    [LoggerMessage(1, LogLevel.Warning, "{Step} went on without the exposure holding still: it still moved after {Seconds:F0} s, at EV {Ev:F3}")]
    internal static partial void LogExposureMoving(ILogger logger, string step, double seconds, double ev);

    // What a still was exposed at: two stills are compared by it.
    [LoggerMessage(12, LogLevel.Information, "--settle holds the exposure at EV {Ev:F2}")]
    private static partial void LogExposureHeld(ILogger logger, double ev);

    [LoggerMessage(2, LogLevel.Warning, "The player's rendering settings could not be put back after a measuring segment: {Reason}")]
    internal static partial void LogSettingsNotRestored(ILogger logger, string reason);

    [LoggerMessage(4, LogLevel.Information, "This run draws with --settings {Settings} and saves no settings")]
    private static partial void LogRunSettings(ILogger logger, RunSettings settings);

    [LoggerMessage(5, LogLevel.Information, "No Graphics Quality chosen: drawing at {Quality} on {Gpu} ({Kind}, {Memory} MiB)")]
    internal static partial void LogAutomaticQuality(ILogger logger, GraphicsQuality quality, string gpu, DeviceKind kind, ulong memory);

    // What a step that needs the morning returns without it: it waits while Play still makes the body of a --body run.
    private static StepStatus? NotPlaying(DawnScene scene, string flag) => scene switch
    {
        { IsActive: true } => null,
        { IsStarting: true } => StepStatus.Waiting,
        _ => StepStatus.Failed($"{flag} needs the morning: Play first, as in --press Key/Enter."),
    };

    // A measurement begins once a --body run's body is made, as the other steps do.
    private sealed class OnceStarted(DawnScene scene, IScriptedStep step) : IScriptedStep
    {
        public StepStatus Advance() => scene is { IsActive: false, IsStarting: true } ? StepStatus.Waiting : step.Advance();
    }

    private sealed class PlannedStep(MeasurePlan plan) : IScriptedStep
    {
        public StepStatus Advance() => plan.Taken
            ? StepStatus.Done
            : StepStatus.Failed("--measure-segment, -repeat, -warm-up, -settle and -frames set the next --measure: put a --measure after them.");
    }

    // --settle: holds Universe Time while the terrain streams and the ground textures, the model, the stars and the
    // forest (its Assets, Impostors and every Node in reach) arrive, then while the exposure closes on what it meters
    // (ExposureSettle: still by the game's clock, at any Frame rate, or given up after 30 s with a log line), then for
    // the Frames of a still, and lets it run again. While streaming or the stars hold it, it is Waiting: how many Frames
    // that takes depends on the machine (about 13 s of Generation at a 165 Hz panel's Frame rate on an RTX 3070 laptop),
    // so a test's fixed-step clock stands still and only the Frames after it spend the run's --timeout.
    //
    // Those last Frames make a still after it the same in every launch (#244, docs/design/sample-measuring.md, "The same
    // still twice"): the exposure closes in and is held, and the camera cuts, so TAA and the clouds start again and the
    // still lands on the same step of their cycles, however many Frames came before.
    private sealed class SettleStep(GameContext game, DawnScene scene, ILogger logger) : IScriptedStep
    {
        // The exposure closes on what it meters ever more slowly, so two launches that both call it still are up to a
        // thousandth of an EV apart. After these Frames they are a hundredth of that apart, and it is held on a hundredth
        // of an EV, at most a third of a percent of brightness away.
        private const int ClosingFrames = 96;

        // Whole cycles of TAA's jitter at 67% (24 phases), 50% (32) and 100% (8), and more than the 144 Frames the clouds
        // average over.
        private const int HeldFrames = 192;

        private int _quiet;
        private long _last;
        private ExposureSettle _exposure;
        private int _still = -1;
        private Exposure _held;

        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--settle") is { } status)
            {
                return status;
            }

            scene.IsHeld = true;
            if (_still >= 0)
            {
                return Still();
            }

            _quiet = scene.IsStreamedIn && scene.IsLit ? _quiet + 1 : 0;
            var now = game.Time.GetTimestamp();
            if (_quiet < 3 || !scene.HasStars || !scene.IsWeatherMade)
            {
                _exposure.Reset();
                _last = now;
                return scene.IsGroundFading ? StepStatus.Running : StepStatus.Waiting;
            }

            var stillness = _exposure.Step(game.Rendering.Exposure.Ev100, game.Time.GetElapsedTime(_last, now).TotalSeconds);
            _last = now;
            if (stillness == Stillness.Moving)
            {
                return StepStatus.Running;
            }

            if (stillness == Stillness.GaveUp)
            {
                LogExposureMoving(logger, "--settle", _exposure.Waited, game.Rendering.Exposure.Ev100);
            }

            _still = 0;
            return StepStatus.Running;
        }

        private StepStatus Still()
        {
            _still++;
            if (_still < ClosingFrames)
            {
                return StepStatus.Running;
            }

            if (_still == ClosingFrames)
            {
                _held = new Exposure(Math.Round(game.Rendering.Exposure.Ev100, 2));
                LogExposureHeld(logger, _held.Ev100);
                scene.View!.Cut();
            }

            // The meter moves it on after every Frame.
            game.Rendering.Exposure = _held;
            if (_still < ClosingFrames + HeldFrames)
            {
                return StepStatus.Running;
            }

            scene.IsHeld = false;
            return StepStatus.Done;
        }
    }

    // --face 255: turns the player to face that azimuth, in degrees clockwise from north; 255 faces the forest's hill.
    // --face 255:-12 looks 12 degrees down as well.
    private sealed class FaceStep : IScriptedStep
    {
        private readonly DawnScene _scene;
        private readonly double _azimuth;
        private readonly double? _pitch;

        public FaceStep(DawnScene scene, string value)
        {
            _scene = scene;
            var colon = value.IndexOf(':', StringComparison.Ordinal);
            if (!double.TryParse(colon < 0 ? value : value[..colon], NumberStyles.Float, CultureInfo.InvariantCulture, out _azimuth) || !double.IsFinite(_azimuth))
            {
                throw new ArgumentException($"--face needs an azimuth in degrees, such as --face 255, not '{value}'.", nameof(value));
            }

            if (colon >= 0)
            {
                _pitch = double.TryParse(value[(colon + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var pitch) && Math.Abs(pitch) <= 90
                    ? pitch
                    : throw new ArgumentException($"--face takes degrees above the horizon after the colon, -90 to 90, such as --face 255:-12, not '{value}'.", nameof(value));
            }
        }

        public StepStatus Advance()
        {
            if (NotPlaying(_scene, "--face") is { } status)
            {
                return status;
            }

            _scene.Face(_azimuth, _pitch);
            return StepStatus.Done;
        }
    }

    // --light torch, --light fire:4 (metres ahead), --light nudge:0.05 (the fire that many metres to the right, as a flicker
    // moves it: under 5 cm it keeps its shadow maps) or --light off.
    private sealed class LightStep(DawnScene scene, string value) : IScriptedStep
    {
        private readonly double? _nudge = value.StartsWith("nudge:", StringComparison.Ordinal)
            && double.TryParse(value.AsSpan(6), NumberStyles.Float, CultureInfo.InvariantCulture, out var metres) && Math.Abs(metres) <= 1 ? metres : null;

        // --light embers:0.7: the campfire's flame goes and leaves its coals this hot, 0 for cold.
        private readonly double? _embers = !value.StartsWith("embers:", StringComparison.Ordinal) ? null
            : double.TryParse(value.AsSpan(7), NumberStyles.Float, CultureInfo.InvariantCulture, out var heat) && heat is >= 0 and <= 1 ? heat
            : throw new ArgumentException($"--light embers needs how hot from 0 to 1, such as --light embers:0.7, not '{value}'.", nameof(value));

        private readonly double _ahead = value is "torch" or "off" or "fire:tower" || value.StartsWith("nudge:", StringComparison.Ordinal) || value.StartsWith("embers:", StringComparison.Ordinal) ? 0
            : value.StartsWith("fire:", StringComparison.Ordinal) && double.TryParse(value.AsSpan(5), NumberStyles.Float, CultureInfo.InvariantCulture, out var ahead) && ahead is > 0 and <= 200 ? ahead
            : throw new ArgumentException($"--light needs torch, off, fire:tower, fire and the metres ahead, such as --light fire:4, or embers and how hot, such as --light embers:0.7, not '{value}'.", nameof(value));

        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--light") is { } status)
            {
                return status;
            }

            if (_nudge is { } metres)
            {
                scene.NudgeCampfire(metres);
            }
            else if (_embers is { } hot)
            {
                return scene.LeaveEmbers(hot) ? StepStatus.Done : throw new InvalidOperationException("--light embers needs a campfire first, such as --light fire:3.");
            }
            else if (value == "off")
            {
                scene.LightTorch(false);
                scene.LightCampfire(0);
            }
            else if (_ahead > 0)
            {
                scene.LightCampfire(_ahead);
            }
            else if (value == "fire:tower")
            {
                return scene.LightTowerFire() ? StepStatus.Done : throw new InvalidOperationException("--light fire:tower needs the tower: add --structures.");
            }
            else
            {
                scene.LightTorch(true);
            }

            return StepStatus.Done;
        }
    }

    // --firewood 3: a stack of firewood that many metres ahead.
    private sealed class FirewoodStep(DawnScene scene, string value) : IScriptedStep
    {
        private readonly double _ahead = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ahead) && ahead is > 0 and <= 200
            ? ahead : throw new ArgumentException($"--firewood needs the metres ahead, such as --firewood 3, not '{value}'.", nameof(value));

        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--firewood") is { } status)
            {
                return status;
            }

            scene.LayFirewood(_ahead);
            return StepStatus.Done;
        }
    }

    // --banner 0, 1 or 2: the tower's banner in that pattern; --banner off takes it down.
    private sealed class BannerStep(DawnScene scene, string value) : IScriptedStep
    {
        private readonly int? _pattern = value == "off" ? null : value is "0" or "1" or "2" ? value[0] - '0'
            : throw new ArgumentException($"--banner needs a pattern from 0 to 2, or off, not '{value}'.", nameof(value));

        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--banner") is { } status)
            {
                return status;
            }

            scene.HangBanner(_pattern);
            return StepStatus.Done;
        }
    }

    // --cloak off: the traveller seen from behind goes without their cloak, which then takes no step and isn't drawn; --cloak on puts it back.
    private sealed class CloakStep(DawnScene scene, string value) : IScriptedStep
    {
        private readonly bool _isWorn = value is "on" or "off" ? value == "on" : throw new ArgumentException($"--cloak needs on or off, not '{value}'.", nameof(value));

        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--cloak") is { } status)
            {
                return status;
            }

            scene.WearsCloak = _isWorn;
            return StepStatus.Done;
        }
    }

    // --effect dust:2 or sparks:2 (metres ahead), twice a second from then on, --effect smoke:3 or candle:1, which go on, or --effect off.
    private sealed class EffectStep(DawnScene scene, string value) : IScriptedStep
    {
        private readonly (ShownEffect Which, double Ahead) _shown = Parse(value);

        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--effect") is { } status)
            {
                return status;
            }

            (scene.Effects.Shown, scene.Effects.Ahead) = _shown;
            return StepStatus.Done;
        }

        private static (ShownEffect, double) Parse(string value)
        {
            if (value == "off")
            {
                return default;
            }

            var colon = value.IndexOf(':', StringComparison.Ordinal);
            var which = value[..Math.Max(colon, 0)] switch { "dust" => ShownEffect.Dust, "sparks" => ShownEffect.Sparks, "smoke" => ShownEffect.Smoke, "candle" => ShownEffect.Candle, "torch" => ShownEffect.Torch, _ => ShownEffect.None };
            return which != ShownEffect.None && double.TryParse(value.AsSpan(colon + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var ahead) && ahead is > 0 and <= 200
                ? (which, ahead)
                : throw new ArgumentException($"--effect needs dust, sparks, smoke, candle or torch and the metres ahead, such as --effect sparks:2, or off, not '{value}'.", nameof(value));
        }
    }

    // --advance 150: moves the player that many metres ahead on the ground in one Frame, where a run would take too
    // many Frames, such as on a software renderer. --advance 150:12 lifts the eye 12 m higher there, until the next stop.
    private sealed class AdvanceStep : IScriptedStep
    {
        private readonly DawnScene _scene;
        private readonly double _metres;
        private readonly double _up;

        public AdvanceStep(DawnScene scene, string value)
        {
            _scene = scene;
            var colon = value.IndexOf(':');
            if (!TryParse(colon < 0 ? value : value[..colon], out _metres) || (colon >= 0 && !TryParse(value[(colon + 1)..], out _up)))
            {
                throw new ArgumentException($"--advance needs a distance in metres and may take a height to rise, such as --advance 150 or --advance 150:12, not '{value}'.", nameof(value));
            }
        }

        public StepStatus Advance()
        {
            if (NotPlaying(_scene, "--advance") is { } status)
            {
                return status;
            }

            _scene.Move(_metres, _up);
            return StepStatus.Done;
        }

        private static bool TryParse(string text, out double metres) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out metres) && double.IsFinite(metres);
    }

    // --wind 7: the morning's wind speed in m/s for the rest of the run, 0 for still air (DawnScene.WindSpeed). Before
    // Play it is kept and applies when the morning starts, so --wind 0 --press Key/Enter --stop edge runs in still air.
    internal static double WindSpeed(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) && speed is >= 0 and <= 100
            ? speed
            : throw new ArgumentException($"--wind needs a speed in m/s from 0 (still air) to 100 (nothing sways further past 30), such as --wind 7, not '{value}'.", nameof(value));

    // --turn 6: the Ground Camera turns right at that many degrees a second from now on, left below 0, as a slow pan for
    // a clip; 0 stops it.
    internal static double TurnDegrees(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var degrees) && degrees is >= -360 and <= 360
            ? degrees
            : throw new ArgumentException($"--turn needs degrees a second from -360 to 360, right above 0, such as --turn 6, not '{value}'.", nameof(value));

    // --on-foot: gives the player a body, which a Scripted Run has none of by itself, and waits until it stands.
    private sealed class OnFootStep(DawnScene scene) : IScriptedStep
    {
        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--on-foot") is { } status)
            {
                return status;
            }

            scene.HasBody = true;
            return scene.IsOnFoot ? StepStatus.Done : StepStatus.Waiting;
        }
    }

    // --behind 3.5: looks from that many metres behind the player, whom it gives a body, and waits until their figure is made; --behind off
    // goes back to their eyes, and 3.5:60 stands 60 degrees round to their right, which shows how they move. The camera is there half a second later: it doesn't wait for that, as a run's clock may stand still meanwhile.
    private sealed class BehindStep : IScriptedStep
    {
        private readonly DawnScene _scene;
        private readonly double? _metres;
        private readonly double? _round;

        public BehindStep(DawnScene scene, string value)
        {
            _scene = scene;
            var (parts, degrees) = (value.Split(':'), 0.0);
            _metres = value == "off" ? null
                : double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var metres) && metres is >= 1.5 and <= 6
                    && (parts.Length == 1 || (parts.Length == 2 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out degrees) && degrees is >= -90 and <= 90)) ? metres
                : throw new ArgumentException($"--behind needs metres from 1.5 to 6, such as --behind 3.5, and if wanted how many degrees round to the right of straight behind, such as 3.5:12, or off, not '{value}'.", nameof(value));
            _round = parts.Length == 2 ? degrees : null;
        }

        public StepStatus Advance()
        {
            if (NotPlaying(_scene, "--behind") is { } status)
            {
                return status;
            }

            (_scene.RunBehind, _scene.RunRound, _scene.HasBody) = (_metres, _round, true);
            return _metres is null || _scene.IsFigureMade ? StepStatus.Done : StepStatus.Waiting;
        }
    }

    private sealed class TurnStep(DawnScene scene, double degrees) : IScriptedStep
    {
        public StepStatus Advance()
        {
            scene.TurnDegrees = degrees;
            return StepStatus.Done;
        }
    }

    private sealed class WindStep(DawnScene scene, double speed) : IScriptedStep
    {
        public StepStatus Advance()
        {
            scene.WindSpeed = speed;
            return StepStatus.Done;
        }
    }

    // --stop edge: puts the player at a camera stop at once, the stop's place and Universe Time (CameraStop), without
    // the warp and walk that reach it in play; --stop edge:360 is there six hours after sunrise. A --settle after it waits for what streams in there.
    private sealed class StopStep(DawnScene scene, CameraStop stop) : IScriptedStep
    {
        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--stop") is { } status)
            {
                return status;
            }

            scene.GoTo(stop);
            return StepStatus.Done;
        }
    }

    // --time hold: Universe Time stands still from here on, before Play for all of a run; --time go lets it run.
    private sealed class TimeStep(DawnScene scene, string value) : IScriptedStep
    {
        private readonly bool _isHeld = value == "hold";
        private readonly long _seconds = value is "hold" or "go" ? 0
            : long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is > 0 and <= 1_000_000_000 ? seconds
            : throw new ArgumentException($"--time needs hold, go or by how many seconds Universe Time jumps ahead, such as 6000, not '{value}'.", nameof(value));

        public StepStatus Advance()
        {
            if (_seconds > 0)
            {
                scene.JumpAhead(_seconds);
            }
            else
            {
                scene.IsTimeHeld = _isHeld;
            }

            return StepStatus.Done;
        }
    }

    // --world 5:frozen: asks for another world, which is made while the run goes on.
    private sealed class WorldStep(DawnScene scene, WorldChoice choice) : IScriptedStep
    {
        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--world") is { } status)
            {
                return status;
            }

            scene.Ask(choice);
            return StepStatus.Done;
        }
    }

    // --world grey-moon: a planet of the menu, as if the player had picked it.
    private sealed class PlanetStep(DawnScene scene, BodyChoice planet) : IScriptedStep
    {
        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--world") is { } status)
            {
                return status;
            }

            scene.Ask(planet);
            return StepStatus.Done;
        }
    }

    // --world hash:3: the third of the six worlds the build's commit picks (HashedWorlds). The log says which that is.
    private sealed class HashedWorldStep : IScriptedStep
    {
        private const string Prefix = "hash:";
        private readonly DawnScene _scene;
        private readonly BodyChoice _world;

        public HashedWorldStep(DawnScene scene, string value, ILogger logger)
        {
            if (!int.TryParse(value.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 1 or > HashedWorlds.Count)
            {
                throw new ArgumentException($"--world hash: takes 1 to {HashedWorlds.Count}, such as --world hash:1, not '{value}'. The commit picks the worlds.", nameof(value));
            }

            (_scene, _world) = (scene, HashedWorlds.OfThisBuild(number));
            LogHashed(logger, HashedWorlds.Commit(), _world.Name, _world.Recipe.Seed, _world.Recipe.Radius / 1000);
        }

        public static bool Reads(string value) => value.StartsWith(Prefix, StringComparison.Ordinal);

        public StepStatus Advance()
        {
            if (NotPlaying(_scene, "--world") is { } status)
            {
                return status;
            }

            _scene.Ask(_world);
            return StepStatus.Done;
        }
    }

    // --go: to the world asked for last, a cut to its orbit, and done once the player is there. --stop land, orbit and globe
    // and --descend work there.
    private sealed class GoStep(DawnScene scene) : IScriptedStep
    {
        private bool _asked;

        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--go") is { } status)
            {
                return status;
            }

            // Not while a tour is on the way: one of the two would be forgotten.
            if (!_asked && !scene.IsGoing)
            {
                _asked = true;
                scene.Go();
            }

            return scene.IsWaitingForWorld ? StepStatus.Waiting : scene.IsGoing ? StepStatus.Running : StepStatus.Done;
        }
    }

    // --tour 3:go,7:down:15,26:home: does these at their times and goes on to the next step, so a --record or --measure after it
    // takes them in.
    private sealed class TourStep(DawnScene scene, Tour tour) : IScriptedStep
    {
        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--tour") is { } status)
            {
                return status;
            }

            scene.Start(tour);
            return StepStatus.Done;
        }
    }

    // --home: back to where the player stood, at once.
    private sealed class HomeStep(DawnScene scene) : IScriptedStep
    {
        private bool _asked;

        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--home") is { } status)
            {
                return status;
            }

            if (!_asked && !scene.IsGoing)
            {
                _asked = true;
                scene.GoHome();
            }

            return scene.IsWaitingForWorld ? StepStatus.Waiting : scene.IsGoing ? StepStatus.Running : StepStatus.Done;
        }
    }

    [LoggerMessage(7, LogLevel.Information, "Asked for world {World}: {State}")]
    internal static partial void LogAsked(ILogger logger, string world, CaelithasEngine.Procedural.Bodies.BodyBakeState state);

    [LoggerMessage(8, LogLevel.Information, "Arrived over world {World}")]
    internal static partial void LogArrived(ILogger logger, string world);

    [LoggerMessage(12, LogLevel.Information, "Found where to land on world {World} after {Seconds:F2} s, with {Tried} places tried on exact ground: {Place}. Shows what it promises: {IsAsWished}. {Sight}")]
    internal static partial void LogLanding(ILogger logger, string world, double seconds, int tried, string place, bool isAsWished, CaelithasEngine.Procedural.Lookouts.LookoutSight sight);

    [LoggerMessage(9, LogLevel.Information, "The way to {Place}: its slowest Frame took {Slowest:F0} ms, all of it was there after {Seconds:F1} s, GPU memory went from {Before} to {After} MiB of the {Budget} it may use")]
    internal static partial void LogTrip(ILogger logger, string place, double slowest, double seconds, ulong before, ulong after, ulong budget);

    [LoggerMessage(11, LogLevel.Information, "Commit {Commit} picks {World}: Seed {Seed}, radius {Radius:F0} km")]
    internal static partial void LogHashed(ILogger logger, string commit, string world, CaelithasEngine.Core.Generation.Seed seed, double radius);

    [LoggerMessage(10, LogLevel.Error, "{Failure}")]
    internal static partial void LogFailed(ILogger logger, string failure);

    // --descend 20: starts the way down from the orbit stop to the coast stop, that many seconds long, and goes on to the
    // next step, so a --record or --measure after it takes it in (DawnScene.Descend). --descend 20,at:33.5,-128,0,500,-30 goes
    // down to that place instead, as --stop takes it.
    internal static double DescendSeconds(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 1 and <= 600
            ? seconds
            : throw new ArgumentException($"--descend needs how many seconds the way down takes, 1 to 600, such as --descend 20, not '{value}'.", nameof(value));

    [LoggerMessage(3, LogLevel.Information, "Descended in {Seconds:F1} s and {Frames} Frames: the longest took {Longest:F1} ms, and {Waiting} had Surface Chunks still to come")]
    internal static partial void LogDescent(ILogger logger, double seconds, int frames, double longest, int waiting);

    // --ground hold: asks for no exact ground of a --body run from here on, so that a stop settles on coarse ground; before
    // Play for all of a run. --ground go: asks again, so that a --record after it shows the ground change.
    // --ground swing:2: before Play, the home's ground rises and sinks for as long as it lasts, each step fading that many
    // seconds, 0 for at once (SwingingGround).
    private sealed class GroundStep : IScriptedStep
    {
        private readonly DawnScene _scene;
        private readonly bool _isHeld;
        private readonly double? _swing;

        public GroundStep(DawnScene scene, string value)
        {
            const string Swing = "swing:";
            _scene = scene;
            _isHeld = value == "hold";
            _swing = value.StartsWith(Swing, StringComparison.Ordinal) && double.TryParse(value[Swing.Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and <= 60
                ? seconds
                : null;
            if (!_isHeld && _swing is null && value != "go")
            {
                throw new ArgumentException($"--ground needs hold, go or swing with the seconds of a step, 0 to 60, such as --ground swing:2, not '{value}'.", nameof(value));
            }
        }

        public StepStatus Advance()
        {
            if (_swing is not null == _scene.IsOnBody)
            {
                return StepStatus.Failed("--ground hold and go need --body, whose ground they hold back; swing moves the home's and needs none.");
            }

            if (_swing is not null)
            {
                _scene.SwingSeconds = _swing;
                return _scene.IsActive ? StepStatus.Failed("--ground swing comes before Play, as the terrain is made for it.") : StepStatus.Done;
            }

            _scene.IsGroundHeld = _isHeld;
            return StepStatus.Done;
        }
    }

    [LoggerMessage(6, LogLevel.Information, "The ground changed with the eye {Height:F1} km up, by up to {Metres:F0} m: places in view move by {Middle:F2} pixels in the middle, 95% under {Most95:F1}, all under {Most:F1}")]
    internal static partial void LogGroundChanged(ILogger logger, double height, double metres, double middle, double most95, double most);

    private sealed class DescendStep(DawnScene scene, double seconds, CameraStop? place) : IScriptedStep
    {
        public StepStatus Advance()
        {
            if (NotPlaying(scene, "--descend") is { } status)
            {
                return status;
            }

            scene.Descend(seconds, place);
            return StepStatus.Done;
        }
    }

    // --until moonrise+40m: runs until Universe Time reaches that many minutes after (or before, with -) the moonrise or
    // sunrise of the morning.
    private sealed class UntilStep : IScriptedStep
    {
        private readonly DawnScene _scene;
        private readonly bool _sunrise;
        private readonly long _offset;

        public UntilStep(DawnScene scene, string value)
        {
            _scene = scene;
            var sign = value.IndexOfAny(['+', '-']);
            var name = sign < 0 ? value : value[..sign];
            var minutes = 0L;
            if (name is not ("moonrise" or "sunrise")
                || (sign >= 0 && !(value.EndsWith('m') && long.TryParse(value[sign..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out minutes))))
            {
                throw new ArgumentException($"--until needs moonrise or sunrise and minutes, such as --until moonrise+40m or --until sunrise-5m, not '{value}'.", nameof(value));
            }

            _sunrise = name == "sunrise";
            _offset = minutes * Minute;
        }

        public StepStatus Advance()
        {
            if (NotPlaying(_scene, "--until") is { } status)
            {
                return status;
            }

            if (_scene.IsOnBody)
            {
                return StepStatus.Failed("--until counts from the moonrise and sunrise of the home's start: run it without --body.");
            }

            var world = _scene.World!;
            var target = (_sunrise ? world.Plan.Sunrise : world.Plan.Moonrise).Microseconds + _offset;
            return _scene.Now.Microseconds >= target ? StepStatus.Done
                : _scene.IsTimeHeld ? StepStatus.Failed("--until never comes while --time hold stops Universe Time.")
                : StepStatus.Running;
        }
    }
}
