using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Rendering;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// --measure with segments: one launch measures several settings back to back (docs/design/sample-measuring.md).
//
//   --measure-segment high:Quality=High --measure-segment medium:Quality=Medium --measure-repeat 2
//   --measure-warm-up 10 --measure 20:out/quality.json
//
// The game is reached and warmed up once. The first Frame marks the walk (DawnScene.MarkWalk): where the player stands,
// faces and is going, and Universe Time. Each run then switches the settings, returns to the mark with the walk and
// Universe Time held, and settles there unmeasured: until streaming is quiet and the exposure still or given up on, as
// --settle waits (ExposureSettle), and at least --measure-settle seconds (1 by default) and 30 Frames, so TAA's history
// (cut by the return) converges and new pipelines are made. Only then does the walk go on, measured by a MeasureStep for the segment's length, so every
// segment walks the same path from the same place under the same sun. A warm-up run of the first segment walks first and
// writes nothing. Runs go round the segments --measure-repeat times: A, B, A, B. Each writes the usual --measure JSON
// beside the path, as quality.high.1.json, with its segment; the path gets an index of every run and the launch's wall
// time. The settings return to the player's at the end, or before KingdomsGame.Run saves them when the run ended
// first (MeasuredSettings), so the settings file keeps the player's.
//
// Stone walkers (--walkers) don't return to the mark: they stand while a run settles and go on from there, so each run has
// them, and the trees whose shadows they redraw, elsewhere in view. Runs with walkers therefore differ by more than the
// GPU's noise: compare several rounds. Walkers=false only takes their stones out of the picture; the Authority still
// moves them, so its Ticks are in both.
//
// Switching allocates (records, the forest placed again when its fields change, a Ground Camera), on the Frame that
// begins a run's settle; settling and measuring Frames allocate nothing.
internal sealed class SegmentedMeasure : IScriptedStep
{
    private const int QuietFrames = 3;
    private const int LeastSettleFrames = 30;

    private readonly GameContext _game;
    private readonly DawnScene _scene;
    private readonly MeasureStep _recorder;
    private readonly GpuSensors _sensors;
    private readonly ILogger _logger;
    private readonly string _path;
    private readonly double _settleSeconds;
    private readonly int _repeat;
    private readonly SegmentRun[] _runs;
    private int _current;
    private Phase _phase;
    private WalkMark _mark;
    private KingdomsGraphics? _graphics;
    private RenderingSettings? _rendering;
    private long _began;
    private long _settleStart;
    private int _settleFrames;
    private int _quiet;
    private long _last;
    private ExposureSettle _exposure;
    private Stillness _stillness;
    private bool _switched;
    private bool _placeEachRun;

    public SegmentedMeasure(GameContext game, DawnScene scene, string value, MeasurePlan plan)
    {
        _game = game;
        _scene = scene;
        _recorder = new MeasureStep(game, scene) { WritesFrames = plan.WritesFrames };
        _logger = game.Logging.CreateLogger("CaelithasKingdoms.Measure");
        _sensors = new GpuSensors(_logger);
        var (length, path) = MeasureLength.ParseWithPath(value);
        if (length.Seconds == 0 && length.Frames == 0)
        {
            throw new ArgumentException($"--measure 0 measures start-up, which happens once: give segments a length, such as --measure 20:{path}.", nameof(value));
        }

        _path = path;
        plan.Taken = true;
        _settleSeconds = plan.SettleSeconds;
        _repeat = plan.Repeat;
        MeasureSegment[] segments = plan.Segments.Count > 0 ? [.. plan.Segments] : [new MeasureSegment("run", [], null)];
        var folder = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var runs = new List<SegmentRun>();
        if (plan.WarmUp is { } warmUp)
        {
            runs.Add(new SegmentRun(segments[0], 0, warmUp, null));
        }

        for (var round = 1; round <= plan.Repeat; round++)
        {
            foreach (var segment in segments)
            {
                runs.Add(new SegmentRun(segment, round, segment.Length ?? length, Path.Combine(folder, $"{stem}.{segment.Name}.{round}.json")));
            }
        }

        _runs = [.. runs];
    }

    private enum Phase
    {
        Mark,
        Switch,
        Settle,
        Measure,
    }

