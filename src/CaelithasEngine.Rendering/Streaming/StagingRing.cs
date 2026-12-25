using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Streaming;

/// <summary>What the staging ring uploaded: per Frame against its budget, and in all.</summary>
/// <param name="OnTransferQueue">Whether uploads run on a transfer-only queue; otherwise on the graphics queue.</param>
/// <param name="BudgetBytes">The most bytes one Frame stages: 8 MiB by default.</param>
/// <param name="BudgetTime">The most main-thread time one Frame spends staging before it stops starting copies: 2 ms by default.</param>
/// <param name="LastFrameBytes">Bytes the last Frame staged.</param>
/// <param name="MaxFrameBytes">The most bytes any Frame staged.</param>
/// <param name="LastFrameTime">Main-thread time the last Frame spent staging.</param>
/// <param name="MaxFrameTime">The most main-thread time any Frame spent staging.</param>
/// <param name="TotalBytes">Bytes staged since the start.</param>
public readonly record struct UploadStats(
    bool OnTransferQueue, long BudgetBytes, TimeSpan BudgetTime, long LastFrameBytes, long MaxFrameBytes, TimeSpan LastFrameTime, TimeSpan MaxFrameTime, long TotalBytes);

/// <summary>
/// The Staging Ring: every upload from the CPU to device-local memory goes through it, at most
/// <see cref="UploadStats.BudgetBytes"/> and <see cref="UploadStats.BudgetTime"/> per Frame.
/// </summary>
/// <remarks>
/// <para>
/// One persistently mapped host buffer with a segment per frame slot: a Frame writes its slot's segment, which is free
/// again once the slot's fence says that Frame finished. Copies record on the transfer-only queue when the device has
/// one (<see cref="GpuDevice.HasTransferQueue"/>), else into the Frame's own command buffer ahead of its passes.
/// </para>
/// <para>
/// Use, on the main thread, between <see cref="BeginFrame"/> and <see cref="EndFrame"/>: <see cref="CopyToBuffer"/>
/// or <see cref="BeginImage"/>, <see cref="CopyToImage"/> and <see cref="FinishImage"/>, each copying what fits and
/// saying how much, so a large upload spreads over Frames. The caller keeps its own progress and calls again next Frame.
/// Finishing hands the resource to the graphics queue: on a transfer queue, a release barrier there and an acquire
/// barrier at the start of this Frame's commands, which wait for the transfer submit (Vulkan's queue family ownership
/// transfer); on the graphics queue, one barrier. The resource is usable by this Frame's passes. Nothing allocates.
/// </para>
/// <para>
/// Images copy whole-width bands of BC block rows, each band a multiple of the queue's
/// <c>minImageTransferGranularity</c> height or reaching the level's last row, so a 16 MiB mip still keeps to the budget.
/// One copy stages at most 1 MiB (or one granularity band), and the time budget is checked before each, so a Frame
/// overruns 2 ms by at most one such copy.
/// Resources must be created <c>EXCLUSIVE</c> with the transfer-destination usage; images start <c>UNDEFINED</c> and end
/// <c>SHADER_READ_ONLY_OPTIMAL</c>.
/// </para>
/// </remarks>
internal sealed unsafe class StagingRing : IDisposable
{
    /// <summary>The default bytes per Frame: 8 MiB.</summary>
    public const long DefaultBudgetBytes = 8L << 20;

    /// <summary>The default main-thread time per Frame: 2 ms.</summary>
    public static readonly TimeSpan DefaultBudgetTime = TimeSpan.FromMilliseconds(2);

    // Copies start on 16 bytes: a multiple of every BC block size and of the 4 a transfer-only queue needs.
    private const int Alignment = 16;

    // The most one copy stages, so the time budget is checked about every 100 µs of copying, not once per 8 MiB band.
    private const long MaxCopyBytes = 1L << 20;

