using Brutal.Numerics;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Screenshots;

/// <summary>A recording on its way to a PNG sequence: poll <see cref="IsFinished"/> in later Frames.</summary>
/// <remarks>
/// Get one from <see cref="Renderer.Record(string, int)"/>. A handle is a small struct, safe to copy and to read from any
/// thread. It finishes a few Frames after its last Frame: each copy waits for its Frame's fence, then one of the
/// recording's two encoder threads writes the file.
/// </remarks>
/// <example>
/// <code>
/// var clip = renderer.Record("out/walk", frames: 600);
/// // in a later Frame:
/// if (clip.IsFinished &amp;&amp; clip.Failure is { } reason) { logger.LogError("No clip: {Reason}", reason); }
/// </code>
/// </example>
public readonly struct RecordingHandle : IEquatable<RecordingHandle>
{
    private readonly Recording? _recording;

    internal RecordingHandle(Recording recording) => _recording = recording;

    /// <summary>The folder the PNGs go to, as it was asked for: <c>frame_00000.png</c> onwards.</summary>
    public string Folder => Get.Folder;

    /// <summary>How many Frames the recording takes.</summary>
    public int Frames => Get.Frames;

    /// <summary>How many Frames are written so far.</summary>
    public int Written => Get.Written;

    // How many Frames the capture pass has copied on the GPU: all of them once the recording needs no more presents.
    internal int Requested => Get.Requested;

    /// <summary>The size of every Frame, in pixels.</summary>
    public int2 Size => Get.Size;

    /// <summary>Whether the Frames hold HDR, 16-bit PQ PNGs, rather than 8-bit sRGB.</summary>
    public bool IsHdr => Get.IsHdr;

    /// <summary>Whether the recording ended: every Frame written, or it failed and <see cref="Failure"/> says why.</summary>
    public bool IsFinished => Get.IsFinished;

    /// <summary>Why the recording failed, or <see langword="null"/> while it runs and once written.</summary>
    public string? Failure => Get.IsFinished ? Get.Failure : null;

    private Recording Get => _recording ?? throw new InvalidOperationException(
        "This RecordingHandle is default and names no recording. Get handles from renderer.Record(folder, frames).");

    /// <inheritdoc/>
    public bool Equals(RecordingHandle other) => ReferenceEquals(_recording, other._recording);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is RecordingHandle other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => _recording?.GetHashCode() ?? 0;

    /// <inheritdoc/>
    public override string ToString() => _recording is null
        ? "(no recording)"
        : $"{_recording.Folder} ({_recording.Written}/{_recording.Frames}, {(!_recording.IsFinished ? "running" : _recording.Failure ?? "written")})";

    /// <summary>Whether two handles name the same recording.</summary>
    public static bool operator ==(RecordingHandle left, RecordingHandle right) => left.Equals(right);

    /// <summary>Whether two handles name different recordings.</summary>
    public static bool operator !=(RecordingHandle left, RecordingHandle right) => !left.Equals(right);
}

// One recording: its file names and a pool of pixel arrays, each with an encode job, all made when it starts, and two
// encoder threads of its own, so its PNGs never queue ahead of the Streaming workers' loads. The main thread copies each
// Frame's bytes into a free array and queues its job; an encoder thread writes the PNG and hands the array back. With
// every array encoding, the main thread waits for one, up to BackPressureLimit: a slow disk slows the Frames and never
// drops one. So recording Frames allocate nothing on the main thread.
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The semaphores hold nothing to release: their wait handles are never read, and an encoder may still release one after the recording ends.")]
internal sealed class Recording
{
    // How long the main thread waits for an encoder before it gives the recording up as stuck.
    private static readonly TimeSpan BackPressureLimit = TimeSpan.FromSeconds(30);

    private const int Encoders = 2;

    private readonly string[] _paths;
    private readonly Queue<Job> _free;
    private readonly Queue<Job> _queued;
    private readonly SemaphoreSlim _available;
    private readonly SemaphoreSlim _work = new(0);
    private int _written;
    private string? _failure;
    private volatile bool _finished;
    private bool _stopped;