    // Seconds of wall time since the process started.
    public static double LaunchSeconds()
    {
        using var process = Process.GetCurrentProcess();
        return (DateTime.Now - process.StartTime).TotalSeconds;
    }

    public StepStatus Advance()
    {
        if (!_scene.IsActive)
        {
            RestoreIfSwitched();
            return StepStatus.Failed("--measure needs the morning: Play first, as in --press Key/Enter.");
        }

        switch (_phase)
        {
            case Phase.Mark:
                _mark = _scene.MarkWalk();
                _graphics = _scene.Graphics.Value;
                _rendering = _game.Rendering.Settings;
                _placeEachRun = PlaceDifferentForests();
                _began = GpuSensors.Now;
                _sensors.Start(_game.Rendering.Gpu.Info.Name);
                goto case Phase.Switch;
            case Phase.Switch:
                Switch(_runs[_current]);
                _phase = Phase.Settle;
                return StepStatus.Running;
            case Phase.Settle:
                return Settle();
            default:
                var status = _recorder.Advance();
                if (!status.IsFinished)
                {
                    return status;
                }

                if (status.Failure is not null)
                {
                    RestoreIfSwitched();
                    return status;
                }

                _runs[_current].Measured(_recorder);
                if (++_current < _runs.Length)
                {
                    _phase = Phase.Switch;
                    return StepStatus.Running;
                }

                RestoreIfSwitched();
                return WriteIndex();
        }
    }

    // Whether the segments place different forests. Then every run places its own anew, so each round of a segment
    // starts from a fresh placement, not from what the run before it streamed along the path.
    private bool PlaceDifferentForests()
    {
        var first = QualityLevel.Of(SegmentSettings.Over(_graphics!, _rendering!, _runs[0].Segment.Settings, _scene.RunSettings).Graphics);
        foreach (var run in _runs)
        {
            if (!first.PlacesSameForest(QualityLevel.Of(SegmentSettings.Over(_graphics!, _rendering!, run.Segment.Settings, _scene.RunSettings).Graphics)))
            {
                return true;
            }
        }

        return false;
    }

    // The run's settings over the player's, and back to the mark, held.
    private void Switch(SegmentRun run)
    {
        var (graphics, rendering) = SegmentSettings.Over(_graphics!, _rendering!, run.Segment.Settings, _scene.RunSettings);
        var renderer = _game.Rendering;
        _switched = true;
        _scene.Graphics.Value = graphics;
        renderer.Settings = rendering;
        _scene.ApplyGraphics(placeForest: _placeEachRun);
        if (renderer.Settings != rendering)
        {
            renderer.Settings = rendering;
        }

        // Uncapped on the swapchain alone, as a timed --measure presents and never in the saved settings, unless the
        // segment names VSync to measure capped on purpose. Set here, so the swapchain's recreation falls in the settle.
        renderer.MainSwapchain.VSync = run.Segment.NamesVSync && rendering.VSync;

        // On through the settle as well, so the window does not open on a change of the GPU's timestamps.
        renderer.Timings.MeasureViewParts = true;

        _scene.PressesGrass = run.Segment.Feet;
        run.Walkers = ShowWalkers(run.Segment.Walkers);
        _scene.Pace = run.Segment.Pace;
        _scene.ReturnTo(_mark);
        _scene.IsWalkHeld = true;
        _scene.IsHeld = true;
        _settleStart = _game.Time.GetTimestamp();
        (_settleFrames, _quiet, _last, _stillness) = (0, 0, _settleStart, Stillness.Moving);
        _exposure.Reset();
    }

    // Draws them or doesn't, and tells how many it draws then: none in a game without any.
    private int ShowWalkers(bool isShown)
    {
        if (!_game.Services.TryGet<WalkerDraw>(out var walkers))
        {
            return 0;
        }

        walkers.IsShown = isShown;
        return walkers.CountShown;
    }

