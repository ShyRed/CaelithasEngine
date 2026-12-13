using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// The Tile Pool: one device-local storage buffer of slots, each one Surface Chunk's 67 x 67 samples of (float3 vertex,
// packed normal), 16 bytes each, which terrain.slang reads by device address. Owned by the main thread.
// Integration packs each chunk into a CPU staging array (Prepare runs before the Frame's slot is known); recording copies
// that into the frame slot's host-visible staging buffer and records buffer copies into the pool between two barriers:
// earlier Frames' vertex reads before the copy (a slot may be evicted and rewritten), the copy before this Frame's.
// Not the Staging Ring: it hands each upload to a fresh resource through a queue-family ownership transfer, while the
// pool is one buffer updated in place under Frames that read its other slots. Moving it needs slot retirement first.
internal sealed unsafe class TilePool : ITileUploads, IDisposable
{
    public const int Samples = SurfaceChunk.Stride * SurfaceChunk.Stride;
    public const int SlotBytes = Samples * 16;

    private readonly GpuDevice _gpu;
    private readonly int _slots;
    private readonly VkBuffer _pool;
    private readonly VmaAllocation _poolMemory;
    private readonly Staging[] _staging = new Staging[Swapchain.FramesInFlight];
    private readonly Sample[] _pending;
    private readonly int[] _pendingSlots;
    private int _pendingCount;
    private bool _disposed;

    public TilePool(GpuDevice gpu, int slots, int maxIntegrations)
    {
        _gpu = gpu;
        _slots = slots;
        _pending = new Sample[maxIntegrations * Samples];
        _pendingSlots = new int[maxIntegrations];
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)((long)slots * SlotBytes),
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        GpuDevice.Check(gpu.Allocator.CreateBuffer(info, new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto }, out _pool, out _poolMemory, out _), "vmaCreateBuffer");
        Address = Unsafe(gpu.Device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = _pool }));
        try
        {
            for (var i = 0; i < _staging.Length; i++)
            {
                _staging[i] = CreateStaging(maxIntegrations * SlotBytes);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // The pool's device address, for terrain.slang.
    public ulong Address { get; }

    // Chunks packed for the next recorded Frame's upload.
    public int PendingCount => _pendingCount;

    public long Bytes => (long)_slots * SlotBytes;

    [HotPath]
    public void Write(int slot, SurfaceChunk chunk)
    {
        if (_pendingCount == _pendingSlots.Length)
        {
            ThrowFull(_pendingSlots.Length);
        }

        var target = _pending.AsSpan(_pendingCount * Samples, Samples);
        var vertices = chunk.Vertices;
        var normals = chunk.Normals;
        for (var i = 0; i < target.Length; i++)
        {
            target[i] = new Sample(vertices[i], normals[i]);
        }

        _pendingSlots[_pendingCount++] = slot;
    }

    // Before the Views pass's rendering scope: copies what Prepare integrated into the pool.
    [HotPath]
    public void Record(VkCommandBuffer commands, int frameSlot)
    {
        if (_pendingCount == 0)
        {
            return;
        }

        ref var table = ref _gpu.Device.PInvoke;
        var staging = _staging[frameSlot];
        var bytes = _pendingCount * SlotBytes;
        MemoryMarshal.AsBytes(_pending.AsSpan(0, _pendingCount * Samples)).CopyTo(new Span<byte>(staging.Mapped, bytes));
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(staging.Memory, default, (Brutal.ByteSize)bytes), "vmaFlushAllocation");

        // Write after read: earlier Frames may still draw the slots being rewritten.
        var barrier = new VkBufferMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.VertexShaderBit,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.CopyBit,
            DstAccessMask = VkAccessFlags2.TransferWriteBit,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Buffer = _pool,
            Size = (Brutal.ByteSize64)Bytes,
        };
        Barrier(commands, barrier);

        var regions = stackalloc VkBufferCopy[_pendingCount];
        for (var i = 0; i < _pendingCount; i++)
        {
            regions[i] = new VkBufferCopy
            {
                SrcOffset = (Brutal.ByteSize64)((long)i * SlotBytes),
                DstOffset = (Brutal.ByteSize64)((long)_pendingSlots[i] * SlotBytes),
                Size = (Brutal.ByteSize64)SlotBytes,
            };
        }

        table.vkCmdCopyBuffer.Invoke(commands, staging.Buffer, _pool, _pendingCount, regions);
        Barrier(commands, barrier with
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.VertexShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageReadBit,
        });
        _pendingCount = 0;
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
            if (!staging.Buffer.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(staging.Buffer, staging.Memory);
            }
        }

        _gpu.Allocator.DestroyBuffer(_pool, _poolMemory);
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowFull(int most) =>
        throw new InvalidOperationException($"Only {most} Surface Chunks upload per Frame; integrate no more than that.");

    private static ulong Unsafe(VkDeviceAddress address) => System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address);

    private void Barrier(VkCommandBuffer commands, in VkBufferMemoryBarrier2 barrier)
    {
        fixed (VkBufferMemoryBarrier2* pointer = &barrier)
        {
            var dependency = new VkDependencyInfo { BufferMemoryBarrierCount = 1, BufferMemoryBarriers = pointer };
            _gpu.Device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        }
    }

    private Staging CreateStaging(int bytes)
    {
        var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferSrcBit, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        return new Staging(buffer, memory, (byte*)allocated.PMappedData);
    }

    // terrain.slang's uint4 per sample: the vertex's float bits, then the packed normal.
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Sample(float3 vertex, uint normal)
    {
        public readonly float3 Vertex = vertex;
        public readonly uint Normal = normal;
    }

    private readonly struct Staging(VkBuffer buffer, VmaAllocation memory, byte* mapped)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;
    }
}
