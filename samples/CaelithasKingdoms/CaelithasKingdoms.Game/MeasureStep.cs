using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Timings;

namespace CaelithasKingdoms.Game;

// --measure 60:out/walk.json: records every Frame for 60 s of real time, then writes percentiles of the GPU Frame, each
// graph pass and the first View's parts, the main thread's time a Frame less its wait at the swapchain, and the draw
// counts, with what the forest held, and each pass group against its tripwire (Tripwire). It presents uncapped
// meanwhile (Swapchain.VSync off, never saved), so the GPU does not idle for the display, unless a driver caps the
// Frame rate.
// --measure 0:out/start.json records from now until the forest has settled and the terrain is quiet: the forest Assets'
// time, the terrain's start-up and the Frames slower than 60 fps meanwhile, under the game's own vsync. Put right after
// Play, it measures start-up. M3's exit criterion and the nature foundation's baseline are measured with it
// (docs/plans/nature-results-baseline.md). A length such as 3000f counts measured Frames instead of seconds. GPU
// clocks, power and temperature come from nvidia-smi on NVIDIA GPUs (GpuSensors). With --measure-segment, -repeat,
// -warm-up or -settle before it, SegmentedMeasure runs one of these per segment in the same launch
// (docs/design/sample-measuring.md). Allocates nothing per Frame: its buffers are made when it is created, and Restart
// reuses them.
internal sealed class MeasureStep : IScriptedStep
{
    // The first Frames read GPU timings of Frames before the measurement, so the percentiles skip this many.
    public const int Skipped = 4;

    // The most measured Frames a length in Frames may ask for.
    public const int MostFrames = Capacity - Skipped;

    // The most Frames one measurement keeps: three minutes at 360 fps, as an uncapped walk on a fast GPU runs.
    private const int Capacity = 65_536;

    // A Frame slower than 60 fps: one 60 Hz interval and a millisecond of the display's and the clock's jitter, so a
    // Frame paced by vsync counts as on time and one that misses it does not.
    private const double SlowFrameMs = (1000.0 / 60) + 1;

    // The slow Frames whose time and length the output lists, the first ones.
    private const int SlowKept = 64;

    // Frames in a row with no Surface Chunk requested or integrated for the terrain to count as complete.
    private const int QuietFrames = 3;

    // How long a start-up measurement waits for the forest and the terrain before it writes what it has.
    private const double GiveUpSeconds = 300;

    // The graph passes reported by name, and the View's parts. Those from Optional on are written only when the graph had
    // them during the window: present under --output-size, screenshot on a capture's Frame, the mist at Ultra, the Effects once there was one.
    private static readonly string[] Passes = ["ground cover", "grass interaction", "cull", "shadows", "views", "atmosphere", "clouds", "sky", "sky objects", "scene copy", "upscaler inputs", "post clear", "taa", "taa sharpen", "exposure", "glare", "bloom", "local exposure", "output", "present", "screenshot", "mist light", "mist", "effects", "posing"];
    private static readonly int Optional = Array.IndexOf(Passes, "present");

