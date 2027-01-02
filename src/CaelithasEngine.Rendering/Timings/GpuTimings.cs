using System.Text.Json;
using System.Text.Json.Serialization;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Timings;

/// <summary>One pass's GPU time over the measured Frames, in milliseconds.</summary>
/// <param name="Pass">The pass's name.</param>
/// <param name="Mean">The mean.</param>
/// <param name="Min">The shortest.</param>
/// <param name="Max">The longest.</param>
public readonly record struct PassTiming(string Pass, double Mean, double Min, double Max);

/// <summary>GPU pass timings with what they were measured on, as Scripted Runs write them to JSON.</summary>
/// <remarks>Numbers compare only on the same GPU, driver and clocks, so the report names them.</remarks>
public sealed record GpuTimingReport
{
    /// <summary>The GPU's name.</summary>
    public required string Gpu { get; init; }

    /// <summary>The driver's name and version.</summary>
    public required string Driver { get; init; }

    /// <summary>Nanoseconds per timestamp tick, as the device reports it.</summary>
    public required double TimestampPeriodNanoseconds { get; init; }

    /// <summary>Whether the GPU's clocks were locked; <see langword="null"/> when unknown, which is the default.</summary>
    public bool? ClocksLocked { get; init; }

    /// <summary>How many Frames the numbers cover.</summary>
    public required long Frames { get; init; }

    /// <summary>How many Frames had no results yet when read, and were left out.</summary>
    public required long DroppedFrames { get; init; }

    /// <summary>The mean GPU time of a whole Frame, first pass start to last pass end, in milliseconds.</summary>
    public required double FrameMean { get; init; }

    /// <summary>Each pass, in run order.</summary>
    public required IReadOnlyList<PassTiming> Passes { get; init; }

    /// <summary>The report as indented JSON with camel-case names.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, GpuTimingJson.Default.GpuTimingReport);
}

/// <summary>Always-on GPU timestamps around every pass of the render graph, read back two Frames later without waiting.</summary>
/// <remarks>
/// <para>
/// One timestamp query pool per frame slot, reset at the start of the slot's command buffer, with a timestamp at
/// <c>ALL_COMMANDS</c> before each pass and after the last, so pass i spans timestamps i and i + 1 and includes its
/// barriers. A slot's results are read when the slot comes round again: its fence has signalled, so reading never
/// waits. A Frame whose results are not all available is dropped and counted. Owned by the main thread.
/// </para>
/// <para>
/// The statistics restart whenever the plan changes, since its passes may differ. Without timestamp support on the
/// graphics queue (<c>timestampValidBits</c> 0) nothing is measured and <see cref="IsSupported"/> is false.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var timings = game.Rendering.Timings;
/// File.WriteAllText("timings.json", timings.Report().ToJson());
/// </code>
/// </example>
public sealed unsafe class GpuTimings : IDisposable, Views.IViewPassMarks
{
    private const int Slots = Swapchains.Swapchain.FramesInFlight;

    // The first View's steps' timestamps (Views.ViewStep), after the passes' in each pool.
    private const int Steps = (int)Views.ViewStep.End + 1;

    // The clouds pass's steps' timestamps (CloudStep), after the View's.
    private const int CloudSteps = 8;

    private readonly Device _device;
    private readonly VkQueryPool[] _pools = new VkQueryPool[Slots];
    private readonly int[] _written = new int[Slots];
    private readonly ulong _validMask;
    private readonly GpuDevice _gpu;
    private readonly string _driver;
    private int _capacity;
    private ulong[] _results = [];
    private string[] _names = [];
    private double[] _last = [];
    private double[] _sum = [];
    private double[] _min = [];
    private double[] _max = [];
    private double _frameSum;
    private readonly int[] _steps = new int[Slots];
    private readonly double[] _parts = new double[Steps - 1];
    private readonly int[] _cloudSteps = new int[Slots];
    private readonly double[] _cloudParts = new double[CloudSteps - 1];
    private bool _disposed;

