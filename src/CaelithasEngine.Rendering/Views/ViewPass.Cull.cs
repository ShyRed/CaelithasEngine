using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Views;

// The cull (engine/shaders/cull.slang and compact.slang): the cull pass writes the Frame's tables into the slot's ring
// and runs every View's early phase; the Views pass runs each View's late and foliage phases between its draws
// (ViewPass.HiZ.cs). Each phase appends to the View's draw commands in the slot's work buffer and compacts what it
// appended into its own list, which the Views pass draws. Each View keeps one visibility bit per pool slot across
// Frames: the late phase writes it, the next Frame's early phase reads it.
internal sealed unsafe partial class ViewPass
{
    private const int GroupSize = 64;
    private const int SliceInstances = 256;
    private const int SliceRow = 65535;

    // The phases, in CullMode order: early, late, foliage.
    private const int Phases = 3;

    private VkShaderModule _cullModule;
    private VkDescriptorSetLayout _cullSetLayout;
    private VkPipelineLayout _cullLayout;
    private readonly VkPipeline[] _cullPipelines = new VkPipeline[Phases];
    private VkShaderModule _compactModule;
    private VkPipelineLayout _compactLayout;
    private VkPipeline _compactPipeline;
    private readonly Ring[] _rings = new Ring[Swapchain.FramesInFlight];
    private readonly Work[] _works = new Work[Swapchain.FramesInFlight];
    private readonly List<(long Frame, VkBuffer Buffer, VmaAllocation Memory)> _retiredVisibility = [];
    private Visibility _visibility;
    private long _cullFrames;

    // The Frame's tables, grown and never shrunk: per mesh row the instances it draws (a row that is not resident
    // draws its instances with the fallback's commands), its first command, and the mesh table itself; the slices and
    // the draw commands with no instances yet.
    private int[] _rowInstances = [];
    private int[] _rowCommand = [];
    private MeshRow[] _meshRows = [];
    private CullSlice[] _slices = [];
    private DrawCommand[] _commandTemplate = [];

    // What the cull laid out for the Views pass this Frame.
    private int _culledViews;
    private int _commandCount;
    private int _sliceCount;
    private int _foliage;
    private int2 _targetSize;
    private RingLayout _ringLayout;
    private WorkLayout _workLayout;

    // For tests that read the cull back: the commands this Frame culled into, a mesh row's first command (-1 when it
    // drew none), and where a View's part of the slot's work buffer starts and how long it is. The part holds the
    // commands with every phase's instance counts, each phase's compacted commands and their count, and the visible list.
    internal int CommandCount => _commandCount;

    internal int FirstCommand(int row) => _rowCommand[row];

    internal (VkBuffer Buffer, long Start, long Bytes, long Visible) CullWork(int slot, int view) =>
        (_works[slot].Buffer, view * _workLayout.Stride, _workLayout.Stride, _workLayout.Visible);

    // Where a phase's compacted commands and their count start in a View's part of the work buffer.
    internal (long Compact, long Count) CullPhase(CullMode phase) => (_workLayout.Compact((int)phase), _workLayout.Count((int)phase));

    // The ring's address of a View's constants.
    private ulong ViewAddress(int slot, int view) => _rings[slot].Address + (ulong)(view * sizeof(ViewConstants));

    private DrawPush DrawPushFor(int slot, int view)
    {
        var ring = _rings[slot].Address;
        var work = _works[slot].Address + (ulong)(view * _workLayout.Stride);
        return new DrawPush
        {
            View = ViewAddress(slot, view),
            Instances = _pool.Address,
            Groups = ring + (ulong)_ringLayout.Groups + (ulong)(view * _preparedGroups * sizeof(GroupView)),
            Visible = work + (ulong)_workLayout.Visible,
        };
    }

    // The work buffer, and the offsets of a View's compact commands for a phase and their count in it.
    private (VkBuffer Buffer, long Compact, long Count) IndirectFor(int slot, int view, CullMode phase)
    {
        var start = view * _workLayout.Stride;
        return (_works[slot].Buffer, start + _workLayout.Compact((int)phase), start + _workLayout.Count((int)phase));
    }