    // Room for alignment padding beyond the budget's payload.
    private const long Slack = 64 << 10;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkBuffer _buffer;
    private readonly VmaAllocation _memory;
    private readonly byte* _mapped;
    private readonly long _segment;
    private readonly long _budgetBytes;
    private readonly long _budgetTicks;
    private readonly TimeSpan _budgetTime;
    private readonly bool _transfer;
    private readonly int _granularity;
    private readonly VkCommandPool[] _pools = new VkCommandPool[Swapchain.FramesInFlight];
    private readonly VkCommandBuffer[] _commands = new VkCommandBuffer[Swapchain.FramesInFlight];
    private readonly VkSemaphore _timeline;
    private VkImageMemoryBarrier2[] _imageAcquires = new VkImageMemoryBarrier2[16];
    private VkBufferMemoryBarrier2[] _bufferAcquires = new VkBufferMemoryBarrier2[16];
    private int _imageAcquireCount;
    private int _bufferAcquireCount;
    private ulong _submitted;
    private int _slot = -1;
    private bool _open;
    private long _lastBytes;
    private long _used;
    private long _staged;
    private long _started;
    private VkCommandBuffer _graphics;
    private long _number;
    private bool _begun;
    private long _maxBytes;
    private long _lastTicks;
    private long _maxTicks;
    private long _totalBytes;
    private bool _disposed;

