using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Views;

/// <summary>
/// One visual-only Scatter Layer, such as grass, placed on the GPU per Node (<see cref="Renderer.AddScatter(SurfaceScatter, int, UniversePosition, ReadOnlySpan{Mesh})"/>): the
/// same cells and priorities as <see cref="SurfaceScatter.PlaceMirror"/> on the CPU, drawn as Instance Groups that the
/// cull thins by distance (<see cref="RenderingSettings.Scatter"/>).
/// </summary>
/// <remarks>
/// Owned by the main thread. <see cref="Place"/> copies what the GPU needs at once, so the ground and chunk may be
/// reused straight after; the Node draws a few Frames later, once its placement's counts are back.
/// </remarks>
public sealed class GpuScatterLayer
{
    private readonly GpuScatter _owner;
    private readonly Dictionary<NodeId, GpuScatter.Placement> _nodes = [];
    private readonly Mesh[] _variants;

    internal GpuScatterLayer(GpuScatter owner, SurfaceScatter scatter, int layer, UniversePosition centre, Mesh[] variants)
    {
        _owner = owner;
        Scatter = scatter;
        Layer = layer;
        Centre = centre;
        _variants = variants;
    }

    /// <summary>The Scatter whose layer this is.</summary>
    public SurfaceScatter Scatter { get; }

    /// <summary>The layer's index in <see cref="SurfaceScatter.Recipe"/>: a GPU layer.</summary>
    public int Layer { get; }

    /// <summary>The body's centre: chunk origins are offsets from it in its frame's axes.</summary>
    public UniversePosition Centre { get; }

    /// <summary>The Nodes placed or waiting to be.</summary>
    public int Nodes => _nodes.Count;

    /// <summary>The Nodes whose instances draw: placed, with their counts back from the GPU.</summary>
    public int Drawn { get; internal set; }

    /// <summary>The instances the drawn Nodes hold, before the cull thins them by distance.</summary>
    public long Instances { get; internal set; }

    internal ReadOnlySpan<Mesh> Variants => _variants;

    internal bool Removed;

    // For the parity probe: per placed Node, the cells' keys and priorities and the variants in append order.
    internal bool Probing;

    internal readonly Dictionary<NodeId, ScatterProbe[]> Probes = [];

    /// <summary>
    /// Places the layer on <paramref name="placed"/>'s Node, replacing any earlier placement there: the GPU keeps the
    /// layer's spacing, masks and clearance from the CPU layers' instances in <paramref name="placed"/>.
    /// </summary>
    /// <param name="ground">The built ground of the Node and its neighbours, as <see cref="SurfaceScatter.Place"/> takes it.</param>
    /// <param name="placed">The Node's CPU layers, placed on <paramref name="ground"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="placed"/> is another Scatter's, or its Node is not the ground's centre.</exception>
    /// <exception cref="InvalidOperationException">The layer was removed.</exception>
    [HotPath]
    public void Place(ScatterGround ground, ScatterChunk placed)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(placed);
        if (Removed)
        {
            throw new InvalidOperationException("This Scatter Layer was removed from the renderer.");
        }

        if (placed.Scatter != Scatter)
        {
            throw new ArgumentException("The chunk was placed by another Scatter.", nameof(placed));
        }

        // An earlier placement that draws keeps drawing until this one's counts are back; one still on its way is
        // dropped, handing over what it was to replace.
        var node = placed.Node;
        GpuScatter.Placement? replaces = null;
        if (_nodes.Remove(node, out var earlier))
        {
            if (earlier.State is GpuScatter.PlacementState.Drawn or GpuScatter.PlacementState.Empty)
            {
                replaces = earlier;
            }
            else
            {
                replaces = earlier.Replaces;
                earlier.Replaces = null;
                _owner.Cancel(earlier);
            }
        }

