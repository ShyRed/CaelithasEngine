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

    // The threads' name, numbered: the Generation pool runs on its own StreamingScheduler.
    internal string ThreadName { get; init; } = "Streaming";

    // Whether the threads start with the first request rather than at once: the host's Generation pool exists in every
    // app, and only one that generates content needs its threads.
    internal bool StartsOnFirstRequest { get; init; }

    // Measures how long the threads run requests (StreamingScheduler.BusyTime).
    internal TimeProvider Time { get; init; } = TimeProvider.System;
}

/// <summary>What a <see cref="StreamingScheduler"/> holds now, for a Debug View and tests.</summary>
public readonly record struct StreamingStats
{
    /// <summary>Requests waiting for a Streaming thread.</summary>
    public int Queued { get; init; }

    /// <summary>Threads reading or decoding: one a request, and a team run's helpers.</summary>
    public int Running { get; init; }

    /// <summary>Threads that a run which takes several holds now, such as a body's Bake on the Generation pool; part of
    /// <see cref="Running"/>.</summary>
    public int TeamThreads { get; init; }

    /// <summary>Requests decoded and not yet released by the owner.</summary>
    public int Finished { get; init; }

    /// <summary>Bytes of running and finished requests not yet released.</summary>
    public long BytesInFlight { get; init; }

    /// <summary>The best queued request waits because its bytes do not fit in the budget.</summary>
    public bool IsThrottled { get; init; }

    /// <summary>The threads start no new request and pause at their next stage edge: a Generation pool held while the
    /// Authority catches up.</summary>
    public bool IsHeld { get; init; }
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
public sealed partial class StreamingScheduler : IDisposable
{
    private const int InitialCapacity = 64;
    private const int None = -1;

    private readonly object _lock = new();
    private readonly Thread[] _threads;
    private readonly long _budget;
    private readonly string _threadName;
    private readonly ThreadPriority _threadPriority;
    private Slot[] _slots = new Slot[InitialCapacity];
    private int[] _heap = new int[InitialCapacity];
    private int[] _free = new int[InitialCapacity];
    private Lane[] _lanes = [new Lane { Head = None, Tail = None }];
    private int _laneCount = 1;
    private readonly Stack<int> _freeLanes = new();
    private int _heapCount;
    private int _freeCount;
    private int _finishedCount;
    private int _running;

    // Runs of requests that may not take the kept threads (IsKept): only these count against the threads the kept ones
    // leave, so the kept lanes' own runs never make other work wait while a thread is free.
    private int _runningOther;
    private int _taken;
    private int _active;
    private int _kept;
    private int _keptBand = int.MaxValue;

    // Queued requests that may take the kept threads (IsKept), so Startable scans only when one could.
    private int _keptQueued;
    private long _sequence;
    private long _bytesInFlight;
    // Thread time spent running requests up to _busySince, in the clock's ticks (BusyTime).
    private readonly TimeProvider _time;
    private long _busy;
    private long _busySince;
    private bool _held;
    private bool _started;
    private bool _stopping;

    /// <summary>Starts the Streaming threads.</summary>
    /// <exception cref="ArgumentOutOfRangeException">No threads, or a budget of zero bytes or less.</exception>
    public StreamingScheduler(StreamingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Threads);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.BudgetBytes);
        _budget = options.BudgetBytes;
        _time = options.Time;
        (_threadName, _threadPriority) = (options.ThreadName, options.Priority);
        _busySince = _time.GetTimestamp();
        AddFreeSlots(0, InitialCapacity);
        _threads = new Thread[options.Threads];
        _active = options.Threads;
        for (var i = 0; i < _threads.Length; i++)
        {
            _threads[i] = NewThread(i);
        }

        if (!options.StartsOnFirstRequest)
        {
            StartThreads();
        }
    }

    private enum State : byte
    {
        Free,
        Queued,
        Running,
        Finished,
        Taken,
    }

    /// <summary>The threads made, started or not.</summary>
    internal int Threads => _threads.Length;

    /// <summary>Whether the threads start no new request and pause at their next stage edge, until released.</summary>
    internal bool Held
    {
        get
        {
            lock (_lock)
            {
                return _held;
            }
        }

        set
        {
            lock (_lock)
            {
                if (_held != value)
                {
                    _held = value;
                    SignalRuns(stopping: false);
                    Monitor.PulseAll(_lock);
                }
            }
        }
    }

    /// <summary>Keeps <paramref name="threads"/> of the active threads for kept lanes' requests of <paramref name="band"/>
    /// or higher (<see cref="AddLane"/>): any other request starts only while other requests run on fewer than the rest,
    /// so a long run of other work never makes a kept lane's request wait for a thread. Kept lanes may run on every thread,
    /// and a free thread still takes the best request it may start, so they never hold the rest back. After
    /// <see cref="Active"/> drops below what other requests already run on, a kept lane still gets its threads, above the
    /// limit until those runs end.</summary>
    internal void Keep(int threads, int band)
    {
        lock (_lock)
        {
            _kept = Math.Max(0, threads);
            _keptBand = band;
            _keptQueued = 0;
            for (var i = 0; i < _heapCount; i++)
            {
                _keptQueued += IsKept(_heap[i]) ? 1 : 0;
            }
            Monitor.PulseAll(_lock);
        }
    }

    /// <summary>How many threads may run requests at once, 1 to <see cref="Threads"/>; the rest wait. A thread above the
    /// limit finishes its request first, and the kept lanes may start up to <see cref="Keep"/>'s threads meanwhile.</summary>
    internal int Active
    {
        get
        {
            lock (_lock)
            {
                return _active;
            }
        }

        set
        {
            var active = Math.Clamp(value, 1, _threads.Length);
            lock (_lock)
            {
                if (_active != active)
                {
                    _active = active;
                    Monitor.PulseAll(_lock);
                }
            }
        }
    }

    /// <summary>Thread time spent running requests since the scheduler was made, summed over its threads.</summary>
    internal TimeSpan BusyTime
    {
        get
        {
            lock (_lock)
            {
                CountBusy();
                return _time.GetElapsedTime(0, _busy);
            }
        }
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
                    Queued = _heapCount + _teamCount,
                    Running = _running,
                    TeamThreads = _runningTeam,
                    Finished = _finishedCount + _taken,
                    BytesInFlight = _bytesInFlight,
                    IsThrottled = _heapCount > 0 && !Fits(_heap[0]),
                    IsHeld = _held,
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
        return Add(work, null, lane: 0, band: 0, priority, bytes, position: 0);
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
        return Add(work, null, lane: 0, band: 0, priority, bytes, position);
    }

    // Generation work for a lane: its own finished list, and its band ahead of its priority.
    internal StreamingRequest Enqueue(IStreamingWork work, int lane, int band, float priority)
    {
        ArgumentNullException.ThrowIfNull(work);
        ThrowIfNotFinite(priority);
        return Add(work, null, lane, band, priority, bytes: 0, position: 0);
    }

    // A new lane: requests queued on it finish into its own list, which only TryTakeFinished(lane) reads. A removed
    // lane's index is reused once its last request ended, so a front end made and removed again and again, as a forest
    // placed anew at each Quality change, never grows the table.
    // A team lane's requests may run on several threads (StreamingScheduler.Teams.cs).
    internal int AddLane(bool kept = false, bool team = false)
    {
        lock (_lock)
        {
            if (!_freeLanes.TryPop(out var lane))
            {
                if (_laneCount == _lanes.Length)
                {
                    Array.Resize(ref _lanes, _lanes.Length * 2);
                }

                lane = _laneCount++;
            }

            _lanes[lane] = new Lane { Head = None, Tail = None, Kept = kept, Team = team };
            return lane;
        }
    }

    // Retires a lane whose front end ended: free for AddLane once none of its requests is alive. Cancel them first; one
    // running ends at its next stage edge. A request still finished and never released keeps the lane retired.
    internal void RemoveLane(int lane)
    {
        lock (_lock)
        {
            ref var entry = ref _lanes[lane];
            if (lane == 0 || entry.Retired)
            {
                return;
            }

            entry.Retired = true;
            if (entry.Live == 0)
            {
                _freeLanes.Push(lane);
            }
        }
    }

    /// <summary>Raises or lowers a queued request's priority.</summary>
    /// <returns>False when a thread already picked the request, or it ended.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number.</exception>
    [HotPath]
    public bool SetPriority(StreamingRequest request, float priority)
    {
        ThrowIfNotFinite(priority);
        return SetPriority(request, band: null, priority);
    }

    // Moves a queued request to a new priority, and to a new band when one is given.
    internal bool SetPriority(StreamingRequest request, int? band, float priority)
    {
        ThrowIfNotFinite(priority);
        lock (_lock)
        {
            if (!IsCurrent(request))
            {
                return false;
            }

            ref var slot = ref _slots[request.Slot];
            if (_lanes[slot.Lane].Team && slot.State is State.Queued or State.Running)
            {
                // Its run ranks by it as long as it goes on: which threads it gets, and which run is awake.
                (slot.Band, slot.Priority) = (band ?? slot.Band, priority);
                Monitor.PulseAll(_lock);
                return slot.State == State.Queued;
            }

            if (slot.State == State.Running)
            {
                // Too late to start sooner, but not for what it gives way to at its next pause point.
                (slot.Band, slot.Priority) = (band ?? slot.Band, priority);
                if (slot.Run is { } run)
                {
                    run.Band = slot.Band;
                }

                return false;
            }

            if (slot.State != State.Queued)
            {
                return false;
            }

            _keptQueued -= IsKept(request.Slot) ? 1 : 0;
            var newBand = band ?? slot.Band;
            var raised = newBand > slot.Band || (newBand == slot.Band && priority > slot.Priority);
            slot.Band = newBand;
            slot.Priority = priority;
            _keptQueued += IsKept(request.Slot) ? 1 : 0;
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
                    CancelRun(request.Slot);

                    // A held request paused at its stage edge drops now rather than at the release.
                    if (_held)
                    {
                        Monitor.PulseAll(_lock);
                    }

                    return true;
                case State.Queued when slot.Run is { } paused:
                    // It unwinds on its own thread, whatever the limits: it holds a place until it has.
                    slot.Cancelled = paused.IsCancelled = true;
                    RemoveQueued(request.Slot);
                    TakePlace(request.Slot);
                    WakesPaused(request.Slot);
                    Monitor.PulseAll(_lock); // the new head may be another one's turn
                    return true;
                case State.Queued:
                    RemoveQueued(request.Slot);
                    cancelled = slot.Work;
                    FreeSlot(request.Slot);
                    Monitor.PulseAll(_lock); // the new head may fit the budget
                    break;
                case State.Finished:
                    cancelled = slot.Work;
                    _bytesInFlight -= slot.Bytes;
                    Unlink(request.Slot);
                    FreeSlot(request.Slot);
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
    public bool TryTakeFinished(out StreamingRequest request, [NotNullWhen(true)] out IStreamingWork? work) =>
        TakeFinished(0, out request, out work);

    // Takes the first request that finished on a lane, in the order they finished: TryTakeFinished for one lane.
    [HotPath]
    internal bool TakeFinished(int lane, out StreamingRequest request, [NotNullWhen(true)] out IStreamingWork? work)
    {
        lock (_lock)
        {
            var index = _lanes[lane].Head;
            if (index != None)
            {
                Unlink(index);
                ref var slot = ref _slots[index];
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
            SignalRuns(stopping: true);
            Monitor.PulseAll(_lock);
        }

        if (_started)
        {
            foreach (var thread in _threads)
            {
                thread.Join();
            }

            foreach (var thread in (IEnumerable<Thread>)[.. _spares ?? [], .. _standIns])
            {
                thread.Join();
            }
        }
    }

    // File work for AssetLibrary: ahead of every priority, first in first out, and it ends on its thread.
    internal void Enqueue(Action work) => Add(null, work, lane: 0, band: int.MaxValue, float.PositiveInfinity, 0, position: 0);

    private static void ThrowIfNotFinite(float priority)
    {
        // Infinity is kept for file work, which runs ahead of every request.
        if (!float.IsFinite(priority))
        {
            throw new ArgumentOutOfRangeException(nameof(priority), priority, "A priority must be a finite number: higher runs sooner.");
        }
    }

    private StreamingRequest Add(IStreamingWork? work, Action? action, int lane, int band, float priority, long bytes, long position)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (!_started)
            {
                StartThreads();
            }

            if (_freeCount == 0)
            {
                Grow();
            }

            var index = _free[--_freeCount];
            ref var slot = ref _slots[index];
            slot.Work = work;
            slot.Action = action;
            slot.Lane = lane;
            _lanes[lane].Live++;
            slot.Band = band;
            slot.Priority = priority;
            slot.Bytes = bytes;
            slot.Position = position;
            slot.Sequence = _sequence++;
            slot.Cancelled = false;
            slot.State = State.Queued;
            if (_lanes[lane].Team)
            {
                AddTeamRequest(index);
            }
            else
            {
                AddToHeap(index);
            }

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
            TeamRun? run;
            var ask = 0;
            lock (_lock)
            {
                int at;
                int start;
                while (!Next(out at, out run, out start))
                {
                    if (_stopping)
                    {
                        return;
                    }

                    Monitor.Wait(_lock);
                }

                if (run is not null)
                {
                    var helps = JoinOrWake(run, out ask);
                    Monitor.Pulse(_lock); // another thread may help too
                    if (!helps)
                    {
                        continue;
                    }

                    (index, work, action) = (-1, null, null);
                }
                else
                {
                    index = start >= 0 ? _team[start] : _heap[at];
                    RemoveQueued(index);
                    TakePlace(index);
                    if (WakesPaused(index))
                    {
                        Monitor.Pulse(_lock); // another thread may fit the next request too
                        continue;
                    }

                    ref var slot = ref _slots[index];
                    _bytesInFlight += slot.Bytes;
                    work = slot.Work;
                    action = slot.Action;
                    if (work is IPausableWork pausable)
                    {
                        slot.Run = start >= 0 ? StartRun(index) : new PoolRun(this, index, slot.Band);
                        pausable.Join(slot.Run);
                    }

                    // Another thread may fit the next request too.
                    if (_heapCount > 0 || HasTeams)
                    {
                        Monitor.Pulse(_lock);
                    }
                }
            }

            if (run is not null)
            {
                Help(run, ask);
                continue;
            }

            if (action is not null)
            {
                action();
                lock (_lock)
                {
                    Ended(index);
                    FreeSlot(index);
                    Monitor.Pulse(_lock);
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

    // A stage edge. The check and the publish share one lock, so a cancel can't slip in between them. Between read and
    // decode a held scheduler pauses the request until it is released or cancelled.
    private bool DropIfCancelled(int index, IStreamingWork work, bool publish)
    {
        lock (_lock)
        {
            while (!publish && _held && !_stopping && !_slots[index].Cancelled)
            {
                Monitor.Wait(_lock);
            }

            if (!_slots[index].Cancelled)
            {
                if (publish)
                {
                    Ended(index);
                    _slots[index].State = State.Finished;
                    Append(index);
                    Monitor.Pulse(_lock); // a thread over the active limit may go on
                }

                return false;
            }

            Ended(index);
            _bytesInFlight -= _slots[index].Bytes;
            FreeSlot(index);
            Monitor.PulseAll(_lock);
        }

        work.Cancelled();
        return true;
    }

    // The heap position of the request a free thread may start: the best one, unless only kept threads are free and it
    // may not take them; then the best a kept lane holds, so a Surface Chunk never waits behind work that may not run.
    // -1 for none.
    private int Startable()
    {
        if (MayStart(_heap[0]))
        {
            return 0;
        }

        // Nothing a kept lane queued: no scan.
        if (_keptQueued == 0)
        {
            return -1;
        }

        var best = -1;
        for (var i = 1; i < _heapCount; i++)
        {
            if (MayStart(_heap[i]) && Fits(_heap[i]) && (best < 0 || Before(_heap[i], _heap[best])))
            {
                best = i;
            }
        }

        return best;
    }

    // Whether a request may take the kept threads: a kept lane's, in the kept band or above.
    private bool IsKept(int index) => _slots[index].Band >= _keptBand && _lanes[_slots[index].Lane].Kept;

    // Whether no request may start: the active threads all run, the kept lanes' share among them. Other work alone can
    // only fill them right after Active dropped, as when a menu closes: the threads above the limit then stand in for
    // the kept ones until those runs end (#291).
    private bool IsFull => _running >= _active && _running - _runningOther >= _kept;

    // Whether a request may start while the pool is not full: a kept lane's always; any other while fewer than the threads
    // the kept ones leave run other work, which is never so above the limit. The kept lanes may use every thread; the kept
    // ones are only ever theirs.
    private bool MayStart(int index) => IsKept(index) || _runningOther < _active - _kept;

    // A run ended, finished or cancelled: it no longer holds a thread.
    private void Ended(int index)
    {
        LeavePlace(ref _slots[index]);
        _slots[index].Run = null;
        if (_runs.Count > 0)
        {
            EndRun(index);
        }
    }

    // Whether any team lane's request is queued or runs: without one, everything goes as if there were no teams.
    private bool HasTeams => _teamCount > 0 || _runs.Count > 0;

    private Thread NewThread(int number) =>
        new(Work) { IsBackground = true, Name = $"{_threadName} {number}", Priority = _threadPriority };

    private void RemoveQueued(int index)
    {
        if (_lanes[_slots[index].Lane].Team)
        {
            RemoveTeamRequest(_slots[index].HeapIndex);
        }
        else
        {
            RemoveFromHeap(_slots[index].HeapIndex);
        }
    }

    // Before _running changes: adds the threads' time since it last did.
    private void CountBusy()
    {
        var now = _time.GetTimestamp();
        _busy += _running * (now - _busySince);
        _busySince = now;
    }

    private bool Fits(int index)
    {
        var bytes = _slots[index].Bytes;
        return bytes == 0 || _bytesInFlight == 0 || _bytesInFlight + bytes <= _budget;
    }

    private bool IsCurrent(StreamingRequest request) =>
        (uint)request.Slot < (uint)_slots.Length && _slots[request.Slot].Generation == request.Generation
        && _slots[request.Slot].State != State.Free;

    private void StartThreads()
    {
        _started = true;
        foreach (var thread in _threads)
        {
            thread.Start();
        }
    }

    // Puts a finished request at the end of its lane's list.
    private void Append(int index)
    {
        ref var slot = ref _slots[index];
        ref var lane = ref _lanes[slot.Lane];
        slot.Prev = lane.Tail;
        slot.Next = None;
        if (lane.Tail == None)
        {
            lane.Head = index;
        }
        else
        {
            _slots[lane.Tail].Next = index;
        }

        lane.Tail = index;
        _finishedCount++;
    }

    // Takes a finished request out of its lane's list.
    private void Unlink(int index)
    {
        ref var slot = ref _slots[index];
        ref var lane = ref _lanes[slot.Lane];
        if (slot.Prev == None)
        {
            lane.Head = slot.Next;
        }
        else
        {
            _slots[slot.Prev].Next = slot.Next;
        }

        if (slot.Next == None)
        {
            lane.Tail = slot.Prev;
        }
        else
        {
            _slots[slot.Next].Prev = slot.Prev;
        }

        _finishedCount--;
    }

    private void FreeSlot(int index)
    {
        ref var slot = ref _slots[index];
        ref var lane = ref _lanes[slot.Lane];
        if (--lane.Live == 0 && lane.Retired)
        {
            _freeLanes.Push(slot.Lane);
        }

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

    // Best first: the higher band, then the higher priority, then the lower position in a Pack, then the earlier sequence.
    private bool Before(int a, int b)
    {
        ref var x = ref _slots[a];
        ref var y = ref _slots[b];
        if (x.Band != y.Band)
        {
            return x.Band > y.Band;
        }

        return x.Priority > y.Priority
            || (x.Priority == y.Priority && (x.Position < y.Position || (x.Position == y.Position && x.Sequence < y.Sequence)));
    }

    private void AddToHeap(int index)
    {
        _slots[index].HeapIndex = _heapCount;
        _heap[_heapCount++] = index;
        _keptQueued += IsKept(index) ? 1 : 0;
        SiftUp(_slots[index].HeapIndex);
    }

    private void RemoveFromHeap(int position)
    {
        _keptQueued -= IsKept(_heap[position]) ? 1 : 0;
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
        if (position == 0)
        {
            _headBand = _slots[index].Band;
        }
    }

    private struct Slot
    {
        public IStreamingWork? Work;
        public Action? Action;

        // From its start to its end, also while it is queued again in the middle (StreamingScheduler.Pauses.cs).
        public PoolRun? Run;
        public float Priority;
        public long Sequence;
        public long Position;
        public long Bytes;
        public int Generation;
        public int HeapIndex;
        public int Band;
        public int Lane;
        public int Prev;
        public int Next;
        public State State;
        public bool Cancelled;

        // Whether its run counts as a kept lane's, decided when it starts (IsKept), so Keep never moves a run between counts.
        public bool RunsKept;
    }

    // One lane's finished requests, oldest first, linked through their slots; how many of its requests are alive, and
    // whether its front end removed it.
    private struct Lane
    {
        public int Head;
        public int Tail;
        public int Live;
        public bool Retired;

        // Whether its requests may take the threads Keep holds back.
        public bool Kept;

        // Whether its requests may run on several threads.
        public bool Team;
    }
}
