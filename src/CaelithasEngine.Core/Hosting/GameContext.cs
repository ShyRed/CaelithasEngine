using System.Diagnostics.CodeAnalysis;
using Brutal.Concurrency.Jobs;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Logging;
using CaelithasEngine.Core.Settings;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Hosting;

/// <summary>What Features and game code may use for the app's whole life: arguments, time, logging, services and schedulers.</summary>
/// <remarks>
/// The engine has no static mutable state: everything a callback may use comes through this or the <see cref="TickContext"/>.
/// A package exposes its services as extension members on this type, so game code reads <c>game.Audio</c> rather than
/// <c>game.Services.Get&lt;…&gt;()</c>.
/// </remarks>
[SuppressMessage("Design", "CA1001", Justification = "The stop source holds nothing to release: no timer, and its wait handle is never read. Left undisposed, a late signal handler can still call RequestStop.")]
public sealed class GameContext
{
    private readonly CancellationTokenSource _stop = new();
    private readonly JobScheduler? _simulation;
    private readonly JobScheduler? _frame;

    internal GameContext(
        IReadOnlyList<string> args,
        TimeProvider time,
        ILoggerFactory logging,
        RunLog runLog,
        AppSettings settings,
        ProcessRoles roles,
        JobScheduler? simulation,
        JobScheduler? frame,
        GenerationPool generation)
    {
        Args = args;
        Clock = new FrameClock(time);
        Time = Clock;
        Logging = logging;
        RunLog = runLog;
        Settings = settings;
        Roles = roles;
        _simulation = simulation;
        _frame = frame;
        Generation = generation;
        ScriptedRun = new ScriptedRun(this, logging.CreateLogger("CaelithasEngine.ScriptedRun"));
    }

    /// <summary>The command-line arguments the app was created with.</summary>
    public IReadOnlyList<string> Args { get; }

    /// <summary>The game's clock: the app's time source (<see cref="TimeProvider.System"/> in a game, a fake in tests), or a clock that moves a fixed step each Frame while <see cref="Client.FixedFrameStep"/> is set.</summary>
    /// <remarks>Timers and <see cref="TimeProvider.GetUtcNow"/> always come from the app's time source.</remarks>
    public TimeProvider Time { get; }

    // The clock behind Time, which the client steps.
    internal FrameClock Clock { get; }

    /// <summary>The app's one logger factory. BRUTAL's own messages arrive in it under <c>Brutal.*</c> categories.</summary>
    public ILoggerFactory Logging { get; }

    /// <summary>This run's log file and Crash Report: tell it facts, such as the Graphics Quality, that help to read them.</summary>
    /// <remarks>Files or not, it is always there (<see cref="EngineAppBuilder.RunLog"/>).</remarks>
    public RunLog RunLog { get; }

    /// <summary>The app's settings, loaded before any Feature starts. Features take their sections in <c>Start</c>.</summary>
    public AppSettings Settings { get; }

    /// <summary>What this process runs, from the Features in use.</summary>
    public ProcessRoles Roles { get; }

    /// <summary>The Scripted Run's steps from the command line. Features add their own steps to it in <c>Start</c>.</summary>
    public ScriptedRun ScriptedRun { get; }

    /// <summary>The services the Features started.</summary>
    public EngineServices Services { get; } = new();

    /// <summary>Cancelled once a stop is requested. Ticks check it, and edges such as HTTP calls can pass it on.</summary>
    public CancellationToken Stopping => _stop.Token;

    /// <summary>Asks the app to stop: the current Tick finishes, no more run, and <see cref="EngineApp.Run"/> returns.</summary>
    /// <remarks>Safe from any thread, such as a signal handler, and from inside a Tick. Asking again does nothing.</remarks>
    /// <example>
    /// <code>
    /// using var stopOnCtrlC = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal =>
    /// {
    ///     signal.Cancel = true;
    ///     app.Context.RequestStop();
    /// });
    /// app.Run();
    /// </code>
    /// </example>
    public void RequestStop() => _stop.Cancel();

    /// <summary>The Authority's worker scheduler, for Tick jobs. Owned by the Authority thread.</summary>
    /// <exception cref="InvalidOperationException">The app hosts no Authority.</exception>
    public JobScheduler Simulation => _simulation ?? throw new InvalidOperationException(
        "The app hosts no Authority, so it has no Simulation scheduler. Call builder.UseAuthority() or builder.UseServerDefaults().");

    /// <summary>The Generation pool: the threads every Generator, Surface Chunk and Scatter Node runs on, with one
    /// priority order, sized by the core split (<see cref="WorkerOptions"/>). Its threads start with the first request.</summary>
    /// <remarks>The Authority holds it while catch-up Ticks are pending. The client sets
    /// <see cref="GenerationPool.Boosted"/> in menus and while paused.</remarks>
    public GenerationPool Generation { get; }

    /// <summary>The client's worker scheduler, for Frame jobs. Owned by the main thread.</summary>
    /// <exception cref="InvalidOperationException">The app runs no client.</exception>
    public JobScheduler Frame => _frame ?? throw new InvalidOperationException(
        "The app runs no client, so it has no Frame scheduler. Use a client Feature, one whose Roles include ProcessRoles.Client.");
}