    private readonly GameContext _game;
    private readonly DawnScene _scene;
    private readonly GpuSensors? _ownSensors;
    private MeasureLength _length;
    private string? _path;
    private SegmentRun? _run;
    private GpuSensors? _sensors;
    private long _sensorsFrom;
    private readonly double[] _gpu = new double[Capacity];
    private readonly double[] _cpu = new double[Capacity];
    private readonly double[] _interval = new double[Capacity];
    private readonly double[] _poolBusy = new double[Capacity];
    private readonly double[] _poolQueued = new double[Capacity];
    private readonly double[] _poolTeam = new double[Capacity];
    private TimeSpan _poolBusyTime;
    private readonly double[][] _passes = new double[Passes.Length][];
    private readonly double[][] _parts = new double[Enum.GetValues<ViewPart>().Length][];
    private readonly double[][] _cloudParts = new double[Enum.GetValues<CloudPart>().Length][];
    private readonly double[] _triangles = new double[Capacity];
    private readonly double[] _shadowTriangles = new double[Capacity];
    private readonly double[] _terrainTriangles = new double[Capacity];
    private long _grassCards;
    private long _grassOverflowFrames;
    private readonly double[] _shadowCommands = new double[Capacity];
    private readonly double[] _shadowRedrawn = new double[Capacity];
    private readonly long[] _coverRecentres = new long[Capacity];
    private readonly long[] _coverNodeRedraws = new long[Capacity];
    private readonly double[] _commands = new double[Capacity];
    private readonly double[] _instances = new double[Capacity];
    private readonly int[] _passIndex = new int[Passes.Length];
    private readonly bool[] _passSeen = new bool[Passes.Length];
    private long _started;
    private long _last;
    private int _frames;
    private int _slow;
    private readonly double[] _slowAt = new double[SlowKept];
    private readonly double[] _slowMs = new double[SlowKept];
    private readonly double[] _slowCpu = new double[SlowKept];
    private double _worst;
    private VkPresentModeKHR _presentMode;
    private bool _keepsPresent;
    private int _quiet;
    private double _terrainQuietAt = -1;
    private double _terrainDrawnAt = -1;
    private double _firstTreeAt = -1;
    private double _forestPlacedAt = -1;
    private double _forestVisibleAt = -1;
    private double _forestSettledAt = -1;
    private double _visibleReach = -1;
    private int _mostInFlight;
    private int _mostIntegrated;
    private int _mostSelected;
    private int _mostResident;
    private double _coarsest;
    private long _integrated;
    private int _framesIntegrating;
    private long _framesSeen;
    private long _catchUpTicksAtStart;

    public MeasureStep(GameContext game, DawnScene scene, string value)
        : this(game, scene)
    {
        (_length, _path) = MeasureLength.ParseWithPath(value);
        _ownSensors = new GpuSensors(game.Logging.CreateLogger("CaelithasKingdoms.Measure"));
        _sensors = _ownSensors;
    }

    // One reused by SegmentedMeasure: Restart sets each window's length, path and segment.
    public MeasureStep(GameContext game, DawnScene scene)
    {
        _game = game;
        _scene = scene;
        foreach (var tripwire in Tripwire.All)
        {
            foreach (var name in tripwire.Passes)
            {
                if (Array.IndexOf(Passes, name) < 0)
                {
                    throw new InvalidOperationException($"Tripwire '{tripwire.Name}' names the pass '{name}', which --measure does not record.");
                }
            }
        }

        for (var i = 0; i < _passes.Length; i++)
        {
            _passes[i] = new double[Capacity];
        }

        for (var i = 0; i < _parts.Length; i++)
        {
            _parts[i] = new double[Capacity];
        }

        for (var i = 0; i < _cloudParts.Length; i++)
        {
            _cloudParts[i] = new double[Capacity];
        }
    }

    // Whether the window also writes every measured Frame's times beside its JSON (--measure-frames): walk.frames.csv for
    // walk.json. A sum of parts, or what one Frame had in common with the next, can't be told from percentiles (#366).
    public bool WritesFrames { get; init; }

    // The window's measured GPU Frame, p50 and p95 in ms, once written.
    public double GpuP50 { get; private set; }

    public double GpuP95 { get; private set; }

    // Seconds the last window measured.
    public double Seconds { get; private set; }

    public int Frames => _frames;

    // Starts again for another window: a length, a path (null measures without writing, for a warm-up), the segment it
    // measures and the sensors it reads. The present mode is the segment's, set on the swapchain in its settle. Reuses the
    // buffers, so it allocates nothing.
    public void Restart(MeasureLength length, string? path, SegmentRun? run, GpuSensors? sensors)
    {
        (_length, _path, _run, _sensors) = (length, path, run, sensors);
        (_keepsPresent, _presentMode, _framesSeen) = (true, default, 0);
        (_started, _last, _frames, _slow, _worst) = (0, 0, 0, 0, 0);
        (_quiet, _terrainQuietAt, _terrainDrawnAt, _mostInFlight, _mostIntegrated, _integrated, _framesIntegrating) = (0, -1, -1, 0, 0, 0, 0);
        (_mostSelected, _mostResident, _coarsest) = (0, 0, 0);
        (_firstTreeAt, _forestPlacedAt, _forestVisibleAt, _forestSettledAt, _visibleReach) = (-1, -1, -1, -1, -1);
        (GpuP50, GpuP95, Seconds, _grassCards, _grassOverflowFrames) = (0, 0, 0, 0, 0);
        Array.Clear(_passSeen);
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
            _catchUpTicksAtStart = _game.Services.TryGet<Authority>(out var authority) ? authority.CatchUpTicks : 0;
            renderer.Timings.MeasureViewParts = true;
            _ownSensors?.Start(renderer.Gpu.Info.Name);
            _sensorsFrom = GpuSensors.Now;
            _poolBusyTime = _game.Generation.BusyTime;
            _started = now;
            _last = now;
            return StepStatus.Running;
        }

