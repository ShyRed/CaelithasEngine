using System.Diagnostics.CodeAnalysis;
using Brutal.Concurrency.Jobs;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Logging;
using CaelithasEngine.Core.Settings;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Hosting;

/// <summary>A built app: its Features have started, and <see cref="Context"/> holds what they made.</summary>
/// <remarks>
/// The host owns the app's logger factory, BRUTAL's log routing and the worker schedulers. It creates the
/// <see cref="GameContext.Simulation"/> scheduler when a Feature hosts the Authority and the <see cref="GameContext.Frame"/>
/// scheduler when one runs a client, splitting the cores between them (<see cref="WorkerOptions"/>).
/// </remarks>
/// <example>
/// <code>
/// using var app = EngineApp.CreateBuilder(args)
///     .UseServerDefaults()
///     .Build();
/// </code>
/// </example>
public sealed partial class EngineApp : IDisposable
{
    // The host's steps while Frames and Ticks may run, whose own steps then tell more.
    internal const string BuiltStep = "built";
    internal const string RunningStep = "running";

    private readonly ILoggerFactory _loggerFactory;
    private readonly IDisposable _brutalLogRoute;
    private readonly ILogger _logger;
    private bool _disposed;

    private EngineApp(GameContext context, ILoggerFactory loggerFactory, IDisposable brutalLogRoute)
    {
        Context = context;
        _loggerFactory = loggerFactory;
        _brutalLogRoute = brutalLogRoute;
        _logger = loggerFactory.CreateLogger("CaelithasEngine.Host");
    }

    /// <summary>What the app's Features and game code use: arguments, time, logging, services and schedulers.</summary>
    public GameContext Context { get; }

    /// <summary>Starts building an app from the command-line <paramref name="args"/>.</summary>
    public static EngineAppBuilder CreateBuilder(string[] args) => new(args);

    /// <summary>Runs the app until a stop is requested: Frames on the calling thread if it is a client, Ticks on the Authority thread.</summary>
    /// <remarks>
    /// <para>
    /// A client runs Frames back to back on the calling thread, which must be the main thread, while the Authority (if the
    /// app hosts one) ticks on its own thread. A Dedicated Server's calling thread just waits for the Authority.
    /// <see cref="GameContext.RequestStop"/> from any thread ends the run within one Frame or Tick, and so do <c>--frames N</c>
    /// and <c>--ticks N</c> on the command line.
    /// </para>
    /// <para>
    /// Returns the <see cref="ExitCode"/> for <c>Main</c> to return: 0 after a normal stop, or what the
    /// <see cref="GameContext.ScriptedRun"/>'s steps ended with. If a Frame or Tick System throws, the run ends and its
    /// exception is rethrown here, the Frame's first; during a Scripted Run (steps or <c>--timeout</c> on the command line)
    /// it is logged and the run returns <see cref="ExitCode.Crashed"/> instead.
    /// </para>
    /// </remarks>
    /// <returns>The process exit code: 0 passed, 1 a step failed, 2 timed out, 3 crashed.</returns>
    /// <exception cref="InvalidOperationException">The app hosts neither a client nor an Authority, or it already runs.</exception>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args).UseServerDefaults().Build();
    /// using var stopOnCtrlC = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal =>
    /// {
    ///     signal.Cancel = true;
    ///     app.Context.RequestStop();
    /// });
    /// return app.Run();
    /// </code>
    /// </example>
    [SuppressMessage("Design", "CA1031", Justification = "A Scripted Run reports a crash through its exit code; the client or Authority logged the exception.")]
    public int Run()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var hasAuthority = Context.Services.TryGet<Authority>(out var authority);
        var hasClient = Context.Services.TryGet<Client>(out var client);
        if (!hasClient && !hasAuthority)
        {
            throw new InvalidOperationException(
                "The app has nothing to run: it hosts no Authority and runs no client. Call builder.UseServerDefaults(), builder.UseAuthority() or builder.UseClient(...) before Build().");
        }

        Context.RunLog.EnterApp(RunningStep);
        try
        {
            if (!hasClient)
            {
                authority!.Run();
            }
            else
            {
                RunClient(client!, authority);
            }
        }
        catch (Exception) when (Context.ScriptedRun.IsActive)
        {
            return Context.ScriptedRun.Crash();
        }
        finally
        {
            Context.RunLog.EnterApp("stopped");
        }

