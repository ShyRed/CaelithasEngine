using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// Draws terrains inside the Views pass (engine/shaders/terrain.slang): per View, terrain and cull phase, one indirect
// instanced draw of the shared grid mesh, an instance per Node the GPU cull kept (TerrainDraw.Cull.cs). The early phase
// draws with the View's early instances, before its first pyramid; the late phase after the late instances, before
// foliage, so terrain occludes both. Prepare runs before the Frame acquires its image: it streams each terrain
// (TerrainStreamer), records every Node in view with its culling sphere, and encodes each View's eye (TerrainPosition).
// Upload runs in the pass before its first rendering scope: the Tile Pools' copies, the records into the frame slot's
// ring, and every View's early cull. Neither allocates once the arrays and rings have grown. A terrain with a
// TerrainMaterial whose textures are on the GPU draws with the textured fragment, through a descriptor set per frame
// slot written in Upload.
internal sealed unsafe partial class TerrainDraw : IDisposable
{
    // Precise: every float operation carries NoContraction, so no driver reassociates or fuses relativeOf's exact
    // differences into sums at the body's scale (TerrainPosition).
    public static readonly ShaderRequest Shader = new("engine/shaders/terrain.slang", "terrainVertex", "texturedVertex", "terrainFragment", "wireFragment", "texturedFragment") { Floats = ShaderFloats.Precise };

    // A TerrainMaterial's textures, and how many terrains per Frame can draw textured.
    public const int MaterialTextures = 6;
    public const int MaxTexturedTerrains = 8;

    private const VkShaderStageFlags Stages = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewContent _content;
    private readonly VkShaderModule _module;
    private readonly VkPipelineLayout _layout;
    private readonly VkPipeline _fill;
    private readonly VkPipeline _wire;
    private readonly VkPipeline _textured;
    private readonly VkPipeline _caster;
    private readonly VkDescriptorSetLayout _shadowSetLayout;
    private readonly GpuStreaming _streaming;
    private readonly VkSampler _sampler;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkDescriptorPool _setPool;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[Swapchain.FramesInFlight * MaxTexturedTerrains];

    // The material each terrain draws with this Frame, by its index; null for the stand-in colours.
    private readonly TerrainMaterial?[] _materials = new TerrainMaterial?[MaxTexturedTerrains];
    private readonly VkBuffer _indices;
    private readonly VmaAllocation _indexMemory;
    private readonly Ring[] _rings = new Ring[Swapchain.FramesInFlight];

    private NodeRecord[] _records = new NodeRecord[256];
    private Batch[] _batches = new Batch[8];
    private int _recordCount;

    // The sun's casters: each terrain's resident Nodes the first View selected, in view or not, with their bounds in
    // body axes; then the records each cascade drawn this Frame keeps, a run per cascade and terrain, after the ring's
    // own contents.
    private NodeRecord[] _casterRecords = new NodeRecord[256];
    private NodeBounds[] _casterBounds = new NodeBounds[256];
    private CasterSource[] _casterSources = new CasterSource[8];
    private int _casterCount;
    private NodeRecord[] _shadowRecords = new NodeRecord[256];
    private int2[] _shadowRuns = new int2[8 * ShadowSettings.MaxCascades];
    private int _shadowCount;
    private long _shadowStamp;
    private int _terrains;
    private bool _disposed;

