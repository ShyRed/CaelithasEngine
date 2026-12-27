using CaelithasEngine.Core.Assets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Core.Tests.Assets;

// The filesystem is this module's edge, so each test gets its own real temporary folder.
public sealed class AssetCacheTests : IDisposable
{
    private static readonly string[] Names = ["a", "b", "c", "d"];

    private readonly TemporaryFolder _folder = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void TryRead_AfterAWriteInAnEarlierRun_ReturnsTheSameBytes()
    {
        byte[] content = [1, 2, 3, 4, 5];
        Open().Write(Key("a"), content);

        var later = Open();
        var hit = later.TryRead(Key("a"), out var read);

        Assert.True(hit);
        Assert.Equal(content, read);
        Assert.Equal(new AssetCacheStats { Hits = 1 }, later.Stats);
    }

    public enum Damage
    {
        Truncated,
        ContentBitFlipped,
        HeaderBitFlipped,
        ZeroFilled,
        Appended,
        Empty,
        ForeignEntry,
    }

    // Each row is a file a crash, a disk, a user or another key's writer could leave at the entry's path.
    [Theory]
    [InlineData(Damage.Truncated)]
    [InlineData(Damage.ContentBitFlipped)]
    [InlineData(Damage.HeaderBitFlipped)]
    [InlineData(Damage.ZeroFilled)]
    [InlineData(Damage.Appended)]
    [InlineData(Damage.Empty)]
    [InlineData(Damage.ForeignEntry)]
    public void TryRead_DamagedEntry_MissesDiscardsItAndTheRebuiltEntryHits(Damage damage)
    {
        var recorded = new RecordingLoggerProvider();
        var cache = Open(logger: recorded.CreateLogger("Cache"));
        byte[] content = [.. Enumerable.Range(0, 300).Select(i => (byte)i)];
        cache.Write(Key("a"), content);
        cache.Write(Key("b"), [9, 9, 9]);
        var path = EntryPath(Key("a"));
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, damage switch
        {
            Damage.Truncated => bytes[..^1],
            Damage.ContentBitFlipped => Flip(bytes, bytes.Length - 1),
            Damage.HeaderBitFlipped => Flip(bytes, 0),
            Damage.ZeroFilled => new byte[bytes.Length],
            Damage.Appended => [.. bytes, 0],
            Damage.Empty => [],
            _ => File.ReadAllBytes(EntryPath(Key("b"))),
        });

        var missed = !cache.TryRead(Key("a"), out _);
        var discarded = !File.Exists(path);
        cache.Write(Key("a"), content);
        var rebuilt = cache.TryRead(Key("a"), out var read);

