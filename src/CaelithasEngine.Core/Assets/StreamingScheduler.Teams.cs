using System.Diagnostics.CodeAnalysis;

namespace CaelithasEngine.Core.Assets;

/// <summary>Work that may use several threads: it is given its <see cref="TeamRun"/> before its first stage.</summary>
internal interface ITeamWork : IStreamingWork
{
    void Join(TeamRun run);
}

// Teams: requests of a team lane, such as a body's Bake, whose run may take several threads (GenContext.For). One run is
// awake at a time; its own thread is the owner, and further threads join a loop as helpers and leave at any chunk edge.
//
// - Team requests wait apart from the heap (_team), as one that may not start would otherwise hide what waits behind it.
//   The better of the two, by band and priority, starts.
// - While none is awake, the next owner, a sleeper or a new request, goes ahead of all but the ground (OwnerMayGo):
//   a chain of stages would otherwise queue behind a whole forest again and again. Helpers go by band and priority.
// - An owner stands aside for a more urgent one only if that one would get its place (OwnerMayGo), or neither would run.
// - Helpers aren't requests: the awake run says how many its loop has use for (Wants), and a free thread joins.
// - An owner that gives way sleeps on its own signal, never on _lock, so it can't swallow a pulse meant for a thread that
//   looks for work. A free thread wakes it when its turn comes, and it then holds a place again. A cancel or the
//   scheduler's end wakes it at once.
// - Threads: SpareThreads more than Threads exist once a team lane is used, so sleeping owners never use up the others.
public sealed partial class StreamingScheduler
{
    // The most owners that sleep for a more urgent request: one more urgent than all of them then waits for the awake run
    // to end. The awake one can always sleep for the ground as well.
    private const int UrgentSleepers = 2;

    internal const int SpareThreads = UrgentSleepers + 1;

    private readonly List<TeamRun> _runs = [];
    private int[] _team = new int[8];
    private int _teamCount;
    private int _teamLimit = 1;
    private int _runningTeam;
    private int _sleeping;
    private TeamRun? _awake;
    private Thread[]? _spares;

    /// <summary>The most threads all team lanes' runs hold together; at least 1. Helpers above it leave at their next
    /// chunk.</summary>
    internal int TeamLimit
    {
        get
        {
            lock (_lock)
            {
                return _teamLimit;
            }
        }

        set
        {
            lock (_lock)
            {
                _teamLimit = Math.Max(1, value);
                Monitor.PulseAll(_lock);
            }
        }
    }

    internal TimeProvider Time => _time;

    // Whether a chunk edge needs a look under the lock. Read without it: a value just missed is seen at the next edge.
    internal bool TeamsMustLook => Volatile.Read(ref _heapCount) > 0 || Volatile.Read(ref _teamCount) > 0 || Volatile.Read(ref _sleeping) > 0
        || Volatile.Read(ref _held) || Volatile.Read(ref _stopping) || Volatile.Read(ref _runningTeam) > Volatile.Read(ref _teamLimit);

    // The awake run's loop has this many chunks its owner needn't do itself: ask for as many helpers as the limit allows,
    // until one finds nothing left to do. The count follows from what is there now, never from joins and leaves counted
    // up, so a helper still on its way out of the last loop, or a limit that rises, can't leave the loop short.
    internal void AskForHelpers(TeamRun run, int chunks)
    {
        lock (_lock)
        {
            if (_awake != run || _stopping)
            {
                return;
            }

            run.Wants = chunks;
            run.Ask++;
            var room = Math.Min(_teamLimit - _runningTeam, Math.Min(_active - _running, _active - _kept - _runningOther));
            for (var i = Math.Min(Missing(run), room); i > 0; i--)
            {
                Monitor.Pulse(_lock);
            }
        }
    }

    private int Missing(TeamRun run) => Math.Min(run.Wants, _teamLimit - 1) - run.Helpers;