        Probes.Remove(node);
        var placement = _owner.Queue(this, ground, placed);
        placement.Replaces = replaces;
        _nodes[node] = placement;
    }

    /// <summary>Stops drawing the layer on <paramref name="node"/> and frees its instances.</summary>
    /// <returns>Whether the layer was placed there.</returns>
    [HotPath]
    public bool Remove(NodeId node)
    {
        if (!_nodes.Remove(node, out var placement))
        {
            return false;
        }

        Probes.Remove(node);
        _owner.Cancel(placement);
        return true;
    }

    internal void RemoveAll()
    {
        foreach (var placement in _nodes.Values)
        {
            _owner.Cancel(placement);
        }

        _nodes.Clear();
        Probes.Clear();
    }
}

// One appended instance as the probe saw it: its cell's key, priority and variant.
internal readonly record struct ScatterProbe(ulong Key, int Priority, int Variant);

// The GPU Scatter (engine/shaders/scatter.slang): places Nodes of every GPU Scatter Layer straight into the instance
// pool. A Node is queued on the main thread; Update gives it a run of cells² pool slots; the cull pass's Record copies
// its input into the slot's upload buffer and dispatches the candidates and the placement; FramesInFlight Frames later
// Update reads its counts back, adds its Instance Group and frees the run's unused tail. Owned by the main thread.
internal sealed unsafe class GpuScatter : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/scatter.slang", "scatterCandidates", "scatterPlace") { Floats = ShaderFloats.Precise };

    // At most this many Nodes start each Frame; Surface Chunks arrive a few a Frame, so this keeps the GPU's share low.
    public const int PerFrame = 4;

    private const int GroupSize = 64;
    private const int CandidateBytes = 24;

    // Per placement in flight its counts: the instances appended, then per variant.
    private const int MaxVariants = ScatterGpuInput.SlotWords - ScatterGpuInput.VariantWords;
    private const int CountWords = 1 + MaxVariants;
    private const int Regions = PerFrame * (Swapchain.FramesInFlight + 2);

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly InstancePool _pool;
    private readonly ViewContent _content;
    private readonly PipelineShader _module;
    private readonly VkPipelineLayout _layout;
    private readonly VkPipeline _candidatesPipeline;
    private readonly VkPipeline _placePipeline;
    private readonly VkPipelineCache _cache;

    // The same with the probe's writes, once a test asks for them: the other has no code for them at all.
    private VkPipeline _probedPipeline;
    private readonly List<Placement> _queue = [];
    private readonly List<Placement> _inFlight = [];
    private readonly List<Placement> _recording = [];
    private readonly Stack<Placement> _freePlacements = [];
    private readonly Stack<ScatterGpuInput> _freeInputs = [];
    private readonly Stack<int> _freeRegions = [];
    private readonly Buffer[] _uploads = new Buffer[Swapchain.FramesInFlight];
    private readonly Buffer[] _inputs = new Buffer[Swapchain.FramesInFlight];
    private readonly List<(long Frame, Buffer Buffer)> _retired = [];
    private readonly Buffer _counts;
    private readonly Buffer _deviceCounts;
    private Buffer _candidates;
    private long _recorded;
    private bool _disposed;

    public GpuScatter(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, InstancePool pool, ViewContent content)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's scatter shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(PlacePush))
        {
            throw new InvalidOperationException(
                $"scatter.slang's push constants take {shader.Layout.PushConstantBytes} bytes and GpuScatter.PlacePush {sizeof(PlacePush)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        _pool = pool;
        _content = content;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        try
        {
            _module = new PipelineShader(_device, shader);

            var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(PlacePush) };
            var layoutInfo = new VkPipelineLayoutCreateInfo { PushConstantRangeCount = 1, PushConstantRanges = &range };
            VkPipelineLayout layout;
            GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
            _layout = layout;
            _candidatesPipeline = CreatePipeline(cache, "scatterCandidates\0"u8);
            _placePipeline = CreatePipeline(cache, "scatterPlace\0"u8);
            _cache = cache;
            _counts = CreateBuffer(Regions * CountWords * sizeof(uint), host: true, random: true);
            _deviceCounts = CreateBuffer(Regions * CountWords * sizeof(uint), host: false, random: false);
            for (var r = Regions - 1; r >= 0; r--)
            {
                _freeRegions.Push(r);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Placements in flight or waiting, for tests that wait for them.
    public int Pending => _queue.Count + _inFlight.Count;

    public Placement Queue(GpuScatterLayer layer, ScatterGround ground, ScatterChunk placed)
    {
        var input = _freeInputs.TryPop(out var reused) ? reused : new ScatterGpuInput();
        layer.Scatter.WriteGpuInput(ground, placed, layer.Layer, input);
        var placement = _freePlacements.TryPop(out var free) ? free : new Placement();
        placement.Reset(layer, input);
        _queue.Add(placement);
        return placement;
    }

    // Stops a placement; the one it replaces too, which still draws until the new one's counts are back.
    public void Cancel(Placement placement)
    {
        if (placement.Replaces is { } replaced)
        {
            placement.Replaces = null;
            Cancel(replaced);
        }

        switch (placement.State)
        {
            case PlacementState.Queued:
                _queue.Remove(placement);
                Release(placement);
                break;
            case PlacementState.Allocated or PlacementState.Recorded:
                placement.Cancelled = true;
                break;
            case PlacementState.Drawn:
                var group = placement.Group!;
                _content.Groups.Remove(group);
                group.Removed = true;
                _pool.Free(group.Start, group.Count);
                _content.ReturnGroup(group);
                placement.Layer!.Drawn--;
                placement.Layer.Instances -= group.Count;
                Release(placement);
                break;
            case PlacementState.Empty:
                Release(placement);
                break;
        }
    }

    // In Prepare, on the main thread, before the instance pool records: finishes the placements whose counts are back
    // and gives the next ones their runs of the pool.
    [HotPath]
    public void Update()
    {
        if (_inFlight.Count > 0)
        {
            var invalidated = false;
            for (var i = _inFlight.Count - 1; i >= 0; i--)
            {
                var placement = _inFlight[i];
                if (placement.State != PlacementState.Recorded || _recorded - placement.RecordedAt < Swapchain.FramesInFlight)
                {
                    if (placement is { State: PlacementState.Allocated, Cancelled: true })
                    {
                        // Never recorded: nothing read or wrote its run.
                        _inFlight.RemoveAt(i);
                        _pool.Free(placement.Start, placement.Capacity);
                        _freeRegions.Push(placement.Region);
                        Release(placement);
                    }

                    continue;
                }

                if (!invalidated)
                {
                    GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_counts.Memory, default, (Brutal.ByteSize)(nuint)_counts.Bytes), "vmaInvalidateAllocation");
                    invalidated = true;
                }

                _inFlight.RemoveAt(i);
                Finish(placement);
            }
        }

        // A Frame that did not begin (a minimised window) recorded nothing: what it allocated still waits for Record,
        // and counts against this Frame's share, so Record never meets more than PerFrame.
        var started = 0;
        foreach (var placement in _inFlight)
        {
            started += placement is { State: PlacementState.Allocated, Cancelled: false } ? 1 : 0;
        }

        while (_queue.Count > 0 && started < PerFrame && _freeRegions.Count > 0)
        {
            var placement = _queue[0];
            _queue.RemoveAt(0);
            placement.Capacity = placement.Input!.Capacity;
            placement.Start = _pool.Allocate(placement.Capacity);
            placement.Region = _freeRegions.Pop();
            placement.State = PlacementState.Allocated;
            _inFlight.Add(placement);
            started++;
        }
    }

    // At the start of the cull pass, after the instance pool's copies: every allocated placement's candidates, then its
    // placement into its run, then barriers to the cull, the draws and the host.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot)
    {
        _recorded++;
        RetireBuffers();
        _recording.Clear();
        long uploadBytes = 0;
        var windowCells = 0;
        foreach (var placement in _inFlight)
        {
            if (placement.State == PlacementState.Allocated && !placement.Cancelled && _recording.Count < PerFrame)
            {
                _recording.Add(placement);
                uploadBytes += UploadBytes(placement.Input!);
                windowCells = Math.Max(windowCells, placement.Input!.WindowCells);
            }
        }

        if (_recording.Count == 0)
        {
            return;
        }

        // The slot's previous Frame has finished (its fence was waited on before acquire), so its buffers are free. The
        // shaders read the input from a device-local copy: every candidate reads four heights, too slow across the bus.
        ref var upload = ref _uploads[slot];
        ref var device = ref _inputs[slot];
        if (upload.Bytes < uploadBytes)
        {
            DestroyBuffer(upload);
            DestroyBuffer(device);
            upload = CreateBuffer(Math.Max(uploadBytes, upload.Bytes * 2), host: true, random: false);
            device = CreateBuffer(upload.Bytes, host: false, random: false);
        }

        var candidateBytes = (long)_recording.Count * windowCells * CandidateBytes;
        if (_candidates.Bytes < candidateBytes)
        {
            if (!_candidates.Handle.IsNull())
            {
                _retired.Add((_recorded, _candidates));
            }

            _candidates = CreateBuffer(Math.Max(candidateBytes, _candidates.Bytes * 2), host: false, random: false);
        }

        ref var table = ref _device.PInvoke;
        Span<PlacePush> pushes = stackalloc PlacePush[PerFrame];
        long offset = 0;
        for (var p = 0; p < _recording.Count; p++)
        {
            var placement = _recording[p];
            var input = placement.Input!;
            var layer = placement.Layer!;
            var words = input.Words;
            var at = upload.Mapped + offset;
            words.CopyTo(new Span<uint>(at, words.Length));
            var rowsAt = offset + Align16(words.Length * sizeof(uint));
            var rows = new Span<uint>(upload.Mapped + rowsAt, input.Variants);
            for (var v = 0; v < input.Variants; v++)
            {
                // AddScatter took only meshes with rows, and a mesh keeps its row while it lives.
                placement.Rows[v] = layer.Variants[v].Row;
                rows[v] = (uint)placement.Rows[v];
            }

            var heightsAt = rowsAt + Align16(input.Variants * sizeof(uint));
            input.Heights.AsSpan().CopyTo(new Span<float>(upload.Mapped + heightsAt, input.Heights.Length));
            var pointsAt = heightsAt + Align16(input.Heights.Length * sizeof(float));
            input.Points.AsSpan().CopyTo(new Span<float3>(upload.Mapped + pointsAt, input.Points.Length));
            pushes[p] = new PlacePush
            {
                Words = device.Address + (ulong)offset,
                Heights = device.Address + (ulong)heightsAt,
                Points = device.Address + (ulong)pointsAt,
                Candidates = _candidates.Address + (ulong)((long)p * windowCells * CandidateBytes),
                Instances = _pool.Address + (ulong)(placement.Start * InstancePool.RecordBytes),
                Counts = _deviceCounts.Address + (ulong)(placement.Region * CountWords * sizeof(uint)),
                Probe = layer.Probing ? EnsureProbe(placement) : _gpu.Scratch,
                Rows = device.Address + (ulong)rowsAt,
                Base = BaseOf(input.East, input.Up),
            };
            offset = pointsAt + Align16(input.Points.Length * 3L * sizeof(float));
            table.vkCmdFillBuffer.Invoke(commands, _deviceCounts.Handle, (Brutal.ByteSize64)(placement.Region * CountWords * sizeof(uint)), (Brutal.ByteSize64)(CountWords * sizeof(uint)), 0);
        }

        GpuDevice.Check(_gpu.Allocator.FlushAllocation(upload.Memory, default, (Brutal.ByteSize)offset), "vmaFlushAllocation");
        var copy = new VkBufferCopy { Size = (Brutal.ByteSize64)offset };
        table.vkCmdCopyBuffer.Invoke(commands, upload.Handle, device.Handle, 1, &copy);

        // After the input's copy, the counts' clears, earlier Frames' reads of the candidates and the cull's and draws'
        // reads of the runs' slots before they were freed.
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.CopyBit | VkPipelineStageFlags2.ClearBit | VkPipelineStageFlags2.ComputeShaderBit | GpuArena.ReadStages,
            VkAccessFlags2.TransferWriteBit | VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _candidatesPipeline);
        for (var p = 0; p < _recording.Count; p++)
        {
            var push = pushes[p];
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(PlacePush), &push);
            table.vkCmdDispatch.Invoke(commands, (_recording[p].Input!.WindowCells + GroupSize - 1) / GroupSize, 1, 1);
        }

        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        for (var p = 0; p < _recording.Count; p++)
        {
            var push = pushes[p];
            if (push.Probe != _gpu.Scratch && _probedPipeline.IsNull())
            {
                MakeProbing();
            }

            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, push.Probe != _gpu.Scratch ? _probedPipeline : _placePipeline);
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(PlacePush), &push);
            table.vkCmdDispatch.Invoke(commands, (_recording[p].Capacity + GroupSize - 1) / GroupSize, 1, 1);
            _recording[p].State = PlacementState.Recorded;
            _recording[p].RecordedAt = _recorded;
        }

        // The records to the cull and the vertex shader, the counts to their copy and the probes to the host. The
        // counts' atomics stay in device memory: one per instance across the bus cost ten times the placement.
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.CopyBit | VkPipelineStageFlags2.HostBit,
            VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.TransferReadBit | VkAccessFlags2.HostReadBit);
        Span<VkBufferCopy> regions = stackalloc VkBufferCopy[PerFrame];
        for (var p = 0; p < _recording.Count; p++)
        {
            var at = (Brutal.ByteSize64)(_recording[p].Region * CountWords * sizeof(uint));
            regions[p] = new VkBufferCopy { SrcOffset = at, DstOffset = at, Size = (Brutal.ByteSize64)(CountWords * sizeof(uint)) };
        }

        fixed (VkBufferCopy* copies = regions)
        {
            table.vkCmdCopyBuffer.Invoke(commands, _deviceCounts.Handle, _counts.Handle, _recording.Count, copies);
        }

        GpuArena.Barrier(_device, commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit, VkPipelineStageFlags2.HostBit, VkAccessFlags2.HostReadBit);
    }

    // The counts are back: the Node's group joins the drawn ones, and the run's tail past its instances is freed.
    private void Finish(Placement placement)
    {
        var layer = placement.Layer!;
        var counts = new ReadOnlySpan<uint>((uint*)_counts.Mapped + (placement.Region * CountWords), CountWords);
        _freeRegions.Push(placement.Region);
        var count = (int)Math.Min(counts[0], (uint)placement.Capacity);
        if (layer.Probing && !placement.Cancelled && placement.Probe.Mapped is not null)
        {
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(placement.Probe.Memory, default, (Brutal.ByteSize)(nuint)placement.Probe.Bytes), "vmaInvalidateAllocation");
            var entries = new ReadOnlySpan<uint>(placement.Probe.Mapped, count * 4);
            var probes = new ScatterProbe[count];
            for (var i = 0; i < count; i++)
            {
                probes[i] = new ScatterProbe(entries[4 * i] | ((ulong)entries[(4 * i) + 1] << 32), (int)entries[(4 * i) + 2], (int)entries[(4 * i) + 3]);
            }

            layer.Probes[placement.Input!.Node] = probes;
        }

        // The GPU has finished with the probe.
        DestroyBuffer(placement.Probe);
        placement.Probe = default;
        if (placement.Cancelled || count == 0)
        {
            _pool.Free(placement.Start, placement.Capacity);
            if (!placement.Cancelled)
            {
                // Nothing grew on this Node: it stays placed with no group.
                ReleaseReplaced(placement);
                placement.State = PlacementState.Empty;
                ReturnInput(placement);
                return;
            }

            Release(placement);
            return;
        }

        var input = placement.Input!;
        var group = _content.RentGroup();
        var centre = layer.Centre;
        group.Reset(centre with { Offset = centre.Offset + input.Origin }, placement.Start, count, foliage: 0, scatter: true);
        for (var v = 0; v < input.Variants; v++)
        {
            if (counts[1 + v] > 0)
            {
                group.AddRow(placement.Rows[v], (int)counts[1 + v]);
            }
        }

        group.Uploaded = true;
        _content.Groups.Add(group);
        if (count < placement.Capacity)
        {
            _pool.Free(placement.Start + count, placement.Capacity - count);
        }

        ReleaseReplaced(placement);
        placement.Group = group;
        placement.State = PlacementState.Drawn;
        layer.Drawn++;
        layer.Instances += count;
        ReturnInput(placement);
    }

    // The new placement's counts are back: the one it replaces stops drawing.
    private void ReleaseReplaced(Placement placement)
    {
        if (placement.Replaces is { } replaced)
        {
            placement.Replaces = null;
            Cancel(replaced);
        }
    }

    // The form that also answers a probe, at the first one; Renderer.MakeEveryPipeline makes it as well.
    internal void MakeProbing() => _probedPipeline = CreatePipeline(_cache, "scatterPlace\0"u8, probes: true);

    private ulong EnsureProbe(Placement placement)
    {
        var bytes = (long)placement.Capacity * 16;
        if (placement.Probe.Bytes < bytes)
        {
            DestroyBuffer(placement.Probe);
            placement.Probe = CreateBuffer(bytes, host: true, random: true);
        }

        return placement.Probe.Address;
    }

    private void ReturnInput(Placement placement)
    {
        if (placement.Input is { } input)
        {
            _freeInputs.Push(input);
            placement.Input = null;
        }
    }

    private void Release(Placement placement)
    {
        ReturnInput(placement);
        placement.State = PlacementState.Free;
        placement.Layer = null;
        placement.Group = null;
        _freePlacements.Push(placement);
    }

    private static long UploadBytes(ScatterGpuInput input) =>
        Align16(input.Words.Length * sizeof(uint)) + Align16(input.Variants * sizeof(uint)) + Align16(input.Heights.Length * sizeof(float))
        + Align16(input.Points.Length * 3L * sizeof(float));

    // The turn from a mesh's axes into the body's: x east, y up, z east × up, as a unit quaternion (x, y, z, w).
    internal static float4 BaseOf(double3 east, double3 up)
    {
        var z = double3.Cross(east, up);
        double m00 = east.X, m10 = east.Y, m20 = east.Z;
        double m01 = up.X, m11 = up.Y, m21 = up.Z;
        double m02 = z.X, m12 = z.Y, m22 = z.Z;
        var trace = m00 + m11 + m22;
        double4 q;
        if (trace > 0)
        {
            var s = Math.Sqrt(trace + 1) * 2;
            q = new double4((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, s / 4);
        }
        else if (m00 > m11 && m00 > m22)
        {
            var s = Math.Sqrt(1 + m00 - m11 - m22) * 2;
            q = new double4(s / 4, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
        }
        else if (m11 > m22)
        {
            var s = Math.Sqrt(1 + m11 - m00 - m22) * 2;
            q = new double4((m01 + m10) / s, s / 4, (m12 + m21) / s, (m02 - m20) / s);
        }
        else
        {
            var s = Math.Sqrt(1 + m22 - m00 - m11) * 2;
            q = new double4((m02 + m20) / s, (m12 + m21) / s, s / 4, (m10 - m01) / s);
        }

        return new float4((float)q.X, (float)q.Y, (float)q.Z, (float)q.W);
    }

    private static long Align16(long bytes) => (bytes + 15) & ~15L;

    private VkPipeline CreatePipeline(VkPipelineCache cache, ReadOnlySpan<byte> entryPoint, bool probes = false)
    {
        fixed (byte* name = entryPoint)
        {
            var value = probes ? 1u : 0u;
            var entry = new VkSpecializationMapEntry { ConstantID = 0, Offset = (Brutal.ByteSize32)0, Size = (Brutal.ByteSize64)sizeof(uint) };
            var specialization = new VkSpecializationInfo { MapEntryCount = 1, MapEntries = &entry, DataSize = (Brutal.ByteSize64)sizeof(uint), Data = &value };
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Name = name, SpecializationInfo = probes ? &specialization : null },
                Layout = _layout,
            };
            return _module.CreateCompute(cache, info);
        }
    }

    private Buffer CreateBuffer(long bytes, bool host, bool random)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit | VkBufferUsageFlags.TransferSrcBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = host
            ? new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = (random ? VmaAllocationCreateFlags.HostAccessRandomBit : VmaAllocationCreateFlags.HostAccessSequentialWriteBit) | VmaAllocationCreateFlags.MappedBit,
            }
            : new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new Buffer(buffer, memory, host ? (byte*)allocated.PMappedData : null, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), bytes);
    }

    private void DestroyBuffer(in Buffer buffer)
    {
        if (!buffer.Handle.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(buffer.Handle, buffer.Memory);
        }
    }

    private void RetireBuffers()
    {
        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            if (_recorded - _retired[i].Frame > Swapchain.FramesInFlight)
            {
                DestroyBuffer(_retired[i].Buffer);
                _retired.RemoveAt(i);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var placement in _inFlight)
        {
            DestroyBuffer(placement.Probe);
        }

        foreach (var (_, buffer) in _retired)
        {
            DestroyBuffer(buffer);
        }

        foreach (var upload in _uploads)
        {
            DestroyBuffer(upload);
        }

        foreach (var input in _inputs)
        {
            DestroyBuffer(input);
        }

        DestroyBuffer(_candidates);
        DestroyBuffer(_counts);
        DestroyBuffer(_deviceCounts);
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyPipeline.Invoke(handle, _placePipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _probedPipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _candidatesPipeline, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
    }

    internal enum PlacementState
    {
        Free,
        Queued,
        Allocated,
        Recorded,
        Drawn,
        Empty,
    }

    // One Node's placement of one layer, reused.
    internal sealed class Placement
    {
        public GpuScatterLayer? Layer;
        public ScatterGpuInput? Input;
        public PlacementState State;
        public bool Cancelled;
        public long Start;
        public int Capacity;
        public int Region;
        public long RecordedAt;
        public InstanceGroup? Group;

        // The Node's earlier placement, drawn until this one's counts are back, so a Node placed again never blinks.
        public Placement? Replaces;
        public Buffer Probe;
        public int[] Rows = new int[MaxVariants];

        public void Reset(GpuScatterLayer layer, ScatterGpuInput input)
        {
            Layer = layer;
            Input = input;
            State = PlacementState.Queued;
            Cancelled = false;
            Group = null;
            Replaces = null;
        }
    }

    internal readonly struct Buffer(VkBuffer handle, VmaAllocation memory, byte* mapped, ulong address, long bytes)
    {
        public VkBuffer Handle { get; } = handle;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public ulong Address { get; } = address;

        public long Bytes { get; } = bytes;
    }

    // scatter.slang's push constants, cbuffer Place.
    [StructLayout(LayoutKind.Sequential, Size = 80)]
    private struct PlacePush : IAddressRecord
    {
        public ulong Words;
        public ulong Heights;
        public ulong Points;
        public ulong Candidates;
        public ulong Instances;
        public ulong Counts;
        public ulong Probe;
        public ulong Rows;
        public float4 Base;

        public readonly string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(Words) ? nameof(Words) :
            GpuDevice.IsNull(Heights) ? nameof(Heights) :
            GpuDevice.IsNull(Points) ? nameof(Points) :
            GpuDevice.IsNull(Candidates) || Candidates == zeros ? nameof(Candidates) :
            GpuDevice.IsNull(Instances) || Instances == zeros ? nameof(Instances) :
            GpuDevice.IsNull(Counts) || Counts == zeros ? nameof(Counts) :
            GpuDevice.IsNull(Probe) || Probe == zeros ? nameof(Probe) :
            GpuDevice.IsNull(Rows) ? nameof(Rows) : null;
    }
}