    internal GpuTimings(GpuDevice gpu, int timestampValidBits, float timestampPeriod, string driver)
    {
        _device = gpu.Device;
        _gpu = gpu;
        _driver = driver;
        IsSupported = timestampValidBits > 0 && timestampPeriod > 0;
        _validMask = timestampValidBits >= 64 ? ulong.MaxValue : (1UL << timestampValidBits) - 1;
        TimestampPeriodNanoseconds = timestampPeriod;
    }

    /// <summary>Whether the graphics queue writes timestamps; false means every number stays zero.</summary>
    public bool IsSupported { get; }

    /// <summary>Nanoseconds per timestamp tick.</summary>
    public double TimestampPeriodNanoseconds { get; }

    /// <summary>How many Frames were measured since the plan last changed.</summary>
    public long Frames { get; private set; }

    /// <summary>How many Frames were dropped because their results were not available yet.</summary>
    public long DroppedFrames { get; private set; }

    /// <summary>The last measured Frame's GPU time, first pass start to last pass end, in milliseconds.</summary>
    public double LastFrameMilliseconds { get; private set; }

    /// <summary>The passes measured, in run order.</summary>
    public IReadOnlyList<string> Passes => _names;

    /// <summary>The last measured Frame's time of pass <paramref name="index"/>, in milliseconds.</summary>
    public double LastPassMilliseconds(int index) => _last[index];

    /// <summary>
    /// Whether the Views pass also measures the first View's parts (<see cref="LastViewPartMilliseconds"/>): twenty more
    /// timestamps a Frame, between its draws, three of them between shading draws. False by default.
    /// </summary>
    public bool MeasureViewParts { get; set; }

    /// <summary>
    /// The last measured Frame's time of one part of the first View in the Views pass, in milliseconds, while
    /// <see cref="MeasureViewParts"/> is set; 0 for a part the Frame skipped, such as the foliage's with no foliage.
    /// </summary>
    public double LastViewPartMilliseconds(ViewPart part) => _parts[(int)part];

    /// <summary>
    /// The last measured Frame's time of one part of the clouds pass, every View's together, in milliseconds, while
    /// <see cref="MeasureViewParts"/> is set (eight more timestamps a Frame); 0 for a part the Frame skipped.
    /// </summary>
    public double LastCloudPartMilliseconds(CloudPart part) => _cloudParts[(int)part];

    /// <summary>The statistics since the plan last changed, with the GPU, driver and timestamp period.</summary>
    public GpuTimingReport Report()
    {
        var passes = new PassTiming[_names.Length];
        for (var i = 0; i < passes.Length; i++)
        {
            passes[i] = Frames == 0 ? new PassTiming(_names[i], 0, 0, 0) : new PassTiming(_names[i], _sum[i] / Frames, _min[i], _max[i]);
        }

        return new GpuTimingReport
        {
            Gpu = _gpu.Info.Name,
            Driver = _driver,
            TimestampPeriodNanoseconds = TimestampPeriodNanoseconds,
            Frames = Frames,
            DroppedFrames = DroppedFrames,
            FrameMean = Frames == 0 ? 0 : _frameSum / Frames,
            Passes = passes,
        };
    }