    // A helper at a chunk edge: true when it gives way. Its place is free from here on, so two helpers never leave for one
    // waiting request; the thread then looks for the best request itself.
    internal bool HelperLeaves(TeamRun run)
    {
        lock (_lock)
        {
            if (_awake == run && !_held && _runningTeam <= _teamLimit && !HoldsBack(run) && !MoreUrgentWaits(run))
            {
                return false;
            }

            HelperEnded(run);
            return true;
        }
    }

    // The owner at a chunk edge or pause point: returns once it may go on, or was cancelled.
    // Returns whether it slept: its helpers left meanwhile.
    internal bool OwnerEdge(TeamRun run)
    {
        var slept = false;
        while (true)
        {
            lock (_lock)
            {
                // Asleep, an old signal woke it: its turn hasn't come.
                if (!run.IsAsleep && (run.IsCancelled || _stopping || (!_held && !OwnerGivesWay(run))))
                {
                    return slept;
                }

                // Held, it keeps its place, as every run does; otherwise it gives it up until a thread wakes it.
                if (!run.IsAsleep && !_held)
                {
                    slept = true;
                    PlaceEnded();
                    _runningTeam--;
                    _awake = null;
                    run.Wants = 0;
                    run.IsAsleep = true;
                    _sleeping++;
                    Monitor.PulseAll(_lock);
                }
            }

            run.WaitForSignal();
        }
    }

    // What a free thread may do for a team: join the awake run as a helper, wake a sleeping owner, or start a request.
    // Better than the heap's candidate, or with none (heapAt −1). start is a position in _team.
    private bool PickTeam(int heapAt, out TeamRun? run, out int start)
    {
        run = null;
        start = -1;
        if (_stopping)
        {
            // Everything queued still runs, one thread each.
            start = _teamCount > 0 ? BestTeamRequest() : -1;
            return start >= 0;
        }

        if (_held || IsFull || _runningOther >= _active - _kept || _runningTeam >= _teamLimit)
        {
            return false;
        }

        if (_awake is { } awake)
        {
            run = Missing(awake) > 0 && !MoreUrgentWaits(awake) && (heapAt < 0 || Before(awake.Slot, _heap[heapAt])) ? awake : null;
            return run is not null;
        }

        run = BestSleeper() is { } sleeper && OwnerMayGo(sleeper.Slot, sleeps: true, heapAt) ? sleeper : null;
        if (_teamCount > 0 && _sleeping < SpareThreads && BestTeamRequest() is var best && (run is null || Before(_team[best], run.Slot))
            && OwnerMayGo(_team[best], sleeps: false, heapAt))
        {
            run = null;
            start = best;
        }

        return run is not null || start >= 0;
    }

    // Whether an owner would get a place that the heap's request at heapAt (−1 for none) could take: by its rank, and ahead
    // of all below the ground's band. Never ahead of that band, whichever lane the request came through: an owner sleeps for
    // it (OwnerGivesWay), and would be woken and sleep again for ever. With a single thread a new run waits its turn, or
    // placements would wait for a whole Bake.
    private bool OwnerMayGo(int owner, bool sleeps, int heapAt) => heapAt < 0 || Before(owner, _heap[heapAt])
        || (_slots[_heap[heapAt]].Band < _keptBand && (sleeps || _active - _kept > 1));

    private TeamRun? BestSleeper()
    {
        TeamRun? best = null;
        if (_sleeping > 0)
        {
            foreach (var run in _runs)
            {
                if (run.IsAsleep && (best is null || Before(run.Slot, best.Slot)))
                {
                    best = run;
                }
            }
        }

        return best;
    }

    private int BestTeamRequest()
    {
        var best = 0;
        for (var i = 1; i < _teamCount; i++)
        {
            if (Before(_team[i], _team[best]))
            {
                best = i;
            }
        }

        return best;
    }

    // Under the lock: a thread joins or wakes the run. ask is what a helper came for.
    private bool JoinOrWake(TeamRun run, out int ask)
    {
        ask = run.Ask;
        PlaceTaken();
        _runningTeam++;
        if (run.IsAsleep)
        {
            _awake = run;
            WakeSleeper(run);
            return false;
        }

        run.Helpers++;
        return true;
    }