    // buffers: the pool's size; zero for a recording refused before it starts, which starts no encoders.
    public Recording(string folder, int frames, int2 size, SurfaceFormatChoice format, int buffers)
    {
        Folder = folder;
        Frames = frames;
        Size = size;
        Format = format;
        Bytes = buffers > 0 ? (long)size.X * size.Y * Screenshot.BytesPerPixel(format.Format, format.Encoding) : 0;
        _paths = new string[buffers > 0 ? frames : 0];
        for (var i = 0; i < _paths.Length; i++)
        {
            _paths[i] = Path.Combine(folder, FileName(i));
        }

        _free = new Queue<Job>(buffers);
        _queued = new Queue<Job>(buffers);
        for (var i = 0; i < buffers; i++)
        {
            _free.Enqueue(new Job(this, GC.AllocateUninitializedArray<byte>(checked((int)Bytes))));
        }

        _available = new SemaphoreSlim(buffers);
        for (var i = 0; buffers > 0 && i < Encoders; i++)
        {
            new Thread(Encode) { IsBackground = true, Name = "Recording encoder", Priority = ThreadPriority.BelowNormal }.Start();
        }
    }

    public string Folder { get; }

    public int Frames { get; }

    public int2 Size { get; }

    public SurfaceFormatChoice Format { get; }

    public long Bytes { get; }

    public bool IsHdr => Format.IsHdr;

    // How many Frames the capture pass copied on the GPU so far.
    public int Requested { get; private set; }

    // How many Frames the main thread copied out after their fences: the next file's number.
    public int Copied { get; private set; }

    public int Written => Volatile.Read(ref _written);

    public bool IsFinished => _finished;

    // Read only after IsFinished, or on the main thread to stop copying.
    public string? Failure => Volatile.Read(ref _failure);

    // A Frame's file name in the folder: what an encoder's image-sequence pattern reads.
    public static string FileName(int frame) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"frame_{frame:D5}.png");

    // The pattern of FileName, for ffmpeg's image2 input.
    public const string FilePattern = "frame_%05d.png";

    // Counts a Frame the capture pass copies; false once that was the last.
    public bool Request() => ++Requested < Frames;

    // On the main thread, after the Frame's fence: copies its bytes and queues the encode. Waits while every array encodes.
    public unsafe void Take(byte* mapped)
    {
        if (!_available.Wait(BackPressureLimit))
        {
            Stuck();
            return;
        }

        Job job;
        lock (_free)
        {
            job = _free.Dequeue();
        }

        new ReadOnlySpan<byte>(mapped, job.Pixels.Length).CopyTo(job.Pixels);
        job.Path = _paths[Copied++];
        lock (_queued)
        {
            _queued.Enqueue(job);
        }

        _work.Release();
        if (Copied == Frames)
        {
            Stop();
        }
    }

    // On any thread: the first reason ends the recording, and the encoders stop once they drained their queue.
    public void Fail(string reason)
    {
        if (Interlocked.CompareExchange(ref _failure, reason, null) is null)
        {
            _finished = true;
        }

        Stop();
    }

    private void Stuck() => Fail($"No encoder finished a PNG for {BackPressureLimit.TotalSeconds} s while recording {Folder}: the disk is too slow or stuck.");

    // No more jobs come: wakes every encoder, so each exits once the queue is empty.
    private void Stop()
    {
        lock (_queued)
        {
            if (_stopped)
            {
                return;
            }

            _stopped = true;
        }

        _work.Release(Encoders);
    }

    // An encoder thread: writes queued Frames until the recording stops and its queue is empty.
    private void Encode()
    {
        while (true)
        {
            _work.Wait();
            Job? job;
            lock (_queued)
            {
                if (!_queued.TryDequeue(out job) && _stopped)
                {
                    return;
                }
            }

            job?.Write();
        }
    }

    private void Done(Job job)
    {
        lock (_free)
        {
            _free.Enqueue(job);
        }

        _available.Release();
        if (Interlocked.Increment(ref _written) == Frames && Failure is null)
        {
            _finished = true;
        }
    }

    // One pixel array and its encode: the array is the encoder's until it hands it back.
    private sealed class Job(Recording recording, byte[] pixels)
    {
        public byte[] Pixels { get; } = pixels;

        public string Path { get; set; } = "";

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Any failure belongs to the recording, which its caller polls; one escaping an encoder thread would end the process.")]
        public void Write()
        {
            try
            {
                if (recording.Failure is null)
                {
                    var screenshot = Screenshot.Adopt(recording.Size, recording.Format.Format, recording.Format.Encoding, Pixels);
                    using var file = File.Create(Path);
                    screenshot.WritePng(file);
                }
            }
            catch (Exception exception)
            {
                recording.Fail($"{Path} can't be written: {exception.Message}");
            }
            finally
            {
                recording.Done(this);
            }
        }
    }
}