    /// <summary>Destroys the query pools; the caller waited for the GPU first.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DestroyPools();
    }

    // A new plan: room for its timestamps, its pass names, fresh statistics. The GPU is idle.
    internal void Use(RenderPlan plan)
    {
        var count = plan.Passes.Length;
        _names = new string[count];
        for (var i = 0; i < count; i++)
        {
            _names[i] = plan.Passes[i].Pass.Name;
        }

        _last = new double[count];
        _sum = new double[count];
        _min = new double[count];
        _max = new double[count];
        Array.Fill(_min, double.MaxValue);
        _frameSum = 0;
        Frames = 0;
        DroppedFrames = 0;
        Array.Clear(_written);
        Array.Clear(_steps);
        Array.Clear(_cloudSteps);
        if (!IsSupported || count + 1 <= _capacity)
        {
            return;
        }

        DestroyPools();
        _capacity = Math.Max(16, (count + 1) * 2);
        _results = new ulong[(_capacity + Steps + CloudSteps) * 2];
        for (var slot = 0; slot < Slots; slot++)
        {
            var info = new VkQueryPoolCreateInfo { QueryType = VkQueryType.Timestamp, QueryCount = _capacity + Steps + CloudSteps };
            VkQueryPool pool;
            GpuDevice.Check(_device.PInvoke.vkCreateQueryPool.Invoke(_device.Handle, &info, null, &pool), "vkCreateQueryPool");
            _pools[slot] = pool;
        }
    }

    // At the start of a slot's commands, after its fence: read what the slot measured last time, then reset its pool.
    [HotPath]
    internal void BeginFrame(VkCommandBuffer commands, int slot)
    {
        if (!IsSupported)
        {
            return;
        }

        if (_written[slot] > 1)
        {
            Read(slot, _written[slot]);
        }

        ReadSteps(slot);
        ReadCloudSteps(slot);
        _device.PInvoke.vkCmdResetQueryPool.Invoke(commands, _pools[slot], 0, _capacity + Steps + CloudSteps);
        _written[slot] = 0;
        _steps[slot] = 0;
        _cloudSteps[slot] = 0;
    }

    // A step of a View in the Views pass: the first View's each Frame, while measuring its parts.
    [HotPath]
    void Views.IViewPassMarks.Mark(VkCommandBuffer commands, int slot, Views.ViewStep step)
    {
        var bit = 1 << (int)step;
        if (!IsSupported || !MeasureViewParts || _capacity == 0 || (_steps[slot] & bit) != 0)
        {
            return;
        }

        _device.PInvoke.vkCmdWriteTimestamp2.Invoke(commands, VkPipelineStageFlags2.AllCommandsBit, _pools[slot], _capacity + (int)step);
        _steps[slot] |= bit;
    }

    // A step of the clouds pass, while measuring the parts.
    [HotPath]
    internal void MarkCloud(VkCommandBuffer commands, int slot, CloudStep step)
    {
        var bit = 1 << (int)step;
        if (!IsSupported || !MeasureViewParts || _capacity == 0 || (_cloudSteps[slot] & bit) != 0)
        {
            return;
        }

        _device.PInvoke.vkCmdWriteTimestamp2.Invoke(commands, VkPipelineStageFlags2.AllCommandsBit, _pools[slot], _capacity + Steps + (int)step);
        _cloudSteps[slot] |= bit;
    }

    // The slot's last clouds steps, as ReadSteps reads a View's.
    [HotPath]
    private void ReadCloudSteps(int slot)
    {
        var written = _cloudSteps[slot];
        const int ends = (1 << (int)CloudStep.Start) | (1 << (int)CloudStep.End);
        if ((written & ends) != ends)
        {
            return;
        }

        fixed (ulong* results = _results)
        {
            var result = _device.PInvoke.vkGetQueryPoolResults.Invoke(
                _device.Handle, _pools[slot], _capacity + Steps, CloudSteps, (nuint)(CloudSteps * 2 * sizeof(ulong)), results,
                (Brutal.ByteSize64)(2 * sizeof(ulong)), VkQueryResultFlags._64Bit | VkQueryResultFlags.WithAvailabilityBit);
            if (result != VkResult.Success && result != VkResult.NotReady)
            {
                _gpu.CheckDevice(result, "vkGetQueryPoolResults");
            }
        }

        var before = 0;
        for (var step = 1; step < CloudSteps; step++)
        {
            if ((written & (1 << step)) == 0 || _results[(step * 2) + 1] == 0)
            {
                _cloudParts[step - 1] = 0;
                continue;
            }

            _cloudParts[step - 1] = Milliseconds(_results[before * 2], _results[step * 2]);
            before = step;
        }
    }

    // The slot's last View steps, once it wrote its start and end: each part from the step before it that was written.
    [HotPath]
    private void ReadSteps(int slot)
    {
        var written = _steps[slot];
        const int ends = (1 << (int)Views.ViewStep.Start) | (1 << (int)Views.ViewStep.End);
        if ((written & ends) != ends)
        {
            return;
        }

        fixed (ulong* results = _results)
        {
            var result = _device.PInvoke.vkGetQueryPoolResults.Invoke(
                _device.Handle, _pools[slot], _capacity, Steps, (nuint)(Steps * 2 * sizeof(ulong)), results, (Brutal.ByteSize64)(2 * sizeof(ulong)),
                VkQueryResultFlags._64Bit | VkQueryResultFlags.WithAvailabilityBit);
            if (result != VkResult.Success && result != VkResult.NotReady)
            {
                _gpu.CheckDevice(result, "vkGetQueryPoolResults");
            }
        }

        var before = 0;
        for (var step = 1; step < Steps; step++)
        {
            if ((written & (1 << step)) == 0 || _results[(step * 2) + 1] == 0)
            {
                _parts[step - 1] = 0;
                continue;
            }

            _parts[step - 1] = Milliseconds(_results[before * 2], _results[step * 2]);
            before = step;
        }
    }

    [HotPath]
    internal void Write(VkCommandBuffer commands, int slot, int boundary)
    {
        if (!IsSupported || boundary >= _capacity)
        {
            return;
        }

        _device.PInvoke.vkCmdWriteTimestamp2.Invoke(commands, VkPipelineStageFlags2.AllCommandsBit, _pools[slot], boundary);
        _written[slot] = boundary + 1;
    }

    [HotPath]
    private void Read(int slot, int count)
    {
        fixed (ulong* results = _results)
        {
            var result = _device.PInvoke.vkGetQueryPoolResults.Invoke(
                _device.Handle, _pools[slot], 0, count, (nuint)(count * 2 * sizeof(ulong)), results, (Brutal.ByteSize64)(2 * sizeof(ulong)),
                VkQueryResultFlags._64Bit | VkQueryResultFlags.WithAvailabilityBit);
            if (result != VkResult.Success && result != VkResult.NotReady)
            {
                _gpu.CheckDevice(result, "vkGetQueryPoolResults");
            }
        }

        for (var i = 0; i < count; i++)
        {
            if (_results[(i * 2) + 1] == 0)
            {
                DroppedFrames++;
                return;
            }
        }

        var passes = Math.Min(count - 1, _names.Length);
        for (var i = 0; i < passes; i++)
        {
            var ms = Milliseconds(_results[i * 2], _results[(i + 1) * 2]);
            _last[i] = ms;
            _sum[i] += ms;
            _min[i] = Math.Min(_min[i], ms);
            _max[i] = Math.Max(_max[i], ms);
        }

        LastFrameMilliseconds = Milliseconds(_results[0], _results[(count - 1) * 2]);
        _frameSum += LastFrameMilliseconds;
        Frames++;
    }

    private double Milliseconds(ulong begin, ulong end) => ((end - begin) & _validMask) * TimestampPeriodNanoseconds / 1e6;

    private void DestroyPools()
    {
        for (var slot = 0; slot < Slots; slot++)
        {
            _device.PInvoke.vkDestroyQueryPool.Invoke(_device.Handle, _pools[slot], null);
            _pools[slot] = default;
        }
    }
}

