using Brutal.Concurrency.Jobs;
using CaelithasEngine.Core.Settings;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Hosting;

/// <summary>What Features and game code may use for the app's whole life: arguments, time, logging, services and schedulers.</summary>
/// <remarks>
/// The engine has no static mutable state: everything a callback may use comes through this or the <see cref="TickContext"/>.
/// A package exposes its services as extension members on this type, so game code reads <c>game.Audio</c> rather than
/// <c>game.Services.Get&lt;…&gt;()</c>.
/// </remarks>
public sealed class GameContext
{
    private readonly JobScheduler? _simulation;
    private readonly JobScheduler? _frame;

    internal GameContext(
        IReadOnlyList<string> args,
        TimeProvider time,
        ILoggerFactory logging,
        AppSettings settings,
        ProcessRoles roles,
        JobScheduler? simulation,
        JobScheduler? frame)
    {
        Args = args;
        Time = time;
        Logging = logging;
        Settings = settings;
        Roles = roles;
        _simulation = simulation;
        _frame = frame;
    }

    /// <summary>The command-line arguments the app was created with.</summary>
    public IReadOnlyList<string> Args { get; }

    /// <summary>The app's time source: <see cref="TimeProvider.System"/> in a game, a fake in tests.</summary>
    public TimeProvider Time { get; }

    /// <summary>The app's one logger factory. BRUTAL's own messages arrive in it under <c>Brutal.*</c> categories.</summary>
    public ILoggerFactory Logging { get; }

    /// <summary>The app's settings, loaded before any Feature starts. Features take their sections in <c>Start</c>.</summary>
    public AppSettings Settings { get; }

    /// <summary>What this process runs, from the Features in use.</summary>
    public ProcessRoles Roles { get; }

    /// <summary>The services the Features started.</summary>
    public EngineServices Services { get; } = new();

    /// <summary>The Authority's worker scheduler, for Tick jobs. Owned by the Authority thread.</summary>
    /// <exception cref="InvalidOperationException">The app hosts no Authority.</exception>
    public JobScheduler Simulation => _simulation ?? throw new InvalidOperationException(
        "The app hosts no Authority, so it has no Simulation scheduler. Call builder.UseAuthority() or builder.UseServerDefaults().");

    /// <summary>The client's worker scheduler, for Frame jobs. Owned by the main thread.</summary>
    /// <exception cref="InvalidOperationException">The app runs no client.</exception>
    public JobScheduler Frame => _frame ?? throw new InvalidOperationException(
        "The app runs no client, so it has no Frame scheduler. Use a client Feature, one whose Roles include ProcessRoles.Client.");
}