    public StagingRing(GpuDevice gpu, long budgetBytes, TimeSpan budgetTime)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(budgetBytes, 64L << 10);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(budgetTime, TimeSpan.Zero);
        _gpu = gpu;
        _device = gpu.Device;
        _budgetBytes = budgetBytes;
        _budgetTime = budgetTime;
        _budgetTicks = (long)(budgetTime.TotalSeconds * TimeProvider.System.TimestampFrequency);
        _transfer = gpu.HasTransferQueue;
        _granularity = Math.Max(1, gpu.TransferGranularityHeight);
        _segment = budgetBytes + Slack;
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)(_segment * Swapchain.FramesInFlight),
            Usage = VkBufferUsageFlags.TransferSrcBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out _buffer, out _memory, out var allocated), "vmaCreateBuffer");
        _mapped = (byte*)allocated.PMappedData;
        try
        {
            var type = new VkSemaphoreTypeCreateInfo { SemaphoreType = VkSemaphoreType.Timeline };
            _timeline = _device.CreateSemaphore(new VkSemaphoreCreateInfo { Next = &type }, null);
            if (_transfer)
            {
                for (var i = 0; i < Swapchain.FramesInFlight; i++)
                {
                    _pools[i] = _device.CreateCommandPool(new VkCommandPoolCreateInfo { QueueFamilyIndex = gpu.TransferFamily }, null);
                    _commands[i] = _device.AllocateCommandBuffer(
                        new VkCommandBufferAllocateInfo { CommandPool = _pools[i], Level = VkCommandBufferLevel.Primary }).Handle;
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>What was uploaded so far.</summary>
    public UploadStats Stats => new(
        _transfer, _budgetBytes, _budgetTime, _lastBytes, _maxBytes, Time(_lastTicks), Time(_maxTicks), _totalBytes);

    /// <summary>Whether this Frame still has bytes and time to stage more.</summary>
    public bool HasRoom => _open && _staged < _budgetBytes && Elapsed() < _budgetTicks;

    /// <summary>Starts a Frame's uploads into <paramref name="slot"/>'s segment, after the slot's fence said its last Frame finished.</summary>
    /// <param name="slot">The Frame's slot.</param>
    /// <param name="graphics">The Frame's command buffer, begun: its first commands take the uploads over.</param>
    /// <param name="number">The Frame's number, for a Crash Report.</param>
    [HotPath]
    public void BeginFrame(int slot, VkCommandBuffer graphics, long number = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _slot = slot;
        _open = true;
        _graphics = graphics;
        _number = number;
        _used = 0;
        _staged = 0;
        _begun = false;
        _imageAcquireCount = 0;
        _bufferAcquireCount = 0;
        _started = TimeProvider.System.GetTimestamp();
    }

    /// <summary>Stages as much of <paramref name="source"/> as fits this Frame and copies it to <paramref name="destination"/>.</summary>
    /// <returns>Bytes staged, from the start of <paramref name="source"/>: zero when the Frame has no room left.</returns>
    [HotPath]
    public int CopyToBuffer(ReadOnlySpan<byte> source, VkBuffer destination, ulong destinationOffset)
    {
        if (source.IsEmpty || !HasRoom)
        {
            return 0;
        }

        var bytes = (int)Math.Min(Math.Min(source.Length, MaxCopyBytes), Math.Min(_budgetBytes - _staged, _segment - Align(_used)));
        if (bytes <= 0 || !TryReserve(bytes, out var offset))
        {
            return 0;
        }

        source[..bytes].CopyTo(new Span<byte>(_mapped + offset, bytes));
        var region = new VkBufferCopy { SrcOffset = (Brutal.ByteSize64)offset, DstOffset = (Brutal.ByteSize64)destinationOffset, Size = (Brutal.ByteSize64)bytes };
        _device.PInvoke.vkCmdCopyBuffer.Invoke(Commands(), _buffer, destination, 1, &region);
        return bytes;
    }

    /// <summary>Hands a buffer whose copies are all recorded to the graphics queue, for this Frame's passes to read.</summary>
    [HotPath]
    public void FinishBuffer(VkBuffer buffer)
    {
        var barrier = new VkBufferMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.AllCommandsBit,
            DstAccessMask = VkAccessFlags2.MemoryReadBit,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Buffer = buffer,
            Size = (Brutal.ByteSize64)ulong.MaxValue,
        };
        if (_transfer)
        {
            // Release: the destination's masks are ignored here, the source's in the acquire (Vulkan, "Queue Family Ownership Transfer").
            (barrier.SrcQueueFamilyIndex, barrier.DstQueueFamilyIndex) = (_gpu.TransferFamily, _gpu.QueueFamily);
            var release = barrier;
            release.DstStageMask = VkPipelineStageFlags2.None;
            release.DstAccessMask = VkAccessFlags2.None;
            Record(Commands(), &release, null);
            barrier.SrcStageMask = VkPipelineStageFlags2.None;
            barrier.SrcAccessMask = VkAccessFlags2.None;
            if (_bufferAcquireCount == _bufferAcquires.Length)
            {
                Array.Resize(ref _bufferAcquires, _bufferAcquires.Length * 2);
            }

            _bufferAcquires[_bufferAcquireCount++] = barrier;
            return;
        }

        Record(Commands(), &barrier, null);
    }

    /// <summary>Makes a new image ready for copies: <c>UNDEFINED</c> to <c>TRANSFER_DST_OPTIMAL</c>, every level and layer.</summary>
    [HotPath]
    public void BeginImage(VkImage image, int levels, int layers)
    {
        var barrier = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.None,
            DstStageMask = VkPipelineStageFlags2.CopyBit,
            DstAccessMask = VkAccessFlags2.TransferWriteBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.TransferDstOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = image,
            SubresourceRange = Range(levels, layers),
        };
        Record(Commands(), null, &barrier);
    }

    /// <summary>Stages whole-width rows of 4 × 4 blocks of one layer of one level, from <paramref name="firstRow"/>, as many as fit.</summary>
    /// <param name="layerBlocks">The layer's level: its block rows, tightly packed, from row 0.</param>
    /// <param name="image">An image between <see cref="BeginImage"/> and <see cref="FinishImage"/>.</param>
    /// <param name="level">The image's level.</param>
    /// <param name="layer">The image's array layer (layer × faces + face for a cubemap).</param>
    /// <param name="size">The level's size in texels.</param>
    /// <param name="blockBytes">Bytes per block: 8 or 16.</param>
    /// <param name="firstRow">The first block row still to copy.</param>
    /// <returns>Block rows staged: zero when the Frame has no room for one band.</returns>
    [HotPath]
    public int CopyToImage(ReadOnlySpan<byte> layerBlocks, VkImage image, int level, int layer, int2 size, int blockBytes, int firstRow)
    {
        var rowBytes = ((size.X + 3) / 4) * blockBytes;
        var rows = (size.Y + 3) / 4;
        if (firstRow >= rows || !HasRoom)
        {
            return 0;
        }

        var left = rows - firstRow;
        var most = Math.Max(MaxCopyBytes, (long)_granularity * rowBytes);
        var fit = (int)(Math.Min(most, Math.Min(_budgetBytes - _staged, _segment - Align(_used))) / rowBytes);
        var band = BandRows(left, fit, _granularity);
        if (band == 0 || !TryReserve((long)band * rowBytes, out var offset))
        {
            return 0;
        }

        layerBlocks.Slice(firstRow * rowBytes, band * rowBytes).CopyTo(new Span<byte>(_mapped + offset, band * rowBytes));
        var top = firstRow * 4;
        var region = new VkBufferImageCopy
        {
            BufferOffset = (Brutal.ByteSize64)offset,
            ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, MipLevel = level, BaseArrayLayer = layer, LayerCount = 1 },
            ImageOffset = new VkOffset3D(0, top, 0),
            ImageExtent = new VkExtent3D(size.X, Math.Min(band * 4, size.Y - top), 1),
        };
        _device.PInvoke.vkCmdCopyBufferToImage.Invoke(Commands(), _buffer, image, VkImageLayout.TransferDstOptimal, 1, &region);
        return band;
    }

    /// <summary>Hands an image whose copies are all recorded to the graphics queue in <c>SHADER_READ_ONLY_OPTIMAL</c>, for this Frame's passes.</summary>
    [HotPath]
    public void FinishImage(VkImage image, int levels, int layers)
    {
        var barrier = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.AllCommandsBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.TransferDstOptimal,
            NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = image,
            SubresourceRange = Range(levels, layers),
        };
        if (_transfer)
        {
            // Both halves name the same layouts, so the transition happens once, between release and acquire.
            (barrier.SrcQueueFamilyIndex, barrier.DstQueueFamilyIndex) = (_gpu.TransferFamily, _gpu.QueueFamily);
            var release = barrier;
            release.DstStageMask = VkPipelineStageFlags2.None;
            release.DstAccessMask = VkAccessFlags2.None;
            Record(Commands(), null, &release);
            barrier.SrcStageMask = VkPipelineStageFlags2.None;
            barrier.SrcAccessMask = VkAccessFlags2.None;
            if (_imageAcquireCount == _imageAcquires.Length)
            {
                Array.Resize(ref _imageAcquires, _imageAcquires.Length * 2);
            }

            _imageAcquires[_imageAcquireCount++] = barrier;
            return;
        }

        Record(Commands(), null, &barrier);
    }

    /// <summary>Ends the Frame's uploads: submits the transfer queue's copies and records the acquires into the Frame's commands.</summary>
    /// <returns>The timeline value the Frame's submit waits for, or 0 when nothing went to the transfer queue.</returns>
    [HotPath]
    public ulong EndFrame()
    {
        // No copies outside a Frame: HasRoom is false until the next BeginFrame.
        _open = false;
        _lastBytes = _staged;
        var elapsed = Elapsed();
        _lastTicks = elapsed;
        _maxTicks = Math.Max(_maxTicks, elapsed);
        _maxBytes = Math.Max(_maxBytes, _staged);
        _totalBytes += _staged;
        if (_used > 0)
        {
            // A no-op on host-coherent memory.
            GpuDevice.Check(_gpu.Allocator.FlushAllocation(_memory, (Brutal.ByteSize)(_slot * _segment), (Brutal.ByteSize)_used), "vmaFlushAllocation");
        }

        if (!_begun || !_transfer)
        {
            return 0;
        }

        ref var table = ref _device.PInvoke;
        var commands = _commands[_slot];
        _gpu.Marks?.Leave(GpuMarkQueue.Uploads, commands, _slot);
        GpuDevice.Check(table.vkEndCommandBuffer.Invoke(commands), "vkEndCommandBuffer");
        var signal = new VkSemaphoreSubmitInfo { Semaphore = _timeline, Value = (nint)(++_submitted), StageMask = VkPipelineStageFlags2.AllCommandsBit };
        var buffer = new VkCommandBufferSubmitInfo { CommandBuffer = commands };
        var submit = new VkSubmitInfo2 { CommandBufferInfoCount = 1, CommandBufferInfos = &buffer, SignalSemaphoreInfoCount = 1, SignalSemaphoreInfos = &signal };
        _gpu.CheckDevice(table.vkQueueSubmit2.Invoke(_gpu.TransferQueue.Handle, 1, &submit, default), "vkQueueSubmit2");

        if (_imageAcquireCount + _bufferAcquireCount > 0)
        {
            fixed (VkImageMemoryBarrier2* images = _imageAcquires)
            fixed (VkBufferMemoryBarrier2* buffers = _bufferAcquires)
            {
                var dependency = new VkDependencyInfo
                {
                    ImageMemoryBarrierCount = _imageAcquireCount, ImageMemoryBarriers = images,
                    BufferMemoryBarrierCount = _bufferAcquireCount, BufferMemoryBarriers = buffers,
                };
                table.vkCmdPipelineBarrier2.Invoke(_graphics, &dependency);
            }
        }

        return _submitted;
    }

    /// <summary>The timeline semaphore the transfer queue signals, for the Frame's submit to wait on.</summary>
    public VkSemaphore Timeline => _timeline;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (var i = 0; i < Swapchain.FramesInFlight; i++)
        {
            _device.DestroyCommandPool(_pools[i], null);
        }

        _device.DestroySemaphore(_timeline, null);
        _gpu.Allocator.DestroyBuffer(_buffer, _memory);
    }

    // The block rows of one band: all that are left if they fit, else the most that fit rounded down to the queue's
    // granularity, so every band but the last starts and ends on it (Vulkan, vkCmdCopyBufferToImage).
    internal static int BandRows(int left, int fit, int granularity) =>
        fit >= left ? left : fit / granularity * granularity;

    private static long Align(long offset) => (offset + Alignment - 1) & ~(long)(Alignment - 1);

    private static VkImageSubresourceRange Range(int levels, int layers) =>
        new() { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = levels, LayerCount = layers };

    private static TimeSpan Time(long ticks) => TimeSpan.FromSeconds((double)ticks / TimeProvider.System.TimestampFrequency);

    private long Elapsed() => TimeProvider.System.GetTimestamp() - _started;

    private bool TryReserve(long bytes, out long offset)
    {
        var start = Align(_used);
        offset = 0;
        if (start + bytes > _segment || _staged + bytes > _budgetBytes)
        {
            return false;
        }

        _used = start + bytes;
        _staged += bytes;
        offset = (_slot * _segment) + start;
        return true;
    }

    // Where this Frame's copies record: the transfer queue's command buffer, begun at its first use, or the Frame's own.
    private VkCommandBuffer Commands()
    {
        if (!_transfer)
        {
            return _graphics;
        }

        if (!_begun)
        {
            ref var table = ref _device.PInvoke;
            GpuDevice.Check(table.vkResetCommandPool.Invoke(_device.Handle, _pools[_slot], 0), "vkResetCommandPool");
            var begin = new VkCommandBufferBeginInfo { Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit };
            GpuDevice.Check(table.vkBeginCommandBuffer.Invoke(_commands[_slot], &begin), "vkBeginCommandBuffer");
            _begun = true;
            _gpu.Marks?.Begin(GpuMarkQueue.Uploads, _slot, _number);
            _gpu.Marks?.Enter(GpuMarkQueue.Uploads, _commands[_slot], _slot, "copies");
        }

        return _commands[_slot];
    }

    private void Record(VkCommandBuffer commands, VkBufferMemoryBarrier2* buffer, VkImageMemoryBarrier2* image)
    {
        var dependency = new VkDependencyInfo
        {
            BufferMemoryBarrierCount = buffer is null ? 0 : 1, BufferMemoryBarriers = buffer,
            ImageMemoryBarrierCount = image is null ? 0 : 1, ImageMemoryBarriers = image,
        };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }
}
