namespace CaelithasEngine.Core.Assets;

/// <summary>Work that can give its thread back in between: it is given its <see cref="PoolRun"/> before its first stage.</summary>
internal interface IPausableWork : IStreamingWork
{
    void Join(PoolRun run);
}

// Pauses: an ordinary run that stands at a pause point (GenContext.PausePoint) gives its place to a request of a higher band.
//
// - It goes back into the queue, with its band, priority and age, and its thread sleeps with all it holds. To everything
//   else here it is a queued request: whoever picks it wakes that thread instead of running it.
// - It pauses only if its place is what the other one waits for. What would start there is asked of the functions that start
//   everything, so no second rule can disagree with them.
// - For a higher band only, never for a better priority: two of a band would take turns, each with its memory held.
// - A thread of its own stands in for each that sleeps, so as many as ever look for work. They are made when first needed.
// - Runs that take several threads have their own rules (StreamingScheduler.Teams.cs).
public sealed partial class StreamingScheduler
{
    private readonly List<Thread> _standIns = [];
    private int _paused;

    // The band of the best queued request that isn't a team's, for a look without the lock.
    private int _headBand;

    // Whether a pause point needs a look under the lock. Read without it: a value just missed is seen at the next one.
    internal bool PauseMustLook(int band) => (Volatile.Read(ref _heapCount) > 0 && Volatile.Read(ref _headBand) > band)
        || Volatile.Read(ref _teamCount) > 0 || Volatile.Read(ref _sleeping) > 0 || Volatile.Read(ref _awake) is { Wants: > 0 };

    // An ordinary run at a pause point: returns once it may go on, or was cancelled.
    internal void Pause(PoolRun run)
    {
        lock (_lock)
        {
            if (!GivesWay(run.Slot))
            {
                return;
            }

            if (_paused == _standIns.Count)
            {
                var thread = NewThread(_threads.Length + SpareThreads + _paused);
                _standIns.Add(thread);
                thread.Start();
            }

            ref var slot = ref _slots[run.Slot];
            LeavePlace(ref slot);
            slot.State = State.Queued;
            slot.Paused = run;
            _paused++;
            AddToHeap(run.Slot);
            Monitor.PulseAll(_lock);
        }

        run.WaitForSignal();
    }

    // Under the lock: a request starts or goes on.
    private void TakePlace(int index)
    {
        ref var slot = ref _slots[index];
        slot.State = State.Running;
        slot.RunsKept = IsKept(index);
        CountBusy();
        _running++;
        _runningOther += slot.RunsKept ? 0 : 1;
    }

    private void LeavePlace(ref Slot slot)
    {
        CountBusy();
        _running--;
        _runningOther -= slot.RunsKept ? 0 : 1;
    }

    // Under the lock, for a request that was queued and has its place again.
    private bool WakesPaused(int index)
    {
        ref var slot = ref _slots[index];
        if (slot.Paused is not { } run)
        {
            return false;
        }

        slot.Paused = null;
        _paused--;
        run.Band = slot.Band;
        run.Signal();
        return true;
    }

    // Whether a request of a higher band, or a team run, waits for the place of this run.
    private bool GivesWay(int index)
    {
        // At most one asleep for each place such runs can have, as in a menu: each holds its memory.
        if (_held || _stopping || _slots[index].RunsKept || _paused >= _threads.Length - _kept || Next(out _, out _, out _))
        {
            return false; // or a free thread is about to take what waits
        }

        // As if it had left, and all above the limit too, as after a boost: one after the other they do.
        var (running, other) = (_running, _runningOther);
        _running = Math.Min(running, _active) - 1;
        _runningOther = Math.Min(other, _active - _kept) - 1;
        var waits = Next(out var at, out var run, out var start);
        (_running, _runningOther) = (running, other);
        if (!waits)
        {
            return false;
        }

        // A team run's own thread goes ahead of all but the ground, its helpers by their band.
        var owner = start >= 0 ? _team[start] : run is { IsAsleep: true } ? run.Slot : -1;
        return owner >= 0
            ? RanksAhead(owner, sleeps: start < 0, index)
            : _slots[run?.Slot ?? _heap[at]].Band > _slots[index].Band;
    }

