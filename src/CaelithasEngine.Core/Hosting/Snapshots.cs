using System.Runtime.CompilerServices;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Core.Hosting;

/// <summary>Carries state between the Authority and the client as copied rows with their time: the last few of them, so that the
/// reader sees the state at any moment between two.</summary>
/// <remarks>
/// <para>
/// One thread writes and one reads, without a lock: neither ever waits for the other. A write copies the rows in and a read
/// copies two sets out, and nothing is allocated. A row holds what the Transport will send one day: an entity's id and its
/// movement state, no references and no poses. It is at most <see cref="MaxRowBytes"/> long, as each is copied three times.
/// </para>
/// <para>
/// A writer that laps a reader never leaves it with half a row. Each of the eight sets counts up before its rows change and
/// again after, so a count that is odd, or differs after the copy, means that the copy is torn. The reader then starts
/// again, from the newest. It also does when the set it copied was written over whole. It never looks at the oldest set,
/// which is the next to be written, so this happens only to a reader that is held up for the length of some seven writes.
/// </para>
/// <para>
/// The reader looks a little into the past, so that there is a newer snapshot to blend towards. Two Ticks are enough in one
/// process, late timers included (<c>docs/design/networking.md</c>, "Interpolation and extrapolation"). When nothing newer has
/// come the newest holds: nothing is guessed ahead.
/// </para>
/// <para>
/// State that begins anew, as a level does that is played again, is written with another epoch. Nothing is blended between two
/// epochs, and of the earlier one nothing is seen any more: what stood in one place and starts in another would fly there.
/// Until the new one's first write the reader still gets the earlier, and can tell by <see cref="SnapshotPair{T}.Epoch"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // In a Tick System:
/// snapshots.Write(tick.Timestamp, rows);
/// // In a Frame System:
/// var seen = snapshots.Read(frame.Timestamp - delay);
/// var place = double.Lerp(seen.From[i].Place, seen.To[i].Place, seen.Part);
/// </code>
/// </example>
/// <typeparam name="T">The row.</typeparam>
public sealed class Snapshots<T>
    where T : unmanaged
{
    // The networking design keeps the last eight poses of an entity.
    private const int Kept = 8;

    private readonly Slot[] _slots = new Slot[Kept];
    private readonly T[] _from;
    private readonly T[] _to;

    /// <summary>The longest a row may be, in bytes.</summary>
    public const int MaxRowBytes = 256;

    // How many were written; the newest is in slot (_written - 1) % Kept.
    private long _written;

    /// <summary>An empty exchange.</summary>
    /// <param name="capacity">The most rows a snapshot holds.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not above 0.</exception>
    /// <exception cref="NotSupportedException">A row is longer than <see cref="MaxRowBytes"/>.</exception>
    public Snapshots(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        if (Unsafe.SizeOf<T>() > MaxRowBytes)
        {
            throw new NotSupportedException($"A row of {typeof(T).Name} is {Unsafe.SizeOf<T>()} bytes long and may have {MaxRowBytes}: carry movement state, and leave poses to the reader.");
        }

        for (var i = 0; i < Kept; i++)
        {
            _slots[i] = new Slot(capacity);
        }

        (_from, _to) = (new T[capacity], new T[capacity]);
    }

    /// <summary>The most rows a snapshot holds.</summary>
    public int Capacity => _from.Length;

    /// <summary>Writes the state at a time. On the writer's thread only.</summary>
    /// <param name="timestamp">When it is so, on the game's clock (<see cref="GameContext.Time"/>): not before the last one's.</param>
    /// <param name="rows">All of the state's rows.</param>
    /// <param name="epoch">Which beginning of the state they belong to: another number than the last write's begins it anew.</param>
    /// <exception cref="ArgumentException">There are more rows than <see cref="Capacity"/>.</exception>
    [HotPath]
    public void Write(long timestamp, ReadOnlySpan<T> rows, int epoch = 0)
    {
        if (rows.Length > Capacity)
        {
            throw new ArgumentException($"{rows.Length} rows don't fit: make the Snapshots for as many as there can be, not {Capacity}.", nameof(rows));
        }

        var slot = _slots[_written % Kept];

        // Odd while its rows change, so a reader that copies them meanwhile sees it and starts again.
        Interlocked.Increment(ref slot.Version);
        (slot.Timestamp, slot.Count, slot.Epoch) = (timestamp, rows.Length, epoch);
        rows.CopyTo(slot.Rows);
        Interlocked.Increment(ref slot.Version);
        Volatile.Write(ref _written, _written + 1);
    }

    /// <summary>The two snapshots around a time. On the reader's thread only.</summary>
    /// <remarks>Its rows are the reader's own copies, good until the next read. Rows may come and go between the two: match them by
    /// their ids.</remarks>
    /// <param name="timestamp">The time to see, on the game's clock.</param>
    /// <returns>The two, both of the newest epoch; equal before its first and after its last; empty while nothing was written.</returns>
    [HotPath]
    public SnapshotPair<T> Read(long timestamp)
    {
        while (true)
        {
            var newest = Volatile.Read(ref _written) - 1;
            if (newest < 0)
            {
                return default;
            }

            // The oldest of the eight may be written over at any moment, so it isn't looked at.
            var oldest = Math.Max(0, newest - Kept + 2);
            var at = newest;
            var epoch = Volatile.Read(ref _slots[newest % Kept].Epoch);
            while (at > oldest && Volatile.Read(ref _slots[at % Kept].Timestamp) > timestamp && Volatile.Read(ref _slots[(at - 1) % Kept].Epoch) == epoch)
            {
                at--;
            }

            var next = Math.Min(at + 1, newest);
            if (!TryCopy(_slots[at % Kept], _from, out var from, out var fromCount, out var fromEpoch)
                || !TryCopy(_slots[next % Kept], _to, out var to, out var toCount, out var toEpoch)
                || fromEpoch != toEpoch || Volatile.Read(ref _written) - at >= Kept)
            {
                continue;
            }

            var part = to > from ? Math.Clamp((timestamp - from) / (double)(to - from), 0, 1) : 1;
            return new SnapshotPair<T>(_from.AsSpan(0, fromCount), _to.AsSpan(0, toCount), part, toEpoch);
        }
    }

    private static bool TryCopy(Slot slot, T[] rows, out long timestamp, out int count, out int epoch)
    {
        var version = Volatile.Read(ref slot.Version);
        (timestamp, count, epoch) = (slot.Timestamp, slot.Count, slot.Epoch);
        slot.Rows.AsSpan(0, count).CopyTo(rows);
        Interlocked.MemoryBarrier();
        return (version & 1) == 0 && Volatile.Read(ref slot.Version) == version;
    }

    private sealed class Slot(int capacity)
    {
        public readonly T[] Rows = new T[capacity];
        public int Version;
        public int Count;
        public int Epoch;
        public long Timestamp;
    }
}

/// <summary>The state just before and just after a time (<see cref="Snapshots{T}.Read"/>).</summary>
/// <typeparam name="T">The row.</typeparam>
public readonly ref struct SnapshotPair<T>
    where T : unmanaged
{
    internal SnapshotPair(ReadOnlySpan<T> from, ReadOnlySpan<T> to, double part, int epoch)
    {
        From = from;
        To = to;
        Part = part;
        Epoch = epoch;
    }

    /// <summary>The state before.</summary>
    public ReadOnlySpan<T> From { get; }

    /// <summary>The state after.</summary>
    public ReadOnlySpan<T> To { get; }

    /// <summary>How far the time is from <see cref="From"/> to <see cref="To"/>, 0 to 1.</summary>
    public double Part { get; }

    /// <summary>The epoch both were written with (<see cref="Snapshots{T}.Write"/>); 0 while nothing was written.</summary>
    public int Epoch { get; }
}