    private StepStatus Settle()
    {
        _settleFrames++;
        _quiet = _scene.IsStreamedIn && _scene.IsLit ? _quiet + 1 : 0;
        var now = _game.Time.GetTimestamp();
        if (_quiet < QuietFrames)
        {
            _exposure.Reset();
            _stillness = Stillness.Moving;
            _last = now;
            return StepStatus.Waiting;
        }

        // The same stillness as --settle's (ExposureSettle), held once reached; one that gives up is logged and noted.
        if (_stillness == Stillness.Moving)
        {
            _stillness = _exposure.Step(_game.Rendering.Exposure.Ev100, _game.Time.GetElapsedTime(_last, now).TotalSeconds);
            if (_stillness == Stillness.GaveUp)
            {
                DawnFeature.LogExposureMoving(_logger, "--measure's settle", _exposure.Waited, _game.Rendering.Exposure.Ev100);
            }
        }

        _last = now;
        var seconds = _game.Time.GetElapsedTime(_settleStart).TotalSeconds;
        if (_stillness == Stillness.Moving || _settleFrames < LeastSettleFrames || seconds < _settleSeconds)
        {
            return StepStatus.Running;
        }

        var run = _runs[_current];
        run.Settled(seconds, _settleFrames, _stillness == Stillness.Still);
        _scene.IsWalkHeld = false;
        _scene.IsHeld = false;
        _recorder.Restart(run.Length, run.Path, run, _sensors);
        _phase = Phase.Measure;
        return _recorder.Advance();
    }

    // The player's own settings again, if a run switched them, and the walk and Universe Time free. After the run has
    // ended (MeasuredSettings), only the settings: nothing draws with them again.
    public void RestoreIfSwitched(bool apply = true)
    {
        _sensors.Stop();
        _scene.PressesGrass = true;
        ShowWalkers(true);
        _scene.Pace = null;
        _scene.IsWalkHeld = false;
        _scene.IsHeld = false;
        if (!_switched)
        {
            return;
        }

        _switched = false;
        _scene.Graphics.Value = _graphics!;
        if (apply)
        {
            _game.Rendering.Timings.MeasureViewParts = false;
            _game.Rendering.Settings = _rendering!;
            _scene.ApplyGraphics();
            return;
        }

        // After the run: the renderer may have stopped on a lost device or a closed window, and the settings file and
        // the exit code still come first.
        try
        {
            _game.Rendering.Settings = _rendering!;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
            DawnFeature.LogSettingsNotRestored(_logger, exception.Message);
        }
    }

    private StepStatus WriteIndex()
    {
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(_path));
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            using var stream = File.Create(_path);
            using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            json.WriteStartObject();
            json.WriteString("gpu"u8, _game.Rendering.Gpu.Info.Name);
            json.WriteNumber("launchSeconds"u8, LaunchSeconds());
            json.WriteNumber("segmentedSeconds"u8, Stopwatch.GetElapsedTime(_began).TotalSeconds);
            json.WriteNumber("repeat"u8, _repeat);
            json.WriteNumber("leastSettleSeconds"u8, _settleSeconds);
            json.WriteStartArray("runs"u8);
            foreach (var run in _runs)
            {
                run.WriteIndex(json);
            }

            json.WriteEndArray();
            json.WriteEndObject();
            return StepStatus.Done;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return StepStatus.Failed($"{_path} can't be written: {exception.Message}");
        }
    }
}

// The segmented measurements of a run, so KingdomsGame.Run can put the player's settings back before it saves them when
// the run ended inside one, as --timeout or a closed window ends it. A service of DawnFeature's.
internal sealed class MeasuredSettings
{
    private readonly List<SegmentedMeasure> _measures = [];

    public void Add(SegmentedMeasure measure) => _measures.Add(measure);

    public void Restore()
    {
        foreach (var measure in _measures)
        {
            measure.RestoreIfSwitched(apply: false);
        }
    }
}