        // A timed measurement presents uncapped on the swapchain alone, never in the settings the game saves, so a run
        // that ends inside the window leaves the player's VSync as it was. Setting it again is free, and holds against
        // a settings change meanwhile. Start-up keeps the game's vsync, as its Frame rate paces what it measures.
        if (!_keepsPresent && (_length.Seconds > 0 || _length.Frames > 0))
        {
            renderer.MainSwapchain.VSync = false;
        }

        // The last Frame: its main-thread time is the time between two of these calls less its wait to begin.
        var interval = time.GetElapsedTime(_last, now).TotalMilliseconds;
        _last = now;
        _framesSeen++;
        if (_frames < Capacity)
        {
            var f = _frames++;
            _interval[f] = interval;
            _cpu[f] = Math.Max(0, interval - renderer.FrameWait.TotalMilliseconds);
            var timings = renderer.Timings;
            _gpu[f] = timings.LastFrameMilliseconds;
            var busy = _game.Generation.BusyTime;
            _poolBusy[f] = (busy - _poolBusyTime).TotalMilliseconds / Math.Max(interval, 1e-3);
            _poolBusyTime = busy;
            var pool = _game.Generation.Stats;
            _poolQueued[f] = pool.Queued;
            _poolTeam[f] = pool.TeamThreads;
            _presentMode = renderer.MainSwapchain.PresentMode;
            var names = timings.Passes;
            for (var p = 0; p < Passes.Length; p++)
            {
                if ((uint)_passIndex[p] >= (uint)names.Count || !string.Equals(names[_passIndex[p]], Passes[p], StringComparison.Ordinal))
                {
                    _passIndex[p] = IndexOf(names, Passes[p]);
                }

                _passes[p][f] = _passIndex[p] < 0 ? 0 : timings.LastPassMilliseconds(_passIndex[p]);
                _passSeen[p] |= _passIndex[p] >= 0 && f >= Skipped;
            }

            for (var part = 0; part < _parts.Length; part++)
            {
                _parts[part][f] = timings.LastViewPartMilliseconds((ViewPart)part);
            }

            for (var part = 0; part < _cloudParts.Length; part++)
            {
                _cloudParts[part][f] = timings.LastCloudPartMilliseconds((CloudPart)part);
            }

            var counts = renderer.DrawCounts;
            _triangles[f] = counts.Triangles;
            _shadowTriangles[f] = counts.ShadowTriangles;
            _terrainTriangles[f] = counts.TerrainTriangles;
            _shadowCommands[f] = counts.ShadowCommands;
            _shadowRedrawn[f] = counts.ShadowCascadesRedrawn;
            _coverRecentres[f] = counts.GroundCoverRecentres;
            _coverNodeRedraws[f] = counts.GroundCoverNodeRedraws;
            _commands[f] = counts.Commands;
            _instances[f] = counts.ViewInstances;
            _grassCards = Math.Max(_grassCards, counts.GrassCards);
            _grassOverflowFrames += counts.GrassOverflowed ? 1 : 0;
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
        Watch(elapsed);
        WatchForest(elapsed);
        var done = _length.Frames > 0 ? _frames >= _length.Frames + Skipped
            : _length.Seconds > 0 ? elapsed >= _length.Seconds
            : (_forestSettledAt >= 0 && _terrainQuietAt >= 0) || elapsed >= GiveUpSeconds;
        if (!done)
        {
            return StepStatus.Running;
        }

        renderer.Timings.MeasureViewParts = false;
        if (!_keepsPresent)
        {
            renderer.MainSwapchain.VSync = renderer.Settings.VSync;
        }

        _ownSensors?.Stop();
        Seconds = elapsed;
        if (_path is null)
        {
            return StepStatus.Done;
        }

        try
        {
            Write(_path, elapsed);
            if (WritesFrames)
            {
                WriteFrames(Path.ChangeExtension(_path, ".frames.csv"));
            }

            return StepStatus.Done;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return StepStatus.Failed($"{_path} can't be written: {exception.Message}");
        }
    }