    private void Help(TeamRun run, int ask)
    {
        if (run.Help())
        {
            return;
        }

        lock (_lock)
        {
            HelperEnded(run);
            if (run.Ask == ask)
            {
                run.Wants = 0; // nothing left of the loop it came for
            }

            Monitor.Pulse(_lock);
        }
    }

    private void HelperEnded(TeamRun run)
    {
        run.Helpers--;
        PlaceEnded();
        _runningTeam--;
    }

    // A team's thread takes or gives up a place: never a kept one.
    private void PlaceTaken()
    {
        CountBusy();
        _running++;
        _runningOther++;
    }

    private void PlaceEnded()
    {
        CountBusy();
        _running--;
        _runningOther--;
    }

    private void WakeSleeper(TeamRun run)
    {
        run.IsAsleep = false;
        _sleeping--;
        run.Signal();
    }

    // Wakes a sleeping owner to unwind, whatever the limits: it holds a place until it ends, but isn't the awake run.
    private void WakeToEnd(TeamRun run)
    {
        if (run.IsAsleep)
        {
            PlaceTaken();
            _runningTeam++;
            WakeSleeper(run);
        }
        else
        {
            run.Signal();
        }
    }

    private TeamRun StartRun(int index)
    {
        var run = new TeamRun(this, index);
        _runs.Add(run);
        _runningTeam++;

        // While stopping, several may run at once, each alone.
        _awake ??= run;
        return run;
    }

    // Its request ended: finished, failed or cancelled. No helper is inside any more (TeamRun.For).
    private void EndRun(int index)
    {
        var at = RunOf(index);
        if (at < 0)
        {
            return;
        }

        _runningTeam--;
        if (_awake == _runs[at])
        {
            _awake = null;
        }

        _runs.RemoveAt(at);
        Monitor.PulseAll(_lock);
    }

    private int RunOf(int index)
    {
        for (var i = 0; i < _runs.Count; i++)
        {
            if (_runs[i].Slot == index)
            {
                return i;
            }
        }

        return -1;
    }

    // A running team request was cancelled: it must see it wherever it waits.
    private void CancelRun(int index)
    {
        if (RunOf(index) is >= 0 and var at)
        {
            _runs[at].IsCancelled = true;
            WakeToEnd(_runs[at]);
        }
    }

    private void SignalRuns(bool stopping)
    {
        foreach (var run in _runs)
        {
            if (stopping)
            {
                WakeToEnd(run);
            }
            else if (!run.IsAsleep)
            {
                run.Signal();
            }
        }
    }

    // Whether a request that ranks ahead of the run waits only because this thread isn't free. By the same rule that
    // starts requests, so the two can't disagree.
    private bool HoldsBack(TeamRun run)
    {
        if (_heapCount == 0 || !Before(_heap[0], run.Slot))
        {
            return false;
        }

        if (!IsFull && MayStart(_heap[0]))
        {
            return false; // a free thread takes it
        }

        return !IsFullWithoutOne && (IsKept(_heap[0]) || _runningOther - 1 < _active - _kept || (IsFull && _keptQueued > 0));
    }

    // An owner stays for other work, so that a run always goes on. It leaves for a more urgent team request, and for a kept
    // lane's, such as a Surface Chunk, when none of those runs at all: never in a pool that keeps threads for them.
    private bool OwnerGivesWay(TeamRun run)
    {
        if (_awake != run)
        {
            return false;
        }

        if (_sleeping < SpareThreads && _keptQueued > 0 && _running == _runningOther && IsFull && !IsFullWithoutOne && _keptBand > _slots[run.Slot].Band && run.Helpers == 0)
        {
            return true;
        }

        return _runningOther - 1 < _active - _kept && MoreUrgentWaits(run);
    }

