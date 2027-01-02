using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Logging;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Hosting;

/// <summary>The client in this process: it runs the Frame on the main thread, from device input to the Frame Systems.</summary>
/// <remarks>
/// <para>
/// Created by <see cref="CoreFeatures.UseClient"/>; game code reaches it as <c>game.Client</c>. Each Frame, in order:
/// runs the <see cref="ScriptedRun"/>'s steps, polls the device event sources in the order they were added (<c>Platform</c>, <see cref="ScriptedInput"/>), updates the Local
/// Player's <see cref="Input"/>, applies finished Asset loads (<see cref="AssetLibrary.Apply"/>), then runs the Frame
/// Systems in the order they were added. Polling, translating and updating allocate nothing.
/// </para>
/// <para>
/// <see cref="EngineApp.Run"/> runs Frames back to back on the thread that calls it, the main thread, until a stop
/// request; the Authority, if the app hosts one, ticks on its own thread meanwhile. Present waits for vsync, so
/// rendering paces the Frames. Tests and benchmarks call <see cref="RunFrame"/> instead.
/// </para>
/// </remarks>
public sealed partial class Client : IDisposable
{
    private const int Idle = 0;
    private const int Running = 1;

    private readonly GameContext _game;
    private readonly ILogger _logger;
    private readonly List<IDeviceEventSource> _sources = [];
    private readonly List<IFrameSystem> _systems = [];
    private readonly List<string> _systemNames = [];
    private readonly DeviceEventBuffer _events = new();
    private readonly ManualResetEventSlim _idle = new(initialState: true);
    private readonly long _frameLimit;
    private AssetLibrary? _assets;
    private Authority? _authority;
    private bool _wasStepping;
    private bool _servicesLookedUp;
    private long _start;
    private TimeSpan _lastTime;
    private int _state;
    private int _frameThread;
    private bool _disposed;

    internal Client(GameContext game, PlayerInput input, long frameLimit, ILogger logger)
    {
        _game = game;
        _logger = logger;
        _frameLimit = frameLimit;
        Input = input;
    }

    /// <summary>The Local Player's Actions. M1 has one Local Player, who owns every device.</summary>
    public PlayerInput Input { get; }

    /// <summary>The device events the current Frame polled, in order, from every source; the last Frame's between Frames.</summary>
    /// <remarks>
    /// For adapters that need raw device input beside Actions, such as the Dear ImGui backend. Gameplay code reads
    /// <see cref="Input"/> instead. Valid until the next Frame polls; reading it allocates nothing.
    /// </remarks>
    public ReadOnlySpan<DeviceEvent> Events => _events.Events;

    /// <summary>
    /// A fixed step the game's clock (<see cref="GameContext.Time"/>) moves at the start of each Frame instead of following
    /// the real clock; <see cref="TimeSpan.Zero"/> (the default) for the real clock.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For a recording, which slows the Frames but must play at real speed: each Frame's <see cref="FrameContext.Delta"/>
    /// is the step, and everything that reads the game's clock (animation, wind, exposure, fades) moves by it. Back at
    /// zero, the clock goes on from where the steps left it, without a jump. Set it on the main thread, in a Frame or
    /// between Frames: the next Frame is the first to step. Every Frame steps, presented or not, so whoever sets it checks
    /// that Frames present, as <c>--record</c> does.
    /// </para>
    /// <para>
    /// An Authority in the same process keeps in step: each Frame waits until it has run every Tick that the step made due, so
    /// a recording shows the same Ticks each time and drops none, up to a step of <see cref="Authority.MaxCatchUpTicks"/>.
    /// Timers, <c>--timeout</c> and costs keep the app's time source. A Generation scheduler given this clock sees no time pass within a Frame, so its integration budget
    /// never runs out and it integrates everything waiting.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The step is negative.</exception>
    public TimeSpan FixedFrameStep
    {
        get => _game.Clock.Step;
        set => _game.Clock.SetStep(value);
    }

    /// <summary>How many Frames have run, which is also the number of the next Frame.</summary>
    public long FramesRun { get; private set; }

    /// <summary>Adds a source of device events, polled each Frame after those added before it.</summary>
    /// <exception cref="InvalidOperationException">Frames are running: add sources in a Feature's <c>Start</c> or between Frames.</exception>
    public void AddSource(IDeviceEventSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ThrowIfRunning("a device event source");
        _sources.Add(source);
    }

    /// <summary>Adds a Frame System that runs each Frame after those added before it.</summary>
    /// <exception cref="InvalidOperationException">Frames are running: add Frame Systems in a Feature's <c>Start</c> or between Frames.</exception>
    public void Add(IFrameSystem system)
    {
        ArgumentNullException.ThrowIfNull(system);
        ThrowIfRunning("a Frame System");
        _systems.Add(system);
        _systemNames.Add(RunStep.NameOf(system));
    }

