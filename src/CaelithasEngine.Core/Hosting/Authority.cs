using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using Arch.Core;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Logging;
using CaelithasEngine.Core.Time;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Hosting;

/// <summary>The Authority in this process: it owns the authoritative World and runs the Tick Systems each Tick.</summary>
/// <remarks>
/// <para>
/// Created by <see cref="CoreFeatures.UseAuthority"/>; game code reaches it as <c>game.Authority</c>. Until
/// <see cref="EngineApp.Run"/>, the thread that built the app owns the World: Features add Tick Systems and entities in
/// <c>Start</c>. <see cref="EngineApp.Run"/> hands the World to the Authority thread, which runs Ticks paced by a
/// <see cref="TickClock"/> until <see cref="GameContext.RequestStop"/>.
/// </para>
/// <para>
/// While catch-up Ticks are pending, from a batch of more than one due Tick until a batch of one or a wait, it holds
/// <see cref="GameContext.Generation"/>: no new Generation run starts, so background work never deepens the lag. An
/// Authority still behind after a second of Ticks lets Generation go on until it catches up, so a Tick that always
/// overruns never starves the world's content.
/// </para>
/// <para>
/// A stop request lets the current Tick finish and runs no more. A Tick System that throws ends the run, and
/// <see cref="EngineApp.Run"/> rethrows its exception. Disposing disposes the Tick Systems in reverse order of adding,
/// then the World.
/// </para>
/// </remarks>
public sealed partial class Authority : IDisposable
{
    private const int Idle = 0;
    private const int Ticking = 1;
    private const int Running = 2;

    private readonly GameContext _game;
    private readonly ILogger _logger;
    private readonly List<ITickSystem> _systems = [];
    private readonly List<string> _systemNames = [];
    private readonly long _tickLimit;
    private readonly bool _runsSteps;
    private readonly Wake _wake = new();
    private Thread? _thread;
    private ExceptionDispatchInfo? _failure;
    private int _state;
    private long _catchUpTicks;
    private int _heldTicks;
    private bool _holding;
    private bool _holdSpent;
    private bool _disposed;