    // The terrain's streaming since the measurement began: when its first Node drew, when it was first complete (no
    // Surface Chunk requested or integrated for a few Frames), the most chunks in flight and integrated in a Frame.
    private void Watch(double elapsed)
    {
        if (_scene.Terrain is not { } terrain)
        {
            return;
        }

        var stats = terrain.Stats;
        _mostInFlight = Math.Max(_mostInFlight, stats.Requested);
        _mostIntegrated = Math.Max(_mostIntegrated, stats.Integrated);
        (_mostSelected, _mostResident, _coarsest) = (Math.Max(_mostSelected, stats.Selected), Math.Max(_mostResident, stats.Resident), Math.Max(_coarsest, stats.PixelError));
        _integrated += stats.Integrated;
        _framesIntegrating += stats.Integrated > 0 ? 1 : 0;
        if (_terrainDrawnAt < 0 && stats.Drawn > 0)
        {
            _terrainDrawnAt = elapsed;
        }

        _quiet = stats is { Requested: 0, Integrated: 0 } && stats.Resident > 0 ? _quiet + 1 : 0;
        if (_terrainQuietAt < 0 && _quiet >= QuietFrames)
        {
            _terrainQuietAt = elapsed;
        }
    }

    // The forest's arrival since the measurement began: when its first trees, shrubs or rocks drew, and when it first
    // reached each step of its Readiness. A step reached skips the ones below it.
    private void WatchForest(double elapsed)
    {
        if (_scene.Forest is not { } forest)
        {
            return;
        }

        if (_firstTreeAt < 0 && forest.Drawing)
        {
            _firstTreeAt = elapsed;
        }

        var readiness = forest.Readiness;
        _forestPlacedAt = _forestPlacedAt < 0 && readiness >= Readiness.Placed ? elapsed : _forestPlacedAt;
        if (_forestVisibleAt < 0 && readiness >= Readiness.Visible)
        {
            _forestVisibleAt = elapsed;
            _visibleReach = forest.MeshReach ?? -1;
        }

        _forestSettledAt = _forestSettledAt < 0 && readiness >= Readiness.Settled ? elapsed : _forestSettledAt;
    }

