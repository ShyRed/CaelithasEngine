using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Terrain;

// The GPU Node cull (engine/shaders/terrain-cull.slang), in two phases as the instance cull's (docs/design/gpu-culling.md).
// The CPU keeps each View's Nodes that are resident, in the frustum and above the horizon (TerrainStreamer, in double);
// the GPU then culls those against the View's Hi-Z pyramid. Per frame slot: a host-visible ring holds the Frame's
// NodeRecords, a NodeCull beside each, and two empty draw commands per View and terrain (a batch); a device-local work
// buffer holds the commands the cull counts into and each phase's visible records, which terrain.slang reads by instance.
// One visibility bit per View, terrain and Tile Pool slot carries a Node's last late verdict to the next Frame's early
// phase. A slot's Node can change under its bit, or a bit can start clear; either costs one Frame's occlusion test,
// never a wrong pixel, as for instances. After every View the commands are copied back, so TerrainStats.Occluded reads
// how many Nodes the pyramid hid, two Frames late.
internal sealed unsafe partial class TerrainDraw
{
    public static readonly ShaderRequest CullShader = new("engine/shaders/terrain-cull.slang", "cullNodes") { Floats = ShaderFloats.Precise };

    private const int CullGroup = 64;
    private const int CommandBytes = 20;

    private readonly VkPipeline[] _cullPipelines = new VkPipeline[2];
    private readonly Work[] _works = new Work[Swapchain.FramesInFlight];
    private readonly Readback[] _readbacks = new Readback[Swapchain.FramesInFlight];
    private readonly List<(long Frame, VkBuffer Buffer, VmaAllocation Memory)> _retiredBits = [];
    private VkShaderModule _cullModule;
    private VkDescriptorSetLayout _cullSetLayout;
    private VkPipelineLayout _cullLayout;
    private Bits _bits;
    private long _cullFrames;

    // Per terrain, its first visibility word in each View's block, and the words in a block.
    private int[] _wordBase = new int[8];
    private int _words;

    private NodeCull[] _culls = new NodeCull[256];
    private DrawCommand[] _commandTemplate = new DrawCommand[16];
    private int _batchCount;

    // Whether any terrain has Nodes in a View this Frame: the View then builds a pyramid and runs the late phase.
    [HotPath]
    public bool Draws(int view)
    {
        for (var first = 0; first < _batchCount; first += _placed)
        {
            for (var t = 0; t < _terrains; t++)
            {
                if (_batches[first + (view * _terrains) + t].Count > 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Outside any rendering scope, before the first View: the commands reset from the ring, then every View's early
    // phase in one dispatch. pyramid is the instance cull's set (ViewPass), whose layout matches this cull's; the early
    // phase never samples it.
    [HotPath]
    private void RecordEarly(VkCommandBuffer commands, int slot, in Ring ring, VkDescriptorSet pyramid)
    {
        ref var table = ref _device.PInvoke;
        var layout = new WorkLayout(_batchCount, _recordCount);
        ref var work = ref _works[slot];
        if (work.Bytes < layout.Bytes)
        {
            // The slot's previous Frame has finished, so its buffers are free.
            DestroyWork(work);
            work = CreateWork(Math.Max(layout.Bytes, work.Bytes * 2));
        }

        ref var readback = ref _readbacks[slot];
        if (readback.Bytes < layout.Commands)
        {
            DestroyReadback(readback);
            readback = CreateReadback(Math.Max(layout.Commands, readback.Bytes * 2));
        }

        EnsureBits(commands);
        var copy = new VkBufferCopy
        {
            SrcOffset = (Brutal.ByteSize64)new RingLayout(_recordCount, _batchCount).Commands,
            DstOffset = default,
            Size = (Brutal.ByteSize64)(_batchCount * 2 * CommandBytes),
        };
        table.vkCmdCopyBuffer.Invoke(commands, ring.Buffer, work.Buffer, 1, &copy);

        // Also after the previous Frame's late phases, which wrote the bits this one reads, and its readback copy.
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.CopyBit | VkPipelineStageFlags2.ClearBit | VkPipelineStageFlags2.ComputeShaderBit,
            VkAccessFlags2.TransferWriteBit | VkAccessFlags2.TransferReadBit | VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cullPipelines[0]);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _cullLayout, 0, 1, &pyramid, 0, null);
        var push = CullPushFor(ring, work, default, default, 0, 0, _recordCount);
        _gpu.CheckAddresses(push);
        table.vkCmdPushConstants.Invoke(commands, _cullLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(CullPush), &push);
        table.vkCmdDispatch.Invoke(commands, (_recordCount + CullGroup - 1) / CullGroup, 1, 1);
        ToDraws(commands);
    }

    // Inside the Views pass once the View's pyramid is built, outside its rendering scopes: the late phase of each
    // terrain's batch in the View.
    [HotPath]
    public void CullLate(VkCommandBuffer commands, int slot, int view, VkDescriptorSet pyramid)
    {
        ref var table = ref _device.PInvoke;
        var ring = _rings[slot];
        var work = _works[slot];
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cullPipelines[1]);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _cullLayout, 0, 1, &pyramid, 0, null);
        for (var first = 0; first < _batchCount; first += _placed)
        {
            for (var t = 0; t < _terrains; t++)
            {
                var batch = _batches[first + (view * _terrains) + t];
                if (batch.Count == 0)
                {
                    continue;
                }

                var push = CullPushFor(ring, work, batch.Projection, batch.Area, batch.Levels, batch.First, batch.Count);
                _gpu.CheckAddresses(push);
                table.vkCmdPushConstants.Invoke(commands, _cullLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(CullPush), &push);
                table.vkCmdDispatch.Invoke(commands, (batch.Count + CullGroup - 1) / CullGroup, 1, 1);
            }
        }

        ToDraws(commands);
    }