    // Whether the run is to stand aside for another one, which would then go: its helpers leave, and its owner sleeps.
    private bool MoreUrgentWaits(TeamRun run)
    {
        if (_sleeping >= UrgentSleepers)
        {
            return false;
        }

        var head = _heapCount > 0 ? 0 : -1;
        return (_teamCount > 0 && _team[BestTeamRequest()] is var request && IsMoreUrgent(request, run.Slot) && OwnerMayGo(request, sleeps: false, head))
            || (BestSleeper() is { } sleeper && IsMoreUrgent(sleeper.Slot, run.Slot) && OwnerMayGo(sleeper.Slot, sleeps: true, head));
    }

    private bool IsFullWithoutOne => _running - 1 >= _active && _running - _runningOther >= _kept;

    // Strictly: an equal one waits, or two would take turns for ever.
    private bool IsMoreUrgent(int a, int b) =>
        _slots[a].Band > _slots[b].Band || (_slots[a].Band == _slots[b].Band && _slots[a].Priority > _slots[b].Priority);

    private void AddTeamRequest(int index)
    {
        if (_teamCount == _team.Length)
        {
            Array.Resize(ref _team, _teamCount * 2);
        }

        _slots[index].HeapIndex = _teamCount;
        _team[_teamCount++] = index;
        if (_spares is null)
        {
            _spares = new Thread[SpareThreads];
            for (var i = 0; i < _spares.Length; i++)
            {
                _spares[i] = NewThread(_threads.Length + i);
                _spares[i].Start();
            }
        }
    }

    private void RemoveTeamRequest(int position)
    {
        var last = _team[--_teamCount];
        if (position != _teamCount)
        {
            _team[position] = last;
            _slots[last].HeapIndex = position;
        }
    }
}

/// <summary>One team request's run: its owner thread's loops, and the helpers that join them.</summary>
/// <remarks>The fields marked so belong to the scheduler's lock. A loop is an object of its own, so a helper that comes
/// late finds it closed and touches nothing.</remarks>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "A SemaphoreSlim whose wait handle is never asked for holds nothing to release, and a late signal may still reach it.")]
internal sealed class TeamRun(StreamingScheduler scheduler, int slot)
{
    [ThreadStatic]
    private static bool _inBody;

    private readonly SemaphoreSlim _signal = new(0);
    private Loop? _loop;
    private long _edge = scheduler.Time.GetTimestamp();
    private long _longest;
    private int _cancelled;

    /// <summary>The request's slot: its band, its priority, its place among equals.</summary>
    public int Slot { get; } = slot;

    // Under the scheduler's lock.
    public int Wants { get; set; }

    public int Ask { get; set; }

    public int Helpers { get; set; }

    public bool IsAsleep { get; set; }

    // Written under the scheduler's lock, read at every edge.
    public bool IsCancelled
    {
        get => Volatile.Read(ref _cancelled) != 0;
        set => Volatile.Write(ref _cancelled, value ? 1 : 0);
    }

    /// <summary>The longest time the run went without a chunk edge or pause point.</summary>
    public TimeSpan LongestStretch => scheduler.Time.GetElapsedTime(0, Volatile.Read(ref _longest));

    /// <summary>The work itself starts: what came before it, such as a wait while the pool was held, is no stretch.</summary>
    public void Begin() => _edge = scheduler.Time.GetTimestamp();

    public void Signal() => _signal.Release();

    public void WaitForSignal() => _signal.Wait();

    /// <summary>Lets the pool take the thread back for a while. On the owner's thread.</summary>
    /// <exception cref="OperationCanceledException">The request was cancelled.</exception>
    public void PausePoint(CancellationToken token)
    {
        if (_inBody)
        {
            token.ThrowIfCancellationRequested();
            return; // inside a loop's body: its chunk edges are the pause points
        }

        Edge(token);
    }

    public void For(int count, int grain, Action<int, int> body, CancellationToken token)
    {
        // A loop inside a body runs on the thread it is on.
        if (_inBody)
        {
            Loop.RunSerially(count, grain, body, token);
            return;
        }

        var loop = new Loop(count, grain, body);
        Volatile.Write(ref _loop, loop);
        try
        {
            if (loop.ChunksLeft > 1)
            {
                scheduler.AskForHelpers(this, loop.ChunksLeft - 1);
            }

            while (true)
            {
                if (Edge(token) && loop.ChunksLeft > 1)
                {
                    scheduler.AskForHelpers(this, loop.ChunksLeft - 1);
                }

                if (!RunChunk(loop))
                {
                    break;
                }
            }
        }
        finally
        {
            // By every path: nobody is inside a chunk once this returns, so the memory a body writes may be given back.
            Volatile.Write(ref _loop, null);
            loop.Close();
        }

        loop.ThrowIfFailed();
    }

