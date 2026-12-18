using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// The GPU's graphics and memory clocks, power draw and temperature while a measurement runs, where the driver reports
// them: on NVIDIA GPUs, from one nvidia-smi on the PATH that prints them once a second (--loop-ms), so no process starts
// inside a measured window. It only reads them and changes no setting (no session changes a GPU's clocks, power limits
// or driver settings, docs/plans/nature-foundation-sessions.md). A worker thread reads its lines and hands samples to the
// main thread through a queue; the main thread drains it only when a measurement writes, never per Frame. Stop, and the
// process's exit, end nvidia-smi. On other GPUs, or without nvidia-smi (the AMD integrated GPU, lavapipe), the
// measurement goes on: one log line says why, and the output has no "gpuSensors". If the game dies without its exit
// handlers, nvidia-smi should end at its next write to the closed pipe.
internal sealed partial class GpuSensors(ILogger logger, string tool = "nvidia-smi")
{
    private readonly ConcurrentQueue<Sample> _queue = new();
    private readonly List<Sample> _samples = [];
    private bool _started;
    private volatile bool _stopping;
    private string _gpu = "";
    private volatile string? _unavailable;
    private volatile Process? _process;

    // A timestamp on the real clock, which the samples are stamped with: Stopwatch's, whatever clock the game runs on.
    public static long Now => Stopwatch.GetTimestamp();

    // Why there are no samples, once that is known: not an NVIDIA GPU, or the query tool would not run.
    public string? Unavailable => _unavailable;

    // Starts sampling the GPU named so, if it is an NVIDIA GPU. Samples until Stop; starts once.
    public void Start(string gpu)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        if (!gpu.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
        {
            NoSensors($"{gpu} is not an NVIDIA GPU");
            return;
        }

        _gpu = gpu;
        new Thread(Run) { IsBackground = true, Name = "GPU sensors", Priority = ThreadPriority.BelowNormal }.Start();
    }

    // Stops sampling: ends the query process, which ends the worker.
    public void Stop()
    {
        _stopping = true;
        Kill();
    }

    // "gpuSensors": the samples taken from one timestamp to another, as p50, mean, min and max of each reading.
    public void Write(Utf8JsonWriter json, string gpu, long from, long to)
    {
        while (_queue.TryDequeue(out var sample))
        {
            _samples.Add(sample);
        }

        var count = 0;
        foreach (var sample in _samples)
        {
            count += sample.At >= from && sample.At <= to ? 1 : 0;
        }

        if (count == 0)
        {
            return;
        }

        var values = new double[count];
        json.WriteStartObject("gpuSensors"u8);
        json.WriteString("source"u8, "nvidia-smi"u8);
        json.WriteString("gpu"u8, gpu);
        json.WriteNumber("samples"u8, count);
        Reading(json, "graphicsClockMhz", values, from, to, static s => s.GraphicsMhz);
        Reading(json, "memoryClockMhz", values, from, to, static s => s.MemoryMhz);
        Reading(json, "powerW", values, from, to, static s => s.PowerW);
        Reading(json, "temperatureC", values, from, to, static s => s.TemperatureC);
        json.WriteEndObject();
    }

    private void Reading(Utf8JsonWriter json, string name, double[] values, long from, long to, Func<Sample, double> read)
    {
        var n = 0;
        foreach (var sample in _samples)
        {
            if (sample.At >= from && sample.At <= to && double.IsFinite(read(sample)))
            {
                values[n++] = read(sample);
            }
        }

        if (n == 0)
        {
            return;
        }

        var sorted = values.AsSpan(0, n);
        sorted.Sort();
        var sum = 0.0;
        foreach (var v in sorted)
        {
            sum += v;
        }

        json.WriteStartObject(name);
        json.WriteNumber("p50"u8, sorted[(n - 1) / 2]);
        json.WriteNumber("mean"u8, sum / n);
        json.WriteNumber("min"u8, sorted[0]);
        json.WriteNumber("max"u8, sorted[^1]);
        json.WriteEndObject();
    }

    // One nvidia-smi that prints every GPU's readings once a second until it is killed; the measured GPU's lines are kept.
    private void Run()
    {
        var start = new ProcessStartInfo(tool, "--query-gpu=name,clocks.gr,clocks.mem,power.draw,temperature.gpu --format=csv,noheader,nounits --loop-ms=1000")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException($"{tool} did not start.");
            _process = process;
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Kill();
            if (_stopping)
            {
                Kill();
            }

            while (!_stopping && process.StandardOutput.ReadLine() is { } line)
            {
                var fields = line.Split(',', StringSplitOptions.TrimEntries);
                if (fields.Length == 5 && (string.Equals(fields[0], _gpu, StringComparison.OrdinalIgnoreCase) || _gpu.Contains(fields[0], StringComparison.OrdinalIgnoreCase)))
                {
                    _queue.Enqueue(new Sample(Now, Number(fields[1]), Number(fields[2]), Number(fields[3]), Number(fields[4])));
                }
            }

            Kill();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            NoSensors($"{tool} did not run: {exception.Message}");
        }
    }

    // Ends the query process, if it still runs; from either thread, or at the process's exit.
    private void Kill()
    {
        try
        {
            _process?.Kill();
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // It had exited already.
        }
    }

    private void NoSensors(string reason)
    {
        _unavailable = reason;
        LogNoSensors(logger, reason);
    }

    [LoggerMessage(1, LogLevel.Information, "--measure records no GPU clocks or power: {Reason}")]
    private static partial void LogNoSensors(ILogger logger, string reason);

    // A reading, or NaN where the driver reports none ("[N/A]").
    private static double Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

    private readonly record struct Sample(long At, double GraphicsMhz, double MemoryMhz, double PowerW, double TemperatureC);
}
