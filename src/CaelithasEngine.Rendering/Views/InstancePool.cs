using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// Instances that share a Reference Frame and an origin, such as a Zone's or a Surface Chunk's: uploaded together into
// one run of the instance pool and culled per View under one camera-relative transform. Its records are fixed once
// added. Owned by the main thread; ViewContent pools removed groups, so adding one allocates nothing once its rows fit.
internal sealed class InstanceGroup
{
    private int[] _rows = new int[4];
    private int[] _counts = new int[4];

    // Its frame and origin: its records' positions are from here, in the frame's axes.
    public UniversePosition Origin { get; private set; }

    // Its run in the instance pool.
    public long Start { get; private set; }

    public int Count { get; private set; }

    // The mesh rows its records name, and how many records name each.
    public ReadOnlySpan<int> MeshRows => _rows.AsSpan(0, RowCount);

    public ReadOnlySpan<int> MeshCounts => _counts.AsSpan(0, RowCount);

    public int RowCount { get; private set; }

    // How many of its records are foliage, which the cull draws after the Hi-Z pyramid is finished.
    public int Foliage { get; private set; }

    // Whether the GPU Scatter placed it: its records carry FlagScatter, and the cull's scatter mode takes them.
    public bool Scatter { get; private set; }

    // Whether every record reached the GPU: the cull skips it until then.
    public bool Uploaded { get; internal set; }

    // Whether it fades in over InstanceCull.ArrivalSeconds from the first Frame it is drawn, as a CPU Scatter Node does;
    // when that Frame came (the content's clock), and this Frame's threshold, 0 once whole (ViewPass.PrepareGroupArrivals).
    public bool Fades { get; private set; }

    public long ArrivedAt { get; set; }

    public byte Arrival { get; set; }

    internal bool Removed;

    // Its records' positions as a sphere from its origin, in its frame's axes, and their largest scale: with its meshes'
    // spheres, the bounds a cached shadow cascade redraws when it changes (ViewPass.InvalidateCasters), and by which every
    // cascade picks its casters (ViewPass.MayCast).
    internal float3 BoundsCentre;
    internal float BoundsRadius;
    internal float MostScale;

    // What it last cast into the Shadow Cascades, as ViewPass.InvalidateCasters saw it: a stamp of its placement, rows
    // and state, and its bounding sphere in the cascades' frame (radius 0 when it cast nothing).
    internal long ShadowStamp;
    internal double3 ShadowCentre;
    internal double ShadowRadius;

    // Its transform as each View placed it in a Frame, for the pre-pass's motion (ViewPass.PreparePreviousGroups).
    internal SeenGroup[] Seen = new SeenGroup[4];

    // Starts it afresh, with no rows and no last Frame.
    internal void Reset(UniversePosition origin, long start, int count, int foliage, bool scatter, bool fades = false)
    {
        Fades = fades;
        ArrivedAt = long.MinValue;

        // From its first culled Frame, which may come before the next Prepare starts its clock.
        Arrival = fades ? (byte)1 : (byte)0;
        Origin = origin;
        Start = start;
        Count = count;
        Foliage = foliage;
        Scatter = scatter;
        RowCount = 0;
        Uploaded = false;
        Removed = false;
        Array.Clear(Seen);
        BoundsCentre = default;
        BoundsRadius = 0;
        MostScale = 0;
        ShadowStamp = 0;
        ShadowCentre = default;
        ShadowRadius = 0;
    }

    // Its records' bounds, from their positions and scales.
    internal void Bound(ReadOnlySpan<InstanceRecord> records)
    {
        var (min, max) = (new float3(float.MaxValue), new float3(float.MinValue));
        var scale = 0f;
        foreach (var record in records)
        {
            var p = record.Position;
            min = new float3(MathF.Min(min.X, p.X), MathF.Min(min.Y, p.Y), MathF.Min(min.Z, p.Z));
            max = new float3(MathF.Max(max.X, p.X), MathF.Max(max.Y, p.Y), MathF.Max(max.Z, p.Z));
            scale = MathF.Max(scale, record.Scale);
        }

        var half = new float3((max.X - min.X) * 0.5f, (max.Y - min.Y) * 0.5f, (max.Z - min.Z) * 0.5f);
        BoundsCentre = new float3(min.X + half.X, min.Y + half.Y, min.Z + half.Z);
        BoundsRadius = MathF.Sqrt((half.X * half.X) + (half.Y * half.Y) + (half.Z * half.Z));
        MostScale = scale;
    }

    internal void AddRow(int row, int count)
    {
        if (RowCount == _rows.Length)
        {
            Array.Resize(ref _rows, RowCount * 2);
            Array.Resize(ref _counts, RowCount * 2);
        }

        _rows[RowCount] = row;
        _counts[RowCount++] = count;
    }
}

// The instance pool: every instance's 32-byte record (InstanceRecord) in one device-local buffer that the cull and the
// vertex shader read by device address, with a copy on the CPU. Records reach the GPU only when they change, by copies
// on the graphics queue at the start of a Frame: a MeshInstance's changed record at once, a new group's records up to
// 8 MiB a Frame. Owned by the main thread; nothing allocates once the lists and the staging buffers have grown.
internal sealed unsafe class InstancePool : IDisposable
{
    public const int RecordBytes = 32;

    // Bytes of new groups' records one Frame copies: 262,144 records.
    public const long BudgetBytes = 8L << 20;

    private const long InitialRecords = 1L << 16;

    private readonly GpuDevice _gpu;
    private readonly GpuArena _arena;
    private readonly List<long> _changed = [];
    private readonly List<Upload> _uploads = [];
    private readonly Staging[] _staging = new Staging[Swapchain.FramesInFlight];
    private InstanceRecord[] _mirror = new InstanceRecord[InitialRecords];
    private VkBufferCopy[] _regions = new VkBufferCopy[64];
    private bool _disposed;