    public TerrainDraw(GpuDevice gpu, CompiledShader shader, CompiledShader cullShader, VkPipelineCache cache, VkFormat sceneFormat, VkFormat depthFormat, ViewContent content, GpuStreaming streaming)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's terrain shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(DrawConstants))
        {
            throw new InvalidOperationException(
                $"terrain.slang's push constants take {shader.Layout.PushConstantBytes} bytes and TerrainDraw.DrawConstants {sizeof(DrawConstants)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        _content = content;
        _streaming = streaming;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
            _module = module;
        }

        // The material: six combined image samplers, one sampler, a set per frame slot and textured terrain.
        var anisotropic = (gpu.EnabledFeatures & DeviceFeatures.SamplerAnisotropy) != 0;
        var samplerInfo = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Linear,
            MinFilter = VkFilter.Linear,
            MipmapMode = VkSamplerMipmapMode.Linear,
            AddressModeU = VkSamplerAddressMode.Repeat,
            AddressModeV = VkSamplerAddressMode.Repeat,
            AddressModeW = VkSamplerAddressMode.Repeat,
            AnisotropyEnable = anisotropic,
            MaxAnisotropy = anisotropic ? 8f : 1f,
            MaxLod = 16f,
        };
        VkSampler sampler;
        GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
        _sampler = sampler;
        var binding = new VkDescriptorSetLayoutBinding
        {
            Binding = 0,
            DescriptorType = VkDescriptorType.CombinedImageSampler,
            DescriptorCount = MaterialTextures,
            StageFlags = VkShaderStageFlags.FragmentBit,
        };
        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 1, Bindings = &binding };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;
        var size = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = MaterialTextures * _sets.Length };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = _sets.Length, PoolSizeCount = 1, PoolSizes = &size };
        VkDescriptorPool setPool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &setPool), "vkCreateDescriptorPool");
        _setPool = setPool;
        var layouts = stackalloc VkDescriptorSetLayout[_sets.Length];
        for (var i = 0; i < _sets.Length; i++)
        {
            layouts[i] = setLayout;
        }

        var allocateInfo = new VkDescriptorSetAllocateInfo { DescriptorPool = setPool, DescriptorSetCount = _sets.Length, SetLayouts = layouts };
        fixed (VkDescriptorSet* sets = _sets)
        {
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocateInfo, sets), "vkAllocateDescriptorSets");
        }

        // Set 1: the sun's shadow maps, laid out as ViewPass's receivers have them (ShadowMaps).
        _shadowSetLayout = ShadowMaps.CreateSetLayout(_device);
        var setLayouts = stackalloc VkDescriptorSetLayout[2];
        setLayouts[0] = setLayout;
        setLayouts[1] = _shadowSetLayout;
        var range = new VkPushConstantRange { StageFlags = Stages, Size = (Brutal.ByteSize32)sizeof(DrawConstants) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 2, SetLayouts = setLayouts, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;
        _fill = CreatePipeline(cache, sceneFormat, depthFormat, "terrainVertex\0"u8, "terrainFragment\0"u8, wire: false);
        _textured = CreatePipeline(cache, sceneFormat, depthFormat, "texturedVertex\0"u8, "texturedFragment\0"u8, wire: false);
        _caster = CreateCaster(cache);
        if ((gpu.EnabledFeatures & DeviceFeatures.FillModeNonSolid) != 0)
        {
            _wire = CreatePipeline(cache, sceneFormat, depthFormat, "terrainVertex\0"u8, "wireFragment\0"u8, wire: true);
        }

        var indices = GridIndices();
        IndexCount = indices.Length;
        var bufferInfo = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)(indices.Length * sizeof(ushort)), Usage = VkBufferUsageFlags.IndexBufferBit, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(gpu.Allocator.CreateBuffer(bufferInfo, allocation, out _indices, out _indexMemory, out var mapped), "vmaCreateBuffer");
        MemoryMarshal.AsBytes(indices.AsSpan()).CopyTo(new Span<byte>(mapped.PMappedData, indices.Length * sizeof(ushort)));
        GpuDevice.Check(gpu.Allocator.FlushAllocation(_indexMemory, default, (Brutal.ByteSize)(indices.Length * sizeof(ushort))), "vmaFlushAllocation");
        CreateCull(cullShader, cache);
    }

    // Indices in the shared grid mesh: the 64 x 64 quads and the four skirts.
    public int IndexCount { get; }

    // The vertex ids terrain.slang reads as the grid, (i, j) at j * 65 + i, then the skirts. Every quad's diagonal runs
    // from (i, j) to (i + 1, j + 1), which the morph needs; triangles wind counter-clockwise seen from outside the body,
    // as S2's faces are right-handed. Skirt k runs along its edge so its quads face away from the Node.
    public static ushort[] GridIndices()
    {
        const int n = SurfaceChunk.Samples;
        const int q = SurfaceChunk.Quads;
        var indices = new List<ushort>((q * q * 6) + (4 * q * 6));
        for (var j = 0; j < q; j++)
        {
            for (var i = 0; i < q; i++)
            {
                var v00 = (ushort)((j * n) + i);
                var v10 = (ushort)(v00 + 1);
                var v01 = (ushort)(v00 + n);
                var v11 = (ushort)(v01 + 1);
                indices.AddRange([v00, v10, v11, v00, v11, v01]);
            }
        }

        // Each edge's grid vertices in the order that makes (a, a', b) face outwards, and the skirt vertex below each.
        for (var edge = 0; edge < 4; edge++)
        {
            for (var t = 0; t < q; t++)
            {
                var (a, b) = edge switch
                {
                    0 => ((0 * n) + t, (0 * n) + t + 1),                // MinY, along +i
                    1 => ((t * n) + q, ((t + 1) * n) + q),              // MaxX, along +j
                    2 => ((q * n) + q - t, (q * n) + q - t - 1),        // MaxY, along −i
                    _ => ((q - t) * n, (q - t - 1) * n),                // MinX, along −j
                };
                var (sa, sb) = edge switch
                {
                    0 => (t, t + 1),
                    1 => (t, t + 1),
                    2 => (q - t, q - t - 1),
                    _ => (q - t, q - t - 1),
                };
                var skirtA = (ushort)((n * n) + (edge * n) + sa);
                var skirtB = (ushort)((n * n) + (edge * n) + sb);
                indices.AddRange([(ushort)a, skirtA, (ushort)b, (ushort)b, skirtA, skirtB]);
            }
        }

        return [.. indices];
    }

    // Before the Frame acquires its image: streams every terrain and works out each View's drawn Nodes.
    [HotPath]
    public void Prepare(int2 target)
    {
        var terrains = _content.Terrains;
        var views = _content.Views;
        _terrains = terrains.Count;
        _recordCount = 0;
        _casterCount = 0;
        _shadowCount = 0;
        _shadowStamp = terrains.Count;
        _batchCount = views.Count * terrains.Count;
        if (_batches.Length < _batchCount)
        {
            GrowBatches(_batchCount);
        }

        if (_casterSources.Length < terrains.Count)
        {
            GrowSources(terrains.Count);
        }

        LayOutBits();

        for (var t = 0; t < terrains.Count; t++)
        {
            var terrain = terrains[t];
            var streamer = terrain.Streamer;
            var draw = terrain.Visible && target.X > 0 && target.Y > 0;
            if (draw)
            {
                streamer.BeginFrame();
            }

            var textured = draw && t < MaxTexturedTerrains && Want(terrain.Material);
            if (t < MaxTexturedTerrains)
            {
                _materials[t] = textured ? terrain.Material : null;
            }

            _casterSources[t] = default;
            for (var v = 0; v < views.Count; v++)
            {
                var index = (v * terrains.Count) + t;
                ref var batch = ref _batches[index];
                batch = default;
                if (draw)
                {
                    batch = Prepare(terrain, views[v], target, textured ? t : -1, index, (uint)(((v * _words) + _wordBase[t]) * 32));
                }
            }

            if (draw)
            {
                // A Frame that recorded nothing left its uploads pending: integrate more only once they are on the GPU.
                streamer.EndFrame(integrate: terrain.Pool.PendingCount == 0);
            }
        }
    }

    // In the Views pass, before its first rendering scope: the Tile Pools' uploads, the frame slot's Node records and
    // every View's early cull. pyramid is the instance cull's descriptor set (ViewPass), which the cull binds.
    [HotPath]
    public void Upload(VkCommandBuffer commands, int slot, VkDescriptorSet pyramid)
    {
        ReadOccluded(slot);
        var terrains = _content.Terrains;
        for (var t = 0; t < terrains.Count; t++)
        {
            terrains[t].Pool.Record(commands, slot);
        }

        // A textured terrain's set, which every View's batch of it binds.
        for (var t = 0; t < Math.Min(_terrains, MaxTexturedTerrains); t++)
        {
            if (_materials[t] is { } material)
            {
                UpdateMaterial(_sets[(slot * MaxTexturedTerrains) + t], material);
            }
        }

        if (_recordCount == 0 && _shadowCount == 0)
        {
            return;
        }

        var layout = new RingLayout(_recordCount, _batchCount);
        var bytes = layout.Shadows + ((long)_shadowCount * sizeof(NodeRecord));
        ref var ring = ref _rings[slot];
        if (ring.Bytes < bytes)
        {
            // The slot's previous Frame has finished (its fence was waited on before acquire), so its ring is free.
            Destroy(ring);
            ring = CreateRing(Math.Max(bytes, ring.Bytes * 2));
        }

        // Each batch's two commands draw the grid; the cull counts their instances.
        if (_commandTemplate.Length < _batchCount * 2)
        {
            _commandTemplate = GrowCommands(_batchCount);
        }

        _commandTemplate.AsSpan(0, _batchCount * 2).Fill(new DrawCommand { IndexCount = (uint)IndexCount });
        _records.AsSpan(0, _recordCount).CopyTo(new Span<NodeRecord>(ring.Mapped, _recordCount));
        _culls.AsSpan(0, _recordCount).CopyTo(new Span<NodeCull>(ring.Mapped + layout.Culls, _recordCount));
        _commandTemplate.AsSpan(0, _batchCount * 2).CopyTo(new Span<DrawCommand>(ring.Mapped + layout.Commands, _batchCount * 2));
        _shadowRecords.AsSpan(0, _shadowCount).CopyTo(new Span<NodeRecord>(ring.Mapped + layout.Shadows, _shadowCount));
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)bytes), "vmaFlushAllocation");
        if (_recordCount > 0)
        {
            RecordEarly(commands, slot, ring, pyramid);
        }
    }

    // Inside a rendering scope: each terrain's Nodes the phase's cull kept, in one indirect instanced draw, lit through
    // the shadow maps' set. The wireframe Debug View draws both phases' lines after the late fill, which would
    // otherwise cover early lines.
    [HotPath]
    public void Draw(VkCommandBuffer commands, int view, ulong viewConstants, int slot, VkDescriptorSet shadows, bool late)
    {
        ref var table = ref _device.PInvoke;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 1, 1, &shadows, 0, null);
        var work = _works[slot];
        var visible = new WorkLayout(_batchCount, _recordCount).Visible;
        var wire = false;
        for (var t = 0; t < _terrains; t++)
        {
            var b = (view * _terrains) + t;
            var batch = _batches[b];
            if (batch.Count == 0)
            {
                continue;
            }

            if (batch.Material >= 0)
            {
                var set = _sets[(slot * MaxTexturedTerrains) + batch.Material];
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _textured);
                table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);
            }
            else
            {
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _fill);
            }

            table.vkCmdBindIndexBuffer.Invoke(commands, _indices, default, VkIndexType.UInt16);
            DrawPhase(commands, batch, b, late ? 1 : 0, viewConstants, work, visible);
            wire |= late && batch.Wireframe && !_wire.IsNull();
        }

        if (!wire)
        {
            return;
        }

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _wire);
        for (var t = 0; t < _terrains; t++)
        {
            var b = (view * _terrains) + t;
            var batch = _batches[b];
            if (batch.Count > 0 && batch.Wireframe)
            {
                DrawPhase(commands, batch, b, 0, viewConstants, work, visible);
                DrawPhase(commands, batch, b, 1, viewConstants, work, visible);
            }
        }
    }

    // What the sun's far cascades redraw for (ViewPass.ContentStamp): every terrain's casting Nodes, by their ids.
    public long ShadowStamp => _shadowStamp;

    // In Prepare, once the cascades drawn this Frame are known: each one's casters, from every terrain's Nodes the first
    // View selected, in view or not, culled against the cascade's box stretched SunShadows.Toward metres to the sun.
    // drawn names the cascades, as SunShadows.Drawn.
    [HotPath]
    public void PrepareShadows(SunShadows sun, ReadOnlySpan<int> drawn)
    {
        _shadowCount = 0;
        if (_casterCount == 0 || drawn.Length == 0)
        {
            _shadowRuns.AsSpan(0, Math.Min(_shadowRuns.Length, drawn.Length * _terrains)).Clear();
            return;
        }

        if (_shadowRecords.Length < drawn.Length * _casterCount)
        {
            GrowShadowRecords(drawn.Length * _casterCount);
        }

        var size = sun.Settings.Size;
        for (var k = 0; k < drawn.Length; k++)
        {
            ref readonly var cascade = ref sun[drawn[k]];
            var extent = cascade.Extent(size);
            for (var t = 0; t < _terrains; t++)
            {
                var first = _shadowCount;
                var source = _casterSources[t];
                if (source.Count > 0)
                {
                    // The cascade in the body's axes, from its centre.
                    var centre = source.ToBody.Apply(cascade.Centre) - source.Offset;
                    var x = source.ToBody.ApplyDirection(cascade.AxisX);
                    var y = source.ToBody.ApplyDirection(cascade.AxisY);
                    var z = source.ToBody.ApplyDirection(cascade.AxisZ);
                    for (var i = source.First; i < source.First + source.Count; i++)
                    {
                        var bounds = _casterBounds[i];
                        var d = bounds.Centre - centre;
                        var r = bounds.Radius;
                        var along = Dot(d, z);
                        if (Math.Abs(Dot(d, x)) <= extent + r && Math.Abs(Dot(d, y)) <= extent + r && along >= -extent - r && along <= extent + SunShadows.Toward + r)
                        {
                            _shadowRecords[_shadowCount++] = _casterRecords[i];
                        }
                    }
                }

                _shadowRuns[(k * _terrains) + t] = new int2(first, _shadowCount - first);
            }
        }

        static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
    }

    // Inside a shadow cascade's rendering scope: every terrain's Nodes PrepareShadows kept for the k-th cascade drawn
    // this Frame, as depth only. viewConstants is the cascade's, whose origin moves the first View's camera-relative
    // Nodes to its centre. Upload wrote the records this Frame, in the cull pass.
    [HotPath]
    public void DrawShadow(VkCommandBuffer commands, int slot, ulong viewConstants, int k)
    {
        if (_shadowCount == 0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _caster);
        table.vkCmdBindIndexBuffer.Invoke(commands, _indices, default, VkIndexType.UInt16);
        var records = _rings[slot].Address + (ulong)new RingLayout(_recordCount, _batchCount).Shadows;
        for (var t = 0; t < _terrains; t++)
        {
            var run = _shadowRuns[(k * _terrains) + t];
            if (run.Y == 0)
            {
                continue;
            }

            // The first View's batch: its axes and eye place the Nodes, as that View sees them.
            var constants = _batches[t].Constants;
            constants.Nodes = records + (ulong)(run.X * sizeof(NodeRecord));
            constants.View = viewConstants;
            table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(DrawConstants), &constants);
            table.vkCmdDrawIndexed.Invoke(commands, IndexCount, run.Y, 0, 0, 0);
        }
    }

    // One batch's draw in one phase: its run of the phase's visible records, as many as the cull counted. The count
    // is the command's own instance count, at most one draw: an empty phase draws nothing. A plain
    // vkCmdDrawIndexedIndirect right after the instances' vkCmdDrawIndexedIndirectCount drew nothing on Mesa 26.2.4's
    // lavapipe, though its command and records read back right; the counted form draws there and everywhere.
    [HotPath]
    private void DrawPhase(VkCommandBuffer commands, in Batch batch, int b, int phase, ulong viewConstants, in Work work, long visible)
    {
        ref var table = ref _device.PInvoke;
        var constants = batch.Constants;
        constants.Nodes = work.Address + (ulong)(visible + (((phase * (long)_recordCount) + batch.First) * sizeof(NodeRecord)));
        constants.View = viewConstants;
        table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(DrawConstants), &constants);
        var at = ((2 * b) + phase) * CommandBytes;
        table.vkCmdDrawIndexedIndirectCount.Invoke(
            commands, work.Buffer, (Brutal.ByteSize64)at, work.Buffer, (Brutal.ByteSize64)(at + sizeof(uint)), 1, CommandBytes);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeCull();
        foreach (var ring in _rings)
        {
            Destroy(ring);
        }

        _gpu.Allocator.DestroyBuffer(_indices, _indexMemory);
        ref var table = ref _device.PInvoke;
        if (!_wire.IsNull())
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, _wire, null);
        }

        table.vkDestroyPipeline.Invoke(_device.Handle, _textured, null);
        table.vkDestroyPipeline.Invoke(_device.Handle, _caster, null);
        table.vkDestroyPipeline.Invoke(_device.Handle, _fill, null);
        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _layout, null);
        table.vkDestroyDescriptorPool.Invoke(_device.Handle, _setPool, null);
        table.vkDestroyDescriptorSetLayout.Invoke(_device.Handle, _setLayout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(_device.Handle, _shadowSetLayout, null);
        table.vkDestroySampler.Invoke(_device.Handle, _sampler, null);
        table.vkDestroyShaderModule.Invoke(_device.Handle, _module, null);
    }

    // One View's selection of one terrain, as records in double relative to its camera, each with its culling sphere
    // in the View's axes and its visibility bit, from firstBit plus its Tile Pool slot.
    [HotPath]
    private Batch Prepare(TerrainInstance terrain, View view, int2 target, int material, int batch, uint firstBit)
    {
        var (_, size) = view.Area.Pixels(target);
        var aspect = size.X / (double)size.Y;
        var camera = new CameraView(view.Camera, aspect);
        var centre = terrain.Centre;
        var toCamera = _content.ToCamera(centre.Frame, camera.Frame);
        var toBody = toCamera.Inverse();
        var tanHalfHeight = Math.Tan(view.Camera.VerticalFieldOfView * 0.5);
        var eye = new TerrainEye(
            toBody.Apply(camera.Origin) - centre.Offset,
            toBody.ApplyDirection(camera.AxisX),
            toBody.ApplyDirection(camera.AxisY),
            toBody.ApplyDirection(camera.AxisZ),
            tanHalfHeight * aspect,
            tanHalfHeight,
            size.Y);

        var streamer = terrain.Streamer;
        var drawn = streamer.Select(eye);
        if (_records.Length < _recordCount + drawn.Length)
        {
            GrowRecords(_recordCount + drawn.Length);
        }

        if (_culls.Length < _records.Length)
        {
            _culls = GrowCulls(_culls, _records.Length, _recordCount);
        }

        var options = terrain.Options;
        var detail = eye.Detail(streamer.PixelError, options.MaxLevel);
        var radius = terrain.Surface.Radius;
        var tileSize = terrain.Material?.TileSize ?? 4;
        var first = _recordCount;
        foreach (var node in drawn)
        {
            _culls[_recordCount] = new NodeCull
            {
                Sphere = eye.Cull(node.Bounds),
                Command = (uint)(2 * batch),
                Bit = firstBit + (uint)node.Slot,
                Run = (uint)first,
            };
            _records[_recordCount++] = RecordOf(node, detail, radius, tileSize);
        }

        // The first View's batches come first: its whole selection casts the sun's shadows, culled per cascade later.
        if (batch < _terrains)
        {
            var selected = streamer.Selected;
            if (_casterRecords.Length < _casterCount + selected.Length)
            {
                GrowCasters(_casterCount + selected.Length);
            }

            _casterSources[batch] = new CasterSource(_casterCount, selected.Length, toBody, centre.Offset);
            foreach (var node in selected)
            {
                var id = node.Node;
                _shadowStamp = (_shadowStamp * 1_000_003) ^ (((long)id.Face << 58) ^ ((long)id.Level << 52) ^ ((long)id.X << 26) ^ id.Y);
                _casterBounds[_casterCount] = node.Bounds;
                _casterRecords[_casterCount++] = RecordOf(node, detail, radius, tileSize);
            }
        }

        // Only the turn into the camera frame's axes: points become camera-relative against the eye in body axes.
        var axes = camera.Relative(toCamera, centre.Offset, doubleQuat.Identity, 1);
        var offset = TerrainPosition.Eye(eye.Position, terrain.Pool.Unit);
        return new Batch(
            new DrawConstants
            {
                Model0 = new float4(axes.Row0, (float)radius),
                Model1 = new float4(axes.Row1, offset.LowScale),
                Model2 = new float4(axes.Row2, 0),
                EyeHigh = new float4(offset.High, 0),
                EyeLow = new float4(offset.Low, 0),
                EyeRest = new float4(offset.Rest, 0),
                Pool = terrain.Pool.Address,
                PoolLow = terrain.Pool.LowAddress,
            },
            first,
            _recordCount - first,
            terrain.Wireframe,
            material,
            camera.Projection,
            size,
            HiZ.Levels(size),
            terrain);
    }

    // A Node's record: its morph range at this View's detail, its slot and edges, and its ground textures' origin.
    private static NodeRecord RecordOf(in TerrainNode node, in DetailView detail, double radius, double tileSize)
    {
        var level = node.Node.Level;
        var range = TerrainMorph.Range(detail, radius, level);
        return new NodeRecord
        {
            Morph = new float4(range.X, range.Y, (float)DetailView.NodeError(radius, level), 0),
            Info = new uint4((uint)node.Slot, (uint)node.CoarserEdges, (uint)node.FinerEdges, (uint)level),
            Uv = TextureOrigin(node.Node, radius, tileSize),
        };
    }

    // How many repeats the shader's second, larger sample of a ground colour spans (terrain.slang's MacroRepeats).
    public const int MacroRepeats = 7;

    // The ground textures' coordinates at a Node's sample (0, 0), in repeats along the face grid's i and j with whole
    // multiples of MacroRepeats taken off, and the repeats per sample step. A face is taken as a quarter of the reference
    // sphere's great circle long. Where two Nodes of a face meet, their coordinates differ by a whole multiple of
    // MacroRepeats, so both of the shader's samples join without a seam.
    public static float4 TextureOrigin(NodeId node, double radius, double tileSize)
    {
        var repeatsPerFace = radius * Math.PI / 2 / tileSize;
        var perNode = repeatsPerFace / (1L << node.Level);
        return new float4((float)Remainder(node.X * perNode), (float)Remainder(node.Y * perNode), (float)(perNode / SurfaceChunk.Quads), 0);

        static double Remainder(double value) => value - (Math.Floor(value / MacroRepeats) * MacroRepeats);
    }

    // Wants a material's textures at full detail this Frame; whether all of them have at least their tails on the GPU.
    [HotPath]
    private bool Want(TerrainMaterial? material)
    {
        if (material is null)
        {
            return false;
        }

        var ready = true;
        for (var i = 0; i < MaterialTextures; i++)
        {
            var handle = material[i];
            if (!handle.IsReady || handle.HasFailed)
            {
                ready = false;
                continue;
            }

            var texture = handle.Value;
            _streaming.Want(texture, Math.Max(texture.Width, texture.Height));
            ready &= texture.IsResident && texture.ArrayLayers == 1 && texture.Header.Faces == 1;
        }

        return ready;
    }

    // Points a frame slot's set at the material's textures: each one's most detailed image on the GPU now.
    [HotPath]
    private void UpdateMaterial(VkDescriptorSet set, TerrainMaterial material)
    {
        var infos = stackalloc VkDescriptorImageInfo[MaterialTextures];
        for (var i = 0; i < MaterialTextures; i++)
        {
            var texture = material[i].Value;
            var image = texture.Streamed.Exists ? texture.Streamed : texture.Tail;
            infos[i] = new VkDescriptorImageInfo { Sampler = _sampler, ImageView = image.View, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        }

        var write = new VkWriteDescriptorSet
        {
            DstSet = set,
            DstBinding = 0,
            DescriptorCount = MaterialTextures,
            DescriptorType = VkDescriptorType.CombinedImageSampler,
            ImageInfo = infos,
        };
        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 1, &write, 0, null);
    }

    private void GrowBatches(int batches) => _batches = new Batch[batches * 2];

    private void GrowSources(int terrains)
    {
        _casterSources = new CasterSource[terrains * 2];
        _shadowRuns = new int2[terrains * 2 * ShadowSettings.MaxCascades];
    }

    private void GrowCasters(int casters)
    {
        Array.Resize(ref _casterRecords, casters * 2);
        Array.Resize(ref _casterBounds, casters * 2);
    }

    private void GrowShadowRecords(int records) => _shadowRecords = new NodeRecord[records * 2];

    private void GrowRecords(int records)
    {
        var grown = new NodeRecord[records * 2];
        _records.AsSpan(0, _recordCount).CopyTo(grown);
        _records = grown;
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

    private void Destroy(in Ring ring)
    {
        if (!ring.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(ring.Buffer, ring.Memory);
        }
    }

    private VkPipeline CreatePipeline(VkPipelineCache cache, VkFormat sceneFormat, VkFormat depthFormat, ReadOnlySpan<byte> vertexName, ReadOnlySpan<byte> fragmentName, bool wire)
    {
        fixed (byte* vertex = vertexName)
        fixed (byte* fragment = fragmentName)
        {
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = _module, Name = vertex };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = _module, Name = fragment };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo();
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };

            // Lines sit on the ground they outline: pulled towards the camera by the slope (reversed-Z: nearer is
            // greater) and tested GREATER_OR_EQUAL without writing.
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = wire ? VkPolygonMode.Line : VkPolygonMode.Fill,
                CullMode = VkCullModeFlags.BackBit,
                FrontFace = VkFrontFace.CounterClockwise,
                DepthBiasEnable = wire,
                DepthBiasSlopeFactor = wire ? 1f : 0f,
                LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };
            var depthState = new VkPipelineDepthStencilStateCreateInfo
            {
                DepthTestEnable = true,
                DepthWriteEnable = !wire,
                DepthCompareOp = wire ? VkCompareOp.GreaterOrEqual : VkCompareOp.Greater,
            };
            var blendAttachment = new VkPipelineColorBlendAttachmentState
            {
                ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 1, Attachments = &blendAttachment };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };
            var colorFormat = sceneFormat;
            var rendering = new VkPipelineRenderingCreateInfo
            {
                ColorAttachmentCount = 1,
                ColorAttachmentFormats = &colorFormat,
                DepthAttachmentFormat = depthFormat,
            };
            var info = new VkGraphicsPipelineCreateInfo
            {
                Next = &rendering,
                StageCount = 2,
                Stages = stages,
                VertexInputState = &vertexInput,
                InputAssemblyState = &assembly,
                ViewportState = &viewport,
                RasterizationState = &raster,
                MultisampleState = &multisample,
                DepthStencilState = &depthState,
                ColorBlendState = &blend,
                DynamicState = &dynamic,
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateGraphicsPipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
            return pipeline;
        }
    }

    // The shadow caster: terrainVertex alone, depth only, as ViewPass's casters (ViewPass.CreateDepthOnlyPipeline).
    private VkPipeline CreateCaster(VkPipelineCache cache)
    {
        fixed (byte* vertex = "terrainVertex\0"u8)
        {
            var stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = _module, Name = vertex };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo();
            return ViewPass.CreateDepthOnlyPipeline(_gpu, cache, _layout, &stage, 1, &vertexInput);
        }
    }

    // terrain.slang's NodeRecord.
    [StructLayout(LayoutKind.Sequential)]
    private struct NodeRecord
    {
        public float4 Morph;
        public uint4 Info;
        public float4 Uv;
    }

    // terrain.slang's push constants, cbuffer Draw: std430 rounds the block up to its 16-byte alignment.
    [StructLayout(LayoutKind.Sequential, Size = 128)]
    private struct DrawConstants
    {
        public float4 Model0;
        public float4 Model1;
        public float4 Model2;
        public float4 EyeHigh;
        public float4 EyeLow;
        public float4 EyeRest;
        public ulong Pool;
        public ulong PoolLow;
        public ulong Nodes;
        public ulong View;
    }

    // Material: the terrain's index for its textured set, or -1 for the stand-in colours. Projection, Area and Levels:
    // the View's, for the late cull's Hi-Z test.
    // One terrain's casters among _casterRecords, and how to bring the cascades into its body's axes: toBody from the
    // first View's camera frame, then less offset, the body's centre.
    private readonly record struct CasterSource(int First, int Count, FrameTransform ToBody, double3 Offset);

    private readonly record struct Batch(
        DrawConstants Constants, int First, int Count, bool Wireframe, int Material, float4 Projection, int2 Area, int Levels, TerrainInstance? Terrain);

    private readonly struct Ring(VkBuffer buffer, VmaAllocation memory, byte* mapped, ulong address, long bytes)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public ulong Address { get; } = address;

        public long Bytes { get; } = bytes;
    }
}
