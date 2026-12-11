using CaelithasEngine.Core.Assets;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// A warm start's shader or Generator lookup: one Asset Cache hit on a 64 KiB entry, which opens the file, checks
/// its header and content hash, and stamps its last use. Timed on the machine's temporary folder, so the disk and the
/// operating system's file cache count: compare runs on one machine only.
/// </summary>
internal sealed class AssetCacheHit : Benchmark
{
    private const int EntryBytes = 64 * 1024;

    private string _folder = "";
    private AssetCache? _cache;
    private AssetCacheKey _key;
    private byte[]? _read;

    public override string Name => "AssetCache.Hit64K";

    public override void Setup(BenchContext context)
    {
        var content = new byte[EntryBytes];
        context.Random().NextBytes(content);
        _folder = Path.Combine(Path.GetTempPath(), "caelithas-bench", Guid.NewGuid().ToString("N"));
        _cache = new AssetCache(new AssetCacheOptions { Directory = _folder }, NullLogger.Instance, TimeProvider.System);
        using var builder = new AssetCacheKeyBuilder(AssetCacheSection.Shaders, "bench", producerVersion: 1);
        _key = builder.AddBytes(content).Build();
        _cache.Write(_key, content);
    }

    public override void Invoke()
    {
        if (!_cache!.TryRead(_key, out _read))
        {
            throw new InvalidOperationException("The benchmark's cache entry was not read back. Is the temporary folder writable?");
        }
    }

    public override void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // Left to the system's temporary-folder cleanup.
        }

        base.Dispose();
    }
}