    public InstancePool(GpuDevice gpu)
    {
        _gpu = gpu;
        _arena = new GpuArena(gpu, RecordBytes, InitialRecords, VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit);
    }

    // The pool's device address, valid after the Frame's Record.
    public ulong Address => _arena.Address;

    // Slots the pool holds once the Frame's Record has run.
    public long Capacity => _arena.Capacity;

    [HotPath]
    public long Allocate(long count)
    {
        var start = _arena.Allocate(count);
        if (_mirror.Length < _arena.Capacity)
        {
            Array.Resize(ref _mirror, (int)_arena.Capacity);
        }

        return start;
    }

    [HotPath]
    public void Free(long start, long count) => _arena.Free(start, count);

    // One record, copied at the next Frame's start.
    [HotPath]
    public void Write(long slot, in InstanceRecord record)
    {
        _mirror[slot] = record;
        _changed.Add(slot);
    }

    // A new group's records, copied over the next Frames within the budget; the group is Uploaded once all are.
    public void Write(InstanceGroup group, ReadOnlySpan<InstanceRecord> records)
    {
        records.CopyTo(_mirror.AsSpan((int)group.Start, records.Length));
        _uploads.Add(new Upload(group, 0));
    }

    // Stops a removed group's upload at once, so its object can be reused.
    public void Cancel(InstanceGroup group)
    {
        for (var i = _uploads.Count - 1; i >= 0; i--)
        {
            if (_uploads[i].Group == group)
            {
                _uploads.RemoveAt(i);
            }
        }
    }

    // At the start of a Frame's commands, before any pass.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot)
    {
        _arena.Record(commands);
        for (var i = _uploads.Count - 1; i >= 0; i--)
        {
            if (_uploads[i].Group.Removed)
            {
                _uploads.RemoveAt(i);
            }
        }

        if (_changed.Count == 0 && _uploads.Count == 0)
        {
            return;
        }

        var budget = BudgetBytes;
        var bytes = (_changed.Count * (long)RecordBytes) + budget;
        ref var staging = ref _staging[slot];
        if (staging.Bytes < bytes)
        {
            // The slot's previous Frame has finished (its fence was waited on before acquire), so its buffer is free.
            Destroy(staging);
            staging = CreateStaging(Math.Max(bytes, staging.Bytes * 2));
        }

        var count = 0;
        long offset = 0;

        // Changed records first, runs of neighbours as one copy; a slot changed twice copies its latest record.
        _changed.Sort();
        for (var i = 0; i < _changed.Count; i++)
        {
            var first = _changed[i];
            var last = first;
            while (i + 1 < _changed.Count && _changed[i + 1] <= last + 1)
            {
                last = _changed[++i];
            }

            var records = (int)(last - first + 1);
            Copy(ref count, ref offset, staging, first, records);
        }

        _changed.Clear();
        while (_uploads.Count > 0 && budget >= RecordBytes)
        {
            var upload = _uploads[0];
            var group = upload.Group;
            var records = (int)Math.Min(group.Count - upload.Done, budget / RecordBytes);
            Copy(ref count, ref offset, staging, group.Start + upload.Done, records);
            budget -= records * (long)RecordBytes;
            if (upload.Done + records == group.Count)
            {
                group.Uploaded = true;
                _uploads.RemoveAt(0);
            }
            else
            {
                _uploads[0] = upload with { Done = upload.Done + records };
            }
        }

        GpuDevice.Check(_gpu.Allocator.FlushAllocation(staging.Memory, default, (Brutal.ByteSize)offset), "vmaFlushAllocation");

        // After earlier Frames' reads of these slots, the growth copy, if any, and the GPU Scatter's writes into slots
        // freed since; then visible to the cull and draws.
        GpuArena.Barrier(
            _gpu.Device, commands, VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.CopyBit,
            VkAccessFlags2.TransferWriteBit | VkAccessFlags2.ShaderStorageWriteBit, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit);
        fixed (VkBufferCopy* regions = _regions)
        {
            _gpu.Device.PInvoke.vkCmdCopyBuffer.Invoke(commands, staging.Buffer, _arena.Buffer, count, regions);
        }

        GpuArena.Barrier(
            _gpu.Device, commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit,
            VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var staging in _staging)
        {
            Destroy(staging);
        }

        _arena.Dispose();
    }

    private void Copy(ref int count, ref long offset, in Staging staging, long first, int records)
    {
        var bytes = records * RecordBytes;
        new ReadOnlySpan<InstanceRecord>(_mirror, (int)first, records).CopyTo(new Span<InstanceRecord>(staging.Mapped + offset, records));
        if (count == _regions.Length)
        {
            Array.Resize(ref _regions, _regions.Length * 2);
        }

        _regions[count++] = new VkBufferCopy
        {
            SrcOffset = (Brutal.ByteSize64)offset,
            DstOffset = (Brutal.ByteSize64)(first * RecordBytes),
            Size = (Brutal.ByteSize64)bytes,
        };
        offset += bytes;
    }

    private Staging CreateStaging(long bytes)
    {
        var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferSrcBit, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        return new Staging(buffer, memory, (byte*)allocated.PMappedData, bytes);
    }

    private void Destroy(in Staging staging)
    {
        if (staging.Bytes > 0)
        {
            _gpu.Allocator.DestroyBuffer(staging.Buffer, staging.Memory);
        }
    }

    private readonly record struct Upload(InstanceGroup Group, int Done);

    private readonly struct Staging(VkBuffer buffer, VmaAllocation memory, byte* mapped, long bytes)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public long Bytes { get; } = bytes;
    }
}
