using System.Runtime.InteropServices;
using CaelithasEngine.Core.Hosting;
using CaelithasKingdoms;
using Microsoft.Extensions.Logging;

[module: System.Runtime.CompilerServices.SkipLocalsInit]

// The headless Dedicated Server: an Authority that ticks the Kingdoms rules at 30 Hz until it is told to stop.
//   --ticks N   stop by itself after N Ticks (smoke tests)
//   --wait N --quit --timeout S   Scripted Run steps: exit 0 passed, 1 a step failed, 2 timed out, 3 crashed
//   Ctrl+C or SIGTERM   finish the current Tick, then exit with code 0
// Settings: defaults in code, overridden by the optional server.json in the working directory.
using var app = EngineApp.CreateBuilder(args)
    .SettingsFile("server.json")
    .UseServerDefaults()
    .UseKingdoms()
    .Build();

var logger = app.Context.Logging.CreateLogger("CaelithasKingdoms.DedicatedServer");
ServerLog.Starting(logger, KingdomsInfo.Title);

using var onInterrupt = StopOn(PosixSignal.SIGINT);
using var onTerminate = StopOn(PosixSignal.SIGTERM);
var exitCode = app.Run();

ServerLog.Stopped(logger, app.Context.Authority.TicksRun);
return exitCode;

// Turns a signal into a stop request. The loop wakes at once, so the stop takes at most one Tick.
PosixSignalRegistration StopOn(PosixSignal signal) => PosixSignalRegistration.Create(signal, context =>
{
    context.Cancel = true;
    ServerLog.StopRequested(logger, signal);
    app.Context.RequestStop();
});

internal static partial class ServerLog
{
    [LoggerMessage(1, LogLevel.Information, "{Title} Dedicated Server starting; Ctrl+C or SIGTERM stops it")]
    public static partial void Starting(ILogger logger, string title);

    [LoggerMessage(2, LogLevel.Information, "Received {Signal}; stopping after the current Tick")]
    public static partial void StopRequested(ILogger logger, PosixSignal signal);

    [LoggerMessage(3, LogLevel.Information, "Dedicated Server stopped after {Ticks} Ticks")]
    public static partial void Stopped(ILogger logger, long ticks);
}
