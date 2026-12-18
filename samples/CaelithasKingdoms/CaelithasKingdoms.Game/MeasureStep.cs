using System.Globalization;
using System.Text.Json;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Timings;

namespace CaelithasKingdoms.Game;

// --measure 60:out/walk.json: records every Frame for 60 s of real time, then writes percentiles of the GPU Frame, each
// graph pass and the first View's parts, the main thread's time a Frame less its wait at the swapchain, and the draw
// counts, with what the forest held. --measure 0:out/start.json records from now until the forest has settled: its
// Assets' time and the Frames slower than 60 fps meanwhile. M3's exit criterion is measured with it
// (docs/plans/m3-procedural-core.md). Allocates nothing per Frame: its buffers are made when it is created.
internal sealed class MeasureStep : IScriptedStep
{
    // The most Frames one measurement keeps: over a minute at 300 fps.
    private const int Capacity = 20_000;

    // A Frame slower than 60 fps: one 60 Hz interval and a millisecond of the display's and the clock's jitter, so a
    // Frame paced by vsync counts as on time and one that misses it does not.
    private const double SlowFrameMs = (1000.0 / 60) + 1;

    // The slow Frames whose time and length the output lists, the first ones.
    private const int SlowKept = 64;

    // The graph passes reported by name, and the View's parts.
    private static readonly string[] Passes = ["cull", "shadows", "views", "atmosphere", "sky", "sky objects", "scene copy", "upscaler inputs", "post clear", "taa", "taa sharpen", "exposure", "glare", "bloom", "local exposure", "output"];

    private readonly GameContext _game;
    private readonly DawnScene _scene;
    private readonly double _seconds;
    private readonly string _path;
    private readonly double[] _gpu = new double[Capacity];
    private readonly double[] _cpu = new double[Capacity];
    private readonly double[] _interval = new double[Capacity];
    private readonly double[][] _passes = new double[Passes.Length][];
    private readonly double[][] _parts = new double[Enum.GetValues<ViewPart>().Length][];
    private readonly double[] _triangles = new double[Capacity];
    private readonly double[] _shadowTriangles = new double[Capacity];
    private readonly double[] _terrainTriangles = new double[Capacity];
    private readonly double[] _shadowCommands = new double[Capacity];
    private readonly double[] _commands = new double[Capacity];
    private readonly double[] _instances = new double[Capacity];
    private readonly int[] _passIndex = new int[Passes.Length];
    private long _started;
    private long _last;
    private int _frames;
    private int _slow;
    private readonly double[] _slowAt = new double[SlowKept];
    private readonly double[] _slowMs = new double[SlowKept];
    private readonly double[] _slowCpu = new double[SlowKept];
    private double _worst;

    public MeasureStep(GameContext game, DawnScene scene, string value)
    {
        _game = game;
        _scene = scene;
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || !double.TryParse(value.AsSpan(0, colon), NumberStyles.Float, CultureInfo.InvariantCulture, out _seconds) || _seconds < 0 || colon == value.Length - 1)
        {
            throw new ArgumentException($"--measure needs seconds and a path, such as --measure 60:out/walk.json or --measure 0:out/start.json, not '{value}'.", nameof(value));
        }

        _path = value[(colon + 1)..];
        for (var i = 0; i < _passes.Length; i++)
        {
            _passes[i] = new double[Capacity];
        }

