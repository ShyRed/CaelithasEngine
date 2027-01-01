using System.Runtime.InteropServices;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Terrain;

// The Light Tiles of one terrain on the GPU (TerrainLight): one device-local storage buffer of slots of 129 x 129 packed normals, 66,564 bytes each, which
// terrain.slang reads by the slot in each Node's record. Uploads go as the Tile Pool's do, and for its reasons. Owned by the main thread.
internal sealed unsafe class LightPool : ILightUploads, IDisposable
{
    public const int SlotBytes = TerrainLight.Texels * sizeof(uint);

    private readonly GpuDevice _gpu;
    private readonly VkBuffer _pool;
    private readonly VmaAllocation _memory;
    private readonly VkDescriptorPool _sets;
    private readonly long _bytes;
    private readonly Staging[] _staging = new Staging[Swapchain.FramesInFlight];
    private readonly uint[] _pending;
    private readonly int[] _pendingSlots;
    private bool _disposed;

    // most: tiles written between two Records.
    public LightPool(GpuDevice gpu, int slots, int most, VkDescriptorSetLayout layout)
    {
        (_gpu, _bytes) = (gpu, (long)slots * SlotBytes);
        (_pending, _pendingSlots) = (new uint[most * TerrainLight.Texels], new int[most]);
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)_bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        GpuDevice.Check(gpu.Allocator.CreateBuffer(info, new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto }, out _pool, out _memory, out _), "vmaCreateBuffer");
        try
        {
            (_sets, Set) = CreateSet(layout);
            for (var i = 0; i < _staging.Length; i++)
            {
                _staging[i] = CreateStaging(most * SlotBytes);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Tiles written and not yet recorded.
    public int PendingCount { get; private set; }

    // The whole buffer, as terrain.slang's lightTiles; each slot lies SlotBytes on.
    public VkDescriptorSet Set { get; }

    [HotPath]
    public void Write(int slot, ReadOnlySpan<uint> normals)
    {
        normals.CopyTo(_pending.AsSpan(PendingCount * TerrainLight.Texels));
        _pendingSlots[PendingCount++] = slot;
    }

    // Before the Views pass's rendering scope.
    [HotPath]
    public void Record(VkCommandBuffer commands, int frameSlot)
    {
        if (PendingCount == 0)
        {
            return;
        }

        var staging = _staging[frameSlot];
        var bytes = PendingCount * SlotBytes;
        MemoryMarshal.AsBytes(_pending.AsSpan(0, PendingCount * TerrainLight.Texels)).CopyTo(new Span<byte>(staging.Mapped, bytes));
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(staging.Memory, default, (Brutal.ByteSize)bytes), "vmaFlushAllocation");

        // Write after read: earlier Frames may still draw by the slots being rewritten.
        var barrier = new VkBufferMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.FragmentShaderBit,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.CopyBit,
            DstAccessMask = VkAccessFlags2.TransferWriteBit,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Buffer = _pool,
            Size = (Brutal.ByteSize64)_bytes,
        };
        Barrier(commands, barrier);
        var regions = stackalloc VkBufferCopy[PendingCount];
        for (var i = 0; i < PendingCount; i++)
        {
            regions[i] = new VkBufferCopy
            {
                SrcOffset = (Brutal.ByteSize64)((long)i * SlotBytes),
                DstOffset = (Brutal.ByteSize64)((long)_pendingSlots[i] * SlotBytes),
                Size = (Brutal.ByteSize64)SlotBytes,
            };
        }

        _gpu.Device.PInvoke.vkCmdCopyBuffer.Invoke(commands, staging.Buffer, _pool, PendingCount, regions);
        Barrier(commands, barrier with
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageReadBit,
        });
        PendingCount = 0;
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

        _gpu.Device.PInvoke.vkDestroyDescriptorPool.Invoke(_gpu.Device.Handle, _sets, null);
        _gpu.Allocator.DestroyBuffer(_pool, _memory);
    }

    private (VkDescriptorPool Pool, VkDescriptorSet Set) CreateSet(VkDescriptorSetLayout layout)
    {
        ref var table = ref _gpu.Device.PInvoke;
        var handle = _gpu.Device.Handle;
        var size = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = 1 };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 1, PoolSizeCount = 1, PoolSizes = &size };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &layout };
        VkDescriptorSet set;
        GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
        var info = new VkDescriptorBufferInfo { Buffer = _pool, Range = (Brutal.ByteSize64)_bytes };
        var write = new VkWriteDescriptorSet { DstSet = set, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageBuffer, BufferInfo = &info };
        table.vkUpdateDescriptorSets.Invoke(handle, 1, &write, 0, null);
        return (pool, set);
    }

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

    private readonly struct Staging(VkBuffer buffer, VmaAllocation memory, byte* mapped)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;
    }
}
