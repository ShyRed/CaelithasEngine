using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Assets;

/// <summary>How the <see cref="AssetCache"/> treats what is on disk, chosen on the command line.</summary>
public enum AssetCacheMode
{
    /// <summary>Reads and writes entries.</summary>
    Normal,

    /// <summary><c>--rebuild-cache</c>: every read misses, and what is built replaces the old entries.</summary>
    Rebuild,

    /// <summary><c>--no-cache</c>: every read misses and nothing is written.</summary>
    Off,
}

/// <summary>Where the <see cref="AssetCache"/> lives and how big it may grow.</summary>
public sealed record AssetCacheOptions
{
    /// <summary>The cache folder. <see cref="AssetCache.DefaultDirectory"/> gives the usual one for a game.</summary>
    public required string Directory { get; init; }

    /// <summary>Normal, rebuild or off. <see cref="AssetCache.ModeFromArgs"/> reads it from the command line.</summary>
    public AssetCacheMode Mode { get; init; } = AssetCacheMode.Normal;

    /// <summary>The size <see cref="AssetCache.Sweep()"/> trims the cache to. Defaults to 2 GiB.</summary>
    public long BudgetBytes { get; init; } = 2L << 30;

    /// <summary>The most <see cref="AssetCacheSection.Bodies"/> may take of it, kept during a run too, so that a tour of many
    /// bodies pushes out older bodies and costs shaders and materials no more than this. Defaults to 512 MiB.</summary>
    public long BodyBytes { get; init; } = 512L << 20;
}

/// <summary>Counts of what the <see cref="AssetCache"/> did since it opened, for a Debug View and tests.</summary>
public readonly record struct AssetCacheStats
{
    /// <summary>Reads that returned a valid entry.</summary>
    public long Hits { get; init; }

    /// <summary>Reads that found no usable entry, including damaged ones.</summary>
    public long Misses { get; init; }

    /// <summary>Entries written.</summary>
    public long Writes { get; init; }

    /// <summary>Damaged or foreign entries found by a read and deleted.</summary>
    public long Discarded { get; init; }

    /// <summary>Entries deleted to keep within the budget, and generated bodies to keep within their share.</summary>
    public long Evicted { get; init; }
}

/// <summary>Stores built Assets on disk, such as compiled shaders and Generator output, so they are built once.</summary>
/// <remarks>
/// <para>
/// An entry is a file at <c>section/hh/hash</c> with a header that names its key and the hash of its content. A read
/// checks both, and deletes and misses on any doubt: a damaged, truncated or foreign entry is simply rebuilt. A write
/// goes to a temporary file beside the entry, then replaces it in one rename, so a crash never leaves half an entry.
/// Writers of the same key write the same bytes, so concurrent writers, even in other processes, are safe.
/// </para>
/// <para>
/// The cache never fails a start: a folder it cannot create turns it off with one warning, and a write or read that
/// fails later costs only that entry. Thread safe: reads and writes run on workers.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// if (!cache.TryRead(key, out var spirv))
/// {
///     spirv = Compile(source);
///     cache.Write(key, spirv);
/// }
/// </code>
/// </example>
public sealed partial class AssetCache
{
    private const uint Magic = 0x43414543; // "CEAC", little-endian
    private const ushort FormatVersion = 1;
    private const int FixedHeaderLength = 57;
    private const int MaxHeaderLength = FixedHeaderLength + 64;
    private const string TemporarySuffix = ".tmp";
    private const int HashDigits = 32;
    private static readonly TimeSpan TemporaryFileAge = TimeSpan.FromHours(1);

    private readonly string _root;
    private readonly long _budgetBytes;
    private readonly long _bodyBudget;
    private readonly AssetCacheMode _mode;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;

    // When this run used each entry last.
    private readonly ConcurrentDictionary<UInt128, DateTime> _usedThisRun = new();
    private readonly Lock _entryGate = new();
    private int _warned;
    private int _sweeping;

    // What the bodies take, by the last count and what was written since.
    private long _bodyBytes;
    private long _hits;
    private long _misses;
    private long _writes;
    private long _discarded;
    private long _evicted;