    internal Authority(GameContext game, AuthoritySettings settings, long tickLimit, ILogger logger)
    {
        _game = game;
        _logger = logger;
        _tickLimit = tickLimit;
        _runsSteps = (game.Roles & ProcessRoles.Client) == 0;
        TicksPerSecond = settings.TicksPerSecond;
        MaxCatchUpTicks = settings.MaxCatchUpTicks;
        TickDuration = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / TicksPerSecond);
        World = World.Create();
    }

    /// <summary>The authoritative World. Touch it only from Tick Systems, or before <see cref="EngineApp.Run"/>.</summary>
    public World World { get; }

    /// <summary>How many Ticks have run, which is also the number of the next Tick.</summary>
    public long TicksRun { get; private set; }

    /// <summary>The Tick rate, from <see cref="AuthoritySettings"/>.</summary>
    public int TicksPerSecond { get; }

    /// <summary>The most Ticks run at once to catch up after a hitch, from <see cref="AuthoritySettings"/>.</summary>
    public int MaxCatchUpTicks { get; }

    /// <summary>Ticks run so far to catch up: every Tick of a batch after its first. Safe to read from any thread.</summary>
    public long CatchUpTicks => Interlocked.Read(ref _catchUpTicks);

    /// <summary>The fixed length of one Tick, rounded down to a <see cref="TimeSpan"/> tick.</summary>
    public TimeSpan TickDuration { get; }

    /// <summary>Adds a Tick System that runs each Tick after those added before it.</summary>
    /// <exception cref="InvalidOperationException">Ticks are running: add Tick Systems in a Feature's <c>Start</c> or between Ticks.</exception>
    public void Add(ITickSystem system)
    {
        ArgumentNullException.ThrowIfNull(system);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Volatile.Read(ref _state) != Idle)
        {
            throw new InvalidOperationException(
                "Can't add a Tick System while Ticks run. Add Tick Systems in a Feature's Start, before EngineApp.Run().");
        }

        _systems.Add(system);
        _systemNames.Add(RunStep.NameOf(system));
    }

    /// <summary>Runs up to <paramref name="count"/> Ticks now on the calling thread, stopping early on a stop request.</summary>
    /// <remarks>For hosts that pace Ticks themselves, such as <c>TestHost</c> and benchmarks. A game calls
    /// <see cref="EngineApp.Run"/>. More than one Tick is a catch-up: <see cref="GameContext.Generation"/> is held until
    /// the last has run.</remarks>
    /// <returns>The number of Ticks that ran.</returns>
    /// <exception cref="InvalidOperationException">Ticks already run elsewhere: inside a Tick, or on the Authority thread.</exception>
    [HotPath]
    public int RunTicks(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ObjectDisposedException.ThrowIf(_disposed, this);
        Enter(Ticking);
        try
        {
            HoldWhileBehind(count);
            return RunTicksCore(count, _game.Time.GetTimestamp());
        }
        finally
        {
            HoldWhileBehind(0);
            Volatile.Write(ref _state, Idle);
        }
    }

    /// <summary>Stops the Tick loop if it runs, then disposes the Tick Systems in reverse order of adding, then the World.</summary>
    [SuppressMessage("Design", "CA1031", Justification = "Rethrown after every Tick System had its chance to dispose.")]
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _game.RequestStop();
        if (_thread is { } thread && thread != Thread.CurrentThread)
        {
            thread.Join();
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
        World.Dispose();
        failure?.Throw();
    }

    // Runs the Tick loop on the Authority thread until a stop request, and blocks the caller until it ends.
    internal void Run()
    {
        StartThread();
        Join();
    }

    // Starts the Authority thread, which runs Ticks until a stop request. Join waits for it.
    [SuppressMessage("Design", "CA1031", Justification = "Rethrown on the joining thread, as a Tick System's exception ends the run.")]
    internal void StartThread()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Enter(Running);
        _failure = null;
        _wake.Begin();
        _thread = new Thread(() =>
        {
            try
            {
                Loop();
            }
            catch (Exception exception)
            {
                _game.RunLog.Crash(exception);
                LogTickFailed(_logger, exception, TicksRun);
                _failure = ExceptionDispatchInfo.Capture(exception);
                _game.RequestStop();
            }
            finally
            {
                _wake.End();
            }
        })
        {
            Name = "Authority",
            IsBackground = true,
        };
        _thread.Start();
    }

    // Counts Ticks anew from a time on the game's clock. The Frame's thread asks for it while the stepped clock still
    // stands at that time, before its first move: then whoever sees the clock moved also finds the restart (see Loop).
    [HotPath]
    internal void RestartFrom(long timestamp)
    {
        if (_thread is not null)
        {
            _wake.RestartFrom(timestamp);
        }
    }

    // Waits until the Authority thread has run every Tick due by a time on the game's clock, which must stand still
    // meanwhile. Returns at once when no such thread runs, and as soon as it ends.
    [HotPath]
    internal void CatchUp(long timestamp)
    {
        if (_thread is not null)
        {
            _wake.CatchUp(timestamp);
        }
    }

    // Waits for the Authority thread to end, then rethrows a Tick System's exception.
    internal void Join()
    {
        try
        {
            _thread?.Join();
        }
        finally
        {
            _thread = null;
            Volatile.Write(ref _state, Idle);
        }

        _failure?.Throw();
    }

    private void Loop()
    {
        var clock = new TickClock(_game.Time, TicksPerSecond, MaxCatchUpTicks);
        var wake = _wake;
        using var timer = _game.Time.CreateTimer(static state => ((Wake)state!).Set(), wake, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        using var onStop = _game.Stopping.UnsafeRegister(static state => ((Wake)state!).Set(), wake);
        LogRunning(_logger, TicksPerSecond, MaxCatchUpTicks);
        try
        {
            while (!_game.Stopping.IsCancellationRequested)
            {
                // The time first, then the restart, as the Frame's thread asks for the restart and then moves the clock. The
                // other way round, a Tick that the first step made due could run before the restart and again after it.
                var now = _game.Time.GetTimestamp();
                if (wake.TakeRestart() is { } from)
                {
                    clock.Restart(from);

                    // The time read before may still be the real clock's, ahead of the stepped one.
                    now = _game.Time.GetTimestamp();
                }

                var due = clock.TakeTicksDueAt(now);
                if (due > 0)
                {
                    // Held across back-to-back catch-up batches, released by the first batch of one Tick.
                    HoldWhileBehind(due);
                    RunTicksCore(due, clock.DueTimestamp);
                    continue;
                }

                HoldWhileBehind(0);
                wake.Reached(clock.LastTimestamp);
                timer.Change(clock.UntilNextTick(), Timeout.InfiniteTimeSpan);
                wake.Wait();
            }
        }
        finally
        {
            HoldWhileBehind(0);
        }

        LogStopped(_logger, TicksRun, clock.TicksDropped);
    }

    [HotPath]
    private int RunTicksCore(int count, long lastDue)
    {
        var frequency = _game.Time.TimestampFrequency;
        var step = _game.RunLog.Tick;
        var ran = 0;
        while (ran < count && !_game.Stopping.IsCancellationRequested)
        {
            step.Begin(TicksRun);
            if (_runsSteps)
            {
                // Without a client, the Scripted Run's steps run before each Tick.
                step.Enter("Scripted Run");
                _game.ScriptedRun.Advance();
            }

            var tick = new TickContext(_game, World, TicksRun, TickDuration, lastDue - ((count - 1 - ran) * frequency / TicksPerSecond));
            for (var i = 0; i < _systems.Count; i++)
            {
                step.Enter(_systemNames[i]);
                _systems[i].Tick(in tick);
            }

            TicksRun++;
            ran++;
            if (TicksRun == _tickLimit)
            {
                _game.RequestStop();
            }
        }

        return ran;
    }

    // Holds Generation from a batch of more than one due Tick (catch-up Ticks pending) until a batch of at most one, for
    // at most a second of Ticks in a row, and counts the catch-up Ticks.
    [HotPath]
    private void HoldWhileBehind(int due)
    {
        var behind = due > 1;
        if (behind)
        {
            Interlocked.Add(ref _catchUpTicks, due - 1);
            _heldTicks += due;
            if (_heldTicks > TicksPerSecond)
            {
                _holdSpent = true;
            }
        }
        else
        {
            _heldTicks = 0;
            _holdSpent = false;
        }

        var hold = behind && !_holdSpent;
        if (hold != _holding)
        {
            _holding = hold;
            _game.Generation.Hold(hold);
        }
    }

    private void Enter(int state)
    {
        if (Interlocked.CompareExchange(ref _state, state, Idle) != Idle)
        {
            throw new InvalidOperationException(
                "Ticks already run elsewhere: inside a Tick, or on the Authority thread after EngineApp.Run(). Run Ticks from one place.");
        }
    }

    [LoggerMessage(1, LogLevel.Information, "Ticking at {TicksPerSecond} Hz, catching up at most {MaxCatchUpTicks} Ticks")]
    private static partial void LogRunning(ILogger logger, int ticksPerSecond, int maxCatchUpTicks);

    [LoggerMessage(2, LogLevel.Information, "Stopped after {TicksRun} Ticks; {TicksDropped} dropped by capped catch-up")]
    private static partial void LogStopped(ILogger logger, long ticksRun, long ticksDropped);

    [LoggerMessage(3, LogLevel.Error, "Tick {Tick} failed; the Authority stopped")]
    private static partial void LogTickFailed(ILogger logger, Exception exception, long tick);

    // Wakes the Authority thread when a Tick is due or a stop is requested, and tells a Frame that waits how far its Ticks
    // have come. Nothing to dispose, so a late timer callback after the loop ended is harmless.
    private sealed class Wake
    {
        // Monitor.Wait needs an object, not a System.Threading.Lock.
        private readonly object _gate = new();
        private bool _set;
        private bool _runs;
        private long _reached;
        private long? _restart;

        // Before the thread starts, so that a Frame that waits at once waits for it.
        public void Begin()
        {
            lock (_gate)
            {
                (_runs, _reached, _restart) = (true, long.MinValue, null);
            }
        }

        public long? TakeRestart()
        {
            lock (_gate)
            {
                var restart = _restart;
                _restart = null;
                return restart;
            }
        }

        // The thread has run every Tick due by then.
        public void Reached(long timestamp)
        {
            lock (_gate)
            {
                // Not from before a restart that the thread hasn't seen yet.
                if (_restart is null)
                {
                    _reached = timestamp;
                }

                Monitor.PulseAll(_gate);
            }
        }

        public void End()
        {
            lock (_gate)
            {
                _runs = false;
                Monitor.PulseAll(_gate);
            }
        }

        // From the Frame's thread, as CatchUp.
        public void RestartFrom(long timestamp)
        {
            lock (_gate)
            {
                // What was reached on the real clock doesn't count: a stepped one may start behind it.
                (_restart, _reached) = (timestamp, long.MinValue);
            }
        }

        public void CatchUp(long timestamp)
        {
            lock (_gate)
            {
                _set = true;
                Monitor.PulseAll(_gate);
                while (_runs && _reached < timestamp)
                {
                    Monitor.Wait(_gate);
                }
            }
        }

        public void Set()
        {
            lock (_gate)
            {
                _set = true;
                Monitor.PulseAll(_gate);
            }
        }

        public void Wait()
        {
            lock (_gate)
            {
                while (!_set)
                {
                    Monitor.Wait(_gate);
                }

                _set = false;
            }
        }
    }
}

/// <summary>Core's services on the <see cref="GameContext"/>.</summary>
public static class CoreServices
{
    extension(GameContext game)
    {
        /// <summary>The Authority in this process. Get it in a Feature's <c>Start</c> and keep it; don't look it up per Tick.</summary>
        /// <exception cref="InvalidOperationException">The app hosts no Authority.</exception>
        public Authority Authority => game.Services.TryGet<Authority>(out var authority)
            ? authority
            : throw new InvalidOperationException(
                "The app hosts no Authority. Call builder.UseAuthority() or builder.UseServerDefaults(), and require AuthorityFeature in Validate.");

        /// <summary>The client in this process, which runs Frames. Get it in a Feature's <c>Start</c> and keep it.</summary>
        /// <exception cref="InvalidOperationException">The app runs no client.</exception>
        public Client Client => game.Services.TryGet<Client>(out var client)
            ? client
            : throw new InvalidOperationException(
                "The app runs no client. Call builder.UseClient(...), and require ClientFeature in Validate.");
    }
}