    // The cull pass: the tables, each View's work reset, then every View's early phase.
    [HotPath]
    private void RecordCullInto(in PassContext pass)
    {
        _culledViews = 0;
        _cullFrames++;
        RetireVisibility();
        var views = _preparedViews;
        if (views == 0)
        {
            return;
        }

        var (commandCount, sliceCount, visibleCount) = BuildTables();
        var rows = _meshes.Rows.Count;
        _commandCount = commandCount;
        _sliceCount = sliceCount;
        _ringLayout = new RingLayout(views, views * _preparedGroups, rows, sliceCount, commandCount);
        _workLayout = new WorkLayout(commandCount, visibleCount);

        // The slot's previous Frame has finished (its fence was waited on before acquire), so its buffers are free.
        ref var ring = ref _rings[pass.Slot];
        if (ring.Bytes < _ringLayout.Bytes)
        {
            DestroyRing(ring);
            ring = CreateRing(Math.Max(_ringLayout.Bytes, ring.Bytes * 2));
        }

        _targetSize = pass.Images.Size(_scene);
        WriteRing(ring, _targetSize, rows, sliceCount, commandCount);
        _culledViews = views;
        if (commandCount == 0)
        {
            return;
        }

        var workBytes = views * _workLayout.Stride;
        ref var work = ref _works[pass.Slot];
        if (work.Bytes < workBytes)
        {
            DestroyWork(work);
            work = CreateWork(Math.Max(workBytes, work.Bytes * 2));
        }

        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        EnsureVisibility(commands, views);
        RecordFreshPyramid(commands);

        // Each View starts from the commands with no instances, every base and count at 0.
        for (var v = 0; v < views; v++)
        {
            var start = v * _workLayout.Stride;
            var copy = new VkBufferCopy
            {
                SrcOffset = (Brutal.ByteSize64)_ringLayout.Commands,
                DstOffset = (Brutal.ByteSize64)start,
                Size = (Brutal.ByteSize64)(commandCount * sizeof(DrawCommand)),
            };
            table.vkCmdCopyBuffer.Invoke(commands, ring.Buffer, work.Buffer, 1, &copy);
            table.vkCmdFillBuffer.Invoke(commands, work.Buffer, (Brutal.ByteSize64)(start + _workLayout.Base), (Brutal.ByteSize64)(_workLayout.Visible - _workLayout.Base), 0);
        }

        // Also after the previous Frame's late phases, which wrote the visibility bits this one reads, on this queue.
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.CopyBit | VkPipelineStageFlags2.ClearBit | VkPipelineStageFlags2.ComputeShaderBit,
            VkAccessFlags2.TransferWriteBit | VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);

