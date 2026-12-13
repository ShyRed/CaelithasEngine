using System.Collections.Concurrent;
using CaelithasEngine.Core.Analysis;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Assets;

/// <summary>Counts of the <see cref="AssetLibrary"/>'s loads, for a Debug View and tests.</summary>
public readonly record struct AssetStats
{
    /// <summary>Assets whose data arrived.</summary>
    public int Loaded { get; init; }

    /// <summary>Loads still on a worker or waiting for <see cref="AssetLibrary.Apply"/>.</summary>
    public int Pending { get; init; }

    /// <summary>Assets that are missing, failed to load or have an invalid name, and so show their fallback for good.</summary>
    public int Fallbacks { get; init; }
}

/// <summary>Loads Assets by name: <c>game.Assets</c>. A load returns a <see cref="Handle{T}"/> at once and fills it later.</summary>
/// <remarks>
/// <para>
/// Loads run on Streaming workers: the first <see cref="IAssetSource"/> that has the name gives the bytes, and the
/// type's <see cref="IAssetLoader{T}"/> decodes them. Finished loads wait in a queue until the owner thread calls
/// <see cref="Apply"/>, once per Frame, which hands the data to the handles.
/// </para>
/// <para>
/// A missing Asset, bad bytes or an invalid name never throw: the handle keeps its fallback, one warning names the
/// Asset and its source, and <see cref="AssetStats.Fallbacks"/> counts it. Not thread safe apart from handles:
/// the main thread owns the library.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var title = game.Assets.Load&lt;Font&gt;("fonts/title.ttf"); // a handle at once, showing the default font
/// game.Assets.Apply();                                      // each Frame: finished loads reach their handles
/// </code>
/// </example>
public sealed partial class AssetLibrary : IDisposable
{
    private const int WorkerCount = 2;

    private readonly AssetCache _cache;
    private readonly ILogger _logger;
    private readonly StreamingScheduler _workers;
    private readonly Dictionary<Type, object> _loaders = [];
    private readonly Dictionary<string, IAssetWork> _loads = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<IAssetWork> _finished = new();
    private readonly List<IDisposable> _owned = [];
    private IAssetSource[] _sources;
    private ITimer? _sweeps;
    private int _pending;
    private int _loaded;
    private int _fallbacks;

