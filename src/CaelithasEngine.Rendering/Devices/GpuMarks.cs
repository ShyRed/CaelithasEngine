using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Devices;

/// <summary>What the GPU leaves behind of its way through the Frames in flight, for a Crash Report after a device loss.</summary>
/// <remarks>
/// <para>
/// Every step, mostly a pass, writes two numbers into memory the CPU can read (<c>VK_AMD_buffer_marker</c>): one when the
/// GPU's front end reaches its commands, one once it and everything before it is done. The steps between the two are what
/// the GPU was at. No barrier goes with either. NVIDIA's front end still takes about a microsecond for one, and may hold the
/// work after it back that long, so there is a pair per pass and none inside one (docs/design/run-logs.md).
/// </para>
/// <para>
/// Nothing is read while the device lives. After a loss Vulkan promises nothing about memory, so <see cref="Describe"/> is
/// a best effort; its words are the engine's own, picked by numbers it checks (<see cref="GpuTrail"/>).
/// </para>
/// </remarks>
internal sealed unsafe class GpuMarks : IDisposable
{
    private readonly Device _device;
    private readonly GpuTrail _trail = new();
    private readonly VkBuffer _buffer;
    private readonly VkDeviceMemory _memory;
    private readonly int* _marks;

    /// <summary>Makes the marks' memory on a device with <c>VK_AMD_buffer_marker</c>.</summary>
    /// <param name="device">The device.</param>
    /// <param name="memory">Its memory types.</param>
    /// <param name="graphicsFamily">The graphics queue's family.</param>
    /// <param name="transferFamily">The transfer-only queue's family, or -1.</param>
    /// <param name="uncached">Whether <c>deviceCoherentMemory</c> is enabled: the GPU's caches then can't keep a mark from memory.</param>
    public GpuMarks(Device device, in VkPhysicalDeviceMemoryProperties memory, int graphicsFamily, int transferFamily, bool uncached)
    {
        _device = device;
        ref var table = ref device.PInvoke;
        var families = stackalloc int[2] { graphicsFamily, transferFamily };
        var shared = transferFamily >= 0;
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)(GpuTrail.Marks * sizeof(int)),
            Usage = VkBufferUsageFlags.TransferDstBit,
            SharingMode = shared ? VkSharingMode.Concurrent : VkSharingMode.Exclusive,
            QueueFamilyIndexCount = shared ? 2 : 0,
            QueueFamilyIndices = shared ? families : null,
        };
        VkBuffer buffer;
        GpuDevice.Check(table.vkCreateBuffer.Invoke(device.Handle, &info, null, &buffer), "vkCreateBuffer");
        _buffer = buffer;
        try
        {
            // Not through the allocator: it leaves uncached memory alone, as everything but these few bytes should.
            VkMemoryRequirements needs;
            table.vkGetBufferMemoryRequirements.Invoke(device.Handle, buffer, &needs);
            var allocate = new VkMemoryAllocateInfo { AllocationSize = needs.Size, MemoryTypeIndex = MemoryType(memory, needs.MemoryTypeBits, uncached) };
            VkDeviceMemory allocated;
            GpuDevice.Check(table.vkAllocateMemory.Invoke(device.Handle, &allocate, null, &allocated), "vkAllocateMemory");
            _memory = allocated;
            GpuDevice.Check(table.vkBindBufferMemory.Invoke(device.Handle, buffer, allocated, default), "vkBindBufferMemory");
            void* mapped;
            GpuDevice.Check(table.vkMapMemory.Invoke(device.Handle, allocated, default, needs.Size, default, &mapped), "vkMapMemory");
            _marks = (int*)mapped;
            new Span<int>(_marks, GpuTrail.Marks).Clear();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Starts a slot's steps for a Frame; its last commands on this queue are done.</summary>
    [HotPath]
    public void Begin(GpuMarkQueue queue, int slot, long frame) => _trail.Begin(queue, slot, frame);

    /// <summary>A step's commands start here.</summary>
    [HotPath]
    public void Enter(GpuMarkQueue queue, VkCommandBuffer commands, int slot, string name) =>
        Write(commands, VkPipelineStageFlags.TopOfPipeBit, GpuTrail.Place(queue, slot), _trail.Enter(queue, slot, name));

    /// <summary>The commands of the step entered last end here.</summary>
    [HotPath]
    public void Leave(GpuMarkQueue queue, VkCommandBuffer commands, int slot) =>
        Write(commands, VkPipelineStageFlags.BottomOfPipeBit, GpuTrail.Place(queue, slot) + 1, _trail.Leave(queue, slot));

    /// <summary>How far the GPU got, as <see cref="GpuTrail.Describe(ReadOnlySpan{int})"/> puts it.</summary>
    public string Describe()
    {
        // Copied first: a GPU that is only slow may still write.
        Span<int> marks = stackalloc int[GpuTrail.Marks];
        new ReadOnlySpan<int>(_marks, GpuTrail.Marks).CopyTo(marks);
        return _trail.Describe(marks);
    }

    /// <summary>Frees the memory; the GPU is idle or lost.</summary>
    public void Dispose()
    {
        ref var table = ref _device.PInvoke;
        table.vkDestroyBuffer.Invoke(_device.Handle, _buffer, null);
        table.vkFreeMemory.Invoke(_device.Handle, _memory, null);
    }

    [HotPath]
    private void Write(VkCommandBuffer commands, VkPipelineStageFlags stage, int place, int mark) =>
        _device.PInvoke.vkCmdWriteBufferMarkerAMD.Invoke(commands, stage, _buffer, (Brutal.ByteSize64)(place * sizeof(int)), mark);

    // Host-visible and coherent, which every device has for a buffer; then uncached, then the computer's own memory, which
    // a reset of the GPU leaves alone. A type may be coherent on the device only while that feature is on.
    private static int MemoryType(in VkPhysicalDeviceMemoryProperties memory, int allowed, bool uncached)
    {
        const VkMemoryPropertyFlags needed = VkMemoryPropertyFlags.HostVisibleBit | VkMemoryPropertyFlags.HostCoherentBit;
        const VkMemoryPropertyFlags direct = VkMemoryPropertyFlags.DeviceCoherentBitAMD | VkMemoryPropertyFlags.DeviceUncachedBitAMD;
        var best = -1;
        var bestScore = -1;
        for (var i = 0; i < memory.MemoryTypeCount; i++)
        {
            var flags = memory.MemoryTypes[i].PropertyFlags;
            if ((allowed & (1 << i)) == 0 || (flags & needed) != needed || (!uncached && (flags & direct) != 0))
            {
                continue;
            }

            var score = ((flags & direct) == direct ? 2 : 0) + ((flags & VkMemoryPropertyFlags.DeviceLocalBit) == 0 ? 1 : 0);
            if (score > bestScore)
            {
                (best, bestScore) = (i, score);
            }
        }

        return best;
    }
}
