using CaelithasEngine.Core.Assets;
using Microsoft.Win32.SafeHandles;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// Streaming throughput: a 1 GiB set of 1 MiB files, read through the <see cref="StreamingScheduler"/> with its default
/// two threads and 64 MiB budget, 64 requests of mixed priority per invoke, each released as soon as it is taken. One
/// operation is one MiB, so MiB/s = 1e9 / ns per operation. The set is cycled, so after the first pass the operating
/// system's file cache serves it: this times the scheduler and the read calls, not the disk. Compare on one machine only.
/// </summary>
internal sealed class StreamingRead1GiB : Benchmark
{
    private const int FileBytes = 1024 * 1024;
    private const int FileCount = 1024;
    private const int RequestsPerInvoke = 64;

    private readonly SafeFileHandle[] _files = new SafeFileHandle[FileCount];
    private readonly FileRead[] _reads = new FileRead[RequestsPerInvoke];
    private string _folder = "";
    private StreamingScheduler? _scheduler;
    private int _next;

    public override string Name => "Streaming.Read1GiB";

    public override int OperationsPerInvoke => RequestsPerInvoke;

    public override void Setup(BenchContext context)
    {
        var content = new byte[FileBytes];
        context.Random().NextBytes(content);
        _folder = Path.Combine(Path.GetTempPath(), "caelithas-bench", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        for (var i = 0; i < FileCount; i++)
        {
            var path = Path.Combine(_folder, $"{i:D4}.bin");
            content[0] = (byte)i;
            File.WriteAllBytes(path, content);
            _files[i] = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.SequentialScan);
        }

        for (var i = 0; i < RequestsPerInvoke; i++)
        {
            _reads[i] = new FileRead();
        }

        _scheduler = new StreamingScheduler(new StreamingOptions { Priority = ThreadPriority.Normal });
    }

    public override void Invoke()
    {
        var scheduler = _scheduler!;
        for (var i = 0; i < RequestsPerInvoke; i++)
        {
            _reads[i].File = _files[_next];
            _next = (_next + 1) % FileCount;
            scheduler.Enqueue(_reads[i], priority: i % 7, bytes: FileBytes);
        }

        var taken = 0;
        var spinner = default(SpinWait);
        while (taken < RequestsPerInvoke)
        {
            if (scheduler.TryTakeFinished(out var request, out var work))
            {
                if (((FileRead)work).Read != FileBytes)
                {
                    throw new InvalidOperationException("A streamed file came back short. Is the temporary folder on a full disk?");
                }

                scheduler.Release(request);
                taken++;
            }
            else
            {
                spinner.SpinOnce();
            }
        }
    }

    public override void Dispose()
    {
        _scheduler?.Dispose();
        foreach (var file in _files)
        {
            file?.Dispose();
        }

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

    private sealed class FileRead : IStreamingWork
    {
        private readonly byte[] _buffer = new byte[FileBytes];

        public SafeFileHandle? File { get; set; }

        public int Read { get; private set; }

        void IStreamingWork.Read() => Read = RandomAccess.Read(File!, _buffer, fileOffset: 0);

        public void Decode()
        {
        }

        public void Cancelled()
        {
        }
    }
}
