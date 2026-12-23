namespace WBakeCost;

/// <summary>
/// A fixed set of threads that share one loop at a time, the caller among them. Chunks are claimed as threads get free,
/// so nothing a loop writes may depend on which thread ran a chunk.
/// </summary>
/// <remarks>A loop ends when its chunks are done, not when every thread has shown up: under play's load a below-normal
/// thread may not be scheduled for milliseconds, and nobody should wait for one that holds no work.</remarks>
internal sealed class Team : IDisposable
{
    private readonly Thread[] _threads;
    private readonly SemaphoreSlim[] _wake;
    private volatile Loop? _loop;
    private volatile bool _stop;

    public Team(int threads, ThreadPriority priority)
    {
        Threads = threads;
        Priority = priority;
        _threads = new Thread[threads - 1];
        _wake = new SemaphoreSlim[threads - 1];
        for (var t = 0; t < _threads.Length; t++)
        {
            var wake = _wake[t] = new SemaphoreSlim(0);
            _threads[t] = new Thread(() => Work(wake)) { IsBackground = true, Priority = priority, Name = "Bake" };
            _threads[t].Start();
        }
    }

    public int Threads { get; }

    public ThreadPriority Priority { get; }

    /// <summary>Runs <paramref name="body"/> over [0, count) in chunks of <paramref name="grain"/>.</summary>
    public void For(int count, int grain, Action<int, int> body)
    {
        if (count <= 0)
        {
            return;
        }

        if (_threads.Length == 0 || count <= grain)
        {
            for (var from = 0; from < count; from += grain)
            {
                body(from, Math.Min(count, from + grain));
            }

            return;
        }

        using var loop = new Loop(count, grain, body);
        _loop = loop;
        var helpers = Math.Min(_wake.Length, ((count + grain - 1) / grain) - 1);
        for (var t = 0; t < helpers; t++)
        {
            _wake[t].Release();
        }

        loop.Run();
        loop.Wait();
        _loop = null;
    }

    public void Dispose()
    {
        _stop = true;
        foreach (var wake in _wake)
        {
            wake.Release();
        }

        foreach (var thread in _threads)
        {
            thread.Join();
        }
    }

    private void Work(SemaphoreSlim wake)
    {
        while (true)
        {
            wake.Wait();
            if (_stop)
            {
                return;
            }

            _loop?.Run();
        }
    }

    private sealed class Loop(int count, int grain, Action<int, int> body) : IDisposable
    {
        private readonly ManualResetEventSlim _ended = new(false);
        private int _next;
        private int _done;

        public void Run()
        {
            // A late thread finds nothing left to claim and touches nothing else.
            while (Volatile.Read(ref _next) < count)
            {
                var from = Interlocked.Add(ref _next, grain) - grain;
                if (from >= count)
                {
                    return;
                }

                var to = Math.Min(count, from + grain);
                body(from, to);
                if (Interlocked.Add(ref _done, to - from) == count)
                {
                    _ended.Set();
                }
            }
        }

        public void Wait() => _ended.Wait();

        // The event's kernel handle is only made when someone blocks; the last Set may still be running, so leave it to
        // the finaliser rather than dispose it under that thread.
        public void Dispose()
        {
        }
    }
}
