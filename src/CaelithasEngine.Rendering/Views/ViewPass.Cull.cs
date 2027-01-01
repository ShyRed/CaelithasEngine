using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Terrain;

namespace CaelithasEngine.Rendering.Views;

// The cull (engine/shaders/cull.slang and compact.slang): the cull pass writes the Frame's tables into the slot's ring
// and runs every View's early phase; the Views pass runs each View's late and foliage phases between its draws
// (ViewPass.HiZ.cs). Each phase appends to the View's draw commands in the slot's work buffer and compacts what it
// appended into its own list, in a run per pipeline bucket with each command's material row beside it, which the
// Views pass draws. Each View keeps one visibility bit per pool slot across
// Frames: the late phase writes it, the next Frame's early phase reads it.
internal sealed unsafe partial class ViewPass
{
    private const int GroupSize = 64;
    private const int SliceInstances = 256;
    private const int SliceRow = 65535;

    // The phases, in CullMode order: early, late, foliage. The scatter mode runs in the foliage phase, the shadow mode in
    // the early one, each cascade into its own cull view.
    private const int Phases = 3;

    // Pipeline buckets: vertex kind, fragment shader and sidedness, bucket = kind * 6 + shading * 2 + doubleSided. Each
    // pair of buckets that differ only in sidedness shares a pipeline, which sets its cull mode per bucket. A command's
    // bucket is Solid or Masked by its material; its fading instances draw in FadedBucket. ImpostorBucket follows them.
    internal const int Buckets = MeshBuckets + 1;

    private PipelineShader _cullModule = null!;
    private VkDescriptorSetLayout _cullSetLayout;

    // The cull's pyramid set, which the grass's tile pass binds too.
    internal VkDescriptorSetLayout CullSetLayout => _cullSetLayout;
    private VkPipelineLayout _cullLayout;
    private readonly VkPipeline[] _cullPipelines = new VkPipeline[(int)CullMode.Cached + 1];
    private PipelineShader _compactModule = null!;
    private VkPipelineLayout _compactLayout;
    private VkPipeline _compactPipeline;
    private readonly Ring[] _rings = new Ring[Swapchain.FramesInFlight];
    private readonly Work[] _works = new Work[Swapchain.FramesInFlight];
    private readonly StatsBuffer[] _stats = new StatsBuffer[Swapchain.FramesInFlight];
    private readonly List<(long Frame, VkBuffer Buffer, VmaAllocation Memory)> _retiredVisibility = [];
    private Visibility _visibility;
    private long _cullFrames;

    // The Frame's tables, grown and never shrunk: per mesh row the instances it draws (a row that is not resident
    // draws its instances with the fallback's commands), its first command, and the mesh table itself; the slices and
    // the draw commands with no instances yet.
    private int[] _rowInstances = [];
    private int[] _rowCommand = [];

    // Each row's Caster Level command from its first, plus 1; 0 for none (MeshRow.Caster).
    private uint[] _rowCaster = [];
    private MeshRow[] _meshRows = [];
    private CullSlice[] _slices = [];
    private DrawCommand[] _commandTemplate = [];
    private CommandInfo[] _commandInfo = [];

    // Per bucket the compacted commands it may hold (each command may emit one run from each end of its visible run) and
    // its run's first entry in each phase's compact list.
    private readonly uint[] _bucketCommands = new uint[Buckets];
    private readonly uint[] _bucketStarts = new uint[Buckets];

    // What the cull laid out for the Views pass this Frame.
    private int _culledViews;
    private int _commandCount;
    private int _sliceCount;
    private int _scatterSlice;
    private int _foliage;
    private int2 _targetSize;
    private RingLayout _ringLayout;
    private WorkLayout _workLayout;

    // The Foliage instances each View's cull places for all their vertices (placement.slang's PlacedInstance), after every
    // View's and cascade's part of the work buffer: per View a header that counts down how many are left, then the rows.
    // A View that shows more than MaxPlacements as meshes places the rest vertex by vertex.
    internal const int MaxPlacements = 32_768;
    private const int PlacementBytes = 176;
    private const int PlacementsHeader = 16;
    private long _placementsStart;
    private int _placements;

    // Fewer for tests: with 0 every vertex places itself, and the visible list names pool slots alone.
    internal int PlacementLimit { get; set; } = MaxPlacements;

    private long PlacementsStride => PlacementsHeader + ((long)_placements * PlacementBytes);

    // For tests that read the cull back: the commands this Frame culled into, a mesh row's first command (-1 when it
    // drew none), each command's material row and bucket, each bucket's run, and where a View's part of the slot's work
    // buffer starts and how long it is. The part holds the commands with every phase's instance counts, each phase's
    // compacted commands, their material rows and their count per bucket, and the visible list.
    internal int CommandCount => _commandCount;

    internal int FirstCommand(int row) => _rowCommand[row];

    internal CommandInfo Info(int command) => _commandInfo[command];

    internal (int Start, int Commands) Bucket(int bucket) => ((int)_bucketStarts[bucket], (int)_bucketCommands[bucket]);

    internal (VkBuffer Buffer, long Start, long Bytes, long Visible, long Faded) CullWork(int slot, int view) =>
        (_works[slot].Buffer, view * _workLayout.Stride, _workLayout.Stride, _workLayout.Visible, _workLayout.Faded);

    // Where a phase's compacted commands, their per-bucket counts and their material rows start in a View's part of the
    // work buffer.
    internal (long Compact, long Count, long DrawMaterials) CullPhase(CullMode phase) =>
        (_workLayout.Compact((int)phase), _workLayout.Count((int)phase), _workLayout.DrawMaterials((int)phase));

    // The ring's address of a View's constants.
    private ulong ViewAddress(int slot, int view) => _rings[slot].Address + (ulong)(view * sizeof(ViewConstants));

