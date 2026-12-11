using Brutal.Concurrency.Jobs;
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

    /// <summary>Runs the app until a stop is requested: the Authority thread runs Ticks while the calling thread waits.</summary>
    /// <remarks>
    /// <see cref="GameContext.RequestStop"/> from any thread ends the run within one Tick, and so does <c>--ticks N</c> on
    /// the command line after N Ticks. If a Tick System throws, the run ends and its exception is rethrown here.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The app hosts no Authority, or it already runs.</exception>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args).UseServerDefaults().Build();
    /// using var stopOnCtrlC = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal =>
    /// {
    ///     signal.Cancel = true;
    ///     app.Context.RequestStop();
    /// });
    /// app.Run();
    /// </code>
    /// </example>
    public void Run()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Context.Services.TryGet<Authority>(out var authority))
        {
            throw new InvalidOperationException(
                "The app has nothing to run: it hosts no Authority. Call builder.UseServerDefaults() or builder.UseAuthority() before Build().");
        }

        authority.Run();
    }

    /// <summary>Requests a stop, then disposes the services in reverse order of adding, then ends logging.</summary>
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
            Context.Services.DisposeAll();
            LogStopped(_logger);
        }
        finally
        {
            _brutalLogRoute.Dispose();
            _loggerFactory.Dispose();
        }
    }

    internal static EngineApp Start(EngineAppBuilder builder, Feature[] order, ProcessRoles roles, Action<ILoggingBuilder>? configureLogging)
    {
        var (simulationWorkers, frameWorkers) = builder.Workers.Split(roles);
        var simulation = simulationWorkers > 0 ? new JobScheduler((uint)simulationWorkers, "Simulation", builder.Workers.Priority) : null;
        var frame = frameWorkers > 0 ? new JobScheduler((uint)frameWorkers, "Frame", builder.Workers.Priority) : null;

        var loggerFactory = LoggerFactory.Create(logging =>
        {
            logging.AddConsole();
            configureLogging?.Invoke(logging);
        });
        var settings = new AppSettings(builder.SettingsStore, loggerFactory.CreateLogger("CaelithasEngine.Settings"));
        var context = new GameContext(builder.Args, builder.Time, loggerFactory, settings, roles, simulation, frame);
        var app = new EngineApp(context, loggerFactory, BrutalLogRouting.RouteTo(loggerFactory));
        try
        {
            foreach (var feature in order)
            {
                feature.Start(context);
            }
        }
        catch
        {
            app.Dispose();
            throw;
        }

        LogStarted(app._logger, string.Join(", ", Array.ConvertAll(order, static feature => feature.UseCall)), roles, simulationWorkers, frameWorkers);
        return app;
    }

    [LoggerMessage(1, LogLevel.Information, "Started with {Features}; roles {Roles}; {SimulationWorkers} Simulation and {FrameWorkers} Frame workers")]
    private static partial void LogStarted(ILogger logger, string features, ProcessRoles roles, int simulationWorkers, int frameWorkers);

    [LoggerMessage(2, LogLevel.Information, "Stopped")]
    private static partial void LogStopped(ILogger logger);
}
