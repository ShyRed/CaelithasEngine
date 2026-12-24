using System.Collections.Concurrent;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Rendering.Views;

// Where the baker's workers finish atlases (ImpostorAtlas): threads of its own below the Generation pool's, so on Windows
// they take only the cores that the Frame, the tick and Generation leave; .NET gives threads no priorities on Linux. A
// mesh without its Impostor still draws, but a place whose content is not generated is empty (#348). A TaskScheduler, so
// a finish and its Parallel loops run here and never on the thread pool, whose threads run at normal priority. The
// threads start with the first finish.
internal sealed class ImpostorWorkers : TaskScheduler, IDisposable
{
    // Threads a quick finish runs on at most. Quick ones come while the near forest still generates, and even at the lowest
    // priority they share its cores: on 8 cores with 16 threads the forest is Visible at 2.1 s with 4 and at 2.2 to 2.5 s
    // with 14, against 2.0 s without quick ones (#395).
    private const int QuickThreads = 4;

    [ThreadStatic]
    private static ImpostorWorkers? s_current;

    private readonly BlockingCollection<Task> _tasks = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread[] _threads;
    private readonly ThreadPriority _priority;
    private bool _started;
    private bool _disposed;

    // As many threads as the pool has boosted, every core but the owners', since they only take what is left. A pool at
    // normal priority, as in tests, is not undercut: Windows starves lower threads under a test run's load.
    public ImpostorWorkers(GenerationPool pool)
    {
        var threads = pool.BoostedThreads;
        _priority = pool.Priority >= ThreadPriority.Normal ? pool.Priority : ThreadPriority.Lowest;
        _threads = new Thread[threads];
        Options = new ParallelOptions { TaskScheduler = this, MaxDegreeOfParallelism = threads, CancellationToken = _stop.Token };
        QuickOptions = new ParallelOptions { TaskScheduler = this, MaxDegreeOfParallelism = Math.Min(threads, QuickThreads), CancellationToken = _stop.Token };
    }

    // For the loops of a finish running here: they stop at the next row after Stop.
    public ParallelOptions Options { get; }

    // The same for a quick finish.
    public ParallelOptions QuickOptions { get; }

    public override int MaximumConcurrencyLevel => _threads.Length;

    // Runs work on one of the threads. Called by the main thread only.
    public Task<T> Run<T>(Func<T> work)
    {
        if (!_started)
        {
            _started = true;
            for (var i = 0; i < _threads.Length; i++)
            {
                _threads[i] = new Thread(Work) { IsBackground = true, Name = $"Impostors {i}", Priority = _priority };
                _threads[i].Start();
            }
        }

        return Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach, this);
    }

    // Stops the loops of a finish still running at their next row, so closing the game never waits for the lowest
    // priority to get its turn. Wait for the finish, then dispose.
    public void Stop() => _stop.Cancel();

    // Ends the threads, once no finish runs.
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tasks.CompleteAdding();
        if (_started)
        {
            foreach (var thread in _threads)
            {
                thread.Join();
            }
        }

        _tasks.Dispose();
        _stop.Dispose();
    }

    protected override void QueueTask(Task task) => _tasks.Add(task);

    // Only on these threads: a caller's thread would run it at its own priority.
    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => s_current == this && TryExecuteTask(task);

    protected override IEnumerable<Task> GetScheduledTasks() => [.. _tasks];

    private void Work()
    {
        s_current = this;
        foreach (var task in _tasks.GetConsumingEnumerable())
        {
            TryExecuteTask(task);
        }
    }
}
