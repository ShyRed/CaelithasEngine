using Brutal.Concurrency.Jobs;
using CaelithasEngine.Core.Jobs;

namespace CaelithasEngine.Bench.Benchmarks;

// A fixed worker count, not the machine's: the numbers stay comparable between machines with different core counts.
internal abstract class JobGraphBenchmark : Benchmark
{
    private const uint Workers = 3;
    private const int WorkPerJob = 200;

    private JobScheduler? _scheduler;
    private JobGraph? _graph;
    private SpinJob[] _jobs = [];

    // The jobs in the graph, in the order they were added.
    protected abstract int JobCount { get; }

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        _scheduler = new JobScheduler(Workers, "Bench", ThreadPriority.Normal);
        _graph = new JobGraph(_scheduler);
        _jobs = new SpinJob[JobCount];
        for (var i = 0; i < _jobs.Length; i++)
        {
            _jobs[i] = new SpinJob((uint)random.Next(1, int.MaxValue), WorkPerJob);
        }

        Build(_graph, _jobs);
    }

    public override void Invoke() => _graph!.Run();

    protected abstract void Build(JobGraph graph, SpinJob[] jobs);

    // A small fixed amount of integer work that depends on the seed, kept in a field so it is never dropped.
    protected sealed class SpinJob(uint state, int iterations) : IJob
    {
        private uint _state = state;

        public void Run()
        {
            var s = _state;
            for (var i = 0; i < iterations; i++)
            {
                s ^= s << 13;
                s ^= s >> 17;
                s ^= s << 5;
            }

            _state = s;
        }
    }
}

/// <summary>64 jobs in a line, each depending on the one before: 64 waves of one job, run on the owner thread.</summary>
internal sealed class JobGraphChain : JobGraphBenchmark
{
    public override string Name => "JobGraph.Chain64";

    protected override int JobCount => 64;

    protected override void Build(JobGraph graph, SpinJob[] jobs)
    {
        var previous = graph.Add(jobs[0]);
        for (var i = 1; i < jobs.Length; i++)
        {
            previous = graph.Add(jobs[i], previous);
        }
    }
}

/// <summary>8 waves of 8 jobs, each job depending on the whole wave before: 8 scheduler batches.</summary>
internal sealed class JobGraphWaves : JobGraphBenchmark
{
    private const int Width = 8;

    public override string Name => "JobGraph.Waves8x8";

    protected override int JobCount => Width * 8;

    protected override void Build(JobGraph graph, SpinJob[] jobs)
    {
        var previous = new JobHandle[Width];
        var current = new JobHandle[Width];
        for (var wave = 0; wave < jobs.Length / Width; wave++)
        {
            for (var i = 0; i < Width; i++)
            {
                current[i] = wave == 0 ? graph.Add(jobs[i]) : graph.Add(jobs[(wave * Width) + i], previous);
            }

            (previous, current) = (current, previous);
        }
    }
}