    // After every View: the commands, with both phases' counts, into the slot's readback for TerrainStats.Occluded.
    [HotPath]
    public void Finish(VkCommandBuffer commands, int slot)
    {
        if (_recordCount == 0)
        {
            // No Node in view, so none hidden: nothing to read back, and no older count left standing.
            var terrains = _content.Terrains;
            for (var t = 0; t < terrains.Count; t++)
            {
                terrains[t].Streamer.ClearOccluded();
            }

            return;
        }

        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferReadBit);
        var readback = _readbacks[slot];
        var copy = new VkBufferCopy { Size = (Brutal.ByteSize64)(_batchCount * 2 * CommandBytes) };
        _device.PInvoke.vkCmdCopyBuffer.Invoke(commands, _works[slot].Buffer, readback.Buffer, 1, &copy);
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit,
            VkPipelineStageFlags2.HostBit, VkAccessFlags2.HostReadBit);
        ref var read = ref _readbacks[slot];
        read.Batches = _batchCount;
        read.Placed = _placed;
        read.StepFrom = _stepKind * _placed;
        if (read.Terrains.Length < _batchCount)
        {
            GrowReadback(ref read, _batchCount);
        }

        for (var b = 0; b < _batchCount; b++)
        {
            read.Terrains[b] = _batches[b].Terrain;
            read.Counts[b] = _batches[b].Count;
        }
    }

    // The slot's last Frame has finished: how many of each terrain's Nodes in view its pyramids hid.
    [HotPath]
    private void ReadOccluded(int slot)
    {
        ref var read = ref _readbacks[slot];
        LastGroundTriangles = 0;
        LastCommands = 0;
        LastWaterTriangles = 0;
        if (read.Batches == 0)
        {
            return;
        }

        GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(read.Memory, default, (Brutal.ByteSize)(read.Batches * 2 * CommandBytes)), "vmaInvalidateAllocation");
        var counts = (DrawCommand*)read.Mapped;
        for (var b = 0; b < read.Batches; b++)
        {
            read.Terrains[b]?.Streamer.ClearOccluded();
            var early = counts[2 * b].InstanceCount;
            var late = counts[(2 * b) + 1].InstanceCount;
            var triangles = (early + late) * (long)counts[2 * b].IndexCount / 3;
            if (b < read.Placed || b >= read.StepFrom)
            {
                LastGroundTriangles += triangles;
            }
            else
            {
                LastWaterTriangles += triangles;
            }

            LastCommands += (early > 0 ? 1 : 0) + (late > 0 ? 1 : 0);
        }

        for (var b = 0; b < read.Batches; b++)
        {
            if (read.Terrains[b] is { } terrain)
            {
                var drawn = (int)(counts[2 * b].InstanceCount + counts[(2 * b) + 1].InstanceCount);
                terrain.Streamer.AddOccluded(read.Counts[b] - drawn);
                read.Terrains[b] = null;
            }
        }

        read.Batches = 0;
    }

    // The Views' Node draws of the last Frame read back: the ground's triangles in both phases, by the grid that Frame drew,
    // and the indirect draws that drew any.
    internal long LastGroundTriangles { get; private set; }

    internal int LastCommands { get; private set; }

    // The triangles of the same Frame's liquid.
    internal long LastWaterTriangles { get; private set; }

    private static void GrowReadback(ref Readback read, int batches)
    {
        read.Terrains = new TerrainInstance?[batches * 2];
        read.Counts = new int[batches * 2];
    }

    private static int[] GrowWords(int terrains) => new int[terrains * 2];

    private static DrawCommand[] GrowCommands(int batches) => new DrawCommand[batches * 4];

    private static NodeCull[] GrowCulls(NodeCull[] culls, int records, int count)
    {
        var grown = new NodeCull[records];
        culls.AsSpan(0, count).CopyTo(grown);
        return grown;
    }

    // The visible records and counts to the indirect draws and the vertex shader.
    [HotPath]
    private void ToDraws(VkCommandBuffer commands) => GpuArena.Barrier(
        _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
        VkPipelineStageFlags2.DrawIndirectBit | VkPipelineStageFlags2.VertexShaderBit, VkAccessFlags2.IndirectCommandReadBit | VkAccessFlags2.ShaderStorageReadBit);

    private CullPush CullPushFor(in Ring ring, in Work work, float4 projection, int2 area, int levels, int first, int count)
    {
        var ringLayout = new RingLayout(_recordCount, _batchCount);
        var workLayout = new WorkLayout(_batchCount, _recordCount);
        return new CullPush
        {
            Projection = projection,
            Records = ring.Address,
            Culls = ring.Address + (ulong)ringLayout.Culls,
            Commands = work.Address,
            Visible = work.Address + (ulong)workLayout.Visible,
            Visibility = _bits.Address,
            Area = area,
            First = (uint)first,
            Count = (uint)count,
            Levels = (uint)levels,
            LateBase = (uint)_recordCount,
        };
    }

    // The visibility words each View's block needs: a terrain's slots, rounded up to whole words, after the last's.
    [HotPath]
    private void LayOutBits()
    {
        var terrains = _content.Terrains;
        if (_wordBase.Length < terrains.Count)
        {
            _wordBase = GrowWords(terrains.Count);
        }

        _words = 0;
        for (var t = 0; t < terrains.Count; t++)
        {
            _wordBase[t] = _words;
            // A Node's liquid has a bit of its own, after its terrain's ground's.
            _words += (terrains[t].Options.PoolSlots + 31) / 32 * (terrains[t].Pool.DepthAddress != 0 ? 2 : 1);
        }
    }

    // A buffer big enough for every View's block. A new one starts with every bit clear, and the old one waits out the
    // Frames in flight.
    private void EnsureBits(VkCommandBuffer commands)
    {
        _cullFrames++;
        for (var i = _retiredBits.Count - 1; i >= 0; i--)
        {
            if (_cullFrames - _retiredBits[i].Frame > Swapchain.FramesInFlight)
            {
                _gpu.Allocator.DestroyBuffer(_retiredBits[i].Buffer, _retiredBits[i].Memory);
                _retiredBits.RemoveAt(i);
            }
        }

        // Records exist, so there is a terrain, and every terrain has a batch of ground per View.
        var needed = (long)_words * (_placed / _terrains) * sizeof(uint);
        if (_bits.Words == _words && _bits.Bytes >= needed)
        {
            return;
        }

        if (!_bits.Buffer.IsNull())
        {
            _retiredBits.Add((_cullFrames, _bits.Buffer, _bits.Memory));
        }

        var bytes = Math.Max(needed, _bits.Words == _words ? _bits.Bytes : 0);
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out _), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        _bits = new Bits(buffer, memory, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), _words, bytes);
        _device.PInvoke.vkCmdFillBuffer.Invoke(commands, buffer, default, (Brutal.ByteSize64)bytes, 0);
    }

    private void CreateCull(CompiledShader shader, VkPipelineCache cache)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's terrain cull shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(CullPush))
        {
            throw new InvalidOperationException(
                $"terrain-cull.slang's push constants take {shader.Layout.PushConstantBytes} bytes and TerrainDraw.CullPush {sizeof(CullPush)}: make the two layouts match.");
        }

        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;

        // The pyramid's set: defined as ViewPass's cull set is, so that set binds here too.
        var binding = new VkDescriptorSetLayoutBinding
        {
            Binding = 0, DescriptorType = VkDescriptorType.SampledImage, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit,
        };
        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 1, Bindings = &binding };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _cullSetLayout = setLayout;
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
            _cullModule = module;
        }

        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(CullPush) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _cullLayout = layout;

        // The phase is a specialisation constant: each compiles to its own pipeline.
        for (var phase = 0; phase < _cullPipelines.Length; phase++)
        {
            var mode = (uint)phase;
            var entry = new VkSpecializationMapEntry { ConstantID = 0, Offset = (Brutal.ByteSize32)0, Size = (Brutal.ByteSize64)sizeof(uint) };
            var specialization = new VkSpecializationInfo { MapEntryCount = 1, MapEntries = &entry, DataSize = (Brutal.ByteSize64)sizeof(uint), Data = &mode };
            fixed (byte* name = "main\0"u8)
            {
                var info = new VkComputePipelineCreateInfo
                {
                    Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _cullModule, Name = name, SpecializationInfo = &specialization },
                    Layout = layout,
                };
                VkPipeline pipeline;
                GpuDevice.Check(table.vkCreateComputePipelines.Invoke(handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
                _cullPipelines[phase] = pipeline;
            }
        }
    }

    private void DisposeCull()
    {
        foreach (var work in _works)
        {
            DestroyWork(work);
        }

        foreach (var readback in _readbacks)
        {
            DestroyReadback(readback);
        }

        foreach (var (_, buffer, memory) in _retiredBits)
        {
            _gpu.Allocator.DestroyBuffer(buffer, memory);
        }

        _retiredBits.Clear();
        if (!_bits.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(_bits.Buffer, _bits.Memory);
        }

        ref var table = ref _device.PInvoke;
        foreach (var pipeline in _cullPipelines)
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, pipeline, null);
        }

        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _cullLayout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(_device.Handle, _cullSetLayout, null);
        table.vkDestroyShaderModule.Invoke(_device.Handle, _cullModule, null);
    }

    private Work CreateWork(long bytes)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.IndirectBufferBit | VkBufferUsageFlags.TransferDstBit
                | VkBufferUsageFlags.TransferSrcBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out _), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new Work(buffer, memory, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), bytes);
    }

    private void DestroyWork(in Work work)
    {
        if (!work.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(work.Buffer, work.Memory);
        }
    }

    private Readback CreateReadback(long bytes)
    {
        var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferDstBit, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        return new Readback { Buffer = buffer, Memory = memory, Mapped = (byte*)allocated.PMappedData, Bytes = bytes, Terrains = [], Counts = [] };
    }

    private void DestroyReadback(in Readback readback)
    {
        if (!readback.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(readback.Buffer, readback.Memory);
        }
    }

    // terrain-cull.slang's NodeCull.
    [StructLayout(LayoutKind.Sequential)]
    private struct NodeCull
    {
        public float4 Sphere;
        public uint Command;
        public uint Bit;
        public uint Run;
        public uint Pad;
    }

    // VkDrawIndexedIndirectCommand.
    [StructLayout(LayoutKind.Sequential)]
    private struct DrawCommand
    {
        public uint IndexCount;
        public uint InstanceCount;
        public uint FirstIndex;
        public int VertexOffset;
        public uint FirstInstance;
    }

    // terrain-cull.slang's push constants, cbuffer NodeCulls.
    [StructLayout(LayoutKind.Sequential)]
    private struct CullPush : IAddressRecord
    {
        public float4 Projection;
        public ulong Records;
        public ulong Culls;
        public ulong Commands;
        public ulong Visible;
        public ulong Visibility;
        public int2 Area;
        public uint First;
        public uint Count;
        public uint Levels;
        public uint LateBase;

        public readonly string? NullAddress =>
            Records == 0 ? nameof(Records) :
            Culls == 0 ? nameof(Culls) :
            Commands == 0 ? nameof(Commands) :
            Visible == 0 ? nameof(Visible) :
            Visibility == 0 ? nameof(Visibility) : null;
    }

    // The ring: every NodeRecord, every NodeCull, two empty commands per batch, then the shadow cascades' records,
    // each from a 16-byte boundary.
    private readonly struct RingLayout(int records, int batches)
    {
        public long Culls { get; } = Align16((long)records * sizeof(NodeRecord));

        public long Commands { get; } = Align16(Align16((long)records * sizeof(NodeRecord)) + ((long)records * sizeof(NodeCull)));

        public long Bytes => Commands + ((long)batches * 2 * CommandBytes);

        public long Shadows => Align16(Bytes);
    }

    // The work buffer: two commands per batch, then the early phase's visible records and the late phase's.
    private readonly struct WorkLayout(int batches, int records)
    {
        public long Commands { get; } = (long)batches * 2 * CommandBytes;

        public long Visible { get; } = Align16((long)batches * 2 * CommandBytes);

        public long Bytes => Visible + ((long)records * 2 * sizeof(NodeRecord));
    }

    private static long Align16(long bytes) => (bytes + 15) & ~15L;

    private readonly struct Work(VkBuffer buffer, VmaAllocation memory, ulong address, long bytes)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public ulong Address { get; } = address;

        public long Bytes { get; } = bytes;
    }

    // A slot's copy of its commands, and the batches they belong to.
    private struct Readback
    {
        public VkBuffer Buffer;
        public VmaAllocation Memory;
        public byte* Mapped;
        public long Bytes;
        public int Batches;
        public int Placed;
        public int StepFrom;
        public TerrainInstance?[] Terrains;
        public int[] Counts;
    }

    private readonly struct Bits(VkBuffer buffer, VmaAllocation memory, ulong address, int words, long bytes)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public ulong Address { get; } = address;

        public int Words { get; } = words;

        public long Bytes { get; } = bytes;
    }
}
