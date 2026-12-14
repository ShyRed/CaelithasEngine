using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Core.Assets;

/// <summary>Work a <see cref="StreamingScheduler"/> runs in stages: read, decode, then upload by its owner.</summary>
/// <remarks>
/// <see cref="Read"/> and <see cref="Decode"/> run one after the other on one Streaming thread. Read with synchronous
/// <see cref="RandomAccess"/> calls, never <c>async</c>. They get immutable inputs, touch no world, GPU or window state,
/// and catch their own exceptions: one that escapes ends the process. A cancelled request stops at the next stage edge,
/// and the scheduler then calls <see cref="Cancelled"/> once instead of finishing it.
/// </remarks>
public interface IStreamingWork
{
    /// <summary>Reads the bytes, on a Streaming thread. Work with nothing to read, such as a Generator, does nothing.</summary>
    void Read();

    /// <summary>Turns what <see cref="Read"/> produced into data ready to upload, on the same Streaming thread.</summary>
    void Decode();

    /// <summary>Called once instead of finishing, after the request was cancelled: return buffers here.</summary>
    /// <remarks>Runs on the owner thread inside <see cref="StreamingScheduler.Cancel"/>, or on a Streaming thread at the next stage edge.</remarks>
    void Cancelled();
}

/// <summary>A request queued on a <see cref="StreamingScheduler"/>: a small value, safe to keep after the request ends.</summary>
/// <param name="Slot">The scheduler's slot.</param>
/// <param name="Generation">Tells this request from later ones in the same slot.</param>
public readonly record struct StreamingRequest(int Slot, int Generation);

/// <summary>How a <see cref="StreamingScheduler"/> runs.</summary>
public sealed record StreamingOptions
{
    /// <summary>Streaming threads, each doing one blocking read at a time. Two suit a spinning disk; NVMe takes more.</summary>
    public int Threads { get; init; } = 2;

    /// <summary>Bytes in flight, from a worker's pick to the owner's <see cref="StreamingScheduler.Release"/>. Default 64 MiB.</summary>
    /// <remarks>When the best request does not fit, the threads wait rather than skip it. A request larger than the budget runs alone.</remarks>
    public long BudgetBytes { get; init; } = 64L * 1024 * 1024;

    /// <summary>The threads' priority: below normal in a game, normal in tests.</summary>
    public ThreadPriority Priority { get; init; } = ThreadPriority.BelowNormal;

    // The threads' name, numbered: the Generation Scheduler runs on its own StreamingScheduler.
    internal string ThreadName { get; init; } = "Streaming";
}

/// <summary>What a <see cref="StreamingScheduler"/> holds now, for a Debug View and tests.</summary>
public readonly record struct StreamingStats
{
    /// <summary>Requests waiting for a Streaming thread.</summary>
    public int Queued { get; init; }

    /// <summary>Requests a Streaming thread is reading or decoding.</summary>
    public int Running { get; init; }

    /// <summary>Requests decoded and not yet released by the owner.</summary>
    public int Finished { get; init; }

    /// <summary>Bytes of running and finished requests not yet released.</summary>
    public long BytesInFlight { get; init; }

    /// <summary>The best queued request waits because its bytes do not fit in the budget.</summary>
    public bool IsThrottled { get; init; }
}

/// <summary>The Streaming scheduler: engine-owned threads that read and decode requests, best priority first.</summary>
/// <remarks>
/// <para>
/// The owner thread queues work with a priority it computes from screen size, distance and Interest (higher runs
/// sooner; ties run by position in their Pack, then in the order queued). It may raise or lower it until a thread picks it, and cancel it until it is
/// released. Each Frame the owner
/// takes finished requests with <see cref="TryTakeFinished"/>, uploads them, then calls <see cref="Release"/>, which
/// gives their bytes back to the budget. Cancel is checked at the edges between read, decode and upload, never
/// mid-read: a cancelled request never finishes.
/// </para>
/// <para>
/// Threads: every member is safe to call from any thread, but priorities and cancels make sense from one owner, which
/// computes them, and <see cref="Cancel"/> runs <see cref="IStreamingWork.Cancelled"/> on the calling thread when the
/// request is not running. Order is strict: under a steady load of higher priorities, low ones wait, by design.
/// </para>
/// <para>
/// Queuing, changing, taking and releasing allocate nothing while the requests in flight fit the capacity, which
/// doubles when they do not. <c>game.Assets.Streaming</c> is the game's scheduler.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var request = game.Assets.Streaming.Enqueue(mipWork, priority: screenSize / distance, bytes: mipBytes);
/// game.Assets.Streaming.SetPriority(request, 0.1f); // the player turned away
/// while (game.Assets.Streaming.TryTakeFinished(out var done, out var work))
/// {
///     Upload(work);
///     game.Assets.Streaming.Release(done);
/// }
/// </code>
/// </example>
public sealed class StreamingScheduler : IDisposable
{
    private const int InitialCapacity = 64;