    // The background threads that generate content: the Generation pool's, and how many run in play. The process's
    // threads when the measurement ends, and the Authority's catch-up Ticks, which hold Generation, when one runs here.
    private void WriteThreads(Utf8JsonWriter json)
    {
        using var process = Process.GetCurrentProcess();
        json.WriteNumber("processThreads"u8, process.Threads.Count);
        json.WriteNumber("generationThreads"u8, _game.Generation.BoostedThreads);
        json.WriteNumber("generationThreadsInPlay"u8, _game.Generation.Threads);
        var authority = _game.Services.TryGet<Authority>(out var running);
        json.WriteBoolean("authority"u8, authority);
        if (authority)
        {
            json.WriteNumber("catchUpTicks"u8, running!.CatchUpTicks - _catchUpTicksAtStart);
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

    private void Write(string path, double elapsed)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var renderer = _game.Rendering;
        var forest = _scene.Forest;
        var graphics = _scene.DrawnGraphics;
        var settings = renderer.Settings;
        using var stream = File.Create(path);
        using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteString("gpu"u8, renderer.Gpu.Info.Name);
        json.WriteString("driver"u8, renderer.Timings.Report().Driver);
        json.WriteString("quality"u8, graphics.Quality.ToString());
        json.WriteString("shading"u8, graphics.Shading.ToString());
        json.WriteString("size"u8, string.Create(CultureInfo.InvariantCulture, $"{renderer.OutputExtent.X}x{renderer.OutputExtent.Y}"));
        json.WriteString("presentMode"u8, _presentMode.ToString());
        json.WriteBoolean("temporalAa"u8, settings.TemporalAa);
        json.WriteNumber("renderScale"u8, settings.RenderScale);
        json.WriteString("upscaler"u8, !settings.TemporalAa ? "none" : string.IsNullOrEmpty(settings.Upscaler) ? "taa" : settings.Upscaler);
        json.WriteNumber("launchSeconds"u8, SegmentedMeasure.LaunchSeconds());
        _scene.RunSettings.Write(json);
        json.WriteNumber("walkers"u8, _game.Services.TryGet<WalkerDraw>(out var walkers) ? walkers.CountShown : 0);
        _run?.Write(json);
        _sensors?.Write(json, renderer.Gpu.Info.Name, _sensorsFrom, GpuSensors.Now);
        json.WriteNumber("seconds"u8, elapsed);
        json.WriteNumber("frames"u8, _frames);
        json.WriteNumber("framesNotKept"u8, Math.Max(0, _framesSeen - _frames));
        json.WriteNumber("framesSlowerThan60Fps"u8, _slow);
        json.WriteNumber("worstFrameMs"u8, _worst);
        WriteThreads(json);
        if (forest is not null)
        {
            json.WriteNumber("forestNodes"u8, forest.Nodes);
            json.WriteNumber("forestInstances"u8, forest.Trees);
            // The most flower heads and fallen leaves the first View drew in a Frame of the window.
            json.WriteNumber("grassCards"u8, _grassCards);
            json.WriteNumber("grassOverflowFrames"u8, _grassOverflowFrames);
            // Every variant's own mesh made, at a rung: no longer every Asset, which the forest no longer waits for.
            if (forest.AssetTime is { } assets)
            {
                json.WriteNumber("forestMeshSeconds"u8, assets.TotalSeconds);
            }

            // From the window's start: right after Play, from Play. -1 for a step not reached. The first trees also from
            // when the first Node holding trees was placed, and the reach Placed and Visible look at (Forest.MeshReach).
            json.WriteNumber("firstTreeSeconds"u8, _firstTreeAt);
            var placedAt = forest.TreeNodePlacedAt is { } placed && placed >= _started ? _game.Time.GetElapsedTime(_started, placed).TotalSeconds : -1;
            json.WriteNumber("firstTreeFromNodeSeconds"u8, placedAt >= 0 && _firstTreeAt >= placedAt ? _firstTreeAt - placedAt : -1);
            json.WriteNumber("forestVisibleReachMetres"u8, _visibleReach);
            json.WriteNumber("forestPlacedSeconds"u8, _forestPlacedAt);
            json.WriteNumber("forestVisibleSeconds"u8, _forestVisibleAt);
            json.WriteNumber("forestSettledSeconds"u8, _forestSettledAt);
        }

        // The first Frames read GPU timings of Frames before the measurement; skip the first few.
        var from = Math.Min(Skipped, _frames);
        var span = _frames - from;
        (GpuP50, GpuP95) = Summary(json, "gpuFrameMs", _gpu.AsSpan(from, span));
        Summary(json, "mainThreadMs", _cpu.AsSpan(from, span));
        Summary(json, "frameIntervalMs", _interval.AsSpan(from, span));
        // The Generation pool: how many threads ran requests over each Frame, and at its end the requests waiting and the
        // threads a Bake held.
        Summary(json, "generationBusyThreads", _poolBusy.AsSpan(from, span));
        Summary(json, "generationQueued", _poolQueued.AsSpan(from, span));
        Summary(json, "generationTeamThreads", _poolTeam.AsSpan(from, span));
        json.WriteStartObject("passesMs"u8);
        for (var p = 0; p < Passes.Length; p++)
        {
            if (p < Optional || _passSeen[p])
            {
                Summary(json, Passes[p], _passes[p].AsSpan(from, span));
            }
        }

        json.WriteEndObject();
        json.WriteStartObject("viewPartsMs"u8);
        for (var part = 0; part < _parts.Length; part++)
        {
            Summary(json, ((ViewPart)part).ToString(), _parts[part].AsSpan(from, span));
        }

        json.WriteEndObject();
        json.WriteStartObject("cloudPartsMs"u8);
        for (var part = 0; part < _cloudParts.Length; part++)
        {
            Summary(json, ((CloudPart)part).ToString(), _cloudParts[part].AsSpan(from, span));
        }

        json.WriteEndObject();
        // The tripwires hold for a Quality as the table sets it: no override, a renderer setting of --settings or a
        // segment included, Photoreal and TAA's own upscale.
        var asSet = graphics is { Density: null, TemporalAa: null, RenderScale: null, Sharpness: null, Shading: Shading.Photoreal }
            && QualityLevel.Of(graphics).Apply(settings) == settings
            && string.IsNullOrEmpty(settings.Upscaler);
        var extent = renderer.OutputExtent;
        WriteTripwires(json, graphics.Quality ?? GraphicsQuality.High, asSet && Tripwire.Apply(renderer.Gpu.Info.Name, extent.X, extent.Y), from, span);
        json.WriteStartObject("terrain"u8);
        json.WriteBoolean("gaveUp"u8, _length is { Seconds: 0, Frames: 0 } && elapsed >= GiveUpSeconds);
        json.WriteNumber("secondsToFirstDrawn"u8, _terrainDrawnAt);
        json.WriteNumber("secondsToComplete"u8, _terrainQuietAt);
        json.WriteNumber("mostChunksInFlight"u8, _mostInFlight);
        json.WriteNumber("mostChunksIntegratedInAFrame"u8, _mostIntegrated);
        json.WriteNumber("mostNodesSelected"u8, _mostSelected);
        json.WriteNumber("mostChunksResident"u8, _mostResident);
        json.WriteNumber("coarsestPixelError"u8, _coarsest);
        json.WriteNumber("chunksIntegrated"u8, _integrated);
        json.WriteNumber("framesIntegrating"u8, _framesIntegrating);
        json.WriteNumber("chunksPerIntegratingFrame"u8, _framesIntegrating == 0 ? 0 : (double)_integrated / _framesIntegrating);
        json.WriteEndObject();
        // Every world asked for since Play, not only in this window: a run asks for one, goes there, and measures.
        if (_scene.Waits.Count > 0)
        {
            json.WriteStartArray("worlds"u8);
            foreach (var wait in _scene.Waits)
            {
                wait.Write(json);
            }

            json.WriteEndArray();
        }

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
        Summary(json, "shadowCascadesRedrawn", _shadowRedrawn.AsSpan(from, span));
        // The Ground Cover map's redraws in the window, by reason: its counts are running totals.
        json.WriteNumber("groundCoverRecentres"u8, span == 0 ? 0 : _coverRecentres[from + span - 1] - _coverRecentres[from]);
        json.WriteNumber("groundCoverNodeRedraws"u8, span == 0 ? 0 : _coverNodeRedraws[from + span - 1] - _coverNodeRedraws[from]);
        Summary(json, "visibleInstances", _instances.AsSpan(from, span));
        json.WriteEndObject();
    }

    // One line a measured Frame, in ms: the GPU Frame, the main thread's time, the Frame interval, the
    // Generation pool's busy threads, waiting requests and a Bake's threads, then every pass by its
    // name, the first View's parts as views/<part> and the clouds' as clouds/<part>.
    private void WriteFrames(string path)
    {
        using var csv = new StreamWriter(path);
        csv.Write("gpuFrame,mainThread,frameInterval,generationBusy,generationQueued,generationTeam");
        for (var p = 0; p < Passes.Length; p++)
        {
            if (p < Optional || _passSeen[p])
            {
                csv.Write($",{Passes[p]}");
            }
        }

        foreach (var part in Enum.GetNames<ViewPart>())
        {
            csv.Write($",views/{part}");
        }

        foreach (var part in Enum.GetNames<CloudPart>())
        {
            csv.Write($",clouds/{part}");
        }

        csv.WriteLine();
        for (var f = Math.Min(Skipped, _frames); f < _frames; f++)
        {
            csv.Write(string.Create(CultureInfo.InvariantCulture, $"{_gpu[f]:F4},{_cpu[f]:F4},{_interval[f]:F4},{_poolBusy[f]:F2},{_poolQueued[f]:F0},{_poolTeam[f]:F0}"));
            for (var p = 0; p < Passes.Length; p++)
            {
                if (p < Optional || _passSeen[p])
                {
                    csv.Write(string.Create(CultureInfo.InvariantCulture, $",{_passes[p][f]:F4}"));
                }
            }

            foreach (var part in _parts)
            {
                csv.Write(string.Create(CultureInfo.InvariantCulture, $",{part[f]:F4}"));
            }

            foreach (var part in _cloudParts)
            {
                csv.Write(string.Create(CultureInfo.InvariantCulture, $",{part[f]:F4}"));
            }

            csv.WriteLine();
        }
    }

    // Each pass group's p50 or p95 against its tripwire at the run's Quality, and the groups over theirs. The flags hold
    // only for a Quality as the table sets it, on the GPU and output the tripwires were set on; elsewhere the numbers
    // are written and nothing is flagged.
    private void WriteTripwires(Utf8JsonWriter json, GraphicsQuality quality, bool applies, int from, int span)
    {
        var apply = applies && Tripwire.FrameMs(quality) > 0;
        var sums = new double[span];
        var over = new List<string>();
        json.WriteBoolean("tripwiresApply"u8, apply);
        json.WriteStartObject("tripwires"u8);
        foreach (var tripwire in Tripwire.All)
        {
            if (tripwire.Passes.Length == 0 && tripwire.Parts.Length == 0)
            {
                _gpu.AsSpan(from, span).CopyTo(sums);
            }
            else
            {
                Array.Clear(sums);
                foreach (var name in tripwire.Passes)
                {
                    var p = Array.IndexOf(Passes, name);
                    for (var i = 0; i < span; i++)
                    {
                        sums[i] += _passes[p][from + i];
                    }
                }

                foreach (var part in tripwire.Parts)
                {
                    for (var i = 0; i < span; i++)
                    {
                        sums[i] += _parts[(int)part][from + i];
                    }
                }
            }

            Array.Sort(sums);
            var measured = span == 0 ? 0 : tripwire.Tail ? sums[(int)Math.Ceiling(0.95 * span) - 1] : sums[(span - 1) / 2];
            var limit = tripwire.MsAt(quality);
            var isOver = apply && measured > limit;
            if (isOver)
            {
                over.Add(tripwire.Name);
            }

            json.WriteStartObject(tripwire.Name);
            json.WriteString("statistic"u8, tripwire.Tail ? "p95" : "p50");
            json.WriteNumber("measured"u8, measured);
            json.WriteNumber("tripwire"u8, limit);
            json.WriteBoolean("over"u8, isOver);
            json.WriteEndObject();
        }

        json.WriteEndObject();
        json.WriteStartArray("overTripwire"u8);
        foreach (var name in over)
        {
            json.WriteStringValue(name);
        }

        json.WriteEndArray();
    }

    // Median, 95th percentile, mean and maximum; returns the first two.
    private static (double P50, double P95) Summary(Utf8JsonWriter json, string name, ReadOnlySpan<double> values)
    {
        json.WriteStartObject(name);
        if (values.Length == 0)
        {
            json.WriteEndObject();
            return (0, 0);
        }

        var sorted = values.ToArray();
        Array.Sort(sorted);
        var sum = 0.0;
        foreach (var v in sorted)
        {
            sum += v;
        }

        var p50 = sorted[(sorted.Length - 1) / 2];
        var p95 = sorted[(int)Math.Ceiling(0.95 * sorted.Length) - 1];
        json.WriteNumber("p50"u8, p50);
        json.WriteNumber("p95"u8, p95);
        json.WriteNumber("mean"u8, sum / sorted.Length);
        json.WriteNumber("max"u8, sorted[^1]);
        json.WriteEndObject();
        return (p50, p95);
    }
}
