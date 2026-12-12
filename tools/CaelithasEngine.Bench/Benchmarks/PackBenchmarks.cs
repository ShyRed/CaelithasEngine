using System.IO.Compression;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// The same 4096 stored entries of 16 KiB (64 MiB) as a <c>.cpack</c> and as a zip, which ADR 0024 compares. Built in
/// the temporary folder once per run; the operating system's file cache serves them, so this times the formats and
/// their readers, not the disk. Compare on one machine only.
/// </summary>
internal sealed class PackFiles : IDisposable
{
    public const int EntryCount = 4096;
    public const int EntryBytes = 16 * 1024;

    private PackFiles(string folder) => Folder = folder;

    public string Folder { get; }

    public string Cpack => Path.Combine(Folder, "bench.cpack");

    public string Zip => Path.Combine(Folder, "bench.zip");

    public static string Name(int index) => $"textures/t{index:D4}.ktx2";

    public static PackFiles Create(BenchContext context)
    {
        var files = new PackFiles(Path.Combine(Path.GetTempPath(), "caelithas-bench", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(files.Folder);
        var content = new byte[EntryBytes];
        context.Random().NextBytes(content);
        using (var pack = File.Create(files.Cpack))
        {
            var writer = new PackWriter(pack);
            for (var i = 0; i < EntryCount; i++)
            {
                content[0] = (byte)i;
                writer.Add(AssetName.Parse(Name(i)), content);
            }

            writer.Finish();
        }

        using (var zip = ZipFile.Open(files.Zip, ZipArchiveMode.Create))
        {
            for (var i = 0; i < EntryCount; i++)
            {
                content[0] = (byte)i;
                using var entry = zip.CreateEntry(Name(i), CompressionLevel.NoCompression).Open();
                entry.Write(content);
            }
        }

        return files;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // Left to the system's temporary-folder cleanup.
        }
    }
}

/// <summary>Opening a 4096-entry <c>.cpack</c>: header, Zstandard table of contents, checks, map. One open per invoke.</summary>
internal sealed class PacksOpenCpack : Benchmark
{
    private PackFiles? _files;
    private int _count;

    public override string Name => "Packs.OpenCpack4096";

    public override void Setup(BenchContext context) => _files = PackFiles.Create(context);

    public override void Invoke()
    {
        using var pack = new PackSource(_files!.Cpack);
        _count = pack.Count;
    }

    public override void Dispose()
    {
        _files?.Dispose();
        base.Dispose();
    }
}

/// <summary>Opening the same entries as a zip with the BCL's <see cref="ZipArchive"/> and indexing them by name, as a zip source would.</summary>
internal sealed class PacksOpenZip : Benchmark
{
    private PackFiles? _files;
    private int _count;

    public override string Name => "Packs.OpenZip4096";

    public override void Setup(BenchContext context) => _files = PackFiles.Create(context);

    public override void Invoke()
    {
        using var zip = ZipFile.OpenRead(_files!.Zip);
        var index = new Dictionary<string, ZipArchiveEntry>(zip.Entries.Count, StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            index[entry.FullName] = entry;
        }

        _count = index.Count;
    }

    public override void Dispose()
    {
        _files?.Dispose();
        base.Dispose();
    }
}

/// <summary>Finding and reading 64 random 16 KiB entries of an open <c>.cpack</c> into one buffer. One operation is one entry.</summary>
internal sealed class PacksReadCpack : Benchmark
{
    private const int ReadsPerInvoke = 64;

    private readonly byte[] _buffer = new byte[PackFiles.EntryBytes];
    private readonly AssetName[] _names = new AssetName[ReadsPerInvoke];
    private PackFiles? _files;
    private PackSource? _pack;

    public override string Name => "Packs.ReadCpack16K";

    public override int OperationsPerInvoke => ReadsPerInvoke;

    public override void Setup(BenchContext context)
    {
        _files = PackFiles.Create(context);
        _pack = new PackSource(_files.Cpack);
        var random = context.Random();
        for (var i = 0; i < ReadsPerInvoke; i++)
        {
            _names[i] = AssetName.Parse(PackFiles.Name(random.Next(PackFiles.EntryCount)));
        }
    }

    public override void Invoke()
    {
        foreach (var name in _names)
        {
            if (!_pack!.TryFind(name, out var entry))
            {
                throw new InvalidOperationException($"'{name}' is missing from the benchmark Pack.");
            }

            _pack.Read(entry, 0, _buffer);
        }
    }

    public override void Dispose()
    {
        _pack?.Dispose();
        _files?.Dispose();
        base.Dispose();
    }
}

/// <summary>The same 64 reads from the open zip: look up the entry, open its stream, read it whole.</summary>
internal sealed class PacksReadZip : Benchmark
{
    private const int ReadsPerInvoke = 64;

    private readonly byte[] _buffer = new byte[PackFiles.EntryBytes];
    private readonly string[] _names = new string[ReadsPerInvoke];
    private PackFiles? _files;
    private ZipArchive? _zip;
    private Dictionary<string, ZipArchiveEntry>? _index;

    public override string Name => "Packs.ReadZip16K";

    public override int OperationsPerInvoke => ReadsPerInvoke;

    public override void Setup(BenchContext context)
    {
        _files = PackFiles.Create(context);
        _zip = ZipFile.OpenRead(_files.Zip);
        _index = _zip.Entries.ToDictionary(entry => entry.FullName, StringComparer.Ordinal);
        var random = context.Random();
        for (var i = 0; i < ReadsPerInvoke; i++)
        {
            _names[i] = PackFiles.Name(random.Next(PackFiles.EntryCount));
        }
    }

    public override void Invoke()
    {
        foreach (var name in _names)
        {
            using var stream = _index![name].Open();
            stream.ReadExactly(_buffer);
        }
    }

    public override void Dispose()
    {
        _zip?.Dispose();
        _files?.Dispose();
        base.Dispose();
    }
}