/// <summary>A part of a View in the Views pass, as <see cref="GpuTimings.LastViewPartMilliseconds"/> measures it.</summary>
public enum ViewPart
{
    /// <summary>The early phase's depth pre-pass draws: last Frame's visible solid instances, Impostors among them, and terrain Nodes.</summary>
    EarlyDraw,

    /// <summary>The early phase's depth pre-pass draws of the terrains' liquid.</summary>
    EarlyWater,

    /// <summary>The Hi-Z pyramid from the early phase's depth.</summary>
    Pyramid,

    /// <summary>The late phase's cull of instances and terrain Nodes against it.</summary>
    LateCull,

    /// <summary>The late phase's depth pre-pass draws.</summary>
    LateDraw,

    /// <summary>The late phase's depth pre-pass draws of the terrains' liquid.</summary>
    LateWater,

    /// <summary>The pyramid again, for the foliage.</summary>
    FoliagePyramid,

    /// <summary>The foliage phase's cull: trees' leaves, shrubs and the GPU Scatter's grass.</summary>
    FoliageCull,

    /// <summary>The grass blades' tile, blade, card and press passes and their fix-ups (Renderer.AddGrass).</summary>
    GrassBlades,

    /// <summary>The foliage phase's depth pre-pass draws, where its cut-outs discard.</summary>
    FoliageDraw,