    // What a free thread does next: join or wake a team run, start a team request, or start the heap's request at a position.
    private bool Next(out int at, out TeamRun? run, out int start)
    {
        at = _heapCount == 0 ? -1 : _stopping ? 0 : _held || IsFull || !Fits(_heap[0]) ? -1 : Startable();
        (run, start) = (null, -1);
        return (HasTeams && PickTeam(at, out run, out start)) || at >= 0;
    }
}

/// <summary>One request's run on a thread of the pool: where it may pause, and how long it went without.</summary>
/// <remarks>Belongs to the run's own thread, but for what is marked.</remarks>
/// <param name="scheduler">Whose thread it runs on.</param>
/// <param name="slot">The request's slot: its band, its priority, its place among equals.</param>
/// <param name="band">The request's band.</param>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "A SemaphoreSlim whose wait handle is never asked for holds nothing to release, and a late signal may still reach it.")]
internal class PoolRun(StreamingScheduler scheduler, int slot, int band)
{
    [ThreadStatic]
    private static bool t_inBody;

    private readonly SemaphoreSlim _signal = new(0);
    private long _edge = scheduler.Time.GetTimestamp();
    private long _longest;
    private int _cancelled;

    public int Slot { get; } = slot;

    // Written under the scheduler's lock while the run sleeps.
    public int Band { get; set; } = band;

    // Written under the scheduler's lock, read at every edge.
    public bool IsCancelled
    {
        get => Volatile.Read(ref _cancelled) != 0;
        set => Volatile.Write(ref _cancelled, value ? 1 : 0);
    }

    /// <summary>The longest time the run went without a chunk edge or pause point.</summary>
    public TimeSpan LongestStretch => Scheduler.Time.GetElapsedTime(0, Volatile.Read(ref _longest));

    protected StreamingScheduler Scheduler { get; } = scheduler;

    // Whether this thread is inside a loop's body: its chunk edges are the pause points then.
    protected static bool IsInBody => t_inBody;

    /// <summary>The work itself starts: what came before it, such as a wait while the pool was held, is no stretch.</summary>
    public void Begin() => _edge = Scheduler.Time.GetTimestamp();

    /// <summary>The work itself has ended.</summary>
    public void End() => Measure(_edge);

    // From any thread.
    public void Signal() => _signal.Release();

    public void WaitForSignal() => _signal.Wait();

    /// <summary>Lets the pool take the thread back for a while. On the run's own thread.</summary>
    /// <exception cref="OperationCanceledException">The request was cancelled.</exception>
    public void PausePoint(CancellationToken token)
    {
        if (t_inBody)
        {
            token.ThrowIfCancellationRequested();
            return;
        }

        Edge(token);
    }

    /// <summary>Runs a loop's chunks, with an edge before each.</summary>
    public virtual void For(int count, int grain, Action<int, int> body, CancellationToken token)
    {
        if (t_inBody)
        {
            TeamRun.Loop.RunSerially(count, grain, body, token);
            return;
        }

        for (long from = 0; from < count; from += grain)
        {
            Edge(token);
            t_inBody = true;
            try
            {
                body((int)from, (int)Math.Min(count, from + grain));
            }
            finally
            {
                t_inBody = false;
            }
        }
    }

    // Whether the run slept and lost its helpers.
    protected virtual bool Look()
    {
        if (Scheduler.PauseMustLook(Band))
        {
            Scheduler.Pause(this);
        }

        return false;
    }

    protected bool Edge(CancellationToken token)
    {
        Measure(_edge);
        var slept = Look();
        _edge = Scheduler.Time.GetTimestamp();

        // The scheduler marks a cancel before the request's own token is.
        if (IsCancelled)
        {
            throw new OperationCanceledException(token);
        }

        token.ThrowIfCancellationRequested();
        return slept;
    }

    protected static bool RunChunk(TeamRun.Loop loop)
    {
        t_inBody = true;
        try
        {
            return loop.RunNext();
        }
        finally
        {
            t_inBody = false;
        }
    }

    // From the run's own thread and its helpers'.
    protected void Measure(long from)
    {
        var length = Scheduler.Time.GetTimestamp() - from;
        var longest = Volatile.Read(ref _longest);
        while (length > longest)
        {
            var seen = Interlocked.CompareExchange(ref _longest, length, longest);
            if (seen == longest)
            {
                return;
            }

            longest = seen;
        }
    }
}