// How long a measurement lasts: seconds (20 or 20s) or measured Frames (3000f). Zero seconds is --measure's start-up.
internal readonly record struct MeasureLength(double Seconds, int Frames)
{
    public override string ToString() =>
        Frames > 0 ? string.Create(CultureInfo.InvariantCulture, $"{Frames}f") : string.Create(CultureInfo.InvariantCulture, $"{Seconds}s");

    public static bool TryParse(ReadOnlySpan<char> text, out MeasureLength length)
    {
        length = default;
        if (text.EndsWith("f"))
        {
            if (!int.TryParse(text[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var frames) || frames <= 0 || frames > MeasureStep.MostFrames)
            {
                return false;
            }

            length = new MeasureLength(0, frames);
            return true;
        }

        text = text.EndsWith("s") ? text[..^1] : text;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || !(seconds >= 0) || !double.IsFinite(seconds))
        {
            return false;
        }

        length = new MeasureLength(seconds, 0);
        return true;
    }

    public static MeasureLength Parse(string flag, string text) => TryParse(text, out var length)
        ? length
        : throw new ArgumentException($"{flag} needs seconds, such as 20, or measured Frames up to {MeasureStep.MostFrames}, such as 3000f, not '{text}'.", nameof(text));

    // --measure's value: a length, a colon and the output's path, which may hold colons of its own.
    public static (MeasureLength Length, string Path) ParseWithPath(string value)
    {
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || colon == value.Length - 1 || !TryParse(value.AsSpan(0, colon), out var length))
        {
            throw new ArgumentException(
                $"--measure needs seconds or Frames and a path, such as --measure 60:out/walk.json, --measure 3000f:out/walk.json or --measure 0:out/start.json, not '{value}'.",
                nameof(value));
        }

        return (length, value[(colon + 1)..]);
    }
}

// One segment: a name for its files, the settings it sets over the player's, its own length, if any, whether the
// player's feet press the grass, the walk's pace in m/s, if not the player's, and whether the stone walkers show, if any.
internal sealed record MeasureSegment(string Name, KeyValuePair<string, string>[] Settings, MeasureLength? Length, bool Feet = true, double? Pace = null, bool Walkers = true)
{
    private static readonly System.Buffers.SearchValues<char> NameCharacters =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_");

    // Whether it sets VSync itself, as VSync=true measures capped; otherwise it presents uncapped.
    public bool NamesVSync => Array.Exists(Settings, static setting => setting.Key is "VSync" or "Rendering.VSync");

    // --measure-segment's value: name:Key=Value,Key=Value, with Length=3000f for its own length and Feet=false for a walk
    // that leaves the grass standing (settle past InteractionField.RiseSeconds after one that did not), and Pace=40 for one
    // at 40 m/s. A key is a
    // KingdomsGraphics setting (Quality, Shading, Density, TemporalAa, RenderScale, Sharpness), else a RenderingSettings
    // one (Upscaler, Shadows, AmbientOcclusion, …); Rendering.Key names the renderer's where both have it.
    public static MeasureSegment Parse(string value)
    {
        const string Example = "--measure-segment fsr:Quality=High,Upscaler=fsr";
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        var name = colon < 0 ? value : value[..colon];
        if (name.Length == 0 || name.AsSpan().ContainsAnyExcept(NameCharacters))
        {
            throw new ArgumentException($"--measure-segment needs a name of letters, digits, - and _, then its settings, such as {Example}, not '{value}'.", nameof(value));
        }

        var settings = new List<KeyValuePair<string, string>>();
        MeasureLength? length = null;
        var (feet, walkers) = (true, true);
        double? pace = null;
        foreach (var (key, text) in SegmentSettings.Pairs("--measure-segment", colon < 0 ? "" : value[(colon + 1)..], Example))
        {
            if (key == "Length")
            {
                length = MeasureLength.Parse("--measure-segment's Length", text);
                if (length.Value.Frames == 0 && length.Value.Seconds == 0)
                {
                    throw new ArgumentException("--measure-segment's Length is above zero: start-up is measured once, by --measure 0.", nameof(value));
                }
            }
            else if (key is "Feet" or "Walkers")
            {
                var isOn = bool.TryParse(text, out var on)
                    ? on
                    : throw new ArgumentException($"--measure-segment's {key} is true or false, not '{text}'.", nameof(value));
                (feet, walkers) = key == "Feet" ? (isOn, walkers) : (feet, isOn);
            }
            else if (key == "Pace")
            {
                pace = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var metres) && metres > 0 && double.IsFinite(metres)
                    ? metres
                    : throw new ArgumentException($"--measure-segment's Pace is metres a second above zero, such as 40, not '{text}'.", nameof(value));
            }
            else
            {
                settings.Add(new(key, text));
            }
        }

        var segment = new MeasureSegment(name, [.. settings], length, feet, pace, walkers);

