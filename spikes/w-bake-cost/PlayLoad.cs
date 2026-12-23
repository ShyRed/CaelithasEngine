using System.Diagnostics;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Procedural.Noise;

namespace WBakeCost;

/// <summary>Threads that keep the machine busy as play does, and note how their Frames fare.</summary>
internal sealed class PlayLoad : IDisposable
{
    private const double FrameMs = 7.3, MainMs = 2.8, WorkerMs = 0.3, TickMs = 2, DriverMs = 1;
    private const int FrameWorkers = 15;

    private readonly List<Thread> _threads = [];
    private readonly SemaphoreSlim _burst = new(0);
    private readonly SemaphoreSlim _draw = new(0);
    private readonly List<double> _frames = new(1 << 16);
    private const double UnitsPerMs = 20_300; // noise samples, set once on this laptop so that every process loads alike
    private volatile bool _stop;
    private long _copied;

    /// <param name="poolThreads">Generation threads beside the Bake's.</param>
    /// <param name="memory">Whether half of the pool's work streams through memory past the last cache.</param>
    /// <param name="menu">Only the main thread, as in a menu.</param>
    /// <param name="game">Only the pool's threads: a real game runs beside and brings the rest.</param>
    public PlayLoad(int poolThreads, bool memory, bool menu, bool game)
    {
        if (OperatingSystem.IsWindows())
        {
            _ = TimeBeginPeriod(1); // Sleep(1) sleeps about 1 ms, not 15
        }

        for (var t = 0; t < poolThreads; t++)
        {
            Add(() => Pool(memory), ThreadPriority.BelowNormal);
        }

        FrameWorkersRun = !menu && !game;
        if (!game)
        {
            Add(Main, ThreadPriority.Normal);
        }

        if (FrameWorkersRun)
        {
            for (var t = 0; t < FrameWorkers; t++)
            {
                Add(() => Helper(_burst, WorkerMs), ThreadPriority.BelowNormal);
            }

            Add(() => Helper(_draw, DriverMs), ThreadPriority.Normal);
            Add(Ticks, ThreadPriority.Normal);
        }
    }

    private bool FrameWorkersRun { get; }

    /// <summary>Bytes the pool has copied so far.</summary>
    public long Copied => Interlocked.Read(ref _copied);

    /// <summary>Milliseconds each Frame took from its due time to the end of its work since the last call.</summary>
    public double[] TakeFrames()
    {
        lock (_frames)
        {
            var taken = _frames.ToArray();
            _frames.Clear();
            return taken;
        }
    }

    public void Dispose()
    {
        _stop = true;
        _burst.Release(FrameWorkers);
        _draw.Release();
        foreach (var thread in _threads)
        {
            thread.Join();
        }
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint milliseconds);

    private void Add(Action body, ThreadPriority priority)
    {
        var thread = new Thread(() => body()) { IsBackground = true, Priority = priority, Name = "Play" };
        _threads.Add(thread);
        thread.Start();
    }

    /// <summary>Noise samples a millisecond on an idle core, the best of many tries.</summary>
    public static double Calibrate()
    {
        var best = double.MaxValue;
        for (var k = 0; k < 2000; k++)
        {
            var begin = Stopwatch.GetTimestamp();
            Noise(1000, k);
            best = Math.Min(best, Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
        }

        return 1000 / best;
    }

    // A fixed amount of work, not a fixed time: a Frame that loses its core must take longer.
    private static double Noise(int samples, double at)
    {
        var key = new NoiseKey(1, 2, 3);
        double sum = 0;
        for (var k = 0; k < samples; k++)
        {
            sum += GradientNoise.Sample(key, new double3(at + (k * 0.37), k * 0.11, at));
        }

        return sum;
    }

    private void Main()
    {
        var walk = new long[4 << 17]; // 4 MB
        var clock = Stopwatch.StartNew();
        var due = 0.0;
        long sum = 0;
        while (!_stop)
        {
            due = Math.Max(due + FrameMs, clock.Elapsed.TotalMilliseconds - FrameMs);
            while (clock.Elapsed.TotalMilliseconds < due)
            {
                Thread.Sleep(1); // gives the core away, as waiting for the GPU does
            }

            if (FrameWorkersRun)
            {
                _burst.Release(FrameWorkers);
                _draw.Release();
            }

            for (var k = 0; k < walk.Length; k += 8)
            {
                sum += walk[k]++;
            }

            sum += (long)Noise((int)(UnitsPerMs * (MainMs - 0.3)), sum & 7);
            lock (_frames)
            {
                _frames.Add(clock.Elapsed.TotalMilliseconds - due);
            }
        }

        GC.KeepAlive(sum);
    }

    private void Helper(SemaphoreSlim wake, double ms)
    {
        while (true)
        {
            wake.Wait();
            if (_stop)
            {
                return;
            }

            Noise((int)(UnitsPerMs * ms), 3);
        }
    }

    private void Ticks()
    {
        while (!_stop)
        {
            Thread.Sleep(31);
            Noise((int)(UnitsPerMs * TickMs), 5);
        }
    }

    private void Pool(bool memory)
    {
        var chunk = new double[67 * 67];
        var source = new byte[memory ? 24 << 20 : 0];
        var target = new byte[source.Length];
        var round = 0;
        while (!_stop)
        {
            for (var k = 0; k < chunk.Length; k++)
            {
                chunk[k] = Noise(20, k + round);
            }

            // About as long as the chunk above, in blocks that let a stop through.
            source.AsSpan().CopyTo(target);
            round++;
            Interlocked.Add(ref _copied, source.Length);
        }

        GC.KeepAlive(target);
    }
}