    /// <summary>The grass blades' depth pre-pass draws.</summary>
    GrassDraw,

    /// <summary>GTAO from the pre-pass's depth and normals, before the shading reads it.</summary>
    Occlusion,

    /// <summary>The sun's contact shadows from the pre-pass's depth, before the shading reads them, with the barrier back to drawing that they share with GTAO.</summary>
    ContactShadows,

    /// <summary>The shading draws of the early and late phases, depth <c>EQUAL</c>: solid instances, Impostors and terrain.</summary>
    SolidShading,

    /// <summary>The shading draws of the terrains' liquid, depth <c>EQUAL</c>.</summary>
    WaterShading,

    /// <summary>The foliage phase's shading draws, depth <c>EQUAL</c>.</summary>
    FoliageShading,

    /// <summary>The grass blades' shading draws, depth <c>EQUAL</c>.</summary>
    GrassShading,

    /// <summary>The terrains' liquid that one sees into, after all else: the copy of what lies behind, its depth pre-pass and its shading. Opaque liquid is <see cref="WaterShading"/> and the two before it.</summary>
    ClearWater,

    /// <summary>The sky fill without an Atmosphere, then the Shading Preset's outlines; in a View with <see cref="ClearWater"/> the outlines alone, as the sky is filled before it and counts there.</summary>
    Finish,
}

/// <summary>
/// A part of the clouds pass, every View's together, as <see cref="GpuTimings.LastCloudPartMilliseconds"/> measures it.
/// The first three need nothing of one another and overlap on the GPU, so each part counts what finished after the one
/// before: the sum of the three is theirs together, the split between them approximate.
/// </summary>
public enum CloudPart
{
    /// <summary>The cloud shadow map's trace: the refreshed texels and the bands a moving window uncovers.</summary>
    ShadowMap,

    /// <summary>The trace of the sky light's directions this Frame refreshes, each View's.</summary>
    SkyTrace,

    /// <summary>The trace of each View's cloud pixels this Frame.</summary>
    Trace,

    /// <summary>The reprojection of each View's cloud history.</summary>
    Reproject,

    /// <summary>The trace of the pixels the reprojection found uncovered.</summary>
    Edge,

    /// <summary>Each View's clouds' transmittance towards the sun.</summary>
    Sun,

    /// <summary>The clouds' change to each View's sky light, summed over every direction.</summary>
    SkyLight,
}

// The steps of the clouds pass, between which a measurement writes timestamps (GpuTimings.MarkCloud).
internal enum CloudStep
{
    Start,
    ShadowMapped,
    SkyTraced,
    Traced,
    Reprojected,
    Edged,
    Sunned,
    End,
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(GpuTimingReport))]
internal sealed partial class GpuTimingJson : JsonSerializerContext;
