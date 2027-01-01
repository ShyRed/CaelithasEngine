using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace CaelithasEngine.Core.Logging;

/// <summary>Moves log text from the <see cref="RunRecord"/>'s ring to the log file on a thread of its own, so no other thread waits for the disk.</summary>
[SuppressMessage("Design", "CA1001", Justification = "Left to the garbage collector: a thread that logs as the app ends may still wake the writer.")]
internal sealed class RunLogWriter
{
    // A run's bytes are split into this many parts. The first is kept, since it says how the run started.
    private const int Parts = 4;

    private readonly RunRecord _record;
    private readonly RunLogFolder _folder;
    private readonly string _stem;
    private readonly long _partBytes;
    private readonly AutoResetEvent _wake = new(initialState: false);
    private readonly Thread _thread;
    private readonly Action _leave;
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private FileStream? _file;
    private long _fileBytes;
    private int _part = 1;
    private bool _atLineStart = true;
    private long _dropped;
    private long _reportedDropped;

    // How often FlushToDisk was asked for, and up to which of them the disk has it.
    private long _diskAsked;
    private long _diskDone;
    private volatile bool _closing;

    /// <param name="record">Whose ring to empty.</param>
    /// <param name="folder">Where the log file goes.</param>
    /// <param name="stem">What the run's files start with.</param>
    /// <param name="maxBytes">The most the log may take.</param>
    /// <param name="leave">Called once, on the writer's thread, when it reads the record no more.</param>
    public RunLogWriter(RunRecord record, RunLogFolder folder, string stem, long maxBytes, Action leave)
    {
        _record = record;
        _folder = folder;
        _stem = stem;
        _leave = leave;
        _partBytes = Math.Max(4096, maxBytes / Parts);
        _file = Open(folder.LogFile(stem));
        _thread = new Thread(Run) { IsBackground = true, Name = "Run Log", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>Wakes the writer for new text in the ring.</summary>
    public void Wake() => _wake.Set();

    /// <summary>Counts a line the ring had no room for.</summary>
    public void Drop() => Interlocked.Increment(ref _dropped);

    /// <summary>Waits until the file has every line so far, for a second at most: a stuck disk must not hold up a crash. The caller holds the record: it reads its memory.</summary>
    public void Flush()
    {
        var head = Volatile.Read(ref _record.Head);
        _wake.Set();
        for (var i = 0; i < 1000 && Volatile.Read(ref _record.Written) < head; i++)
        {
            Thread.Sleep(1);
        }
    }

    /// <summary>As <see cref="Flush"/>, and the operating system has put the file on the disk too.</summary>
    public void FlushToDisk()
    {
        var asked = Interlocked.Increment(ref _diskAsked);
        _wake.Set();
        for (var i = 0; i < 1000 && Volatile.Read(ref _diskDone) < asked; i++)
        {
            Thread.Sleep(1);
        }
    }

    /// <summary>Writes what is left and closes the file, on the writer's thread. The task ends when that is done.</summary>
    public Task Close()
    {
        // Whoever closes waits, so it no longer runs below what else the computer is busy with: that held a stop up for its whole limit.
        _thread.Priority = ThreadPriority.Normal;
        _closing = true;
        _wake.Set();
        return _done.Task;
    }

    // No buffer: each write goes to the operating system, which keeps it when the process dies.
    private static FileStream Open(string path) => new(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, bufferSize: 0);

    private void Run()
    {
        while (true)
        {
            _wake.WaitOne();
            var closing = _closing;
            var asked = Volatile.Read(ref _diskAsked);
            Drain();
            if (asked != _diskDone)
            {
                Sync();
                Volatile.Write(ref _diskDone, asked);
            }

            if (closing)
            {
                _file?.Dispose();
                _leave();
                _done.SetResult();
                return;
            }
        }
    }

    private void Drain()
    {
        while (true)
        {
            var written = _record.Written;
            var head = Volatile.Read(ref _record.Head);
            if (written == head)
            {
                break;
            }

            var text = _record.Slice(written, head);
            Write(text);
            Volatile.Write(ref _record.Written, written + text.Length);
        }

        var dropped = Interlocked.Read(ref _dropped);
        if (dropped != _reportedDropped)
        {
            Write(Encoding.UTF8.GetBytes(string.Create(
                CultureInfo.InvariantCulture, $"[{dropped - _reportedDropped} log lines are missing here: they came faster than the disk took them]{Environment.NewLine}")));
            _reportedDropped = dropped;
        }
    }

    private void Write(ReadOnlySpan<byte> text)
    {
        try
        {
            while (!text.IsEmpty)
            {
                var fits = Fitting(text);
                if (fits == 0)
                {
                    NextPart();
                    continue;
                }

                _file?.Write(text[..fits]);
                _fileBytes += fits;
                _atLineStart = text[fits - 1] == (byte)'\n';
                text = text[fits..];
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A full or lost disk ends the file, not the game. The ring still holds the newest lines for a Crash Report.
            _file?.Dispose();
            _file = null;
        }
    }

    // What the operating system still holds of the file goes to the disk: a computer that goes down keeps only that.
    private void Sync()
    {
        try
        {
            _file?.Flush(flushToDisk: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _file?.Dispose();
            _file = null;
        }
    }

    // How much of the text this part takes: whole lines up to its size, and at least one, or the rest of one the ring's edge
    // cut in two. 0 when the next part's turn has come.
    private int Fitting(ReadOnlySpan<byte> text)
    {
        var room = _partBytes - _fileBytes;
        if (text.Length <= room)
        {
            return text.Length;
        }

        var lines = room <= 0 ? 0 : text[..(int)room].LastIndexOf((byte)'\n') + 1;
        if (lines > 0 || (_atLineStart && _fileBytes > 0))
        {
            return lines;
        }

        var end = text.IndexOf((byte)'\n') + 1;
        return end == 0 ? text.Length : end;
    }

    // Starts the log's next file, and deletes the oldest after the first when there are too many.
    private void NextPart()
    {
        _fileBytes = 0;
        if (_file is null)
        {
            return;
        }

        Sync();
        _file?.Dispose();
        _part++;
        _file = Open(_folder.LogFile(_stem, _part));
        if (_part - (Parts - 1) > 1)
        {
            RunLogFolder.TryDelete(_folder.LogFile(_stem, _part - (Parts - 1)));
        }
    }
}