    // The same, for the passes after the Views that read them too (MistPass).
    internal ulong AddressOf(int slot, int view) => ViewAddress(slot, view);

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
            Materials = _materials.Address,
            Dfg = _materials.Address,
            Meshes = ring + (ulong)_ringLayout.Rows,

            // Each bucket's own once it draws.
            DrawMaterials = _gpu.Zeros,
        };
    }

    // The sky's fill reads nothing but its View.
    private DrawPush SkyPushFor(ulong view) => new()
    {
        View = view,
        Instances = _gpu.Zeros,
        Groups = _gpu.Zeros,
        Visible = _gpu.Zeros,
        Materials = _gpu.Zeros,
        Dfg = _gpu.Zeros,
        DrawMaterials = _gpu.Zeros,
        Meshes = _gpu.Zeros,
    };

    // The work buffer, the offsets of a View's compact commands for a phase and their per-bucket counts in it, and the
    // address of their material rows.
    private (VkBuffer Buffer, long Compact, long Count, ulong DrawMaterials) IndirectFor(int slot, int view, CullMode phase)
    {
        var start = view * _workLayout.Stride;
        return (_works[slot].Buffer, start + _workLayout.Compact((int)phase), start + _workLayout.Count((int)phase),
            _works[slot].Address + (ulong)(start + _workLayout.DrawMaterials((int)phase)));
    }

    // The cull pass: the tables, each View's and cascade's work reset, every View's early phase and every cascade's
    // cull, then the terrain's uploads and early cull.
    [HotPath]
    private void RecordCullInto(in PassContext pass)
    {
        _culledViews = 0;
        _culledCascades = 0;
        _culledFaces = 0;
        RecordCullViews(pass);

        // Outside any rendering scope: the Tile Pools' copies and their barriers, and every View's early terrain cull,
        // which binds the pyramid's set; before the shadows pass, which draws the Nodes.
        RecordFreshPyramid(pass.Commands);
        _content.Terrain?.Upload(pass.Commands, pass.Slot, _cullSet);
    }

    [HotPath]
    private void RecordCullViews(in PassContext pass)
    {
        // A bake's next rows first, outside any View's work.
        _baker!.Record(pass.Commands, pass.Slot);

        // The GPU Scatter's new Nodes, into the pool before any cull reads it.
        _content.Scatter?.Record(pass.Commands, pass.Slot);
        _cullFrames++;
        RetireVisibility();
        ReadDrawStats(pass.Slot);
        var views = _preparedViews;
        if (views == 0)
        {
            return;
        }

        _targetSize = pass.Images.Size(_scene);
        RecordAmbientParts(pass.Commands, pass.Slot, _targetSize);
        var (commandCount, sliceCount, visibleCount) = BuildTables();
        var rows = _meshes.Rows.Count;
        var cullViews = views + PreparedCasters;
        _commandCount = commandCount;
        _sliceCount = sliceCount;

        // The cascades' slices follow the table: as many again each, at most.
        if (_slices.Length < sliceCount + (PreparedCasters * _scatterSlice))
        {
            Array.Resize(ref _slices, (sliceCount + (PreparedCasters * _scatterSlice)) * 2);
        }

        var tableSlices = PrepareCascadeSlices(sliceCount);
        _ringLayout = new RingLayout(cullViews, views, _preparedGroups, _content.Terrain?.TerrainCount ?? 0, rows, tableSlices, commandCount, PreparedCasters);
        _workLayout = new WorkLayout(commandCount, visibleCount);

        // The slot's previous Frame has finished (its fence was waited on before acquire), so its buffers are free.
        ref var ring = ref _rings[pass.Slot];
        if (ring.Bytes < _ringLayout.Bytes)
        {
            DestroyRing(ring);
            ring = CreateRing(Math.Max(_ringLayout.Bytes, ring.Bytes * 2));
        }

        // Every View's and cascade's part, then the Views' placements. Before the ring, whose View constants name them, also where nothing is drawn from it.
        _placementsStart = cullViews * _workLayout.Stride;
        _placements = Math.Min(_foliage, PlacementLimit);
        var workBytes = _placementsStart + (views * PlacementsStride);
        ref var work = ref _works[pass.Slot];
        if (work.Bytes < workBytes)
        {
            DestroyWork(work);
            work = CreateWork(Math.Max(workBytes, work.Bytes * 2));
        }

        WriteRing(ring, pass.Slot, _targetSize, rows, tableSlices, commandCount);
        _lights.Record(pass.Commands, pass.Slot, views);
        _culledViews = views;
        _culledCascades = _preparedCascades;
        _culledFaces = _preparedFaces;
        if (commandCount == 0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        EnsureVisibility(commands, views);
        RecordFreshPyramid(commands);
        ref var stats = ref _stats[pass.Slot];
        if (stats.Bytes < cullViews * StatsBytes)
        {
            DestroyStats(stats);
            stats = CreateStats(Math.Max(cullViews * StatsBytes, stats.Bytes * 2));
        }

        table.vkCmdFillBuffer.Invoke(commands, stats.Buffer, default, (Brutal.ByteSize64)(cullViews * StatsBytes), 0);
        stats.Views = views;
        stats.Cascades = cullViews - views;

        // Each View and cascade starts from the commands with no instances, every base and count at 0.
        for (var v = 0; v < cullViews; v++)
        {
            var start = v * _workLayout.Stride;
            var copy = new VkBufferCopy
            {
                SrcOffset = (Brutal.ByteSize64)_ringLayout.Commands,
                DstOffset = (Brutal.ByteSize64)start,
                Size = (Brutal.ByteSize64)((commandCount + 1) * sizeof(DrawCommand)),
            };
            table.vkCmdCopyBuffer.Invoke(commands, ring.Buffer, work.Buffer, 1, &copy);
            table.vkCmdFillBuffer.Invoke(commands, work.Buffer, (Brutal.ByteSize64)(start + _workLayout.Base), (Brutal.ByteSize64)(_workLayout.Visible - _workLayout.Base), 0);
        }

        for (var v = 0; v < views; v++)
        {
            table.vkCmdFillBuffer.Invoke(commands, work.Buffer, (Brutal.ByteSize64)(_placementsStart + (v * PlacementsStride)), (Brutal.ByteSize64)PlacementsHeader, _placements);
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

        DispatchCascades(commands, pass.Slot);
        DispatchLocalFaces(commands, pass.Slot);
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _compactPipeline);
        for (var v = 0; v < cullViews; v++)
        {
            DispatchCompact(commands, pass.Slot, v, CullMode.Early);
        }

        // The compacted commands and their count to the indirect draw, the visible lists to the vertex shader, the
        // draw counts to the host once the Frame is done.
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.DrawIndirectBit | VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.HostBit,
            VkAccessFlags2.IndirectCommandReadBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.HostReadBit);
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
        if (phase == CullMode.Foliage && _scatterSlice < _sliceCount)
        {
            // The GPU Scatter's instances draw with the foliage: against every solid draw's pyramid, never feeding it.
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cullPipelines[(int)CullMode.Scatter]);
            DispatchCull(commands, slot, view, scatter: true);
        }

        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _compactPipeline);
        DispatchCompact(commands, slot, view, phase);
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.DrawIndirectBit | VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.HostBit,
            VkAccessFlags2.IndirectCommandReadBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.HostReadBit);
    }

    // The slices of every group but the GPU Scatter's, or with scatter only theirs, which follow the rest.
    private void DispatchCull(VkCommandBuffer commands, int slot, int view, bool scatter = false)
    {
        var first = scatter ? _scatterSlice : 0;
        var end = scatter ? _sliceCount : _scatterSlice;
        if (end == first)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var push = CullPushFor(_rings[slot].Address, _works[slot].Address, view, first, end);
        _gpu.CheckAddresses(push);
        table.vkCmdPushConstants.Invoke(commands, _cullLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(CullPush), &push);
        var slices = end - first;
        table.vkCmdDispatch.Invoke(commands, Math.Min(slices, SliceRow), (slices + SliceRow - 1) / SliceRow, 1);
    }

    // Whether a View has a foliage phase: foliage to cull, or the GPU Scatter's instances.
    private bool HasFoliagePhase => _foliage > 0 || _scatterSlice < _sliceCount;

    private void DispatchCompact(VkCommandBuffer commands, int slot, int view, CullMode phase)
    {
        ref var table = ref _device.PInvoke;
        var start = _works[slot].Address + (ulong)(view * _workLayout.Stride);
        var push = new CompactPush
        {
            Commands = start,
            Base = start + (ulong)_workLayout.Base,
            Faded = start + (ulong)_workLayout.Faded,
            Compact = start + (ulong)_workLayout.Compact((int)phase),
            DrawCount = start + (ulong)_workLayout.Count((int)phase),
            Infos = _rings[slot].Address + (ulong)_ringLayout.Infos,
            BucketStarts = _rings[slot].Address + (ulong)_ringLayout.BucketStarts,
            DrawMaterials = start + (ulong)_workLayout.DrawMaterials((int)phase),
            Stats = _stats[slot].Address + (ulong)(view * StatsBytes),
            CommandCount = (uint)_commandCount,
            Outlines = view < _preparedViews && _content.Views[view].ShadingPreset.Outlines ? 1u : 0u,
        };
        _gpu.CheckAddresses(push);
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

    // Counts each mesh row's instances, gives every row with instances one command per Detail Level and Submesh, each
    // with its material's row and pipeline bucket and a run of the visible list as long as the row's instance count,
    // sizes each bucket's run of the compact lists, and cuts the groups into slices.
    [HotPath]
    private (int Commands, int Slices, long Visible) BuildTables()
    {
        var rows = _meshes.Rows;
        var rowCount = rows.Count;
        var meshes = _content.Meshes;
        var groups = _content.Groups;
        var slices = meshes.Count;
        var scatterSlices = 0;
        _foliage = 0;
        for (var i = 0; i < meshes.Count; i++)
        {
            _foliage += meshes[i].Written.IsFoliage ? 1 : 0;
        }

        foreach (var group in groups)
        {
            if (group.Uploaded)
            {
                var groupSlices = (group.Count + SliceInstances - 1) / SliceInstances;
                slices += groupSlices;
                scatterSlices += group.Scatter ? groupSlices : 0;
                _foliage += group.Foliage;
            }
        }

        _scatterSlice = slices - scatterSlices;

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

        // A variant slot's instances draw in its target's runs, and in the replaced mesh's while the target fades in
        // (ResolveProxies, which made both resident or null). A mesh that is not resident draws as the fallback, so
        // its instances count towards the fallback's runs.
        var fallback = _fallback.Row;
        for (var r = 0; r < rowCount; r++)
        {
            if (rows[r] is { IsProxy: true } proxy)
            {
                if (_rowInstances[r] > 0 && proxy.Target is { } target)
                {
                    _rowInstances[target.Row] += _rowInstances[r];
                    if (proxy.Arrival != 0 && proxy.Previous is { IsResident: true, IsDisposed: false } previous)
                    {
                        _rowInstances[previous.Row] += _rowInstances[r];
                    }
                }
            }
            else if (r != fallback && rows[r] is { IsResident: false })
            {
                _rowInstances[fallback] += _rowInstances[r];
            }
        }

        var commands = 0;
        var visible = 0L;
        Array.Clear(_bucketCommands);
        var fallbackMaterial = _materials.RowOf(Material.Default);
        var wind = _content.Wind;
        var strength = wind.Strength;
        var gusts = wind.GustShare;
        for (var r = 0; r < rowCount; r++)
        {
            var mesh = rows[r];
            _rowCommand[r] = -1;
            if (mesh is null || !mesh.IsResident || _rowInstances[r] == 0)
            {
                continue;
            }

            var submeshes = mesh.SubmeshCount;
            var impostorWord = ImpostorWord(mesh);
            var needed = commands + (mesh.DetailLevels.Length * submeshes) + 3;
            if (_commandTemplate.Length < needed)
            {
                Array.Resize(ref _commandTemplate, needed * 2);
                Array.Resize(ref _commandInfo, needed * 2);
            }

            _rowCommand[r] = commands;
            var (vertexOffset, firstIndex) = (mesh.VertexOffset, mesh.IndexStart);
            var kind = (int)mesh.VertexKind * 6;
            var materials = mesh.MaterialSlots;
            for (var level = 0; level < mesh.DetailLevels.Length; level++)
            {
                // A level that never shows holds the next one that does, which the level before it then fades into.
                // A bent shape holds no finer level than any View needs.
                var shown = Math.Max(InstanceCull.ShownLevel(mesh.DetailLevels, level, _content.FarSwitchScale), mesh.Shape?.Held ?? 0);
                for (var submesh = 0; submesh < submeshes; submesh++)
                {
                    var (first, count) = mesh.Draw(shown, submesh);
                    var material = materials[submesh];

                    // Prepare gave every material of a mesh with instances its row; one that arrived since draws as
                    // the default until the next Frame.
                    var row = _materials.RowOf(material) is var known and >= 0 ? known : fallbackMaterial;
                    var shading = material.AlphaMode == AlphaMode.Mask ? MeshShading.Masked : MeshShading.Solid;
                    var bucket = kind + ((int)shading * 2) + (material.DoubleSided ? 1 : 0);
                    _bucketCommands[bucket]++;
                    _bucketCommands[FadedBucket(bucket)]++;
                    _commandInfo[commands] = new CommandInfo((uint)row, (uint)bucket);
                    _commandTemplate[commands++] = new DrawCommand
                    {
                        IndexCount = (uint)count,
                        FirstIndex = (uint)(firstIndex + first),
                        VertexOffset = vertexOffset,
                        FirstInstance = (uint)visible,
                    };
                    visible += _rowInstances[r];
                }
            }

            // The Impostor: past the levels, the card with the atlases' material.
            if (impostorWord != 0)
            {
                var card = _card.Placement;
                _bucketCommands[ImpostorBucket] += 2;
                _commandInfo[commands] = new CommandInfo((uint)_materials.RowOf(mesh.Impostor!.Material!), ImpostorBucket);
                _commandTemplate[commands++] = new DrawCommand
                {
                    IndexCount = (uint)_card.IndexCount,
                    FirstIndex = (uint)((card.Start + _card.VertexCount) * (MeshBuffer.UnitBytes / sizeof(uint))),
                    VertexOffset = (int)card.Start,
                    FirstInstance = (uint)visible,
                };
                visible += _rowInstances[r];
            }

            // The Caster Level: past the Impostor, one command for all of it, solid, drawn only by the cached cascades
            // (cull.slang's castCached), which draw depth alone and both sides of every face.
            _rowCaster[r] = 0;
            if (mesh.HasCaster)
            {
                var (first, count) = mesh.CasterDraw;
                var bucket = kind + ((int)MeshShading.Solid * 2);
                _bucketCommands[bucket]++;
                _bucketCommands[FadedBucket(bucket)]++;
                _rowCaster[r] = (uint)(commands - _rowCommand[r] + 1);
                var row = _materials.RowOf(materials[0]) is var known and >= 0 ? known : fallbackMaterial;
                _commandInfo[commands] = new CommandInfo((uint)row, (uint)bucket);
                _commandTemplate[commands++] = new DrawCommand
                {
                    IndexCount = (uint)count,
                    FirstIndex = (uint)(firstIndex + first),
                    VertexOffset = vertexOffset,
                    FirstInstance = (uint)visible,
                };
                visible += _rowInstances[r];
            }
        }

        if (commands > 0)
        {
            // The end marker: the cull fills a run's fading instances down from the next command's first instance.
            _commandTemplate[commands] = new DrawCommand { FirstInstance = (uint)visible };
        }

        var start = 0u;
        for (var b = 0; b < Buckets; b++)
        {
            _bucketStarts[b] = start;
            start += _bucketCommands[b];
        }

        for (var r = 0; r < rowCount; r++)
        {
            var mesh = rows[r];
            var drawn = mesh is null ? -1 : mesh.IsProxy ? mesh.Target?.Row ?? -1 : mesh.IsResident ? r : fallback;
            var first = drawn < 0 ? -1 : _rowCommand[drawn];
            if (first < 0)
            {
                // No instance draws with it: no Detail Level, so the cull drops any that names it.
                _meshRows[r] = default;
                continue;
            }

            var source = rows[drawn]!;
            var levels = source.DetailLevels;
            // A mesh whose Impostor is not ready draws its last level at every size meanwhile.
            var impostor = ImpostorWord(source);
            var last = impostor == 0 && source.Impostor is not null ? levels.Length - 1 : InstanceCull.MaxLevels;
            var heights = new float4(Height(levels, 0, last), Height(levels, 1, last), Height(levels, 2, last), Height(levels, 3, last));

            // A bent shape's level goes by its mesh at rest, and its sphere follows the pose.
            var shape = source.Shape;
            heights = shape is null ? heights : heights * (source.Sphere.W / shape.Source.Sphere.W);
            heights *= mesh!.SwitchScale;

            // A slot fading in to its target names the mesh it replaced, by row, if that still has runs.
            var arrival = mesh.IsProxy ? mesh.Arrival : (byte)0;
            var previous = arrival != 0 && mesh.Previous is { IsResident: true, IsDisposed: false, Row: >= 0 } replaced && _rowCommand[replaced.Row] >= 0
                ? (uint)replaced.Row + 1
                : 0;
            _meshRows[r] = new MeshRow
            {
                Sphere = source.Sphere, SwitchHeight = heights, FirstCommand = (uint)first, Levels = (uint)levels.Length, Submeshes = (uint)source.SubmeshCount,
                Impostor = impostor, ImpostorSphere = impostor == 0 ? default : source.Impostor!.Sphere, Wind = WindRow(source, strength, gusts),
                Arrival = arrival, ArrivalPrevious = previous, Caster = _rowCaster[drawn], Radii = shape is null ? (uint)source.RadiiStart : (uint)shape.Back,
            };
        }

        var slice = 0;
        for (var i = 0; i < meshes.Count; i++)
        {
            _slices[slice++] = new CullSlice((uint)i, (uint)meshes[i].Slot, 1);
        }

        // The GPU Scatter's groups last, so the scatter mode takes one range of slices and the others the rest.
        for (var pass = 0; pass < 2; pass++)
        {
            for (var j = 0; j < groups.Count; j++)
            {
                var group = groups[j];
                if (!group.Uploaded || group.Scatter != (pass == 1))
                {
                    continue;
                }

                for (var k = 0; k < group.Count; k += SliceInstances)
                {
                    _slices[slice++] = new CullSlice((uint)(meshes.Count + j), (uint)(group.Start + k), (uint)Math.Min(SliceInstances, group.Count - k));
                }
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
            _rowCaster = new uint[length];
            _meshRows = new MeshRow[length];
            _commandTemplate = new DrawCommand[Math.Max(length * (InstanceCull.MaxLevels + 2), _commandTemplate.Length)];
            _commandInfo = new CommandInfo[_commandTemplate.Length];
        }

        if (_slices.Length < slices)
        {
            _slices = new CullSlice[Math.Max(slices * 2, 16)];
        }
    }

    // A Foliage mesh's wind in its row: its response, its top, and the most this Frame's wind moves a vertex, which the
    // cull grows its sphere by; nothing for a Static mesh.
    [HotPath]
    private static float4 WindRow(Mesh mesh, float strength, float gusts)
    {
        if (mesh.VertexKind != VertexKind.Foliage)
        {
            return default;
        }

        var response = FoliageWind.Response(mesh.WindStiffness);
        var height = mesh.WindHeight;
        return new float4(response, height, FoliageWind.Margin(strength, gusts, response, height), 0);
    }

    // Each View's constants at its area's aspect, the groups' transforms, the mesh table, the slices and the commands.
    [HotPath]
    private void WriteRing(in Ring ring, int slot, int2 target, int rows, int slices, int commands)
    {
        var layout = _ringLayout;
        var light = _content.Light;
        var atmosphere = _content.Atmosphere;
        var views = _content.Views;
        var firstView = default(ViewConstants);
        for (var v = 0; v < _preparedViews; v++)
        {
            var view = views[v];
            var (offset, size) = view.Area.Pixels(target);

            // Prepare built this camera at aspect 1, so the area's aspect is the only new input and it is positive.
            var camera = new CameraView(view.Camera, size.X / (double)size.Y);
            WriteOcclusionArea(v, camera, offset, size);
            ref readonly var lighting = ref _lighting[v];
            ulong ambient;
            if (atmosphere is not null)
            {
                ambient = atmosphere.AmbientAddress(slot, v);
            }
            else
            {
                // A flat ambient: band 0 alone, the same light from every way.
                ambient = ring.Address + (ulong)(layout.Ambient + (v * sizeof(AmbientLight)));
                var flat = new AmbientLight();
                flat.Sh[0] = new float4(light.Color * light.Ambient, 0);
                flat.Ground = new float4(light.Color * light.Ambient, 0);
                ((AmbientLight*)(ring.Mapped + layout.Ambient))[v] = flat;
            }

            var constants = new ViewConstants
            {
                View0 = new float4(camera.ViewRow0, 0),
                View1 = new float4(camera.ViewRow1, 0),
                View2 = new float4(camera.ViewRow2, 0),
                Projection = camera.Projection with { W = 2f / size.Y },
                ToLight = lighting.ToLight,
                Light = lighting.Light,
                Sky = new float4(view.SkyColor, (float)_content.Exposure.Scale),
                Scatter = ScatterDistances.Of(_content.ScatterQuality) with { W = _content.DetailScale },
                Depth = new float4(camera.Projection.Z, 0, -1, 0),
                Shadow = _receivers[v],
                Materials = _materials.Address,
                Ambient = ambient,
                Wind = _wind[v],
                // The calm follows the Detail Level bias as the switches do, and as the cascades' casters get it (PrepareWind).
                // The texture gradients follow the Render Scale; a cascade's stay at 1.
                WindTime = _windTime with { Y = camera.Projection.Y * _content.DetailScale, W = _content.TemporalAa ? _content.GradientScale : 1 },
                ToLight2 = lighting.ToLight2,
                Light2 = lighting.Light2,
                Local0 = lighting.Local0,
                Local1 = lighting.Local1,
                Local2 = lighting.Local2,
                OcclusionArea = lighting.OcclusionArea,
                Canopy0 = lighting.Canopy0,
                Canopy1 = lighting.Canopy1,
                Canopy2 = lighting.Canopy2,
                CanopyInfo = lighting.CanopyInfo,
                GroundCover0 = lighting.GroundCover0,
                GroundCover1 = lighting.GroundCover1,
                GroundCover2 = lighting.GroundCover2,
                GroundCover3 = lighting.GroundCover3,
                GroundCoverInfo = lighting.GroundCoverInfo,
                GroundCoverFade = lighting.GroundCoverFade,
                GroundCoverShift = lighting.GroundCoverShift,
                ContactArea = WriteContactArea(v, camera, offset, size),
                Clouds = atmosphere?.CloudShadow(v) ?? default,
            };
            WritePrevious(
                v, ref constants, ring.Address + (ulong)(layout.PreviousGroups + (v * _preparedGroups * (long)sizeof(GroupView))),
                ring.Address + (ulong)(layout.TerrainMotion + (v * layout.TerrainsPerView * (long)sizeof(TerrainMotion))));
            constants.TerrainLooks = ring.Address + (ulong)(layout.TerrainLooks + (v * layout.TerrainsPerView * (long)sizeof(TerrainLook)));
            constants.Clouds.TerrainWater = ring.Address + (ulong)(layout.TerrainWaters + (v * layout.TerrainsPerView * (long)sizeof(TerrainWater)));

            // Where no clouds cast shadows; their Fade says so.
            if (constants.Clouds.SunThrough == 0)
            {
                constants.Clouds.SunThrough = _gpu.Zeros;
            }

            constants.MeshData = _meshes.Address;
            constants.PlacementsLeft = _works[slot].Address + (ulong)(_placementsStart + (v * PlacementsStride));
            constants.Placements = constants.PlacementsLeft + PlacementsHeader;
            WriteTemporal(v, ref constants, camera, view.Area, offset, size);
            constants.LocalLights = _lights.Write(slot, v, camera, _content, _localFrame, _localShadows.Settings.Taps, _localMaps.Size);
            constants.LocalLook = new float4(_content.HoldColorStart, 0, 0, 0);
            _gpu.CheckAddresses(constants);
            ((ViewConstants*)ring.Mapped)[v] = constants;
            if (v == 0)
            {
                firstView = constants;
            }

            _cullViews[v] = new CullView(camera, _content.DetailScale);
        }

        _content.GustMaps?.Write(slot, Follows);
        for (var k = 0; k < PreparedCasters; k++)
        {
            var constants = k < _preparedCascades ? CascadeConstants(_cascadeOf[k]) : FaceConstants(k - _preparedCascades);
            WriteNoPrevious(ref constants, ring.Address + (ulong)(layout.Groups + ((_preparedViews + k) * _preparedGroups * (long)sizeof(GroupView))));
            WriteUnusedAddresses(ref constants, firstView);
            _gpu.CheckAddresses(constants);
            ((ViewConstants*)ring.Mapped)[_preparedViews + k] = constants;
        }

        var groupViews = (_preparedViews + PreparedCasters) * _preparedGroups;
        _groupViews.AsSpan(0, groupViews).CopyTo(new Span<GroupView>(ring.Mapped + layout.Groups, groupViews));
        var previousGroups = _preparedViews * _preparedGroups;
        _previousGroupViews.AsSpan(0, previousGroups).CopyTo(new Span<GroupView>(ring.Mapped + layout.PreviousGroups, previousGroups));
        if (layout.TerrainsPerView > 0)
        {
            var motion = _content.Terrain!.Motion;
            motion.CopyTo(new Span<TerrainMotion>(ring.Mapped + layout.TerrainMotion, motion.Length));
            var looks = _content.Terrain.Looks;
            looks.CopyTo(new Span<TerrainLook>(ring.Mapped + layout.TerrainLooks, looks.Length));
            var waters = _content.Terrain.Waters;
            waters.CopyTo(new Span<TerrainWater>(ring.Mapped + layout.TerrainWaters, waters.Length));
        }

        RecordedViews();
        _meshRows.AsSpan(0, rows).CopyTo(new Span<MeshRow>(ring.Mapped + layout.Rows, rows));
        _slices.AsSpan(0, slices).CopyTo(new Span<CullSlice>(ring.Mapped + layout.Slices, slices));
        _commandTemplate.AsSpan(0, commands + 1).CopyTo(new Span<DrawCommand>(ring.Mapped + layout.Commands, commands + 1));
        _commandInfo.AsSpan(0, commands).CopyTo(new Span<CommandInfo>(ring.Mapped + layout.Infos, commands));
        _bucketStarts.AsSpan().CopyTo(new Span<uint>(ring.Mapped + layout.BucketStarts, Buckets));
        WriteCascadeRects(ring.Mapped + layout.CasterRects);
        WriteFaceRects(ring.Mapped + layout.CasterRects);
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)layout.Bytes), "vmaFlushAllocation");
    }

    private CullPush CullPushFor(ulong ring, ulong work, int view, int firstSlice, int endSlice)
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
            Faded = start + (ulong)_workLayout.Faded,
            View = ring + (ulong)(view * sizeof(ViewConstants)),
            Visibility = _visibility.Address + (ulong)(view * _visibility.Words * sizeof(uint)),
            SliceCount = (uint)endSlice,
            FirstSlice = (uint)firstSlice,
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
        _cullModule = new PipelineShader(_device, shader);
        _cullLayout = CreateComputeLayout(&setLayout, 1, sizeof(CullPush));
        _compactModule = new PipelineShader(_device, compactShader);
        _compactLayout = CreateComputeLayout(null, 0, sizeof(CompactPush));

        // The cull's mode is a specialisation constant, so each phase compiles to its own pipeline with no branches on it.
        for (var phase = 0; phase < _cullPipelines.Length; phase++)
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
    private VkPipeline CreateComputePipeline(VkPipelineCache cache, PipelineShader module, VkPipelineLayout layout, ReadOnlySpan<byte> entryPoint, VkSpecializationInfo* specialization)
    {
        fixed (byte* name = entryPoint)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Name = name, SpecializationInfo = specialization },
                Layout = layout,
            };
            return module.CreateCompute(cache, info);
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

        foreach (var stats in _stats)
        {
            DestroyStats(stats);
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
    }

    // The draw counts of the slot's last Frame, which has finished: the Views' sum and the cascades' sum.
    [HotPath]
    private void ReadDrawStats(int slot)
    {
        ref var stats = ref _stats[slot];
        if (stats.Views + stats.Cascades == 0)
        {
            // The slot's last Frame culled nothing.
            LastViewDraws = default;
            LastShadowDraws = default;
            return;
        }

        GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(stats.Memory, default, (Brutal.ByteSize)((stats.Views + stats.Cascades) * StatsBytes)), "vmaInvalidateAllocation");
        var words = (uint*)stats.Mapped;
        DrawStats views = default, cascades = default;
        for (var v = 0; v < stats.Views + stats.Cascades; v++)
        {
            var at = v * (StatsBytes / sizeof(uint));
            var counted = new DrawStats(words[at], words[at + 1], words[at + 2], words[at + 3], words[at + 4]);
            if (v < stats.Views)
            {
                views += counted;
            }
            else
            {
                // A cached cascade draws its casters once per wrap quadrant its dirty pieces lie in.
                var passes = _slotPasses[(slot * CasterViews) + v - stats.Views];
                cascades += new DrawStats(counted.Commands * passes, counted.Instances, counted.Triangles * passes, counted.OutlineCommands, counted.OutlineTriangles);
            }
        }

        LastViewDraws = views;
        LastShadowDraws = cascades;
        stats.Views = 0;
        stats.Cascades = 0;
    }

    // The instance draws of the last Frame read back, its Views' and its cascades'.
    internal DrawStats LastViewDraws { get; private set; }

    internal DrawStats LastShadowDraws { get; private set; }

    private StatsBuffer CreateStats(long bytes)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit | VkBufferUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new StatsBuffer
        {
            Buffer = buffer, Memory = memory, Mapped = (byte*)allocated.PMappedData,
            Address = System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), Bytes = bytes,
        };
    }

    private void DestroyStats(in StatsBuffer stats)
    {
        if (!stats.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(stats.Buffer, stats.Memory);
        }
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

    private float Height(ReadOnlySpan<MeshDetailLevel> levels, int level, int last) =>
        level < levels.Length && level != last ? InstanceCull.SwitchHeight(levels, level, _content.FarSwitchScale) : 0;

    private static long Align16(long bytes) => (bytes + 15) & ~15L;

    // compact.slang's fadedBucket: a solid command's fading instances draw with the faded shader beside it; a masked
    // command's stay in its bucket, as its shader always discards.
    internal static int FadedBucket(int bucket) => bucket < MeshBuckets && bucket % 6 < 2 ? bucket + 2 : bucket;

    // cull.slang's push constants, cbuffer Cull.
    [StructLayout(LayoutKind.Sequential, Size = 112)]
    private struct CullPush : IAddressRecord
    {
        public ulong Instances;
        public ulong Meshes;
        public ulong Groups;
        public ulong Slices;
        public ulong Commands;
        public ulong Visible;
        public ulong View;
        public ulong Visibility;
        public ulong Faded;
        public int2 Area;
        public float4 Planes;
        public uint SliceCount;
        public uint Levels;
        public uint FirstSlice;

        public readonly string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(Instances) ? nameof(Instances) :
            GpuDevice.IsNull(Meshes) ? nameof(Meshes) :
            GpuDevice.IsNull(Groups) ? nameof(Groups) :
            GpuDevice.IsNull(Slices) ? nameof(Slices) :
            GpuDevice.IsNull(Commands) || Commands == zeros ? nameof(Commands) :
            GpuDevice.IsNull(Visible) || Visible == zeros ? nameof(Visible) :
            GpuDevice.IsNull(View) ? nameof(View) :
            GpuDevice.IsNull(Visibility) || Visibility == zeros ? nameof(Visibility) :
            GpuDevice.IsNull(Faded) || Faded == zeros ? nameof(Faded) : null;
    }

    // compact.slang's push constants, cbuffer Compact.
    [StructLayout(LayoutKind.Sequential, Size = 80)]
    private struct CompactPush : IAddressRecord
    {
        public ulong Commands;
        public ulong Base;
        public ulong Faded;
        public ulong Compact;
        public ulong DrawCount;
        public ulong Infos;
        public ulong BucketStarts;
        public ulong DrawMaterials;
        public ulong Stats;
        public uint CommandCount;
        public uint Outlines;

        public readonly string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(Commands) ? nameof(Commands) :
            GpuDevice.IsNull(Base) || Base == zeros ? nameof(Base) :
            GpuDevice.IsNull(Faded) ? nameof(Faded) :
            GpuDevice.IsNull(Compact) || Compact == zeros ? nameof(Compact) :
            GpuDevice.IsNull(DrawCount) || DrawCount == zeros ? nameof(DrawCount) :
            GpuDevice.IsNull(Infos) ? nameof(Infos) :
            GpuDevice.IsNull(BucketStarts) ? nameof(BucketStarts) :
            GpuDevice.IsNull(DrawMaterials) || DrawMaterials == zeros ? nameof(DrawMaterials) :
            GpuDevice.IsNull(Stats) || Stats == zeros ? nameof(Stats) : null;
    }

    // The slot's host-visible tables, in this order, each from a 16-byte boundary: every View's and cascade's
    // constants, their group transforms, the Views' group transforms in the last Frame, the Views' terrains' last
    // Frames and far fields, the mesh table, the slices, the commands with no instances, each command's material and bucket, and each
    // bucket's first entry in the compact lists.
    private readonly struct RingLayout
    {
        // views: the Views' and cascades' constants; cameras: the Views alone, which write motion.
        public RingLayout(int views, int cameras, int groups, int terrains, int rows, int slices, int commands, int cascades = 0)
        {
            Groups = Align16(views * (long)sizeof(ViewConstants));
            PreviousGroups = Groups + Align16(views * (long)groups * sizeof(GroupView));
            TerrainMotion = PreviousGroups + Align16(cameras * (long)groups * sizeof(GroupView));
            TerrainsPerView = terrains;
            TerrainLooks = TerrainMotion + Align16(cameras * (long)terrains * sizeof(TerrainMotion));
            TerrainWaters = TerrainLooks + Align16(cameras * (long)terrains * sizeof(TerrainLook));
            Rows = TerrainWaters + Align16(cameras * (long)terrains * sizeof(TerrainWater));
            Slices = Rows + Align16(rows * (long)sizeof(MeshRow));
            Commands = Slices + Align16(slices * (long)sizeof(CullSlice));
            Infos = Commands + Align16((commands + 1) * (long)sizeof(DrawCommand));
            BucketStarts = Infos + Align16(commands * (long)sizeof(CommandInfo));
            Ambient = BucketStarts + Align16(Buckets * sizeof(uint));
            CasterRects = Ambient + Align16(views * (long)sizeof(AmbientLight));
            Bytes = CasterRects + Align16(cascades * (long)CascadeRects * sizeof(float4));
        }

        // Each drawn cascade's dirty rects for the cached cull (WriteCascadeRects), CascadeRects each.
        public long CasterRects { get; }

        // Each View's flat AmbientLight, when no Atmosphere writes one.
        public long Ambient { get; }

        public long Groups { get; }

        public long PreviousGroups { get; }

        public long TerrainMotion { get; }

        public long TerrainLooks { get; }

        // A dry terrain's too: its row says that it is dry, and an address is never one of nothing.
        public long TerrainWaters { get; }

        // The terrains each View's constants name a TerrainMotion and a TerrainLook for.
        public int TerrainsPerView { get; }

        public long Rows { get; }

        public long Slices { get; }

        public long Commands { get; }

        public long Infos { get; }

        public long BucketStarts { get; }

        public long Bytes { get; }
    }

    // One View's part of the slot's work buffer: its commands and their end marker, each phase's compacted ones (up to
    // two per command), each phase's material rows of those, per command the instances earlier phases drew from each
    // end of its run, per command the fading instances at its run's back, each phase's counts per bucket, and the
    // visible list. Base to Visible is zeroed.
    private readonly struct WorkLayout
    {
        private const int CountBytes = Buckets * sizeof(uint);
        private readonly long _commandBytes;
        private readonly long _compactBytes;
        private readonly long _materialBytes;

        public WorkLayout(int commands, long visible)
        {
            _commandBytes = Align16((commands + 1) * (long)sizeof(DrawCommand));
            _compactBytes = Align16(commands * 2L * sizeof(DrawCommand));
            _materialBytes = Align16(commands * 2L * sizeof(uint));
            Base = _commandBytes + ((_compactBytes + _materialBytes) * Phases);
            Faded = Base + Align16(commands * 2L * sizeof(uint));
            Visible = Faded + Align16(commands * (long)sizeof(uint)) + (CountBytes * Phases);
            Stride = Visible + Align16(visible * InstanceCull.VisibleBytes);
        }

        public long Base { get; }

        public long Faded { get; }

        public long Visible { get; }

        public long Stride { get; }

        public long Compact(int phase) => _commandBytes + (_compactBytes * phase);

        public long DrawMaterials(int phase) => _commandBytes + (_compactBytes * Phases) + (_materialBytes * phase);

        public long Count(int phase) => Visible - (CountBytes * (Phases - phase));
    }

    // A slot's draw counts, eight words per View and cascade (compact.slang's stats), host-visible; Views and Cascades
    // name what the slot's last Frame counted, so the next Record of the slot reads them.
    private const int StatsBytes = 8 * sizeof(uint);

    private struct StatsBuffer
    {
        public VkBuffer Buffer;
        public VmaAllocation Memory;
        public byte* Mapped;
        public ulong Address;
        public long Bytes;
        public int Views;
        public int Cascades;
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

// A mesh pipeline's fragment shader (mesh.slang): Solid never discards, so the GPU keeps its early depth test; Faded
// discards the other Detail Level's side of a fade's dither; Masked also discards a cut-out's coverage.
internal enum MeshShading
{
    Solid,
    Faded,
    Masked,
}

// compact.slang's CommandInfo: a command's material row and pipeline bucket.
[StructLayout(LayoutKind.Sequential)]
internal readonly struct CommandInfo(uint material, uint bucket)
{
    public readonly uint Material = material;
    public readonly uint Bucket = bucket;
}

// One View's or cascade's instance draws in a Frame, as compact.slang counts them: the indirect commands with
// instances, the instances they draw and their triangles; then, under a Shading Preset with outlines, the solid and
// fading commands it draws again as hulls, and their triangles.
internal readonly record struct DrawStats(long Commands, long Instances, long Triangles, long OutlineCommands, long OutlineTriangles)
{
    public static DrawStats operator +(DrawStats a, DrawStats b) => new(
        a.Commands + b.Commands, a.Instances + b.Instances, a.Triangles + b.Triangles, a.OutlineCommands + b.OutlineCommands, a.OutlineTriangles + b.OutlineTriangles);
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

    // Not a phase of its own: the GPU Scatter's instances, culled in the foliage phase.
    Scatter = 3,

    // Not a phase of its own: the nearest sun cascade's casters, culled with the early phase into the cascade's cull view.
    Shadow = 4,

    // Not a phase of its own: a cached sun cascade's casters over its dirty rects, culled with the early phase.
    Cached = 5,
}