    /// <summary>Opens the cache in <see cref="AssetCacheOptions.Directory"/>, creating the folder if needed.</summary>
    /// <param name="options">Where the cache lives, its mode and its budget.</param>
    /// <param name="logger">Receives one warning if the cache can't be used, and details at debug level.</param>
    /// <param name="time">Stamps entries as they are used, for least-recently-used eviction.</param>
    public AssetCache(AssetCacheOptions options, ILogger logger, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentException.ThrowIfNullOrEmpty(options.Directory);
        ArgumentOutOfRangeException.ThrowIfNegative(options.BudgetBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(options.BodyBytes);
        _root = Path.GetFullPath(options.Directory);
        _budgetBytes = options.BudgetBytes;
        _bodyBudget = Math.Min(options.BodyBytes, options.BudgetBytes);
        _mode = options.Mode;
        _logger = logger;
        _time = time;
        if (_mode == AssetCacheMode.Off)
        {
            return;
        }

        try
        {
            CreateFolder(_root);
            IsEnabled = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogUnusable(_logger, _root, exception.Message);
        }
    }

    /// <summary>The folder the cache lives in.</summary>
    public string Folder => _root;

    /// <summary>Whether the cache reads or writes anything: false with <c>--no-cache</c> or a folder it can't create.</summary>
    /// <remarks>A write that fails later leaves the cache on: it costs only that entry, with one warning for the first.</remarks>
    public bool IsEnabled { get; }

    /// <summary>What the cache did since it opened.</summary>
    public AssetCacheStats Stats => new()
    {
        Hits = Interlocked.Read(ref _hits),
        Misses = Interlocked.Read(ref _misses),
        Writes = Interlocked.Read(ref _writes),
        Discarded = Interlocked.Read(ref _discarded),
        Evicted = Interlocked.Read(ref _evicted),
    };

    /// <summary>The usual cache folder for a game: <c>%LOCALAPPDATA%\Game\cache</c> on Windows, <c>$XDG_CACHE_HOME/game</c> on Linux.</summary>
    /// <param name="gameName">The game's folder name, such as its product name.</param>
    public static string DefaultDirectory(string gameName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameName);
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), gameName, "cache");
        }

        // XDG Base Directory: a relative $XDG_CACHE_HOME is invalid and must be ignored.
        var cacheHome = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (string.IsNullOrEmpty(cacheHome) || !Path.IsPathRooted(cacheHome))
        {
            cacheHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        }

        return Path.Combine(cacheHome, gameName.ToLowerInvariant());
    }

    /// <summary>Reads the mode from the command line: <c>--no-cache</c> wins over <c>--rebuild-cache</c>.</summary>
    public static AssetCacheMode ModeFromArgs(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var mode = AssetCacheMode.Normal;
        foreach (var arg in args)
        {
            if (arg == "--no-cache")
            {
                return AssetCacheMode.Off;
            }

            if (arg == "--rebuild-cache")
            {
                mode = AssetCacheMode.Rebuild;
            }
        }

        return mode;
    }

    /// <summary>Reads the entry for <paramref name="key"/>, if there is a valid one.</summary>
    /// <returns>False on a miss: no entry, a damaged one (deleted), <c>--rebuild-cache</c> or <c>--no-cache</c>.</returns>
    public bool TryRead(in AssetCacheKey key, [NotNullWhen(true)] out byte[]? content)
    {
        content = null;
        if (!IsEnabled || _mode == AssetCacheMode.Rebuild)
        {
            Interlocked.Increment(ref _misses);
            return false;
        }

        var path = EntryPath(key);
        var valid = false;
        try
        {
            // FileShare.Delete lets another writer replace the entry while this read holds the old one open.
            using (var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                valid = TryReadEntry(file, key, out content);
            }

            if (!valid)
            {
                Discard(path, key);
            }
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogReadFailed(_logger, key, exception.Message);
        }

        if (!valid || content is null)
        {
            content = null;
            Interlocked.Increment(ref _misses);
            return false;
        }

        Interlocked.Increment(ref _hits);

        // Stamping the first use in a run is enough to order entries for eviction, and spares every later hit a write.
        if (MarkUsed(key.Hash))
        {
            Touch(path);
        }

        return true;
    }

    /// <summary>Stores <paramref name="content"/> as the entry for <paramref name="key"/>, replacing any old one.</summary>
    /// <remarks>Never throws for a disk problem: a failed write logs and leaves the cache without the entry.</remarks>
    public void Write(in AssetCacheKey key, ReadOnlySpan<byte> content)
    {
        if (!IsEnabled)
        {
            return;
        }

        var path = EntryPath(key);
        var temporary = string.Create(
            CultureInfo.InvariantCulture, $"{path}.{Environment.ProcessId}.{Random.Shared.NextInt64():x16}{TemporarySuffix}");
        try
        {
            CreateFolder(Path.GetDirectoryName(path)!);
            Span<byte> header = stackalloc byte[MaxHeaderLength];
            var headerLength = WriteHeader(header, key, content);
            using (var file = File.OpenHandle(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                RandomAccess.Write(file, header[..headerLength], 0);
                RandomAccess.Write(file, content, headerLength);
                File.SetLastWriteTimeUtc(file, _time.GetUtcNow().UtcDateTime);

                // Data before the rename: otherwise a power cut can leave the new name over empty blocks.
                RandomAccess.FlushToDisk(file);
            }

            lock (_entryGate)
            {
                MarkUsed(key.Hash);
                File.Move(temporary, path, overwrite: true);
            }

            Interlocked.Increment(ref _writes);
            if (key.Section == AssetCacheSection.Bodies && Interlocked.Add(ref _bodyBytes, headerLength + content.Length) > _bodyBudget)
            {
                Sweep(TrimBodies);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);

            // On Windows a reader holding the entry open blocks the replace. It holds the same bytes, so that is fine.
            if (File.Exists(path))
            {
                LogReplaceSkipped(_logger, key, exception.Message);
            }
            else
            {
                WarnWriteFailed(key, exception);
            }
        }
    }

    private bool MarkUsed(UInt128 hash)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        lock (_entryGate)
        {
            var isFirst = !_usedThisRun.ContainsKey(hash);
            _usedThisRun[hash] = now;
            return isFirst;
        }
    }

    /// <summary>Deletes least-recently-used entries until the cache fits its budget, and temporary files a crash left.</summary>
    /// <remarks>
    /// Never deletes an entry this cache read or wrote, except a generated body's to keep to
    /// <see cref="AssetCacheOptions.BodyBytes"/>, which writing one does by itself too. Nor does it delete a temporary file under an hour old, which may belong to a
    /// writer in another process, nor any file outside the entry layout, such as a game's own files in the same folder.
    /// Slow: it lists every entry, so call it on a worker. A second call while one runs returns.
    /// </remarks>
    public void Sweep() => Sweep(() =>
    {
        // Bodies first, so that they cost the others no more than their share.
        TrimBodies();
        SweepFiles();
    });

    private void Sweep(Action sweep)
    {
        if (!IsEnabled || Interlocked.Exchange(ref _sweeping, 1) == 1)
        {
            return;
        }

        try
        {
            sweep();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogSweepFailed(_logger, exception.Message);
        }
        finally
        {
            Volatile.Write(ref _sweeping, 0);
        }
    }

    // Looks only at the entry layout, <section>/<hh>/<hash> and its temporary files, so a game that points the cache
    // at a folder holding other files, such as saves, never loses them to a sweep.
    private void SweepFiles()
    {
        var entries = new List<(FileInfo File, UInt128 Hash)>();
        long total = 0;
        foreach (var section in Enum.GetValues<AssetCacheSection>())
        {
            total += List(section, entries);
        }

        if (total <= _budgetBytes)
        {
            return;
        }

        entries.Sort((a, b) => a.File.LastWriteTimeUtc.CompareTo(b.File.LastWriteTimeUtc));
        foreach (var (file, hash) in entries)
        {
            if (total <= _budgetBytes)
            {
                break;
            }

            // Checked at deletion, under the lock a write's rename takes, so an entry this run wrote or read after the
            // listing stays.
            lock (_entryGate)
            {
                if (_usedThisRun.ContainsKey(hash) || !TryDelete(file.FullName))
                {
                    continue;
                }
            }

            total -= file.Length;
            Interlocked.Increment(ref _evicted);
        }
    }

    // Down to nine tenths of the bodies' share, so that not every write after it trims again. What this run used goes too,
    // by when it did last: the maps in use are in memory, and any other is made again with the same bits.
    private void TrimBodies()
    {
        var entries = new List<(FileInfo File, UInt128 Hash)>();
        var total = List(AssetCacheSection.Bodies, entries);
        if (total > _bodyBudget)
        {
            // Noted first: other threads read and write entries meanwhile, and a sort needs times that stand still.
            var byUse = entries.ConvertAll(entry => (entry.File, entry.Hash, UsedAt: _usedThisRun.TryGetValue(entry.Hash, out var used) ? used : entry.File.LastWriteTimeUtc));
            byUse.Sort((a, b) => a.UsedAt.CompareTo(b.UsedAt));
            foreach (var (file, hash, _) in byUse)
            {
                if (total <= _bodyBudget / 10 * 9)
                {
                    break;
                }

                lock (_entryGate)
                {
                    if (!TryDelete(file.FullName))
                    {
                        continue;
                    }

                    _usedThisRun.TryRemove(hash, out _);
                }

                total -= file.Length;
                Interlocked.Increment(ref _evicted);
            }
        }

        Interlocked.Exchange(ref _bodyBytes, total);
    }

    // A section's entries and their size together; deletes temporary files a crash left.
    private long List(AssetCacheSection section, List<(FileInfo File, UInt128 Hash)> entries)
    {
        var sectionFolder = new DirectoryInfo(Path.Combine(_root, AssetCacheKey.SectionFolder(section)));
        if (!sectionFolder.Exists)
        {
            return 0;
        }

        var now = _time.GetUtcNow().UtcDateTime;
        long total = 0;
        foreach (var folder in sectionFolder.EnumerateDirectories("??"))
        {
            foreach (var file in folder.EnumerateFiles())
            {
                if (!IsHash(file.Name.AsSpan(0, Math.Min(HashDigits, file.Name.Length)), out var hash)
                    || !file.Name.StartsWith(folder.Name, StringComparison.Ordinal))
                {
                    continue;
                }

                if (file.Name.Length == HashDigits)
                {
                    entries.Add((file, hash));
                    total += file.Length;
                }
                else if (file.Name[HashDigits] == '.' && file.Name.EndsWith(TemporarySuffix, StringComparison.Ordinal)
                    && now - file.LastWriteTimeUtc > TemporaryFileAge)
                {
                    TryDelete(file.FullName);
                }
            }
        }

        return total;
    }

    // 32 lower-case hex digits, as AssetCacheKey.HashText writes them.
    private static bool IsHash(ReadOnlySpan<char> name, out UInt128 hash)
    {
        hash = default;
        foreach (var c in name)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return name.Length == HashDigits
            && UInt128.TryParse(name, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out hash);
    }

    private string EntryPath(in AssetCacheKey key)
    {
        var hash = key.HashText;
        return Path.Combine(_root, AssetCacheKey.SectionFolder(key.Section), hash[..2], hash);
    }

    private static int WriteHeader(Span<byte> header, in AssetCacheKey key, ReadOnlySpan<byte> content)
    {
        var producerLength = Encoding.ASCII.GetBytes(key.Producer, header[FixedHeaderLength..]);
        var headerLength = FixedHeaderLength + producerLength;
        BinaryPrimitives.WriteUInt32LittleEndian(header, Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(header[4..], FormatVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(header[6..], (ushort)headerLength);
        BinaryPrimitives.WriteUInt128LittleEndian(header[8..], key.Hash);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], key.ProducerVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(header[28..], 0);
        BinaryPrimitives.WriteInt64LittleEndian(header[32..], content.Length);
        ContentHash(content, header.Slice(40, 16));
        header[56] = (byte)producerLength;
        return headerLength;
    }

    // Checks the header against the key and the length, then the content against its hash.
    private static bool TryReadEntry(SafeFileHandle file, in AssetCacheKey key, [NotNullWhen(true)] out byte[]? content)
    {
        content = null;
        var length = RandomAccess.GetLength(file);
        var expectedHeaderLength = FixedHeaderLength + key.Producer.Length;
        Span<byte> header = stackalloc byte[MaxHeaderLength];
        Span<byte> expected = stackalloc byte[MaxHeaderLength];
        header.Clear();
        if (length < expectedHeaderLength
            || !ReadExactly(file, header[..expectedHeaderLength], 0)
            || BinaryPrimitives.ReadInt64LittleEndian(header[32..]) != length - expectedHeaderLength)
        {
            return false;
        }

        // Same fields, same bytes: compare everything but the content hash, which needs the content.
        var contentLength = (int)(length - expectedHeaderLength);
        WriteHeader(expected, key, []);
        BinaryPrimitives.WriteInt64LittleEndian(expected[32..], contentLength);
        if (!header[..40].SequenceEqual(expected[..40])
            || !header[56..expectedHeaderLength].SequenceEqual(expected[56..expectedHeaderLength]))
        {
            return false;
        }

        var data = GC.AllocateUninitializedArray<byte>(contentLength);
        Span<byte> hash = stackalloc byte[16];
        if (!ReadExactly(file, data, expectedHeaderLength))
        {
            return false;
        }

        ContentHash(data, hash);
        if (!hash.SequenceEqual(header.Slice(40, 16)))
        {
            return false;
        }

        content = data;
        return true;
    }

    private static bool ReadExactly(SafeFileHandle file, Span<byte> buffer, long offset)
    {
        while (!buffer.IsEmpty)
        {
            var read = RandomAccess.Read(file, buffer, offset);
            if (read == 0)
            {
                return false;
            }

            buffer = buffer[read..];
            offset += read;
        }

        return true;
    }

    private static void ContentHash(ReadOnlySpan<byte> content, Span<byte> destination)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(content, digest);
        digest[..16].CopyTo(destination);
    }

    private void Discard(string path, in AssetCacheKey key)
    {
        Interlocked.Increment(ref _discarded);
        TryDelete(path);
        LogDiscarded(_logger, key);
    }

    private void Touch(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Only the eviction order suffers; the entry is protected for this run anyway.
        }
    }

    // The XDG spec asks for a cache folder only its user can read.
    private static void CreateFolder(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The first failed write warns; later ones are debug detail, so a full disk can't flood the log.
    private void WarnWriteFailed(in AssetCacheKey key, Exception exception)
    {
        if (Interlocked.Exchange(ref _warned, 1) == 0)
        {
            LogFirstWriteFailed(_logger, key, _root, exception.Message);
        }
        else
        {
            LogWriteFailed(_logger, key, exception.Message);
        }
    }

    [LoggerMessage(1, LogLevel.Warning, "The Asset Cache in {Folder} can't be used, so Assets are rebuilt as needed: {Reason}")]
    private static partial void LogUnusable(ILogger logger, string folder, string reason);

    [LoggerMessage(2, LogLevel.Debug, "Asset Cache entry {Key} was not written: {Reason}")]
    private static partial void LogWriteFailed(ILogger logger, AssetCacheKey key, string reason);

    [LoggerMessage(7, LogLevel.Warning, "Asset Cache entry {Key} could not be written in {Folder}, so it is rebuilt next run. Later failures log at debug level: {Reason}")]
    private static partial void LogFirstWriteFailed(ILogger logger, AssetCacheKey key, string folder, string reason);

    [LoggerMessage(3, LogLevel.Debug, "Asset Cache entry {Key} was damaged or foreign; deleted, it will be rebuilt")]
    private static partial void LogDiscarded(ILogger logger, AssetCacheKey key);

    [LoggerMessage(4, LogLevel.Debug, "Asset Cache entry {Key} is in use, so another writer's copy stays: {Reason}")]
    private static partial void LogReplaceSkipped(ILogger logger, AssetCacheKey key, string reason);

    [LoggerMessage(5, LogLevel.Debug, "Asset Cache entry {Key} can't be read: {Reason}")]
    private static partial void LogReadFailed(ILogger logger, AssetCacheKey key, string reason);

    [LoggerMessage(6, LogLevel.Debug, "Asset Cache sweep stopped early: {Reason}")]
    private static partial void LogSweepFailed(ILogger logger, string reason);
}