        // Every key and value checked now, over the defaults, so a typo fails the build of the run, not its end.
        SegmentSettings.Over(new KingdomsGraphics(), new RenderingSettings(), segment.Settings);
        return segment;
    }
}

// What --measure-segment, --measure-repeat, --measure-warm-up, --measure-settle and --measure-frames set for the next --measure.
internal sealed class MeasurePlan
{
    public List<MeasureSegment> Segments { get; } = [];

    public int Repeat { get; set; } = 1;

    public MeasureLength? WarmUp { get; set; }

    public double SettleSeconds { get; set; } = 1;

    // Whether each measured window also writes every Frame's times (MeasureStep.WritesFrames). It alone makes no segments.
    public bool WritesFrames { get; set; }

    public bool IsSet { get; private set; }

    // Whether a --measure took it.
    public bool Taken { get; set; }

    // Marks the plan as set, so the next --measure is segmented.
    public MeasurePlan Set()
    {
        IsSet = true;
        return this;
    }
}

// One run of a segment: the warm-up (round 0, no path) or a measured round, with what its settle and window took.
internal sealed class SegmentRun(MeasureSegment segment, int round, MeasureLength length, string? path)
{
    private double _settleSeconds;
    private int _settleFrames;
    private bool _exposureStill;
    private double _seconds;
    private int _frames;
    private double _p50;
    private double _p95;

    public MeasureSegment Segment => segment;

    public MeasureLength Length => length;

    public string? Path => path;

    // How many stone walkers it draws.
    public int Walkers { get; set; }

    public void Settled(double seconds, int frames, bool exposureStill) => (_settleSeconds, _settleFrames, _exposureStill) = (seconds, frames, exposureStill);

    public void Measured(MeasureStep recorder) => (_seconds, _frames, _p50, _p95) = (recorder.Seconds, recorder.Frames, recorder.GpuP50, recorder.GpuP95);

    // "segment" in the run's own --measure JSON.
    public void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject("segment"u8);
        Fields(json);
        json.WriteEndObject();
    }

    // One entry of the index's "runs".
    public void WriteIndex(Utf8JsonWriter json)
    {
        json.WriteStartObject();
        Fields(json);
        json.WriteString("file"u8, path is null ? null : System.IO.Path.GetFileName(path));
        json.WriteNumber("seconds"u8, _seconds);
        json.WriteNumber("frames"u8, _frames);
        if (path is null)
        {
            // The warm-up writes no percentiles.
            json.WriteNull("gpuFrameMs"u8);
        }
        else
        {
            json.WriteStartObject("gpuFrameMs"u8);
            json.WriteNumber("p50"u8, _p50);
            json.WriteNumber("p95"u8, _p95);
            json.WriteEndObject();
        }
        json.WriteEndObject();
    }

    private void Fields(Utf8JsonWriter json)
    {
        json.WriteString("name"u8, segment.Name);
        json.WriteNumber("round"u8, round);
        json.WriteBoolean("warmUp"u8, round == 0);
        json.WriteString("length"u8, length.ToString());
        json.WriteStartObject("settings"u8);
        foreach (var (key, value) in segment.Settings)
        {
            json.WriteString(key, value);
        }

        json.WriteEndObject();
        json.WriteBoolean("feet"u8, segment.Feet);
        json.WriteNumber("walkers"u8, Walkers);
        if (segment.Pace is { } pace)
        {
            json.WriteNumber("paceMetresPerSecond"u8, pace);
        }

        json.WriteNumber("settleSeconds"u8, _settleSeconds);
        json.WriteNumber("settleFrames"u8, _settleFrames);
        json.WriteBoolean("exposureStill"u8, _exposureStill);
    }
}

// A segment's Key=Value settings over the player's KingdomsGraphics and RenderingSettings, through their JSON, so any
// setting the settings file takes can be measured, with the file's own names and values.
internal static class SegmentSettings
{
    private const string RenderingPrefix = "Rendering.";