    /// <summary>Runs one Frame now on the calling thread, which becomes the main thread for it.</summary>
    /// <remarks>For hosts that pace Frames themselves, such as <c>TestHost</c> and benchmarks. A game calls <see cref="EngineApp.Run"/>.</remarks>
    /// <exception cref="InvalidOperationException">Frames already run elsewhere: inside a Frame, or in <see cref="EngineApp.Run"/>.</exception>
    [HotPath]
    public void RunFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Enter();
        try
        {
            RunFrameCore();
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Disposes the Frame Systems in reverse order of adding.</summary>
    [SuppressMessage("Design", "CA1031", Justification = "Rethrown after every Frame System had its chance to dispose.")]
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ExceptionDispatchInfo? failure = null;
        for (var i = _systems.Count - 1; i >= 0; i--)
        {
            try
            {
                (_systems[i] as IDisposable)?.Dispose();
            }
            catch (Exception exception)
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
            }
        }

        _systems.Clear();
        _idle.Dispose();
        failure?.Throw();
    }

    // Runs Frames on the calling thread until a stop request. A Frame System's exception ends the run and is rethrown.
    internal void Run()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Enter();
        LogRunning(_logger, _sources.Count, _systems.Count);
        try
        {
            while (!_game.Stopping.IsCancellationRequested)
            {
                RunFrameCore();
            }
        }
        catch (Exception exception)
        {
            _game.RunLog.Crash(exception);
            LogFrameFailed(_logger, exception, FramesRun);
            throw;
        }
        finally
        {
            Exit();
        }

        LogStopped(_logger, FramesRun);
    }

    [HotPath]
    private void RunFrameCore()
    {
        var step = _game.RunLog.Frame;
        step.Begin(FramesRun);
        var isFirst = !_servicesLookedUp;
        if (isFirst)
        {
            _servicesLookedUp = true;
            _game.Services.TryGet(out _assets);
            _game.Services.TryGet(out _authority);
        }

        var steps = _game.Clock.Step > TimeSpan.Zero;
        if (steps && !_wasStepping)
        {
            // Ticks count from the first step on, so that every recording shows the same ones. Before the clock moves, or the
            // Authority thread could run a Tick for the step, then count anew and run it again.
            _authority?.RestartFrom(_game.Clock.GetTimestamp());
        }

        _wasStepping = steps;
        _game.Clock.BeginFrame();
        if (isFirst)
        {
            _start = _game.Clock.FrameStart;
        }

        var time = _game.Clock.GetElapsedTime(_start, _game.Clock.FrameStart);
        var delta = FramesRun == 0 ? TimeSpan.Zero : time - _lastTime;
        _lastTime = time;
        if (steps)
        {
            // A stepped clock moves only in BeginFrame: the Ticks it made due run now.
            step.Enter("Ticks");
            _authority?.CatchUp(_game.Clock.FrameStart);
        }

        step.Enter("Scripted Run");
        _game.ScriptedRun.Advance();
        step.Enter("input");
        _events.Clear();
        for (var i = 0; i < _sources.Count; i++)
        {
            _sources[i].Poll(_events);
        }

        Input.Update(_events.Events, time);
        step.Enter("Asset loads");
        _assets?.Apply();

        var frame = new FrameContext(_game, Input, FramesRun, time, delta, _game.Clock.FrameStart);
        for (var i = 0; i < _systems.Count; i++)
        {
            step.Enter(_systemNames[i]);
            _systems[i].Frame(in frame);
        }

        FramesRun++;
        if (FramesRun == _frameLimit)
        {
            _game.RequestStop();
        }
    }

    // Waits until no Frame runs, so services can be disposed under none. Returns at once on the Frames' own thread,
    // where a Frame System that disposes the app would otherwise wait for itself.
    internal void WaitForFrames()
    {
        if (_disposed || Volatile.Read(ref _frameThread) == Environment.CurrentManagedThreadId)
        {
            return;
        }

        _idle.Wait();
    }

    private void Enter()
    {
        if (Interlocked.CompareExchange(ref _state, Running, Idle) != Idle)
        {
            throw new InvalidOperationException(
                "Frames already run elsewhere: inside a Frame, or on the main thread in EngineApp.Run(). Run Frames from one place.");
        }

        _idle.Reset();
        Volatile.Write(ref _frameThread, Environment.CurrentManagedThreadId);
    }

    private void Exit()
    {
        Volatile.Write(ref _frameThread, 0);
        Volatile.Write(ref _state, Idle);
        _idle.Set();
    }

    private void ThrowIfRunning(string what)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Volatile.Read(ref _state) != Idle)
        {
            throw new InvalidOperationException(
                $"Can't add {what} while Frames run. Add it in a Feature's Start, before EngineApp.Run(), or between Frames.");
        }
    }

    [LoggerMessage(1, LogLevel.Information, "Running Frames with {Sources} input sources and {Systems} Frame Systems")]
    private static partial void LogRunning(ILogger logger, int sources, int systems);

    [LoggerMessage(2, LogLevel.Information, "Stopped after {FramesRun} Frames")]
    private static partial void LogStopped(ILogger logger, long framesRun);

    [LoggerMessage(3, LogLevel.Error, "Frame {Frame} failed; the client stopped")]
    private static partial void LogFrameFailed(ILogger logger, Exception exception, long frame);
}