        return Context.ScriptedRun.Finish();
    }

    private void RunClient(Client client, Authority? authority)
    {
        authority?.StartThread();
        try
        {
            client.Run();
        }
        catch
        {
            StopAuthority(authority, frameFailed: true);
            throw;
        }

        StopAuthority(authority, frameFailed: false);
    }

    [SuppressMessage("Design", "CA1031", Justification = "A Frame's exception is already on its way out and wins over the Tick's.")]
    private void StopAuthority(Authority? authority, bool frameFailed)
    {
        Context.RequestStop();
        try
        {
            authority?.Join();
        }
        catch (Exception) when (frameFailed)
        {
        }
    }

    /// <summary>Requests a stop, waits for a running Frame to end, then disposes the services in reverse order of adding, then ends logging.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            Context.RequestStop();

            // Run() may still be in a Frame on the main thread; disposing the Platform under it would pull SDL away mid-poll.
            if (Context.Services.TryGet<Client>(out var client))
            {
                client.WaitForFrames();
            }

            Context.Services.DisposeAll(Context.RunLog);

            // After every service: they cancel their requests on it when disposed.
            Context.Generation.Dispose();
            LogStopped(_logger);
        }
        finally
        {
            _brutalLogRoute.Dispose();
            _loggerFactory.Dispose();
            Context.RunLog.Close();
        }
    }

    internal static EngineApp Start(EngineAppBuilder builder, Feature[] order, ProcessRoles roles, Action<ILoggingBuilder>? configureLogging)
    {
        var (simulationWorkers, frameWorkers) = builder.Workers.Split(roles);
        var simulation = simulationWorkers > 0 ? new JobScheduler((uint)simulationWorkers, "Simulation", builder.Workers.Priority) : null;
        var frame = frameWorkers > 0 ? new JobScheduler((uint)frameWorkers, "Frame", builder.Workers.Priority) : null;
        var (generationThreads, boostedThreads, groundThreads) = builder.Workers.GenerationSplit(roles);
        var generation = new GenerationPool(new GenerationPoolOptions
        {
            Threads = generationThreads,
            BoostedThreads = boostedThreads,
            GroundThreads = groundThreads,
            Priority = builder.Workers.Priority,
            Time = builder.Time,
        });

        var runLog = RunLog.Open(CommandLine.RunLog(builder.Args, builder.RunLog), AppDomain.CurrentDomain.FriendlyName, builder.Args, builder.Time, out var notice);
        var loggerFactory = LoggerFactory.Create(logging =>
        {
            logging.AddConsole();
            configureLogging?.Invoke(logging);
            if (runLog.Path is not null)
            {
                // Last, so a game's ClearProviders() keeps the file; builder.RunLog turns it off.
                logging.AddProvider(new RunLogProvider(runLog));
            }
        });
        runLog.Start(loggerFactory.CreateLogger("CaelithasEngine.RunLog"), notice);
        var settings = new AppSettings(builder.SettingsStore, loggerFactory.CreateLogger("CaelithasEngine.Settings"));
        var context = new GameContext(builder.Args, builder.Time, loggerFactory, runLog, settings, roles, simulation, frame, generation);
        var app = new EngineApp(context, loggerFactory, BrutalLogRouting.RouteTo(loggerFactory));
        try
        {
            foreach (var feature in order)
            {
                runLog.EnterApp("starting", feature.UseCall);
                feature.Start(context);
            }

            context.ScriptedRun.Parse(context.Args);
            if (context.ScriptedRun.Input is { } scripted)
            {
                // After every Feature's sources, so scripted events follow the real ones of the same Frame.
                context.Client.AddSource(scripted);
            }
        }
        catch (Exception exception)
        {
            runLog.Crash(exception);
            app.Dispose();
            throw;
        }

        runLog.EnterApp(BuiltStep);
        LogStarted(app._logger, string.Join(", ", Array.ConvertAll(order, static feature => feature.UseCall)), roles, simulationWorkers, frameWorkers, generationThreads, groundThreads, boostedThreads);
        return app;
    }

    [LoggerMessage(1, LogLevel.Information, "Started with {Features}; roles {Roles}; {SimulationWorkers} Simulation and {FrameWorkers} Frame workers; {GenerationThreads} Generation threads, {GroundThreads} of them kept for Surface Chunks, {BoostedThreads} in menus")]
    private static partial void LogStarted(ILogger logger, string features, ProcessRoles roles, int simulationWorkers, int frameWorkers, int generationThreads, int groundThreads, int boostedThreads);

    [LoggerMessage(2, LogLevel.Information, "Stopped")]
    private static partial void LogStopped(ILogger logger);
}
