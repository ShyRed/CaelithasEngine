using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using CaelithasEngine.Core.Logging;

namespace CaelithasEngine.Core.Hosting;

/// <summary>The services the app's Features started, one per type.</summary>
/// <remarks>
/// Features add services while they start, and later Features and game code get them by type. Nothing is constructed
/// here: each Feature creates its own services (ADR 0017). Read at start-up, not per Tick: keep what you get.
/// <see cref="EngineApp.Dispose"/> disposes the services in reverse order of adding.
/// </remarks>
public sealed class EngineServices
{
    private readonly Dictionary<Type, object> _byType = [];
    private readonly List<object> _added = [];

    /// <summary>Adds <paramref name="service"/> as the app's <typeparamref name="T"/>.</summary>
    /// <exception cref="ArgumentException">A <typeparamref name="T"/> was already added.</exception>
    public void Add<T>(T service)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(service);
        if (!_byType.TryAdd(typeof(T), service))
        {
            throw new ArgumentException(
                $"The app already has a {typeof(T).Name} service. Two Features provide it: use only one of them.", nameof(service));
        }

        if (!_added.Contains(service))
        {
            _added.Add(service);
        }
    }

    /// <summary>Gets the app's <typeparamref name="T"/>.</summary>
    /// <exception cref="InvalidOperationException">No Feature that started so far added a <typeparamref name="T"/>.</exception>
    public T Get<T>()
        where T : class =>
        TryGet<T>(out var service)
            ? service
            : throw new InvalidOperationException(
                $"The app has no {typeof(T).Name} service. Use the Feature that provides it, and if a Feature needs it while starting, " +
                "require that Feature in Validate so it starts first.");

    /// <summary>Gets the app's <typeparamref name="T"/>, if a Feature added one.</summary>
    public bool TryGet<T>([NotNullWhen(true)] out T? service)
        where T : class
    {
        if (_byType.TryGetValue(typeof(T), out var found))
        {
            service = (T)found;
            return true;
        }

        service = null;
        return false;
    }

    // Disposes every disposable service, newest first, naming each to the Run Log, and rethrows the first failure after
    // trying them all.
    [SuppressMessage("Design", "CA1031", Justification = "Rethrown after every service had its chance to dispose.")]
    internal void DisposeAll(RunLog runLog)
    {
        ExceptionDispatchInfo? failure = null;
        for (var i = _added.Count - 1; i >= 0; i--)
        {
            runLog.EnterApp("disposing", RunStep.NameOf(_added[i]));
            try
            {
                (_added[i] as IDisposable)?.Dispose();
            }
            catch (Exception exception)
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
            }
        }

        _added.Clear();
        _byType.Clear();
        failure?.Throw();
    }
}
