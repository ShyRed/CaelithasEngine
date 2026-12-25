using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Text;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Core.Logging;

/// <summary>How a run stands, as its <see cref="RunRecord"/> says.</summary>
internal enum RunState
{
    /// <summary>It runs, or its process died without a word.</summary>
    Running,

    /// <summary>It crashed and wrote its Crash Report.</summary>
    Reported,

    /// <summary>It ended normally.</summary>
    Ended,
}

/// <summary>What a run leaves behind when its process dies without a word: its newest log text, its facts and its last steps, in a mapped file.</summary>
/// <remarks>
/// <para>
/// The pages belong to the operating system, so a write is a plain memory write that survives the process, however it
/// ends. Only a computer that stops, not a game that does, can lose them. A clean end deletes the file, so one that is
/// left and that nobody holds open is a run that did not end normally.
/// </para>
/// <para>
/// Layout: a header, three <see cref="RunStep"/> tracks, a fourth that names the program, and the facts in the first <see cref="RingStart"/> bytes, then
/// the ring of log text. The ring is also the queue of the thread that writes the log file: text between <c>Written</c>
/// and <c>Head</c> has not reached the file yet. Numbers are in the machine's own byte order: only this computer reads them.
/// </para>
/// </remarks>
internal sealed unsafe class RunRecord : IDisposable
{
    public const string Extension = ".run";
    public const int RingBytes = 256 * 1024;

    private const long Magic = 0x3230_4E55_5245_4143; // "CAERUN02"
    private const int TrackStart = 64;
    private const int FactsStart = TrackStart + (4 * RunStep.Bytes);
    private const int ProgramTrack = 3;
    private const int RingStart = 4096;
    private const int FactBytes = RingStart - FactsStart;
    private const int TotalBytes = RingStart + RingBytes;

    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly string _path;
    private byte* _base;

    private RunRecord(string path, FileStream stream, bool create)
    {
        _path = path;
        try
        {
            if (create)
            {
                // Written, not only sized: a hole in a sparse file would be allocated at a memory write, which kills the
                // process with SIGBUS on a full disk.
                stream.Write(new byte[TotalBytes]);
            }

            _file = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
        }
        catch
        {
            stream.Dispose();
            throw;
        }

        try
        {
            _view = _file.CreateViewAccessor(0, TotalBytes);
            byte* pointer = null;
            _view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
            _base = pointer + _view.PointerOffset;
        }
        catch
        {
            _view?.Dispose();
            _file.Dispose();
            throw;
        }

        if (create)
        {
            Volatile.Write(ref *(long*)_base, Magic);
        }
    }

    /// <summary>How the run stands. Still <see cref="RunState.Running"/> in a record nobody holds, its process died without a word.</summary>
    public RunState State
    {
        get => (RunState)Volatile.Read(ref *(int*)(_base + 8));
        set => Volatile.Write(ref *(int*)(_base + 8), (int)value);
    }

    // Bytes ever put in the ring, and how many of them the log file has.
    public ref long Head => ref Unsafe.AsRef<long>(_base + 16);

    public ref long Written => ref Unsafe.AsRef<long>(_base + 24);

    private ref int FactLength => ref Unsafe.AsRef<int>(_base + 32);

    public byte* Track(int index) => _base + TrackStart + (index * RunStep.Bytes);

    /// <summary>Notes which program and process this is, to find the system's own report of its crash.</summary>
    public void SetProgram(string program, uint built, int processId)
    {
        var track = new RunStep(Track(ProgramTrack));
        track.Begin(((long)processId << 32) | built);
        track.Enter(program);
    }

    /// <summary>What <see cref="SetProgram"/> noted, for a run last seen at <paramref name="lastSeen"/>; null when it has no name, or one too long to be whole.</summary>
    public RunTrace? Trace(DateTimeOffset lastSeen)
    {
        var program = RunStep.Describe(Track(ProgramTrack));
        var ids = RunStep.Number(Track(ProgramTrack));
        return program.Length == 0 || Encoding.UTF8.GetByteCount(program) >= RunStep.NameBytes
            ? null
            : new RunTrace(program, (uint)ids, (int)(ids >> 32), lastSeen);
    }