        var pyramidSet = _cullSet;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cullPipelines[(int)CullMode.Early]);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _cullLayout, 0, 1, &pyramidSet, 0, null);
        for (var v = 0; v < views; v++)
        {
            DispatchCull(commands, pass.Slot, v);
        }

        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _compactPipeline);
        for (var v = 0; v < views; v++)
        {
            DispatchCompact(commands, pass.Slot, v, CullMode.Early);
        }

        // The compacted commands and their count to the indirect draw, the visible lists to the vertex shader.
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.DrawIndirectBit | VkPipelineStageFlags2.VertexShaderBit, VkAccessFlags2.IndirectCommandReadBit | VkAccessFlags2.ShaderStorageReadBit);
    }

    // A View's late or foliage phase, inside the Views pass once its pyramid is built: the cull against it, then the
    // compaction, then barriers to the draws.
    [HotPath]
    private void RecordCullPhase(VkCommandBuffer commands, int slot, int view, CullMode phase)
    {
        ref var table = ref _device.PInvoke;
        var pyramidSet = _cullSet;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cullPipelines[(int)phase]);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _cullLayout, 0, 1, &pyramidSet, 0, null);
        DispatchCull(commands, slot, view);
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _compactPipeline);
        DispatchCompact(commands, slot, view, phase);
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.DrawIndirectBit | VkPipelineStageFlags2.VertexShaderBit, VkAccessFlags2.IndirectCommandReadBit | VkAccessFlags2.ShaderStorageReadBit);
    }

    private void DispatchCull(VkCommandBuffer commands, int slot, int view)
    {
        ref var table = ref _device.PInvoke;
        var push = CullPushFor(_rings[slot].Address, _works[slot].Address, view);
        table.vkCmdPushConstants.Invoke(commands, _cullLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(CullPush), &push);
        table.vkCmdDispatch.Invoke(commands, Math.Min(_sliceCount, SliceRow), (_sliceCount + SliceRow - 1) / SliceRow, 1);
    }

    private void DispatchCompact(VkCommandBuffer commands, int slot, int view, CullMode phase)
    {
        ref var table = ref _device.PInvoke;
        var start = _works[slot].Address + (ulong)(view * _workLayout.Stride);
        var push = new CompactPush
        {
            Commands = start,
            Base = start + (ulong)_workLayout.Base,
            Compact = start + (ulong)_workLayout.Compact((int)phase),
            DrawCount = start + (ulong)_workLayout.Count((int)phase),
            CommandCount = (uint)_commandCount,
        };
        table.vkCmdPushConstants.Invoke(commands, _compactLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(CompactPush), &push);
        table.vkCmdDispatch.Invoke(commands, (_commandCount + GroupSize - 1) / GroupSize, 1, 1);
    }

    // The visibility bits: one word per 32 pool slots per View, kept across Frames. When the pool or the Views grow,
    // a new buffer starts with every bit clear (every instance goes to the late phase once), and the old one waits out
    // the Frames in flight.
    private void EnsureVisibility(VkCommandBuffer commands, int views)
    {
        var words = (_pool.Capacity + 31) / 32;
        if (_visibility.Words == words && _visibility.Views >= views)
        {
            return;
        }

        if (!_visibility.Buffer.IsNull())
        {
            _retiredVisibility.Add((_cullFrames, _visibility.Buffer, _visibility.Memory));
        }

        var bytes = Math.Max(views, _visibility.Views) * words * sizeof(uint);
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out _), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        _visibility = new Visibility(buffer, memory, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), words, Math.Max(views, _visibility.Views));
        _device.PInvoke.vkCmdFillBuffer.Invoke(commands, buffer, default, (Brutal.ByteSize64)bytes, 0);
    }

    private void RetireVisibility()
    {
        for (var i = _retiredVisibility.Count - 1; i >= 0; i--)
        {
            if (_cullFrames - _retiredVisibility[i].Frame > Swapchain.FramesInFlight)
            {
                _gpu.Allocator.DestroyBuffer(_retiredVisibility[i].Buffer, _retiredVisibility[i].Memory);
                _retiredVisibility.RemoveAt(i);
            }
        }
    }

    // Counts each mesh row's instances, gives every row with instances one command per Detail Level and a run of the
    // visible list per command as long as its instance count, and cuts the groups into slices.
    [HotPath]
    private (int Commands, int Slices, long Visible) BuildTables()
    {
        var rows = _meshes.Rows;
        var rowCount = rows.Count;
        var meshes = _content.Meshes;
        var groups = _content.Groups;
        var slices = meshes.Count;
        _foliage = 0;
        foreach (var group in groups)
        {
            if (group.Uploaded)
            {
                slices += (group.Count + SliceInstances - 1) / SliceInstances;
                _foliage += group.Foliage;
            }
        }

        if (_rowInstances.Length < rowCount || _slices.Length < slices)
        {
            GrowTables(rowCount, slices);
        }

        Array.Clear(_rowInstances, 0, rowCount);
        foreach (var instance in meshes)
        {
            _rowInstances[instance.Written.MeshRow]++;
        }

        foreach (var group in groups)
        {
            if (group.Uploaded)
            {
                for (var k = 0; k < group.MeshRows.Length; k++)
                {
                    _rowInstances[group.MeshRows[k]] += group.MeshCounts[k];
                }
            }
        }

        // A mesh that is not resident draws as the fallback, so its instances count towards the fallback's runs.
        var fallback = _fallback.Row;
        for (var r = 0; r < rowCount; r++)
        {
            if (r != fallback && rows[r] is { IsResident: false })
            {
                _rowInstances[fallback] += _rowInstances[r];
            }
        }

        var commands = 0;
        var visible = 0L;
        for (var r = 0; r < rowCount; r++)
        {
            var mesh = rows[r];
            _rowCommand[r] = -1;
            if (mesh is null || !mesh.IsResident || _rowInstances[r] == 0)
            {
                continue;
            }

            _rowCommand[r] = commands;
            var placement = mesh.Placement;
            var firstIndex = (placement.Start + mesh.VertexCount) * (MeshBuffer.UnitBytes / sizeof(uint));
            foreach (var level in mesh.DetailLevels)
            {
                _commandTemplate[commands++] = new DrawCommand
                {
                    IndexCount = (uint)level.IndexCount,
                    FirstIndex = (uint)(firstIndex + level.FirstIndex),
                    VertexOffset = (int)placement.Start,
                    FirstInstance = (uint)visible,
                };
                visible += _rowInstances[r];
            }
        }

        for (var r = 0; r < rowCount; r++)
        {
            var mesh = rows[r];
            var drawn = mesh is null ? -1 : mesh.IsResident ? r : fallback;
            var first = drawn < 0 ? -1 : _rowCommand[drawn];
            if (first < 0)
            {
                // No instance draws with it: no Detail Level, so the cull drops any that names it.
                _meshRows[r] = default;
                continue;
            }

            var source = rows[drawn]!;
            var levels = source.DetailLevels;
            var heights = new float4(Height(levels, 0), Height(levels, 1), Height(levels, 2), Height(levels, 3));
            _meshRows[r] = new MeshRow { Sphere = source.Sphere, SwitchHeight = heights, FirstCommand = (uint)first, Levels = (uint)levels.Length };
        }

        var slice = 0;
        for (var i = 0; i < meshes.Count; i++)
        {
            _slices[slice++] = new CullSlice((uint)i, (uint)meshes[i].Slot, 1);
        }

        for (var j = 0; j < groups.Count; j++)
        {
            var group = groups[j];
            if (!group.Uploaded)
            {
                continue;
            }

            for (var k = 0; k < group.Count; k += SliceInstances)
            {
                _slices[slice++] = new CullSlice((uint)(meshes.Count + j), (uint)(group.Start + k), (uint)Math.Min(SliceInstances, group.Count - k));
            }
        }

        return (commands, slices, visible);
    }

    private void GrowTables(int rows, int slices)
    {
        if (_rowInstances.Length < rows)
        {
            var length = Math.Max(rows * 2, 16);
            _rowInstances = new int[length];
            _rowCommand = new int[length];
            _meshRows = new MeshRow[length];
            _commandTemplate = new DrawCommand[length * InstanceCull.MaxLevels];
        }

        if (_slices.Length < slices)
        {
            _slices = new CullSlice[Math.Max(slices * 2, 16)];
        }
    }

    // Each View's constants at its area's aspect, the groups' transforms, the mesh table, the slices and the commands.
    [HotPath]
    private void WriteRing(in Ring ring, int2 target, int rows, int slices, int commands)
    {
        var light = _content.Light;
        var atmosphere = _content.Atmosphere;
        var views = _content.Views;
        for (var v = 0; v < _preparedViews; v++)
        {
            var view = views[v];
            var (_, size) = view.Area.Pixels(target);

            // Prepare built this camera at aspect 1, so the area's aspect is the only new input and it is positive.
            var camera = new CameraView(view.Camera, size.X / (double)size.Y);
            var lightColor = atmosphere is null ? light.Color : atmosphere.SunColor(v);
            ((ViewConstants*)ring.Mapped)[v] = new ViewConstants
            {
                View0 = new float4(camera.ViewRow0, 0),
                View1 = new float4(camera.ViewRow1, 0),
                View2 = new float4(camera.ViewRow2, 0),
                Projection = camera.Projection,
                ToLight = new float4(_toLight[v], 0),
                Light = new float4(lightColor, light.Ambient),
                Sky = new float4(view.SkyColor, 1),
            };
            _cullViews[v] = new CullView(camera);
        }

        var layout = _ringLayout;
        _groupViews.AsSpan(0, _preparedViews * _preparedGroups).CopyTo(new Span<GroupView>(ring.Mapped + layout.Groups, _preparedViews * _preparedGroups));
        _meshRows.AsSpan(0, rows).CopyTo(new Span<MeshRow>(ring.Mapped + layout.Rows, rows));
        _slices.AsSpan(0, slices).CopyTo(new Span<CullSlice>(ring.Mapped + layout.Slices, slices));
        _commandTemplate.AsSpan(0, commands).CopyTo(new Span<DrawCommand>(ring.Mapped + layout.Commands, commands));
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)layout.Bytes), "vmaFlushAllocation");
    }

    private CullPush CullPushFor(ulong ring, ulong work, int view)
    {
        var start = work + (ulong)(view * _workLayout.Stride);
        var (_, area) = _content.Views[view].Area.Pixels(_targetSize);
        return new CullPush
        {
            Instances = _pool.Address,
            Meshes = ring + (ulong)_ringLayout.Rows,
            Groups = ring + (ulong)_ringLayout.Groups + (ulong)(view * _preparedGroups * sizeof(GroupView)),
            Slices = ring + (ulong)_ringLayout.Slices,
            Commands = start,
            Visible = start + (ulong)_workLayout.Visible,
            View = ring + (ulong)(view * sizeof(ViewConstants)),
            Visibility = _visibility.Address + (ulong)(view * _visibility.Words * sizeof(uint)),
            SliceCount = (uint)_sliceCount,
            Levels = (uint)HiZ.Levels(area),
            Area = area,
            Planes = _cullViews[view].Planes,
        };
    }

    private void CreateCull(CompiledShader shader, CompiledShader compactShader, VkPipelineCache cache)
    {
        CheckShader(shader, "cull", sizeof(CullPush), "CullPush");
        CheckShader(compactShader, "compact", sizeof(CompactPush), "CompactPush");
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;

        // The cull reads the View's pyramid; every phase binds it, though the early one never samples it.
        var binding = new VkDescriptorSetLayoutBinding
        {
            Binding = 0, DescriptorType = VkDescriptorType.SampledImage, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit,
        };
        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 1, Bindings = &binding };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _cullSetLayout = setLayout;
        _cullModule = CreateModule(shader);
        _cullLayout = CreateComputeLayout(&setLayout, 1, sizeof(CullPush));
        _compactModule = CreateModule(compactShader);
        _compactLayout = CreateComputeLayout(null, 0, sizeof(CompactPush));

        // The cull's mode is a specialisation constant, so each phase compiles to its own pipeline with no branches on it.
        for (var phase = 0; phase < Phases; phase++)
        {
            var mode = (uint)phase;
            var entry = new VkSpecializationMapEntry { ConstantID = 0, Offset = (Brutal.ByteSize32)0, Size = (Brutal.ByteSize64)sizeof(uint) };
            var specialization = new VkSpecializationInfo { MapEntryCount = 1, MapEntries = &entry, DataSize = (Brutal.ByteSize64)sizeof(uint), Data = &mode };
            _cullPipelines[phase] = CreateComputePipeline(cache, _cullModule, _cullLayout, "main\0"u8, &specialization);
        }

        _compactPipeline = CreateComputePipeline(cache, _compactModule, _compactLayout, "main\0"u8, null);
    }

    private static void CheckShader(CompiledShader shader, string name, int pushBytes, string push)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's {name} shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != pushBytes)
        {
            throw new InvalidOperationException(
                $"{name}.slang's push constants take {shader.Layout.PushConstantBytes} bytes and ViewPass.{push} {pushBytes}: make the two layouts match.");
        }
    }

    private VkPipelineLayout CreateComputeLayout(VkDescriptorSetLayout* sets, int setCount, int pushBytes)
    {
        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)pushBytes };
        var info = new VkPipelineLayoutCreateInfo { SetLayoutCount = setCount, SetLayouts = sets, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(_device.PInvoke.vkCreatePipelineLayout.Invoke(_device.Handle, &info, null, &layout), "vkCreatePipelineLayout");
        return layout;
    }

    // A module with one entry point names it "main".
    private VkPipeline CreateComputePipeline(VkPipelineCache cache, VkShaderModule module, VkPipelineLayout layout, ReadOnlySpan<byte> entryPoint, VkSpecializationInfo* specialization)
    {
        fixed (byte* name = entryPoint)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = module, Name = name, SpecializationInfo = specialization },
                Layout = layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateComputePipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            return pipeline;
        }
    }

    private void DisposeCull()
    {
        foreach (var ring in _rings)
        {
            DestroyRing(ring);
        }

        foreach (var work in _works)
        {
            DestroyWork(work);
        }

        _cullFrames = long.MaxValue;
        RetireVisibility();
        if (!_visibility.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(_visibility.Buffer, _visibility.Memory);
        }

        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyPipeline.Invoke(handle, _compactPipeline, null);
        foreach (var pipeline in _cullPipelines)
        {
            table.vkDestroyPipeline.Invoke(handle, pipeline, null);
        }

        table.vkDestroyPipelineLayout.Invoke(handle, _compactLayout, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _cullLayout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _cullSetLayout, null);
        table.vkDestroyShaderModule.Invoke(handle, _compactModule, null);
        table.vkDestroyShaderModule.Invoke(handle, _cullModule, null);
    }

    private Ring CreateRing(long bytes)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit | VkBufferUsageFlags.TransferSrcBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new Ring(buffer, memory, (byte*)allocated.PMappedData, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), bytes);
    }

    private void DestroyRing(in Ring ring)
    {
        if (!ring.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(ring.Buffer, ring.Memory);
        }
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

    private static float Height(ReadOnlySpan<MeshDetailLevel> levels, int level) => level < levels.Length ? levels[level].SwitchScreenHeight : 0;

    private static long Align16(long bytes) => (bytes + 15) & ~15L;

    // cull.slang's push constants, cbuffer Cull.
    [StructLayout(LayoutKind.Sequential, Size = 96)]
    private struct CullPush
    {
        public ulong Instances;
        public ulong Meshes;
        public ulong Groups;
        public ulong Slices;
        public ulong Commands;
        public ulong Visible;
        public ulong View;
        public ulong Visibility;
        public uint SliceCount;
        public uint Levels;
        public int2 Area;
        public float4 Planes;
    }

    // compact.slang's push constants, cbuffer Compact.
    [StructLayout(LayoutKind.Sequential, Size = 40)]
    private struct CompactPush
    {
        public ulong Commands;
        public ulong Base;
        public ulong Compact;
        public ulong DrawCount;
        public uint CommandCount;
    }

    // The slot's host-visible tables, in this order, each from a 16-byte boundary: every View's constants, every
    // View's group transforms, the mesh table, the slices and the commands with no instances.
    private readonly struct RingLayout
    {
        public RingLayout(int views, int groupViews, int rows, int slices, int commands)
        {
            Groups = Align16(views * (long)sizeof(ViewConstants));
            Rows = Groups + Align16(groupViews * (long)sizeof(GroupView));
            Slices = Rows + Align16(rows * (long)sizeof(MeshRow));
            Commands = Slices + Align16(slices * (long)sizeof(CullSlice));
            Bytes = Commands + Align16(commands * (long)sizeof(DrawCommand));
        }

        public long Groups { get; }

        public long Rows { get; }

        public long Slices { get; }

        public long Commands { get; }

        public long Bytes { get; }
    }

    // One View's part of the slot's work buffer: its commands, each phase's compacted ones, the instances each command
    // drew in earlier phases, each phase's count (16 bytes apart) and the visible list. Base to Visible is zeroed.
    private readonly struct WorkLayout
    {
        private readonly long _commandBytes;

        public WorkLayout(int commands, long visible)
        {
            _commandBytes = Align16(commands * (long)sizeof(DrawCommand));
            Base = _commandBytes * (1 + Phases);
            Visible = Base + Align16(commands * (long)sizeof(uint)) + (16 * Phases);
            Stride = Visible + Align16(visible * InstanceCull.VisibleBytes);
        }

        public long Base { get; }

        public long Visible { get; }

        public long Stride { get; }

        public long Compact(int phase) => _commandBytes * (1 + phase);

        public long Count(int phase) => Visible - (16 * (Phases - phase));
    }

    private readonly struct Ring(VkBuffer buffer, VmaAllocation memory, byte* mapped, ulong address, long bytes)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public ulong Address { get; } = address;

        public long Bytes { get; } = bytes;
    }

    private readonly struct Visibility(VkBuffer buffer, VmaAllocation memory, ulong address, long words, int views)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public ulong Address { get; } = address;

        public long Words { get; } = words;

        public int Views { get; } = views;
    }

    private readonly struct Work(VkBuffer buffer, VmaAllocation memory, ulong address, long bytes)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public ulong Address { get; } = address;

        public long Bytes { get; } = bytes;
    }
}

// cull.slang's Slice: a run of up to 256 instances of one group, one workgroup's.
[StructLayout(LayoutKind.Sequential, Size = 16)]
internal readonly struct CullSlice(uint group, uint first, uint count)
{
    public readonly uint Group = group;
    public readonly uint First = first;
    public readonly uint Count = count;
}

// instances.slang's DrawCommand: VkDrawIndexedIndirectCommand.
[StructLayout(LayoutKind.Sequential)]
internal struct DrawCommand
{
    public uint IndexCount;
    public uint InstanceCount;
    public uint FirstIndex;
    public int VertexOffset;
    public uint FirstInstance;
}

// cull.slang's specialisation constant Mode, and the phase each runs in.
internal enum CullMode : uint
{
    Early = 0,
    Late = 1,
    Foliage = 2,
}