        for (var i = 0; i < _parts.Length; i++)
        {
            _parts[i] = new double[Capacity];
        }
    }

    public StepStatus Advance()
    {
        if (!_scene.IsActive)
        {
            return StepStatus.Failed("--measure needs the morning: Play first, as in --press Key/Enter.");
        }

        var renderer = _game.Rendering;
        var time = _game.Time;
        var now = time.GetTimestamp();
        if (_started == 0)
        {
            renderer.Timings.MeasureViewParts = true;
            _started = now;
            _last = now;
            return StepStatus.Running;
        }

        // The last Frame: its main-thread time is the time between two of these calls less its wait to begin.
        var interval = time.GetElapsedTime(_last, now).TotalMilliseconds;
        _last = now;
        if (_frames < Capacity)
        {
            var f = _frames++;
            _interval[f] = interval;
            _cpu[f] = Math.Max(0, interval - renderer.FrameWait.TotalMilliseconds);
            var timings = renderer.Timings;
            _gpu[f] = timings.LastFrameMilliseconds;
            var names = timings.Passes;
            for (var p = 0; p < Passes.Length; p++)
            {
                if ((uint)_passIndex[p] >= (uint)names.Count || !string.Equals(names[_passIndex[p]], Passes[p], StringComparison.Ordinal))
                {
                    _passIndex[p] = IndexOf(names, Passes[p]);
                }

                _passes[p][f] = _passIndex[p] < 0 ? 0 : timings.LastPassMilliseconds(_passIndex[p]);
            }

            for (var part = 0; part < _parts.Length; part++)
            {
                _parts[part][f] = timings.LastViewPartMilliseconds((ViewPart)part);
            }

            var counts = renderer.DrawCounts;
            _triangles[f] = counts.Triangles;
            _shadowTriangles[f] = counts.ShadowTriangles;
            _terrainTriangles[f] = counts.TerrainTriangles;
            _shadowCommands[f] = counts.ShadowCommands;
            _commands[f] = counts.Commands;
            _instances[f] = counts.ViewInstances;
        }

        if (interval > SlowFrameMs)
        {
            if (_slow < SlowKept)
            {
                _slowAt[_slow] = time.GetElapsedTime(_started, now).TotalSeconds;
                _slowMs[_slow] = interval;
                _slowCpu[_slow] = Math.Max(0, interval - renderer.FrameWait.TotalMilliseconds);
            }

            _slow++;
        }

        _worst = Math.Max(_worst, interval);
        var elapsed = time.GetElapsedTime(_started, now).TotalSeconds;
        var done = _seconds > 0 ? elapsed >= _seconds : _scene.Forest is { IsSettled: true };
        if (!done)
        {
            return StepStatus.Running;
        }

        renderer.Timings.MeasureViewParts = false;
        try
        {
            Write(elapsed);
            return StepStatus.Done;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return StepStatus.Failed($"{_path} can't be written: {exception.Message}");
        }
    }

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (var i = 0; i < names.Count; i++)
        {
            if (string.Equals(names[i], name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void Write(double elapsed)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var renderer = _game.Rendering;
        var forest = _scene.Forest;
        var graphics = _scene.Graphics.Value;
        using var stream = File.Create(_path);
        using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteString("gpu"u8, renderer.Gpu.Info.Name);
        json.WriteString("driver"u8, renderer.Timings.Report().Driver);
        json.WriteString("quality"u8, graphics.Quality.ToString());
        json.WriteString("shading"u8, graphics.Shading.ToString());
        json.WriteString("size"u8, string.Create(CultureInfo.InvariantCulture, $"{renderer.MainSwapchain.Extent.X}x{renderer.MainSwapchain.Extent.Y}"));
        json.WriteNumber("seconds"u8, elapsed);
        json.WriteNumber("frames"u8, _frames);
        json.WriteNumber("framesSlowerThan60Fps"u8, _slow);
        json.WriteNumber("worstFrameMs"u8, _worst);
        if (forest is not null)
        {
            json.WriteNumber("forestNodes"u8, forest.Nodes);
            json.WriteNumber("forestInstances"u8, forest.Trees);
            json.WriteNumber("grassClumps"u8, forest.Clumps);
            if (forest.AssetTime is { } assets)
            {
                json.WriteNumber("forestAssetSeconds"u8, assets.TotalSeconds);
            }
        }

        // The first Frames read GPU timings of Frames before the measurement; skip the first few.
        var from = Math.Min(4, _frames);
        var span = _frames - from;
        Summary(json, "gpuFrameMs", _gpu.AsSpan(from, span));
        Summary(json, "mainThreadMs", _cpu.AsSpan(from, span));
        Summary(json, "frameIntervalMs", _interval.AsSpan(from, span));
        json.WriteStartObject("passesMs"u8);
        for (var p = 0; p < Passes.Length; p++)
        {
            Summary(json, Passes[p], _passes[p].AsSpan(from, span));
        }

        json.WriteEndObject();
        json.WriteStartObject("viewPartsMs"u8);
        for (var part = 0; part < _parts.Length; part++)
        {
            Summary(json, ((ViewPart)part).ToString(), _parts[part].AsSpan(from, span));
        }

        json.WriteEndObject();
        json.WriteStartArray("slowFrames"u8);
        for (var i = 0; i < Math.Min(_slow, SlowKept); i++)
        {
            json.WriteStartObject();
            json.WriteNumber("atSeconds"u8, _slowAt[i]);
            json.WriteNumber("ms"u8, _slowMs[i]);
            json.WriteNumber("mainThreadMs"u8, _slowCpu[i]);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        Summary(json, "triangles", _triangles.AsSpan(from, span));
        Summary(json, "shadowTriangles", _shadowTriangles.AsSpan(from, span));
        Summary(json, "terrainTriangles", _terrainTriangles.AsSpan(from, span));
        Summary(json, "commands", _commands.AsSpan(from, span));
        Summary(json, "shadowCommands", _shadowCommands.AsSpan(from, span));
        Summary(json, "visibleInstances", _instances.AsSpan(from, span));
        json.WriteEndObject();
    }

    // Median, 95th percentile, mean and maximum.
    private static void Summary(Utf8JsonWriter json, string name, ReadOnlySpan<double> values)
    {
        json.WriteStartObject(name);
        if (values.Length > 0)
        {
            var sorted = values.ToArray();
            Array.Sort(sorted);
            var sum = 0.0;
            foreach (var v in sorted)
            {
                sum += v;
            }

            json.WriteNumber("p50"u8, sorted[(sorted.Length - 1) / 2]);
            json.WriteNumber("p95"u8, sorted[(int)Math.Ceiling(0.95 * sorted.Length) - 1]);
            json.WriteNumber("mean"u8, sum / sorted.Length);
            json.WriteNumber("max"u8, sorted[^1]);
        }

        json.WriteEndObject();
    }
}