    /// <summary>Makes a run's record, which this process holds until it ends.</summary>
    /// <exception cref="IOException">The file exists, or the disk is full.</exception>
    public static RunRecord Create(string path) =>
        new(path, new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 0), create: true);

    /// <summary>Takes over the record of a run whose process is gone; <see langword="null"/> while another process holds it, or when it is not whole.</summary>
    public static RunRecord? TryTake(string path)
    {
        try
        {
            // Exclusive: fails while the run's own process has it open, and lets only one of two new processes have it.
            var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 0);
            if (stream.Length != TotalBytes)
            {
                stream.Dispose();
                return null;
            }

            var record = new RunRecord(path, stream, create: false);
            if (*(long*)record._base == Magic && record.Head >= 0 && record.Written >= 0 && record.Written <= record.Head && record.Head - record.Written <= RingBytes)
            {
                return record;
            }

            record.Dispose();
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether a process holds the run's record open.</summary>
    public static bool IsHeld(string path)
    {
        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 0);
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Puts text into the ring; false when the log file is too far behind to take it. One caller at a time.</summary>
    public bool TryAppend(ReadOnlySpan<byte> text)
    {
        var head = Head;
        if (text.Length > RingBytes - (head - Volatile.Read(ref Written)))
        {
            return false;
        }

        var at = (int)(head % RingBytes);
        var first = Math.Min(text.Length, RingBytes - at);
        text[..first].CopyTo(new Span<byte>(_base + RingStart + at, first));
        text[first..].CopyTo(new Span<byte>(_base + RingStart, text.Length - first));

        // Published last, so a process that dies in between leaves whole lines only.
        Volatile.Write(ref Head, head + text.Length);
        return true;
    }

    /// <summary>The ring's text from byte <paramref name="from"/>, up to its end or the ring's edge.</summary>
    public ReadOnlySpan<byte> Slice(long from, long to)
    {
        var at = (int)(from % RingBytes);
        return new ReadOnlySpan<byte>(_base + RingStart + at, (int)Math.Min(to - from, RingBytes - at));
    }

    /// <summary>The newest whole lines, at most <paramref name="maxBytes"/> of them.</summary>
    public string Tail(int maxBytes)
    {
        var head = Volatile.Read(ref Head);
        var from = Math.Max(0, head - Math.Min(maxBytes, RingBytes));
        var bytes = new byte[head - from];
        var first = Slice(from, head);
        first.CopyTo(bytes);
        if (first.Length < bytes.Length)
        {
            Slice(from + first.Length, head).CopyTo(bytes.AsSpan(first.Length));
        }

        var start = from == 0 ? 0 : bytes.AsSpan().IndexOf((byte)'\n') + 1;
        return Encoding.UTF8.GetString(bytes.AsSpan(start));
    }

    /// <summary>The facts, one <c>name: value</c> a line. Written by one caller at a time.</summary>
    public string Facts
    {
        get => Encoding.UTF8.GetString(_base + FactsStart, Math.Clamp(FactLength, 0, FactBytes));
        set
        {
            FactLength = 0;
            // Too many are cut at the end, not lost.
            System.Text.Unicode.Utf8.FromUtf16(value, new Span<byte>(_base + FactsStart, FactBytes), out _, out var length);
            Volatile.Write(ref FactLength, length);
        }
    }

    /// <summary>Closes the record and deletes its file: the run ended normally, or its end has been told.</summary>
    public void Delete()
    {
        // Marked first: should the delete fail, no later start may take it for a crashed run.
        State = RunState.Ended;
        Dispose();
        try
        {
            File.Delete(_path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        if (_base == null)
        {
            return;
        }

        _base = null;
        _view.SafeMemoryMappedViewHandle.ReleasePointer();
        _view.Dispose();
        _file.Dispose();
    }
}

/// <summary>The step one part of the app is at: a number, such as the Frame's, what runs, and a detail of it. A crash report names the last ones.</summary>
/// <remarks>
/// <para>
/// Entering a step copies its name into memory that outlives the process, a few nanoseconds and no allocation, so a Hot
/// Path may do it. One thread at a time writes a track: the main thread <see cref="RunLog.Frame"/>, the Authority's
/// <see cref="RunLog.Tick"/>. Names longer than 56 bytes are cut.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// game.RunLog.Frame.Detail("streaming the forest");
/// </code>
/// </example>
public sealed unsafe class RunStep
{
    internal const int Bytes = 128;
    internal const int NameBytes = 56;

    // 0: the number; 8 and 12: the lengths of the step and the detail; 16 and 72: their UTF-8 text.
    private byte* _track;

    internal RunStep(byte* track) => _track = track;

    /// <summary>Starts a numbered round, such as Frame 190; its step is unknown until <see cref="Enter"/>.</summary>
    [HotPath]
    public void Begin(long number)
    {
        if (_track != null)
        {
            *(long*)_track = number;
            *(long*)(_track + 8) = 0;
        }
    }

    /// <summary>Enters the step <paramref name="name"/>, such as a Frame System, without a detail yet.</summary>
    [HotPath]
    public void Enter(string name)
    {
        if (_track != null)
        {
            *(int*)(_track + 12) = 0;
            Write(8, 16, name);
        }
    }

    /// <summary>Names what the current step does now, such as a pass or a call into a driver.</summary>
    [HotPath]
    public void Detail(string name)
    {
        if (_track != null)
        {
            Write(12, 72, name);
        }
    }

    [HotPath]
    private void Write(int lengthAt, int textAt, string name)
    {
        // The length last, so a reader never sees more text than was written.
        *(int*)(_track + lengthAt) = 0;
        System.Text.Unicode.Utf8.FromUtf16(name, new Span<byte>(_track + textAt, NameBytes), out _, out var length);
        Volatile.Write(ref *(int*)(_track + lengthAt), length);
    }

    // What a step is called: the type's name without its namespace. Allocates, so ask once and keep it.
    internal static string NameOf(object part)
    {
        var name = part.GetType().ToString();
        return name[(name.LastIndexOf('.') + 1)..];
    }

    // The steps stop being written before the memory goes.
    internal void Close() => _track = null;

    internal static string Describe(byte* track)
    {
        var step = Text(track, 8, 16);
        var detail = Text(track, 12, 72);
        return detail.Length == 0 ? step : $"{step}, {detail}";

        static string Text(byte* track, int lengthAt, int textAt) =>
            Encoding.UTF8.GetString(track + textAt, Math.Clamp(*(int*)(track + lengthAt), 0, NameBytes));
    }

    internal static long Number(byte* track) => *(long*)track;
}
