using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Views;

// One device-local buffer suballocated in fixed-size units: the mesh buffer (32-byte vertices), the instance pool
// (32-byte records) and the material table (64-byte records). Ranges are first fit over a sorted free list that
// merges neighbours. When none fits, the capacity doubles at once; the next Record makes the bigger buffer and copies
// the old one into it on the graphics queue, so offsets never change. A freed range, and a replaced buffer, wait out the Frames in flight that may still read them.
// Owned by the main thread; nothing allocates once the lists have grown.
internal sealed unsafe class GpuArena : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly int _unitBytes;
    private readonly VkBufferUsageFlags _usage;
    private readonly List<Run> _free = [];
    private readonly List<(long Frame, Run Run)> _freeing = [];
    private readonly List<(long Frame, VkBuffer Buffer, VmaAllocation Memory)> _retired = [];
    private VmaAllocation _memory;
    private long _bufferUnits;
    private long _frame;
    private bool _disposed;

    public GpuArena(GpuDevice gpu, int unitBytes, long initialUnits, VkBufferUsageFlags usage)
    {
        _gpu = gpu;
        _unitBytes = unitBytes;
        _usage = usage | VkBufferUsageFlags.TransferSrcBit | VkBufferUsageFlags.TransferDstBit;
        Capacity = initialUnits;
        _free.Add(new Run(0, initialUnits));
    }

    // The current buffer, null until the first Record; replaced, never moved, when the arena grows.
    public VkBuffer Buffer { get; private set; }

    // Its device address, for arenas created with the device-address usage.
    public ulong Address { get; private set; }

    // Units the arena holds once the next Record has run.
    public long Capacity { get; private set; }

    public int UnitBytes => _unitBytes;

    // A run of units, first fit; the arena grows when none is free.
    [HotPath]
    public long Allocate(long units)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(units);
        for (var i = 0; i < _free.Count; i++)
        {
            var run = _free[i];
            if (run.Units >= units)
            {
                _free[i] = new Run(run.Start + units, run.Units - units);
                if (_free[i].Units == 0)
                {
                    _free.RemoveAt(i);
                }

                return run.Start;
            }
        }

        // Grow: the free run at the end, if any, extends into the new capacity.
        var start = Capacity;
        if (_free.Count > 0 && _free[^1].Start + _free[^1].Units == Capacity)
        {
            start = _free[^1].Start;
            _free.RemoveAt(_free.Count - 1);
        }

        var capacity = Capacity;
        while (capacity < start + units)
        {
            capacity *= 2;
        }

        if (start + units < capacity)
        {
            _free.Add(new Run(start + units, capacity - start - units));
        }

        Capacity = capacity;
        return start;
    }

    // Returns a run once the Frames in flight that may still read it have finished.
    [HotPath]
    public void Free(long start, long units) => _freeing.Add((_frame, new Run(start, units)));

    // Returns a run at once: the GPU must be idle, or the run never read.
    public void FreeNow(long start, long units) => Release(new Run(start, units));

    // At the start of a Frame's commands: frees what the finished Frames left, makes the buffer if it grew and copies
    // the old one into it, then makes that copy visible to every reader and to later copies into the buffer, whether
    // or not the caller copies anything this Frame.
    [HotPath]
    public void Record(VkCommandBuffer commands)
    {
        _frame++;
        for (var i = _freeing.Count - 1; i >= 0; i--)
        {
            if (_frame - _freeing[i].Frame > Swapchain.FramesInFlight)
            {
                Release(_freeing[i].Run);
                _freeing.RemoveAt(i);
            }
        }

        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            if (_frame - _retired[i].Frame > Swapchain.FramesInFlight)
            {
                _gpu.Allocator.DestroyBuffer(_retired[i].Buffer, _retired[i].Memory);
                _retired.RemoveAt(i);
            }
        }

        if (_bufferUnits == Capacity)
        {
            return;
        }

        var old = Buffer;
        var oldMemory = _memory;
        var oldUnits = _bufferUnits;
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)(Capacity * _unitBytes),
            Usage = _usage,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out _), "vmaCreateBuffer");
        Buffer = buffer;
        _memory = memory;
        _bufferUnits = Capacity;
        if ((_usage & VkBufferUsageFlags.ShaderDeviceAddressBit) != 0)
        {
            Address = System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(
                _gpu.Device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer }));
        }

        if (oldUnits > 0)
        {
            // The old buffer's last writers are the copies of earlier Frames on this queue and the GPU Scatter's
            // placement, and its readers draws and the cull: wait for all before copying out of it.
            Barrier(
                _gpu.Device, commands, ReadStages | VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit | VkAccessFlags2.ShaderStorageWriteBit,
                VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferReadBit);
            var region = new VkBufferCopy { Size = (Brutal.ByteSize64)(oldUnits * _unitBytes) };
            _gpu.Device.PInvoke.vkCmdCopyBuffer.Invoke(commands, old, buffer, 1, &region);
            _retired.Add((_frame, old, oldMemory));
            Barrier(
                _gpu.Device, commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit,
                ReadStages | VkPipelineStageFlags2.CopyBit, ReadAccess | VkAccessFlags2.TransferWriteBit);
        }
    }

    // Every stage that reads an arena: index and vertex input, the vertex and fragment shaders, and the cull.
    public const VkPipelineStageFlags2 ReadStages =
        VkPipelineStageFlags2.IndexInputBit | VkPipelineStageFlags2.VertexAttributeInputBit | VkPipelineStageFlags2.VertexShaderBit |
        VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit;

    public const VkAccessFlags2 ReadAccess =
        VkAccessFlags2.IndexReadBit | VkAccessFlags2.VertexAttributeReadBit | VkAccessFlags2.ShaderStorageReadBit;

    [HotPath]
    public static void Barrier(Device device, VkCommandBuffer commands, VkPipelineStageFlags2 srcStages, VkAccessFlags2 srcAccess, VkPipelineStageFlags2 dstStages, VkAccessFlags2 dstAccess)
    {
        var barrier = new VkMemoryBarrier2 { SrcStageMask = srcStages, SrcAccessMask = srcAccess, DstStageMask = dstStages, DstAccessMask = dstAccess };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var (_, buffer, memory) in _retired)
        {
            _gpu.Allocator.DestroyBuffer(buffer, memory);
        }

        if (_bufferUnits > 0)
        {
            _gpu.Allocator.DestroyBuffer(Buffer, _memory);
        }
    }

    // Into the sorted free list, merged with its neighbours.
    private void Release(Run run)
    {
        var i = 0;
        while (i < _free.Count && _free[i].Start < run.Start)
        {
            i++;
        }

        if (i > 0 && _free[i - 1].Start + _free[i - 1].Units == run.Start)
        {
            run = new Run(_free[i - 1].Start, _free[i - 1].Units + run.Units);
            _free.RemoveAt(--i);
        }

        if (i < _free.Count && run.Start + run.Units == _free[i].Start)
        {
            run = new Run(run.Start, run.Units + _free[i].Units);
            _free.RemoveAt(i);
        }

        _free.Insert(i, run);
    }

    private readonly record struct Run(long Start, long Units);
}