    // What the game draws with when a segment sets these over the player's settings: its KingdomsGraphics, and the
    // renderer's settings with the Quality's applied (QualityLevel), except those the whole run (--settings) or, over
    // it, the segment names for the renderer.
    public static (KingdomsGraphics Graphics, RenderingSettings Rendering) Over(
        KingdomsGraphics graphics, RenderingSettings rendering, KeyValuePair<string, string>[] settings, RunSettings? run = null, string flag = "--measure-segment")
    {
        var (segmentGraphics, segmentRendering) = Named(graphics, rendering, settings, flag);
        var drawn = QualityLevel.Of(segmentGraphics).Apply(segmentRendering);
        return (segmentGraphics, Named(segmentGraphics, run?.Over(drawn, settings) ?? drawn, settings, flag).Rendering);
    }

    // The Key=Value pairs of a flag's value, separated by commas.
    public static List<KeyValuePair<string, string>> Pairs(string flag, string value, string example)
    {
        var pairs = new List<KeyValuePair<string, string>>();
        foreach (var pair in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0 || equals == pair.Length - 1)
            {
                throw new ArgumentException($"{flag}'s settings are Key=Value, such as {example}, not '{pair}'.", nameof(value));
            }

            pairs.Add(new(pair[..equals], pair[(equals + 1)..]));
        }

        return pairs;
    }

    // A setting's name without the prefix that picks the renderer's.
    public static string Bare(string name) => name.StartsWith(RenderingPrefix, StringComparison.Ordinal) ? name[RenderingPrefix.Length..] : name;

    public static string Text(KeyValuePair<string, string>[] settings) =>
        string.Join(',', settings.Select(static setting => $"{setting.Key}={setting.Value}"));

    // The settings named, over these records and nothing else: no Quality is applied.
    public static (KingdomsGraphics Graphics, RenderingSettings Rendering) Named(
        KingdomsGraphics graphics, RenderingSettings rendering, KeyValuePair<string, string>[] settings, string flag)
    {
        if (settings.Length == 0)
        {
            return (graphics, rendering);
        }

        var graphicsJson = JsonSerializer.SerializeToNode(graphics, MeasureJson.Default.KingdomsGraphics)!.AsObject();
        var renderingJson = JsonSerializer.SerializeToNode(rendering, MeasureJson.Default.RenderingSettings)!.AsObject();
        var renderingChanged = false;
        try
        {
            foreach (var (name, value) in settings)
            {
                var key = Bare(name);
                var target = key == name && graphicsJson.ContainsKey(key) ? graphicsJson : renderingJson;
                if (!target.ContainsKey(key))
                {
                    throw new ArgumentException(
                        $"{flag}'s '{name}' is neither a KingdomsGraphics nor a RenderingSettings setting; use the settings file's names, such as Quality or Upscaler.",
                        nameof(settings));
                }

                renderingChanged |= target == renderingJson;
                target[key] = Value(value, target == renderingJson ? MeasureJson.Default.RenderingSettings : MeasureJson.Default.KingdomsGraphics, key);
            }

            return (
                graphicsJson.Deserialize(MeasureJson.Default.KingdomsGraphics)!,
                renderingChanged ? renderingJson.Deserialize(MeasureJson.Default.RenderingSettings)! : rendering);
        }
        catch (JsonException exception)
        {
            throw new ArgumentException($"{flag}'s settings {Text(settings)} don't fit the settings file: {exception.Message}", nameof(settings), exception);
        }
    }

    // A number, true, false or null as JSON; anything else as a string, such as High or fsr, and so is every value of a
    // string or an enum: Device=5090 is part of a name. An enum takes no number, which JSON would (Quality=7).
    private static JsonValue? Value(string text, JsonTypeInfo type, string key)
    {
        if (text == "null")
        {
            return null;
        }

        var property = type.Properties.First(property => property.Name == key).PropertyType;
        var isEnum = (Nullable.GetUnderlyingType(property) ?? property).IsEnum;
        if (isEnum && !char.IsAsciiLetter(text[0]))
        {
            throw new JsonException($"{key} takes a name, not {text}.");
        }

        if (isEnum || property == typeof(string))
        {
            return JsonValue.Create(text);
        }

        return text is "true" or "false" ? JsonValue.Create(text == "true")
            : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? JsonValue.Create(number)
            : JsonValue.Create(text);
    }
}

// Source-generated JSON for the segments' and the run's settings, trim and AOT safe.
[JsonSerializable(typeof(KingdomsGraphics))]
[JsonSerializable(typeof(RenderingSettings))]
internal sealed partial class MeasureJson : JsonSerializerContext;