    /// <summary>Creates a library that reads from <paramref name="sources"/>, first match wins.</summary>
    /// <param name="sources">Searched in order: put overrides first and embedded engine Assets last.</param>
    /// <param name="cache">The Asset Cache, for importers and other producers to share.</param>
    /// <param name="logger">Receives one warning per Asset that falls back.</param>
    /// <param name="workerPriority">The Streaming workers' priority: below normal in a game, normal in tests.</param>
    public AssetLibrary(IEnumerable<IAssetSource> sources, AssetCache cache, ILogger logger, ThreadPriority workerPriority = ThreadPriority.BelowNormal)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(logger);
        _sources = [.. sources];
        _cache = cache;
        _logger = logger;
        _workers = new StreamingScheduler(new StreamingOptions { Threads = WorkerCount, Priority = workerPriority });
    }

    /// <summary>The Asset Cache, where producers such as the shader compiler keep what they built.</summary>
    public AssetCache Cache => _cache;

    /// <summary>The Streaming scheduler, for streamed mips, Detail Levels and Surface Chunks: best priority first, within a byte budget.</summary>
    public StreamingScheduler Streaming => _workers;

    /// <summary>What the library loaded so far.</summary>
    public AssetStats Stats => new() { Loaded = _loaded, Pending = Volatile.Read(ref _pending), Fallbacks = _fallbacks };

    /// <summary>Adds a source after the others, so every earlier source overrides it. Call it while the app starts.</summary>
    public void AddSource(IAssetSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Volatile.Write(ref _sources, [.. _sources, source]);
    }

    /// <summary>Lets the library load <typeparamref name="T"/> Assets. The package that owns the type calls it while it starts.</summary>
    /// <exception cref="ArgumentException">A loader for <typeparamref name="T"/> was already added.</exception>
    public void AddLoader<T>(IAssetLoader<T> loader)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(loader);
        if (!_loaders.TryAdd(typeof(T), loader))
        {
            throw new ArgumentException($"Assets of type {typeof(T).Name} already have a loader. Two Features provide one: use only one of them.", nameof(loader));
        }
    }

    /// <summary>Starts loading the Asset called <paramref name="name"/>, or returns the handle of the earlier load.</summary>
    /// <remarks>Load at start-up or on events, not per Frame: the first call for a name allocates.</remarks>
    /// <exception cref="InvalidOperationException">No loader for <typeparamref name="T"/>, or the name was loaded as another type.</exception>
    public Handle<T> Load<T>(string name)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(name);
        if (_loads.TryGetValue(name, out var existing))
        {
            return existing is AssetSlot<T> slot
                ? new Handle<T>(slot)
                : throw new InvalidOperationException(
                    $"The Asset '{name}' was loaded as another type, not {typeof(T).Name}. Load each name as one type.");
        }

        if (!_loaders.TryGetValue(typeof(T), out var loader))
        {
            throw new InvalidOperationException(
                $"There is no loader for {typeof(T).Name} Assets. Use the Feature that provides them, or call game.Assets.AddLoader(…) while starting.");
        }

        // An invalid name loads nothing; it still gets a slot, so it warns once and counts as a fallback.
        _ = AssetName.TryParse(name, out var assetName);
        var created = new AssetSlot<T>(assetName, name, (IAssetLoader<T>)loader);
        _loads.Add(name, created);
        Interlocked.Increment(ref _pending);
        var sources = Volatile.Read(ref _sources);
        _workers.Enqueue(() =>
        {
            created.Run(sources);
            _finished.Enqueue(created);
        });
        return new Handle<T>(created);
    }

    /// <summary>Starts loading the Asset called <paramref name="name"/>, or returns the handle of the earlier load.</summary>
    public Handle<T> Load<T>(AssetName name)
        where T : class => Load<T>(name.Value);

    /// <summary>Hands finished loads to their handles. The Frame calls it once at its start, on the main thread.</summary>
    /// <returns>How many loads finished.</returns>
    [HotPath]
    public int Apply()
    {
        var count = 0;
        while (_finished.TryDequeue(out var load))
        {
            count++;
            Interlocked.Decrement(ref _pending);
            var result = load.Publish(out var reason);
            switch (result)
            {
                case AssetLoadResult.Loaded:
                    _loaded++;
                    break;
                case AssetLoadResult.Missing:
                    _fallbacks++;
                    LogMissing(_logger, load.Requested);
                    break;
                case AssetLoadResult.InvalidName:
                    _fallbacks++;
                    LogInvalidName(_logger, load.Requested);
                    break;
                default:
                    _fallbacks++;
                    LogFailed(_logger, load.Requested, reason);
                    break;
            }
        }

        return count;
    }

    /// <summary>Queues file work that must not hold up a Frame, such as encoding and writing a screenshot, on a Streaming worker.</summary>
    /// <remarks>
    /// The work runs after the loads queued before it and ahead of every <see cref="Streaming"/> request, below normal priority. It gets immutable inputs, touches no world,
    /// GPU or window state, and reports back through something its owner polls, such as a handle. It catches its own
    /// exceptions: one that escapes ends the process. <see cref="Dispose"/> runs every queued item before it returns.
    /// </remarks>
    /// <param name="work">The work, which catches its own exceptions.</param>
    /// <exception cref="ObjectDisposedException">The library is disposed.</exception>
    public void QueueFileWork(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        _workers.Enqueue(work);
    }

    /// <summary>Finishes the queued loads, stops the Streaming workers and closes the Packs <c>UseAssets()</c> opened.</summary>
    public void Dispose()
    {
        _sweeps?.Dispose();
        _workers.Dispose();
        foreach (var owned in _owned)
        {
            owned.Dispose();
        }

        _owned.Clear();
    }

    // Closes a source with the library, such as a Pack the Assets Feature opened.
    internal void Own(IDisposable source) => _owned.Add(source);

    // Sweeps the cache on a Streaming worker now and every interval, so it keeps within its budget.
    internal void SweepCacheEvery(TimeProvider time, TimeSpan interval)
    {
        _sweeps?.Dispose();
        _sweeps = time.CreateTimer(_ => QueueSweep(), null, TimeSpan.Zero, interval);
    }

    private void QueueSweep()
    {
        try
        {
            _workers.Enqueue(_cache.Sweep);
        }
        catch (ObjectDisposedException)
        {
            // A timer tick that raced Dispose.
        }
    }

    [LoggerMessage(1, LogLevel.Warning, "Asset '{Name}' is in no source, so it shows its fallback. Check the name and the assets folder")]
    private static partial void LogMissing(ILogger logger, string name);

    [LoggerMessage(2, LogLevel.Warning, "Asset '{Name}' failed to load, so it shows its fallback: {Reason}")]
    private static partial void LogFailed(ILogger logger, string name, string? reason);

    [LoggerMessage(3, LogLevel.Warning, "'{Name}' is not an Asset name, so it shows its fallback. Names are lower-case, '/'-separated paths such as 'props/barrel.glb'")]
    private static partial void LogInvalidName(ILogger logger, string name);
}
