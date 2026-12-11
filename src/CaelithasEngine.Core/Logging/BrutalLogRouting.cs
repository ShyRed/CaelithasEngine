using Brutal.Logging;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Logging;

/// <summary>Sends BRUTAL's own log messages into the engine's <see cref="ILoggerFactory"/>, under <c>Brutal.*</c> categories.</summary>
/// <remarks>
/// BRUTAL logs through a process-wide <see cref="LogSystem"/> that drops messages until it is initialized. Routing it
/// into the engine's factory gives one set of sinks and one level filter for both. BRUTAL asks the engine's loggers
/// whether a level is enabled, so filtered messages are never formatted. Only one route is active per process.
/// </remarks>
internal static class BrutalLogRouting
{
    /// <summary>Routes BRUTAL's messages to <paramref name="factory"/> until the result is disposed.</summary>
    public static IDisposable RouteTo(ILoggerFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        LogSystem.Initialize(builder => builder
            .ClearProviders()
            .SetMinimumLevel(LogLevel.Trace)
            .AddProvider(new ForwardingProvider(factory)));
        return new Route();
    }

    private sealed class Route : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            LogSystem.Initialize(static builder => builder.ClearProviders());
            LogSystem.IsEnabled = false;
        }
    }

    private sealed class ForwardingProvider(ILoggerFactory target) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) =>
            target.CreateLogger(categoryName.StartsWith("Brutal", StringComparison.Ordinal) ? categoryName : "Brutal." + categoryName);

        public void Dispose()
        {
        }
    }
}
