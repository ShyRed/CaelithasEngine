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
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// Draws terrains inside the Views pass (engine/shaders/terrain.slang): per View and terrain, one instanced draw of the
// shared grid mesh, an instance per drawn Node, after the View's meshes and before its sky fill, so terrain shares the
// View's viewport, depth clear and order with everything else. Prepare runs before the Frame acquires its image: it
// streams each terrain (TerrainStreamer), records every drawn Node and encodes each View's eye (TerrainPosition). Upload runs
// in the pass before its rendering scope: the Tile Pools' copies and the records into the frame slot's ring. Neither
// allocates once the arrays and rings have grown. A terrain with a TerrainMaterial whose textures are on the GPU draws with
// the textured fragment, through a descriptor set per frame slot written in Upload.
internal sealed unsafe class TerrainDraw : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/terrain.slang", "terrainVertex", "texturedVertex", "terrainFragment", "wireFragment", "texturedFragment");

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
    private int _terrains;
    private bool _disposed;

    public TerrainDraw(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, VkFormat sceneFormat, VkFormat depthFormat, ViewContent content, GpuStreaming streaming)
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

        var range = new VkPushConstantRange { StageFlags = Stages, Size = (Brutal.ByteSize32)sizeof(DrawConstants) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;
        _fill = CreatePipeline(cache, sceneFormat, depthFormat, "terrainVertex\0"u8, "terrainFragment\0"u8, wire: false);
        _textured = CreatePipeline(cache, sceneFormat, depthFormat, "texturedVertex\0"u8, "texturedFragment\0"u8, wire: false);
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
        if (_batches.Length < views.Count * terrains.Count)
        {
            GrowBatches(views.Count * terrains.Count);
        }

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

            for (var v = 0; v < views.Count; v++)
            {
                ref var batch = ref _batches[(v * terrains.Count) + t];
                batch = default;
                if (draw)
                {
                    batch = Prepare(terrain, views[v], target, textured ? t : -1);
                }
            }

            if (draw)
            {
                // A Frame that recorded nothing left its uploads pending: integrate more only once they are on the GPU.
                streamer.EndFrame(integrate: terrain.Pool.PendingCount == 0);
            }
        }
    }

    // In the Views pass, before its rendering scope: the Tile Pools' uploads and the frame slot's Node records.
    [HotPath]
    public void Upload(VkCommandBuffer commands, int slot)
    {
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

        ref var ring = ref _rings[slot];
        if (ring.Records < _recordCount)
        {
            // The slot's previous Frame has finished (its fence was waited on before acquire), so its ring is free.
            Destroy(ring);
            ring = CreateRing(Math.Max(256, _recordCount * 2));
        }

        if (_recordCount > 0)
        {
            var bytes = _recordCount * sizeof(NodeRecord);
            _records.AsSpan(0, _recordCount).CopyTo(new Span<NodeRecord>(ring.Mapped, _recordCount));
            GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)bytes), "vmaFlushAllocation");
        }
    }

    // Inside the rendering scope, after a View's meshes: each terrain's Nodes in one instanced draw.
    [HotPath]
    public void Draw(VkCommandBuffer commands, int view, ulong viewConstants, int slot)
    {
        ref var table = ref _device.PInvoke;
        var ring = _rings[slot];
        for (var t = 0; t < _terrains; t++)
        {
            var batch = _batches[(view * _terrains) + t];
            if (batch.Count == 0)
            {
                continue;
            }

            var constants = batch.Constants;
            constants.Nodes = ring.Address + (ulong)(batch.First * sizeof(NodeRecord));
            constants.View = viewConstants;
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
            table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(DrawConstants), &constants);
            table.vkCmdDrawIndexed.Invoke(commands, IndexCount, batch.Count, 0, 0, 0);
            if (batch.Wireframe && !_wire.IsNull())
            {
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _wire);
                table.vkCmdDrawIndexed.Invoke(commands, IndexCount, batch.Count, 0, 0, 0);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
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
        table.vkDestroyPipeline.Invoke(_device.Handle, _fill, null);
        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _layout, null);
        table.vkDestroyDescriptorPool.Invoke(_device.Handle, _setPool, null);
        table.vkDestroyDescriptorSetLayout.Invoke(_device.Handle, _setLayout, null);
        table.vkDestroySampler.Invoke(_device.Handle, _sampler, null);
        table.vkDestroyShaderModule.Invoke(_device.Handle, _module, null);
    }

    // One View's selection of one terrain, as records in double relative to its camera.
    [HotPath]
    private Batch Prepare(TerrainInstance terrain, View view, int2 target, int material)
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

        var options = terrain.Options;
        var detail = eye.Detail(streamer.PixelError, options.MaxLevel);
        var radius = terrain.Surface.Radius;
        var tileSize = terrain.Material?.TileSize ?? 4;
        var first = _recordCount;
        foreach (var node in drawn)
        {
            var level = node.Node.Level;
            var range = TerrainMorph.Range(detail, radius, level);
            _records[_recordCount++] = new NodeRecord
            {
                Morph = new float4(range.X, range.Y, (float)DetailView.NodeError(radius, level), 0),
                Info = new uint4((uint)node.Slot, (uint)node.CoarserEdges, (uint)node.FinerEdges, (uint)level),
                Uv = TextureOrigin(node.Node, radius, tileSize),
            };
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
            material);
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

    private void GrowRecords(int records)
    {
        var grown = new NodeRecord[records * 2];
        _records.AsSpan(0, _recordCount).CopyTo(grown);
        _records = grown;
    }

    private Ring CreateRing(int records)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)(records * sizeof(NodeRecord)),
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new Ring(buffer, memory, (byte*)allocated.PMappedData, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), records);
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

    // Material: the terrain's index for its textured set, or -1 for the stand-in colours.
    private readonly record struct Batch(DrawConstants Constants, int First, int Count, bool Wireframe, int Material);

    private readonly struct Ring(VkBuffer buffer, VmaAllocation memory, byte* mapped, ulong address, int records)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public ulong Address { get; } = address;

        public int Records { get; } = records;
    }
}
