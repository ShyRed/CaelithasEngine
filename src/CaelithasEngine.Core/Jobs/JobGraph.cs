using System.Runtime.ExceptionServices;
using Brutal.Concurrency.Jobs;

namespace CaelithasEngine.Core.Jobs;

/// <summary>Runs jobs with dependencies on a BRUTAL <see cref="JobScheduler"/>, inside one Tick or Frame.</summary>
/// <remarks>
/// <para>
/// A job's wave is one more than its deepest dependency. <see cref="Run"/> runs the waves in order: each is one
/// scheduler batch, and the owner thread runs the wave's first job itself instead of only waiting. A batch costs
/// about 6 µs, so a graph suits a few dozen coarse jobs per Tick, not one job per entity.
/// </para>
/// <para>
/// Owned by one thread, which also owns the scheduler: a scheduler runs one batch at a time. Build the graph once
/// and run it every Tick, or <see cref="Clear"/> and rebuild it every Tick. Either allocates nothing once its
/// buffers have grown. Jobs are reused objects, never allocated per run.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var physics = graph.Add(stepZones);
/// graph.Add(encodeReplication, physics);
/// graph.Run();
/// </code>
/// </example>
public sealed class JobGraph
{
    private readonly JobScheduler _scheduler;
    private Entry[] _entries = [];
    private int[] _order = [];
    private int[] _waveStarts = [];
    private int[] _cursors = [];
    private int _count;
    private int _waves;
    private int _build;
    private ExceptionDispatchInfo? _failure;

    /// <summary>Creates an empty graph that runs on <paramref name="scheduler"/>.</summary>
    public JobGraph(JobScheduler scheduler)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        _scheduler = scheduler;
    }

    /// <summary>The number of jobs in the graph.</summary>
    public int Count => _count;

    /// <summary>Adds a job with no dependencies.</summary>
    /// <param name="job">The job; it runs once per <see cref="Run"/>.</param>
    /// <param name="cost">Relative cost, so the scheduler can balance its workers.</param>
    public JobHandle Add(IJob job, int cost = 1) => Add(job, [], cost);

    /// <summary>Adds a job that starts after <paramref name="dependsOn"/> finishes.</summary>
    public JobHandle Add(IJob job, JobHandle dependsOn, int cost = 1) => Add(job, [dependsOn], cost);

    /// <summary>Adds a job that starts after every job in <paramref name="dependsOn"/> finishes.</summary>
    /// <exception cref="ArgumentException">A dependency came from another graph or from before <see cref="Clear"/>.</exception>
    public JobHandle Add(IJob job, ReadOnlySpan<JobHandle> dependsOn, int cost = 1)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cost);

        var wave = 0;
        foreach (var dependency in dependsOn)
        {
            if (dependency.Build != _build || (uint)dependency.Index >= (uint)_count || dependency.Graph != this)
            {
                throw new ArgumentException(
                    "A dependency is not a job of this graph since its last Clear(). Add dependencies to the same graph after Clear(), before the jobs that need them.",
                    nameof(dependsOn));
            }

            wave = Math.Max(wave, _entries[dependency.Index].Wave + 1);
        }

        if (_count == _entries.Length)
        {
            Grow();
        }

        var entry = _entries[_count] ??= new Entry(this);
        entry.Job = job;
        entry.Cost = cost;
        entry.Wave = wave;
        _waves = Math.Max(_waves, wave + 1);
        return new JobHandle(this, _count++, _build);
    }

    /// <summary>Removes every job. Handles from before the call can no longer be dependencies.</summary>
    public void Clear()
    {
        for (var i = 0; i < _count; i++)
        {
            _entries[i].Job = null;
        }

        _count = 0;
        _waves = 0;
        _build++;
    }

    /// <summary>Runs every job once, each after its dependencies, and returns when all have finished.</summary>
    /// <remarks>If a job throws, its wave finishes, no later wave starts, and the first exception is rethrown here.</remarks>
    public void Run()
    {
        if (_count == 0)
        {
            return;
        }

        SortByWave();
        for (var wave = 0; wave < _waves; wave++)
        {
            var start = _waveStarts[wave];
            var end = _waveStarts[wave + 1];
            for (var i = start + 1; i < end; i++)
            {
                var entry = _entries[_order[i]];
                _scheduler.Queue(entry, entry.Cost);
            }

            if (end - start > 1)
            {
                _scheduler.ExecuteJobs();
            }

            _entries[_order[start]].Run();

            if (end - start > 1)
            {
                _scheduler.Wait();
            }

            var failure = Interlocked.Exchange(ref _failure, null);
            failure?.Throw();
        }
    }

    private void SortByWave()
    {
        if (_waveStarts.Length < _waves + 1)
        {
            _waveStarts = new int[_waves + 1];
            _cursors = new int[_waves + 1];
        }

        if (_order.Length < _count)
        {
            _order = new int[_entries.Length];
        }

        // Counting sort: count jobs per wave, turn the counts into start offsets, then place each job.
        var starts = _waveStarts.AsSpan(0, _waves + 1);
        starts.Clear();
        for (var i = 0; i < _count; i++)
        {
            starts[_entries[i].Wave + 1]++;
        }

        for (var wave = 1; wave <= _waves; wave++)
        {
            starts[wave] += starts[wave - 1];
        }

        var cursors = _cursors.AsSpan(0, _waves + 1);
        starts.CopyTo(cursors);
        for (var i = 0; i < _count; i++)
        {
            _order[cursors[_entries[i].Wave]++] = i;
        }
    }

    private void Grow() => Array.Resize(ref _entries, Math.Max(8, _entries.Length * 2));

    private void Fail(Exception exception) =>
        Interlocked.CompareExchange(ref _failure, ExceptionDispatchInfo.Capture(exception), null);

    // Wraps a job so its exception reaches the owner thread instead of ending the process on a worker.
    private sealed class Entry(JobGraph graph) : IJob
    {
        public IJob? Job { get; set; }

        public int Cost { get; set; }

        public int Wave { get; set; }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Rethrown on the owner thread by Run().")]
        public void Run()
        {
            try
            {
                Job!.Run();
            }
            catch (Exception exception)
            {
                graph.Fail(exception);
            }
        }
    }
}