    private readonly object _lock = new();
    private readonly Thread[] _threads;
    private readonly long _budget;
    private Slot[] _slots = new Slot[InitialCapacity];
    private int[] _heap = new int[InitialCapacity];
    private int[] _free = new int[InitialCapacity];
    private int[] _finished = new int[InitialCapacity];
    private int _heapCount;
    private int _freeCount;
    private int _finishedHead;
    private int _finishedCount;
    private int _running;
    private int _taken;
    private long _sequence;
    private long _bytesInFlight;
    private bool _stopping;

    /// <summary>Starts the Streaming threads.</summary>
    /// <exception cref="ArgumentOutOfRangeException">No threads, or a budget of zero bytes or less.</exception>
    public StreamingScheduler(StreamingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Threads);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.BudgetBytes);
        _budget = options.BudgetBytes;
        AddFreeSlots(0, InitialCapacity);
        _threads = new Thread[options.Threads];
        for (var i = 0; i < _threads.Length; i++)
        {
            _threads[i] = new Thread(Work) { IsBackground = true, Name = $"{options.ThreadName} {i}", Priority = options.Priority };
            _threads[i].Start();
        }
    }

    private enum State : byte
    {
        Free,
        Queued,
        Running,
        Finished,
        Taken,
        CancelledFinished,
    }

    /// <summary>What the scheduler holds now.</summary>
    public StreamingStats Stats
    {
        get
        {
            lock (_lock)
            {
                return new StreamingStats
                {
                    Queued = _heapCount,
                    Running = _running,
                    Finished = _finishedCount + _taken - CountCancelledFinished(),
                    BytesInFlight = _bytesInFlight,
                    IsThrottled = _heapCount > 0 && !Fits(_heap[0]),
                };
            }
        }
    }

    /// <summary>Queues <paramref name="work"/>, which counts <paramref name="bytes"/> against the budget once a thread picks it.</summary>
    /// <param name="work">The work; the scheduler keeps it until the request ends.</param>
    /// <param name="priority">Higher runs sooner.</param>
    /// <param name="bytes">What the request holds from its read until its release, such as the decoded mip.</param>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number, or the bytes are negative.</exception>
    /// <exception cref="ObjectDisposedException">The scheduler is disposed.</exception>
    [HotPath]
    public StreamingRequest Enqueue(IStreamingWork work, float priority, long bytes)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        ThrowIfNotFinite(priority);
        return Add(work, null, priority, bytes, position: 0);
    }

    /// <summary>Queues <paramref name="work"/> that reads from a Pack: at equal priority, lower positions run first.</summary>
    /// <param name="work">The work; the scheduler keeps it until the request ends.</param>
    /// <param name="priority">Higher runs sooner.</param>
    /// <param name="bytes">What the request holds from its read until its release, such as the decoded mip.</param>
    /// <param name="position">Where the read starts in its Pack, such as <see cref="PackEntry.Offset"/> plus a KTX2 level's
    /// offset, so ties read forward through the file. Requests queued without one have position 0.</param>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number, or the bytes or position are negative.</exception>
    /// <exception cref="ObjectDisposedException">The scheduler is disposed.</exception>
    [HotPath]
    public StreamingRequest Enqueue(IStreamingWork work, float priority, long bytes, long position)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ThrowIfNotFinite(priority);
        return Add(work, null, priority, bytes, position);
    }

    /// <summary>Raises or lowers a queued request's priority.</summary>
    /// <returns>False when a thread already picked the request, or it ended.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number.</exception>
    [HotPath]
    public bool SetPriority(StreamingRequest request, float priority)
    {
        ThrowIfNotFinite(priority);
        lock (_lock)
        {
            if (!IsCurrent(request) || _slots[request.Slot].State != State.Queued)
            {
                return false;
            }

            ref var slot = ref _slots[request.Slot];
            var raised = priority > slot.Priority;
            slot.Priority = priority;
            if (raised)
            {
                SiftUp(slot.HeapIndex);
            }
            else
            {
                SiftDown(slot.HeapIndex);
            }

            // The head may have changed to one that fits the budget.
            Monitor.PulseAll(_lock);
            return true;
        }
    }

    /// <summary>Cancels a request, so it never finishes; its work's <see cref="IStreamingWork.Cancelled"/> runs once.</summary>
    /// <remarks>A queued, finished or taken request ends now. A running one ends when its stage returns, still counting its bytes till then.</remarks>
    /// <returns>False when the request already ended (released or cancelled).</returns>
    [HotPath]
    public bool Cancel(StreamingRequest request)
    {
        IStreamingWork? cancelled;
        lock (_lock)
        {
            if (!IsCurrent(request))
            {
                return false;
            }

            ref var slot = ref _slots[request.Slot];
            switch (slot.State)
            {
                case State.Running:
                    if (slot.Cancelled)
                    {
                        return false;
                    }

                    slot.Cancelled = true;
                    return true;
                case State.Queued:
                    RemoveFromHeap(slot.HeapIndex);
                    cancelled = slot.Work;
                    FreeSlot(request.Slot);
                    Monitor.PulseAll(_lock); // the new head may fit the budget
                    break;
                case State.Finished:
                    // Still in the finished ring: TryTakeFinished frees the slot when it comes to it.
                    cancelled = slot.Work;
                    _bytesInFlight -= slot.Bytes;
                    slot.State = State.CancelledFinished;
                    slot.Work = null;
                    slot.Generation++;
                    Monitor.PulseAll(_lock);
                    break;
                default:
                    cancelled = slot.Work;
                    _taken--;
                    _bytesInFlight -= slot.Bytes;
                    FreeSlot(request.Slot);
                    Monitor.PulseAll(_lock);
                    break;
            }
        }

        cancelled?.Cancelled();
        return true;
    }

    /// <summary>Takes a decoded request, ready to upload. Its bytes count until <see cref="Release"/>.</summary>
    [HotPath]
    public bool TryTakeFinished(out StreamingRequest request, [NotNullWhen(true)] out IStreamingWork? work)
    {
        lock (_lock)
        {
            while (_finishedCount > 0)
            {
                var index = _finished[_finishedHead];
                _finishedHead = (_finishedHead + 1) % _finished.Length;
                _finishedCount--;
                ref var slot = ref _slots[index];
                if (slot.State == State.CancelledFinished)
                {
                    FreeSlot(index);
                    continue;
                }

                slot.State = State.Taken;
                _taken++;
                request = new StreamingRequest(index, slot.Generation);
                work = slot.Work!;
                return true;
            }
        }

        request = default;
        work = null;
        return false;
    }

    /// <summary>Ends a request taken with <see cref="TryTakeFinished"/>, after its upload, and gives its bytes back.</summary>
    /// <exception cref="InvalidOperationException">The request was not taken, or already ended.</exception>
    [HotPath]
    public void Release(StreamingRequest request)
    {
        lock (_lock)
        {
            if (!IsCurrent(request) || _slots[request.Slot].State != State.Taken)
            {
                throw new InvalidOperationException(
                    "Only a request taken with TryTakeFinished can be released, and only once. Cancel ends a request in any other state.");
            }

            _taken--;
            _bytesInFlight -= _slots[request.Slot].Bytes;
            FreeSlot(request.Slot);
            Monitor.PulseAll(_lock);
        }
    }

    /// <summary>Runs everything still queued, ignoring the budget, then stops the threads.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_stopping)
            {
                return;
            }

            _stopping = true;
            Monitor.PulseAll(_lock);
        }

        foreach (var thread in _threads)
        {
            thread.Join();
        }
    }

    // File work for AssetLibrary: ahead of every priority, first in first out, and it ends on its thread.
    internal void Enqueue(Action work) => Add(null, work, float.PositiveInfinity, 0, position: 0);

    private static void ThrowIfNotFinite(float priority)
    {
        // Infinity is kept for file work, which runs ahead of every request.
        if (!float.IsFinite(priority))
        {
            throw new ArgumentOutOfRangeException(nameof(priority), priority, "A priority must be a finite number: higher runs sooner.");
        }
    }

    private StreamingRequest Add(IStreamingWork? work, Action? action, float priority, long bytes, long position)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (_freeCount == 0)
            {
                Grow();
            }

            var index = _free[--_freeCount];
            ref var slot = ref _slots[index];
            slot.Work = work;
            slot.Action = action;
            slot.Priority = priority;
            slot.Bytes = bytes;
            slot.Position = position;
            slot.Sequence = _sequence++;
            slot.Cancelled = false;
            slot.State = State.Queued;
            slot.HeapIndex = _heapCount;
            _heap[_heapCount++] = index;
            SiftUp(slot.HeapIndex);
            Monitor.Pulse(_lock);
            return new StreamingRequest(index, slot.Generation);
        }
    }

    private void Work()
    {
        while (true)
        {
            int index;
            IStreamingWork? work;
            Action? action;
            lock (_lock)
            {
                while (_heapCount == 0 || (!_stopping && !Fits(_heap[0])))
                {
                    if (_heapCount == 0 && _stopping)
                    {
                        return;
                    }

                    Monitor.Wait(_lock);
                }

                index = _heap[0];
                RemoveFromHeap(0);
                ref var slot = ref _slots[index];
                slot.State = State.Running;
                _running++;
                _bytesInFlight += slot.Bytes;
                work = slot.Work;
                action = slot.Action;

                // Another thread may fit the next request too.
                if (_heapCount > 0)
                {
                    Monitor.Pulse(_lock);
                }
            }

            if (action is not null)
            {
                action();
                lock (_lock)
                {
                    _running--;
                    FreeSlot(index);
                }

                continue;
            }

            work!.Read();
            if (DropIfCancelled(index, work, publish: false))
            {
                continue;
            }

            work.Decode();
            DropIfCancelled(index, work, publish: true);
        }
    }

    // A stage edge. The check and the publish share one lock, so a cancel can't slip in between them.
    private bool DropIfCancelled(int index, IStreamingWork work, bool publish)
    {
        lock (_lock)
        {
            if (!_slots[index].Cancelled)
            {
                if (publish)
                {
                    _running--;
                    _slots[index].State = State.Finished;
                    _finished[(_finishedHead + _finishedCount) % _finished.Length] = index;
                    _finishedCount++;
                }

                return false;
            }

            _running--;
            _bytesInFlight -= _slots[index].Bytes;
            FreeSlot(index);
            Monitor.PulseAll(_lock);
        }

        work.Cancelled();
        return true;
    }

    private bool Fits(int index)
    {
        var bytes = _slots[index].Bytes;
        return bytes == 0 || _bytesInFlight == 0 || _bytesInFlight + bytes <= _budget;
    }

    private bool IsCurrent(StreamingRequest request) =>
        (uint)request.Slot < (uint)_slots.Length && _slots[request.Slot].Generation == request.Generation
        && _slots[request.Slot].State is not (State.Free or State.CancelledFinished);

    private int CountCancelledFinished()
    {
        var count = 0;
        for (var i = 0; i < _finishedCount; i++)
        {
            if (_slots[_finished[(_finishedHead + i) % _finished.Length]].State == State.CancelledFinished)
            {
                count++;
            }
        }

        return count;
    }

    private void FreeSlot(int index)
    {
        ref var slot = ref _slots[index];
        slot.Work = null;
        slot.Action = null;
        slot.State = State.Free;
        slot.Generation++;
        _free[_freeCount++] = index;
    }

    // Allocates only when more requests are alive than ever before.
    private void Grow()
    {
        var old = _slots.Length;
        var capacity = old * 2;
        Array.Resize(ref _slots, capacity);
        Array.Resize(ref _heap, capacity);
        Array.Resize(ref _free, capacity);
        var finished = new int[capacity];
        for (var i = 0; i < _finishedCount; i++)
        {
            finished[i] = _finished[(_finishedHead + i) % _finished.Length];
        }

        _finished = finished;
        _finishedHead = 0;
        AddFreeSlots(old, capacity);
    }

    private void AddFreeSlots(int from, int to)
    {
        // Pushed highest first, so the lowest slots are used first.
        for (var i = to - 1; i >= from; i--)
        {
            _free[_freeCount++] = i;
        }
    }

    // Best first: the higher priority, then the lower position in a Pack, then the earlier sequence.
    private bool Before(int a, int b)
    {
        ref var x = ref _slots[a];
        ref var y = ref _slots[b];
        return x.Priority > y.Priority
            || (x.Priority == y.Priority && (x.Position < y.Position || (x.Position == y.Position && x.Sequence < y.Sequence)));
    }

    private void RemoveFromHeap(int position)
    {
        var last = _heap[--_heapCount];
        if (position == _heapCount)
        {
            return;
        }

        _heap[position] = last;
        _slots[last].HeapIndex = position;
        SiftUp(position);
        SiftDown(_slots[last].HeapIndex);
    }

    private void SiftUp(int position)
    {
        var index = _heap[position];
        while (position > 0)
        {
            var parent = (position - 1) / 2;
            if (!Before(index, _heap[parent]))
            {
                break;
            }

            Place(_heap[parent], position);
            position = parent;
        }

        Place(index, position);
    }

    private void SiftDown(int position)
    {
        var index = _heap[position];
        while (true)
        {
            var child = (2 * position) + 1;
            if (child >= _heapCount)
            {
                break;
            }

            if (child + 1 < _heapCount && Before(_heap[child + 1], _heap[child]))
            {
                child++;
            }

            if (!Before(_heap[child], index))
            {
                break;
            }

            Place(_heap[child], position);
            position = child;
        }

        Place(index, position);
    }

    private void Place(int index, int position)
    {
        _heap[position] = index;
        _slots[index].HeapIndex = position;
    }

    private struct Slot
    {
        public IStreamingWork? Work;
        public Action? Action;
        public float Priority;
        public long Sequence;
        public long Position;
        public long Bytes;
        public int Generation;
        public int HeapIndex;
        public State State;
        public bool Cancelled;
    }
}