        Assert.Equal((true, true, true), (missed, discarded, rebuilt));
        Assert.Equal(content, read);
        Assert.Equal(1, cache.Stats.Discarded);
        Assert.DoesNotContain(recorded.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    // Two game instances, or a game and a cook, build the same entry at once. Same key means same bytes, so the
    // entry must end valid, every read must see either nothing or the whole entry, and no temporary file may stay.
    [Fact]
    public void Write_ManyCachesWritingAndReadingOneKeyAtOnce_EveryReadIsWholeAndOneEntryRemains()
    {
        byte[] content = [.. Enumerable.Range(0, 64 * 1024).Select(i => (byte)(i * 7))];
        var caches = Enumerable.Range(0, 8).Select(_ => Open()).ToArray();
        var torn = 0;

        Parallel.ForEach(caches, cache =>
        {
            for (var i = 0; i < 20; i++)
            {
                cache.Write(Key("shared"), content);
                if (cache.TryRead(Key("shared"), out var read) && !read.AsSpan().SequenceEqual(content))
                {
                    Interlocked.Increment(ref torn);
                }
            }
        });

        Assert.Equal(0, torn);
        Assert.True(Open().TryRead(Key("shared"), out var final));
        Assert.Equal(content, final);
        Assert.Empty(Directory.GetFiles(_folder.Path, "*.tmp", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(new string[0], AssetCacheMode.Normal, true, true)]
    [InlineData(new[] { "--rebuild-cache" }, AssetCacheMode.Rebuild, false, true)]
    [InlineData(new[] { "--no-cache" }, AssetCacheMode.Off, false, false)]
    [InlineData(new[] { "--rebuild-cache", "--no-cache" }, AssetCacheMode.Off, false, false)]
    public void Mode_FromCommandLine_DecidesWhetherOldEntriesHitAndNewOnesAreKept(
        string[] args, AssetCacheMode expectedMode, bool oldEntryHits, bool newEntryKept)
    {
        Open().Write(Key("old"), [1]);

        var mode = AssetCache.ModeFromArgs(args);
        var cache = Open(mode);
        var oldHit = cache.TryRead(Key("old"), out _);
        cache.Write(Key("new"), [2]);
        var newKept = Open().TryRead(Key("new"), out _);

        Assert.Equal((expectedMode, oldEntryHits, newEntryKept), (mode, oldHit, newKept));
    }

    // A cache is disposable: a folder it can't create or write never stops a start. It logs once and runs without.
    [Fact]
    public void Open_FolderCannotBeCreated_RunsWithoutACacheAndLogsOnce()
    {
        var recorded = new RecordingLoggerProvider();
        var blocker = _folder.Combine("file");
        File.WriteAllText(blocker, "a file where the cache folder should be");

        var cache = new AssetCache(new AssetCacheOptions { Directory = Path.Combine(blocker, "cache") }, recorded.CreateLogger("Cache"), _time);
        cache.Write(Key("a"), [1]);
        var hit = cache.TryRead(Key("a"), out _);
        cache.Sweep();

        Assert.Equal((false, false), (cache.IsEnabled, hit));
        Assert.Equal([LogLevel.Warning], recorded.Entries.Select(entry => entry.Level));
    }

    // Least recently used goes first, by the time a run first wrote or read an entry. Entries this run used stay even
    // when their stamp is old, and so do temporary files young enough to belong to a running writer. Files outside the
    // entry layout, such as a game's saves in the same folder, are neither counted nor deleted.
    [Fact]
    public void Sweep_OverBudget_EvictsLeastRecentlyUsedEntriesOnlyAndKeepsWhatThisRunUsed()
    {
        var earlier = Open();
        foreach (var name in Names)
        {
            earlier.Write(Key(name), new byte[1000]);
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        Open().TryRead(Key("a"), out _); // a run after that used a, so a is now the most recently used
        var entrySize = new FileInfo(EntryPath(Key("a"))).Length;
        var foreign = new[] { _folder.Combine("save.dat"), _folder.Combine("generated", "ab", "notes.txt") };
        var oldTemporary = EntryPath(Key("c")) + ".1.1234.tmp";
        foreach (var path in foreign.Append(oldTemporary))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[5000]);
            File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime);
        }

        _time.Advance(TimeSpan.FromHours(2));
        var youngTemporary = EntryPath(Key("d")) + ".2.5678.tmp";
        File.WriteAllBytes(youngTemporary, [1]);
        File.SetLastWriteTimeUtc(youngTemporary, _time.GetUtcNow().UtcDateTime);

        var cache = Open(budget: entrySize * 2);
        cache.TryRead(Key("b"), out _);
        File.SetLastWriteTimeUtc(EntryPath(Key("b")), DateTime.UnixEpoch); // as if the stamp had failed: b is the oldest
        cache.Sweep();

        var kept = Names.Where(name => File.Exists(EntryPath(Key(name))));
        Assert.Equal(["a", "b"], kept);
        Assert.Equal((false, true), (File.Exists(oldTemporary), File.Exists(youngTemporary)));
        Assert.All(foreign, path => Assert.True(File.Exists(path), path));
        Assert.Equal(2, cache.Stats.Evicted);
    }

    // A tour of many bodies in one run: their share holds while it goes on, the one visited again and again stays, and nothing
    // else pays for them.
    [Fact]
    public async Task Write_ManyBodiesInOneRun_KeepsToTheirShareByLastUseAndLeavesTheRestAlone()
    {
        var cache = Open(bodies: 5_000);
        cache.Write(Key("material"), new byte[9000]);
        for (var body = 0; body < 40; body++)
        {
            cache.Write(Key($"{body}", AssetCacheSection.Bodies), new byte[900]);
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.True(cache.TryRead(Key("0", AssetCacheSection.Bodies), out _));
            var files = new DirectoryInfo(_folder.Combine("bodies")).EnumerateFiles("*", SearchOption.AllDirectories).ToArray();
            Assert.InRange(files.Sum(file => file.Length), 1, 5_000);
        }

        Assert.True(cache.TryRead(Key("39", AssetCacheSection.Bodies), out _));
        Assert.False(cache.TryRead(Key("20", AssetCacheSection.Bodies), out _));
        Assert.True(cache.TryRead(Key("material"), out _));

        // A smaller share in a later run is kept from its first sweep on. What it deletes is an ordinary miss to a process that has
        // the same folder open, also while that reads: the right bytes or none, and no warning.
        var recorded = new RecordingLoggerProvider();
        var reader = Open(logger: recorded.CreateLogger("Cache"));
        using var stop = new CancellationTokenSource();
        var reading = Task.Run(
            () =>
            {
                for (var n = 0; !stop.IsCancellationRequested; n++)
                {
                    Assert.True(!reader.TryRead(Key($"{n % 40}", AssetCacheSection.Bodies), out var read) || read.AsSpan().SequenceEqual(new byte[900]));
                }
            },
            TestContext.Current.CancellationToken);
        Eventually.Until(() => reader.Stats.Hits > 20, "the other process to read");
        Open(bodies: 2_000).Sweep();
        var misses = reader.Stats.Misses;
        Eventually.Until(() => reader.Stats.Misses > misses + 40, "it to miss what went");
        stop.Cancel();
        await reading;
        Assert.DoesNotContain(recorded.Entries, entry => entry.Level >= LogLevel.Warning);
        Assert.InRange(Directory.GetFiles(_folder.Combine("bodies"), "*", SearchOption.AllDirectories).Length, 1, 2);
    }

    private AssetCache Open(AssetCacheMode mode = AssetCacheMode.Normal, long budget = 1L << 30, ILogger? logger = null, long bodies = 1L << 30) =>
        new(new AssetCacheOptions { Directory = _folder.Path, Mode = mode, BudgetBytes = budget, BodyBytes = bodies }, logger ?? NullLogger.Instance, _time);

    private static AssetCacheKey Key(string input, AssetCacheSection section = AssetCacheSection.Generated)
    {
        using var builder = new AssetCacheKeyBuilder(section, "test", producerVersion: 1);
        return builder.Add(input).Build();
    }

    private string EntryPath(AssetCacheKey key) => _folder.Combine("generated", key.HashText[..2], key.HashText);

    private static byte[] Flip(byte[] bytes, int index)
    {
        var copy = (byte[])bytes.Clone();
        copy[index] ^= 0x10;
        return copy;
    }
}