    /// <summary>A helper's part, on its thread: chunks until none is left or it gives way.</summary>
    /// <returns>True when it gave way, and the scheduler already counted it out.</returns>
    public bool Help()
    {
        if (Volatile.Read(ref _loop) is not { } loop || !loop.TryEnter())
        {
            return false;
        }

        try
        {
            while (true)
            {
                if (IsCancelled)
                {
                    return false;
                }

                if (scheduler.TeamsMustLook && scheduler.HelperLeaves(this))
                {
                    return true;
                }

                var from = scheduler.Time.GetTimestamp();
                if (!RunChunk(loop))
                {
                    return false;
                }

                Measure(from);
            }
        }
        finally
        {
            loop.Exit();
        }
    }

    // Whether the owner slept.
    private bool Edge(CancellationToken token)
    {
        Measure(_edge);
        var slept = scheduler.TeamsMustLook && scheduler.OwnerEdge(this);
        _edge = scheduler.Time.GetTimestamp();
        ThrowIfCancelled(token);
        return slept;
    }

    private static bool RunChunk(Loop loop)
    {
        _inBody = true;
        try
        {
            return loop.RunNext();
        }
        finally
        {
            _inBody = false;
        }
    }

    private void ThrowIfCancelled(CancellationToken token)
    {
        // The scheduler marks a cancel before the request's own token is.
        if (IsCancelled)
        {
            throw new OperationCanceledException(token);
        }

        token.ThrowIfCancellationRequested();
    }

    private void Measure(long from)
    {
        var length = scheduler.Time.GetTimestamp() - from;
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

    /// <summary>One loop's chunks, claimed in order by whoever is free.</summary>
    internal sealed class Loop(int count, int grain, Action<int, int> body)
    {
        private readonly object _gate = new();
        private readonly int _chunks = count <= 0 ? 0 : (int)(((long)count + grain - 1) / grain);
        private int _next;
        private int _inside;
        private bool _closed;
        private System.Runtime.ExceptionServices.ExceptionDispatchInfo? _failure;

        public int ChunksLeft => Math.Max(0, _chunks - Volatile.Read(ref _next));

        public static void RunSerially(int count, int grain, Action<int, int> body, CancellationToken token)
        {
            for (long from = 0; from < count; from += grain)
            {
                token.ThrowIfCancellationRequested();
                body((int)from, (int)Math.Min(count, from + grain));
            }
        }

        // Runs the next chunk; false when none is left. A body's exception ends the claiming and goes to the owner.
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Rethrown on the owner's thread; one that escapes a helper would end the process.")]
        public bool RunNext()
        {
            if (Volatile.Read(ref _next) >= _chunks)
            {
                return false;
            }

            var chunk = Interlocked.Increment(ref _next) - 1;
            if (chunk >= _chunks)
            {
                return false;
            }

            try
            {
                var from = (long)chunk * grain;
                body((int)from, (int)Math.Min(count, from + grain));
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref _failure, System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception), null);
                Volatile.Write(ref _next, _chunks);
            }

            return true;
        }

        public bool TryEnter()
        {
            lock (_gate)
            {
                if (_closed)
                {
                    return false;
                }

                _inside++;
                return true;
            }
        }

        public void Exit()
        {
            lock (_gate)
            {
                if (--_inside == 0)
                {
                    Monitor.PulseAll(_gate);
                }
            }
        }

        public void Close()
        {
            lock (_gate)
            {
                _closed = true;
                while (_inside > 0)
                {
                    Monitor.Wait(_gate);
                }
            }
        }

        public void ThrowIfFailed() => _failure?.Throw();
    }
}
