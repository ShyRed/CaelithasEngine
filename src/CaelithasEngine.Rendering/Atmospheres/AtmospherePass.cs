using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Atmospheres;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Atmospheres;

// The Atmosphere's two passes (engine/shaders/atmosphere.slang), docs/design/atmosphere-and-sky.md:
// - "atmosphere" (compute, before the Views pass): rebuilds a body's transmittance and multi-scattering tables when its
//   description changed, then for each View the sky-view table and the aerial-perspective froxels of the body nearest
//   its camera, each View in its own tile of the two graph targets.
// - "sky" (after the Views pass): per View, two full-screen triangles. The first reads depth and blends the froxels'
//   haze over what was drawn, the second the sky behind it, each by the share of the pixel the Scene Target's alpha
//   says a surface covers: all or none without MSAA, a part at an edge with it.
// - "sky objects" (after "sky", AtmospherePass.SkyObjects.cs): the sun disc, the moon, the glow and the stars.
// A body's two tables are its own images, outside the graph, kept in GENERAL: they live across Frames and change only
// with the description, which a plan fixed per Frame cannot express (as UI textures). Prepare runs before the Frame
// acquires its image and does everything that can throw; recording only reads what it prepared. Nothing allocates once
// the ring has grown. Owned by the main thread.
internal sealed unsafe partial class AtmospherePass : IDisposable
{
    public static readonly ShaderRequest Shader = new(
        "engine/shaders/atmosphere.slang", "transmittanceMain", "multiScatteringMain", "skyViewMain", "aerialMain", "compositeVertex", "compositeFragment",
        "compositeSkyFragment");

    // The per-View tables hold this many Views, tiled: the sky-view table downwards, the froxels across.
    public const int MaxViews = 8;

    // Bodies with an Atmosphere at once: one descriptor set each.
    public const int MaxBodies = 16;

    public const VkFormat TransmittanceFormat = VkFormat.R32G32B32A32SFloat;
    public const VkFormat TableFormat = VkFormat.R16G16B16A16SFloat;

    // The largest channel the passes write, after exposure: FP16 holds 65504, and blending needs room above it.
    public const float Largest = 32768f;

    private const VkShaderStageFlags Stages = VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;
    private const int Bindings = 10;
    private const int SkyViewGroupsX = AtmosphereReference.SkyViewWidth / 8;
    private const int SkyViewGroupsY = (AtmosphereReference.SkyViewHeight + 7) / 8;
    private const int AerialGroups = AtmosphereReference.AerialPerspectiveSlices / 8;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewContent _content;
    private readonly GraphResource _scene;
    private readonly GraphResource _depth;
    private readonly VkShaderModule _module;
    private readonly VkSampler _linear;
    private readonly VkSampler _nearest;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _transmittance;
    private readonly VkPipeline _multiScattering;
    private readonly VkPipeline _skyView;
    private readonly VkPipeline _aerial;
    private readonly VkPipeline _composite;
    private readonly VkPipeline _compositeSky;
    private readonly Ring[] _rings = new Ring[Swapchain.FramesInFlight];
    private readonly int[] _bodyOf = new int[MaxViews];
    private readonly Record[] _views = new Record[MaxViews];
    private readonly float3[] _sunColor = new float3[MaxViews];
    private readonly SunAtCamera[] _sunAtCamera = new SunAtCamera[MaxViews];
    private GraphImages? _images;
    private int _preparedViews;
    private bool _disposed;

    public AtmospherePass(
        GpuDevice gpu, CompiledShader shader, CompiledShader skyObjectsShader, VkPipelineCache cache, ViewContent content,
        GraphResource scene, VkFormat sceneFormat, GraphResource depth, GraphResource skyView, GraphResource aerial)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's atmosphere shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"atmosphere.slang's push constants take {shader.Layout.PushConstantBytes} bytes and AtmospherePass.Push {sizeof(Push)}: make the two layouts match.");
        }

        RequireFormat(gpu, TransmittanceFormat, VkFormatFeatureFlags.StorageImageBit | VkFormatFeatureFlags.SampledImageBit, "its transmittance table");
        RequireFormat(gpu, TableFormat, VkFormatFeatureFlags.StorageImageBit | VkFormatFeatureFlags.SampledImageBit | VkFormatFeatureFlags.SampledImageFilterLinearBit, "its other tables");
        RequireFormat(gpu, ViewPass.DepthFormat, VkFormatFeatureFlags.SampledImageBit, "reading depth");

        _gpu = gpu;
        _device = gpu.Device;
        _content = content;
        _scene = scene;
        _depth = depth;
        SkyView = skyView;
        Aerial = aerial;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
            _module = module;
        }

        _linear = CreateSampler(VkFilter.Linear);
        _nearest = CreateSampler(VkFilter.Nearest);

        // 0, 1: a body's tables as storage; 2, 3: the same, sampled; 4, 5: the per-View tables as storage; 6, 7: the
        // same, sampled; 8: depth; 9: the glow cube map.
        var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
        for (var i = 0; i < Bindings; i++)
        {
            var storage = i is 0 or 1 or 4 or 5;
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i,
                DescriptorType = storage ? VkDescriptorType.StorageImage : VkDescriptorType.CombinedImageSampler,
                DescriptorCount = 1,
                StageFlags = Stages,
            };
        }

        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = Bindings, Bindings = bindings };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;

        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, Size = (Brutal.ByteSize32)sizeof(Push) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;

        var sizes = stackalloc VkDescriptorPoolSize[2];
        sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = 4 * MaxBodies };
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 6 * MaxBodies };
        var poolInfo = new VkDescriptorPoolCreateInfo
        {
            Flags = VkDescriptorPoolCreateFlags.FreeDescriptorSetBit, MaxSets = MaxBodies, PoolSizeCount = 2, PoolSizes = sizes,
        };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;

        _transmittance = CreateCompute(cache, "transmittanceMain\0"u8);
        _multiScattering = CreateCompute(cache, "multiScatteringMain\0"u8);
        _skyView = CreateCompute(cache, "skyViewMain\0"u8);
        _aerial = CreateCompute(cache, "aerialMain\0"u8);
        _composite = CreateGraphics(cache, sceneFormat, _module, "compositeVertex\0"u8, "compositeFragment\0"u8, SkyBlend.Haze);
        _compositeSky = CreateGraphics(cache, sceneFormat, _module, "compositeVertex\0"u8, "compositeSkyFragment\0"u8, SkyBlend.Behind);
        CreateSkyObjects(skyObjectsShader, cache, sceneFormat);
    }

    // The per-View sky-view tables, 192 × (108 × MaxViews), RGBA16F.
    public GraphResource SkyView { get; }

    // The per-View froxels, (32 × MaxViews) × 32 × 32, RGBA16F.
    public GraphResource Aerial { get; }

    public static void RecordTables(in PassContext pass) => ((AtmospherePass)pass.State!).RecordTablesInto(pass);

    public static void RecordComposite(in PassContext pass) => ((AtmospherePass)pass.State!).RecordCompositeInto(pass);

    // What a white surface facing the sun shows in View v's meshes, in Scene Target units: the sun after the
    // Atmosphere's transmittance at the camera, over pi (Lambert), pre-exposed.
    public float3 SunColor(int view) => _sunColor[view];

    // The sun as View v's camera sees it, for the glare: its unit direction in the camera frame's axes and its
    // illuminance after the Atmosphere's transmittance, pre-exposed and not capped.
    public SunAtCamera Sun(int view) => _sunAtCamera[view];

    // Creates the body's tables. They are built by the first Frame that draws them.
    public void Add(AtmosphereInstance instance)
    {
        if (_content.Atmospheres.Count >= MaxBodies)
        {
            throw new InvalidOperationException($"The renderer draws at most {MaxBodies} Atmospheres at once. Remove one that no View is near.");
        }

        var tables = new BodyTables(this);
        instance.Tables = tables;
        if (_images is not null)
        {
            WriteViewTables(tables.Set, _images);
        }
    }

    // Destroys the body's tables. Rare: the GPU goes idle first, since Frames in flight may read them.
    public void Remove(AtmosphereInstance instance)
    {
        if (instance.Tables is { } tables)
        {
            _device.WaitIdle();
            tables.Dispose();
            instance.Tables = null;
        }
    }

    // Points every body's descriptors at the graph's per-View tables and depth, once they are bound. The GPU is idle.
    public void Bind(GraphImages images)
    {
        _images = images;
        foreach (var atmosphere in _content.Atmospheres)
        {
            WriteViewTables(atmosphere.Tables!.Set, images);
        }
    }

    // The passes left the graph: its targets are no longer bound, so new bodies wait for the next Bind.
    public void Unbind() => _images = null;

    // Before the Frame acquires its image: each View's Atmosphere (the nearest), its local axes, the sun and the light
    // its meshes get. A View that cannot be placed throws here.
    [HotPath]
    public void Prepare()
    {
        _preparedViews = 0;
        var views = _content.Views;
        if (views.Count > MaxViews)
        {
            throw new InvalidOperationException($"With an Atmosphere the renderer draws at most {MaxViews} Views; there are {views.Count}. Remove a View.");
        }

        var light = _content.Light;
        var exposure = _content.Exposure.Scale;
        for (var v = 0; v < views.Count; v++)
        {
            var camera = new CameraView(views[v].Camera, 1);
            var best = -1;
            var bestDistance = double.PositiveInfinity;
            var toCentre = default(double3);
            for (var b = 0; b < _content.Atmospheres.Count; b++)
            {
                var centre = _content.Atmospheres[b].Centre;
                var offset = _content.ToCamera(centre.Frame, camera.Frame).Apply(centre.Offset) - camera.Origin;
                var distance = Length(offset);
                if (distance < bestDistance)
                {
                    best = b;
                    bestDistance = distance;
                    toCentre = offset;
                }
            }

            if (best < 0)
            {
                throw new ArgumentException(
                    $"View {v}'s camera is at no finite distance from any Atmosphere's centre. Check the camera's and the Atmospheres' Universe Positions.",
                    nameof(views));
            }

            var atmosphere = _content.Atmospheres[best];
            var description = atmosphere.Description;
            var up = bestDistance > 0 ? toCentre * (-1 / bestDistance) : double3.UnitY;
            var sun = light.Frame == default ? light.Direction : _content.ToCamera(light.Frame, camera.Frame).ApplyDirection(light.Direction);
            var sunLength = Length(sun);
            sun = sunLength > 0 ? sun * (1 / sunLength) : up;
            var sunCosZenith = Math.Clamp(Dot(sun, up), -1, 1);

            // Local axes: z up, x towards the sun's azimuth (any horizontal axis when the sun stands at the zenith).
            var flat = sun - (up * sunCosZenith);
            var flatLength = Length(flat);
            var x = flatLength > 1e-9 ? flat * (1 / flatLength) : Perpendicular(up);
            var y = Cross(up, x);

            var altitude = Math.Max(0, bestDistance - description.GroundRadius);
            var illuminance = atmosphere.SunIlluminance * exposure;
            _bodyOf[v] = best;
            _views[v] = new Record
            {
                Radii = new float4((float)description.GroundRadius, (float)description.TopRadius, (float)altitude, 0),
                Sun = new float4((float)sunCosZenith, (float)illuminance, Largest, (float)exposure),
                LocalX = Narrow(x),
                LocalY = Narrow(y),
                LocalZ = Narrow(up),
            };
            Medium(description, ref _views[v]);

            PrepareSky(v, camera, x, y, up, sun, atmosphere.SunIlluminance, exposure);
            var transmittance = SunTransmittance(description, description.GroundRadius + altitude, sunCosZenith);
            var lit = transmittance * (illuminance / Math.PI);
            // Scaled by one factor, so a sun past the cap keeps its colour.
            var brightest = Math.Max(lit.X, Math.Max(lit.Y, lit.Z));
            var scale = brightest > Largest ? Largest / brightest : 1;
            _sunColor[v] = new float3((float)(lit.X * scale), (float)(lit.Y * scale), (float)(lit.Z * scale));
            _sunAtCamera[v] = new SunAtCamera(sun, transmittance * illuminance);
        }

        _preparedViews = views.Count;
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
            if (!ring.Buffer.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(ring.Buffer, ring.Memory);
            }
        }

        foreach (var atmosphere in _content.Atmospheres)
        {
            atmosphere.Tables?.Dispose();
            atmosphere.Tables = null;
        }

        DisposeSkyObjects();

        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyPipeline.Invoke(handle, _composite, null);
        table.vkDestroyPipeline.Invoke(handle, _compositeSky, null);
        table.vkDestroyPipeline.Invoke(handle, _aerial, null);
        table.vkDestroyPipeline.Invoke(handle, _skyView, null);
        table.vkDestroyPipeline.Invoke(handle, _multiScattering, null);
        table.vkDestroyPipeline.Invoke(handle, _transmittance, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _nearest, null);
        table.vkDestroySampler.Invoke(handle, _linear, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    // The sun's transmittance from a point at radius to the top, per channel; zero when the ground hides the sun.
    [HotPath]
    internal static double3 SunTransmittance(Universe.Atmospheres.AtmosphereDesc description, double radius, double sunCosZenith)
    {
        var sinZenith = Math.Sqrt(Math.Max(0, 1 - (sunCosZenith * sunCosZenith)));
        if (sunCosZenith < 0 && radius * sinZenith <= description.GroundRadius)
        {
            return default;
        }

        var depth = AtmosphereReference.OpticalDepthToTop(description, Math.Min(radius, description.TopRadius), sunCosZenith, AtmosphereReference.TransmittanceSteps);
        return new double3(Math.Exp(-depth.X), Math.Exp(-depth.Y), Math.Exp(-depth.Z));
    }

    [HotPath]
    private void RecordTablesInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var bodies = _content.Atmospheres.Count;
        var views = _preparedViews;
        ref var ring = ref _rings[pass.Slot];
        if (ring.Records < views + bodies)
        {
            // The slot's previous Frame has finished (its fence was waited on before acquire), so its ring is free.
            if (!ring.Buffer.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(ring.Buffer, ring.Memory);
            }

            ring = CreateRing(Math.Max(MaxViews + 4, (views + bodies) * 2));
        }

        // Views first, then bodies; the composite reads the Views' records too.
        var size = pass.Images.Size(_scene);
        var records = (Record*)ring.Mapped;
        for (var v = 0; v < views; v++)
        {
            var view = _content.Views[v];
            var (offset, area) = view.Area.Pixels(size);
            var camera = new CameraView(view.Camera, area.X / (double)area.Y);
            var record = _views[v];
            record.View0 = new float4(camera.ViewRow0, 0);
            record.View1 = new float4(camera.ViewRow1, 0);
            record.View2 = new float4(camera.ViewRow2, 0);
            record.Projection = camera.Projection;
            record.Area = new float4(offset.X, offset.Y, area.X, area.Y);
            records[v] = record;
        }

        for (var b = 0; b < bodies; b++)
        {
            var description = _content.Atmospheres[b].Description;
            var record = new Record { Radii = new float4((float)description.GroundRadius, (float)description.TopRadius, 0, 0) };
            Medium(description, ref record);
            records[views + b] = record;
        }

        GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)((views + bodies) * sizeof(Record))), "vmaFlushAllocation");

        for (var b = 0; b < bodies; b++)
        {
            var atmosphere = _content.Atmospheres[b];
            var tables = atmosphere.Tables!;
            if (tables.BuiltVersion != atmosphere.Version)
            {
                BuildTables(commands, tables, ring.Address + (ulong)((views + b) * sizeof(Record)));
                tables.BuiltVersion = atmosphere.Version;
            }
        }

        var bound = -1;
        for (var v = 0; v < views; v++)
        {
            if (v > 0)
            {
                // Each View writes its own tile, but the two images are shared: order the writes.
                Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderStorageWriteBit);
            }

            if (_bodyOf[v] != bound)
            {
                var set = _content.Atmospheres[_bodyOf[v]].Tables!.Set;
                table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
                bound = _bodyOf[v];
            }

            var push = new Push { Atmosphere = ring.Address + (ulong)(v * sizeof(Record)), Views = ring.Address, View = (uint)v, ViewCount = (uint)views };
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _skyView);
            table.vkCmdDispatch.Invoke(commands, SkyViewGroupsX, SkyViewGroupsY, 1);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _aerial);
            table.vkCmdDispatch.Invoke(commands, AerialGroups, AerialGroups, 1);
        }
    }

    // A body's tables: transmittance, then multi-scattering from it. Both stay in GENERAL.
    [HotPath]
    private void BuildTables(VkCommandBuffer commands, BodyTables tables, ulong record)
    {
        ref var table = ref _device.PInvoke;

        // Earlier Frames' sky-view and froxel passes may still read the old tables: wait for them, then write.
        var barriers = stackalloc VkImageMemoryBarrier2[2];
        var oldLayout = tables.BuiltVersion == BodyTables.NeverBuilt ? VkImageLayout.Undefined : VkImageLayout.General;
        for (var i = 0; i < 2; i++)
        {
            barriers[i] = new VkImageMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
                DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
                DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit,
                OldLayout = oldLayout,
                NewLayout = VkImageLayout.General,
                SrcQueueFamilyIndex = -1,
                DstQueueFamilyIndex = -1,
                Image = i == 0 ? tables.Transmittance.Image : tables.MultiScattering.Image,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            };
        }

        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 2, ImageMemoryBarriers = barriers };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var set = tables.Set;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        var push = new Push { Atmosphere = record, Views = record };
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _transmittance);
        table.vkCmdDispatch.Invoke(commands, AtmosphereReference.TransmittanceWidth / 8, AtmosphereReference.TransmittanceHeight / 8, 1);
        Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _multiScattering);
        table.vkCmdDispatch.Invoke(commands, AtmosphereReference.MultiScatteringSize / 8, AtmosphereReference.MultiScatteringSize / 8, 1);
        Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageWriteBit);
    }

    [HotPath]
    private void Barrier(VkCommandBuffer commands, VkAccessFlags2 source, VkAccessFlags2 destination)
    {
        var barrier = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = source,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit, DstAccessMask = destination,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    [HotPath]
    private void RecordCompositeInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var size = pass.Images.Size(_scene);
        var ring = _rings[pass.Slot];
        var color = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_scene),
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(size.X, size.Y) },
            LayerCount = 1,
            ColorAttachmentCount = 1,
            ColorAttachments = &color,
        };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        var bound = -1;
        for (var v = 0; v < _preparedViews; v++)
        {
            var (offset, area) = _content.Views[v].Area.Pixels(size);
            var viewport = new VkViewport { X = offset.X, Y = offset.Y, Width = area.X, Height = area.Y, MinDepth = 0, MaxDepth = 1 };
            var scissor = new VkRect2D { Offset = new VkOffset2D { X = offset.X, Y = offset.Y }, Extent = new VkExtent2D(area.X, area.Y) };
            table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
            table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
            if (_bodyOf[v] != bound)
            {
                var set = _content.Atmospheres[_bodyOf[v]].Tables!.Set;
                table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);
                bound = _bodyOf[v];
            }

            var push = new Push { Atmosphere = ring.Address + (ulong)(v * sizeof(Record)), Views = ring.Address, View = (uint)v, ViewCount = (uint)_preparedViews };
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);

            // The haze over the surfaces first, then the sky behind them, which the haze must not dim.
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _composite);
            table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _compositeSky);
            table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
        }

        table.vkCmdEndRendering.Invoke(commands);
    }

    private void WriteViewTables(VkDescriptorSet set, GraphImages images)
    {
        var infos = stackalloc VkDescriptorImageInfo[5];
        infos[0] = new VkDescriptorImageInfo { ImageView = images.View(SkyView), ImageLayout = VkImageLayout.General };
        infos[1] = new VkDescriptorImageInfo { ImageView = images.View(Aerial), ImageLayout = VkImageLayout.General };
        infos[2] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = images.View(SkyView), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[3] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = images.View(Aerial), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[4] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = images.SampledView(_depth), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        Write(set, 4, infos, 5);
    }

    // Writes count descriptors from binding first on: storage images at 0, 1, 4 and 5, sampled ones elsewhere (to 9).
    private void Write(VkDescriptorSet set, int first, VkDescriptorImageInfo* infos, int count)
    {
        var writes = stackalloc VkWriteDescriptorSet[count];
        for (var i = 0; i < count; i++)
        {
            var binding = first + i;
            writes[i] = new VkWriteDescriptorSet
            {
                DstSet = set,
                DstBinding = binding,
                DescriptorCount = 1,
                DescriptorType = binding is 0 or 1 or 4 or 5 ? VkDescriptorType.StorageImage : VkDescriptorType.CombinedImageSampler,
                ImageInfo = infos + i,
            };
        }

        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, count, writes, 0, null);
    }

    private static void Medium(Universe.Atmospheres.AtmosphereDesc d, ref Record record)
    {
        record.Rayleigh = Narrow(d.RayleighScattering, d.RayleighScaleHeight);
        record.Mie = Narrow(d.MieScattering, d.MieScaleHeight);
        record.MieAbsorption = Narrow(d.MieAbsorption, d.MiePhaseG);
        record.Absorber = Narrow(d.AbsorberAbsorption);
        record.AbsorberLayer = new float4((float)d.AbsorberLayer.PeakAltitude, (float)d.AbsorberLayer.HalfWidth, 0, 0);
        record.GroundAlbedo = Narrow(d.GroundAlbedo);
    }

    private static void RequireFormat(GpuDevice gpu, VkFormat format, VkFormatFeatureFlags needed, string use)
    {
        var properties = default(VkFormatProperties);
        gpu.Physical.PInvoke.vkGetPhysicalDeviceFormatProperties.Invoke(gpu.Physical.Handle, format, &properties);
        if ((properties.OptimalTilingFeatures & needed) != needed)
        {
            throw new NotSupportedException($"{gpu.Info.Name} lacks {needed} for {format}, which the Atmosphere needs for {use}.");
        }
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 a) => Math.Sqrt(Dot(a, a));

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Perpendicular(double3 up)
    {
        var other = Math.Abs(up.X) < 0.9 ? double3.UnitX : double3.UnitY;
        var x = Cross(other, up);
        return x * (1 / Length(x));
    }

    private static float4 Narrow(double3 value, double w = 0) => new((float)value.X, (float)value.Y, (float)value.Z, (float)w);

    private VkSampler CreateSampler(VkFilter filter)
    {
        var info = new VkSamplerCreateInfo
        {
            MagFilter = filter,
            MinFilter = filter,
            MipmapMode = VkSamplerMipmapMode.Nearest,
            AddressModeU = VkSamplerAddressMode.ClampToEdge,
            AddressModeV = VkSamplerAddressMode.ClampToEdge,
            AddressModeW = VkSamplerAddressMode.ClampToEdge,
        };
        VkSampler sampler;
        GpuDevice.Check(_device.PInvoke.vkCreateSampler.Invoke(_device.Handle, &info, null, &sampler), "vkCreateSampler");
        return sampler;
    }

    private VkPipeline CreateCompute(VkPipelineCache cache, ReadOnlySpan<byte> entryPoint)
    {
        fixed (byte* name = entryPoint)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _module, Name = name },
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateComputePipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            return pipeline;
        }
    }

    // A full-screen or instanced draw into the Scene Target, whose alpha is the share of each pixel a surface covers
    // (Renderer.ClearColor): 1 on a surface, 0 on the sky, between at an edge under MSAA. Every draw keeps it.
    private VkPipeline CreateGraphics(VkPipelineCache cache, VkFormat sceneFormat, VkShaderModule module, ReadOnlySpan<byte> vertexName, ReadOnlySpan<byte> fragmentName, SkyBlend mode)
    {
        fixed (byte* vertex = vertexName)
        fixed (byte* fragment = fragmentName)
        {
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = module, Name = vertex };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = module, Name = fragment };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo();
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = VkPolygonMode.Fill, CullMode = VkCullModeFlags.None, FrontFace = VkFrontFace.CounterClockwise, LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };

            // Haze: colour = src * dst.alpha + dst * src.alpha, the surfaces' share of the haze's light and T of their own.
            // Behind: colour = src * (1 - dst.alpha) + dst, the sky's share of the sky's light.
            var blendAttachment = new VkPipelineColorBlendAttachmentState
            {
                BlendEnable = true,
                SrcColorBlendFactor = mode == SkyBlend.Haze ? VkBlendFactor.DstAlpha : VkBlendFactor.OneMinusDstAlpha,
                DstColorBlendFactor = mode == SkyBlend.Haze ? VkBlendFactor.SrcAlpha : VkBlendFactor.One,
                ColorBlendOp = VkBlendOp.Add,
                SrcAlphaBlendFactor = VkBlendFactor.Zero,
                DstAlphaBlendFactor = VkBlendFactor.One,
                AlphaBlendOp = VkBlendOp.Add,
                ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 1, Attachments = &blendAttachment };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };
            var rendering = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 1, ColorAttachmentFormats = &sceneFormat };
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
                ColorBlendState = &blend,
                DynamicState = &dynamic,
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateGraphicsPipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
            return pipeline;
        }
    }

    private Ring CreateRing(int records)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)(records * sizeof(Record)),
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

    // atmosphere.slang's Atmosphere record.
    [StructLayout(LayoutKind.Sequential)]
    private struct Record
    {
        public float4 Rayleigh;
        public float4 Mie;
        public float4 MieAbsorption;
        public float4 Absorber;
        public float4 AbsorberLayer;
        public float4 GroundAlbedo;
        public float4 Radii;
        public float4 Sun;
        public float4 LocalX;
        public float4 LocalY;
        public float4 LocalZ;
        public float4 View0;
        public float4 View1;
        public float4 View2;
        public float4 Projection;
        public float4 Area;
    }

    // atmosphere.slang's push constants.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public ulong Atmosphere;
        public ulong Views;
        public uint View;
        public uint ViewCount;
        public ulong Sky;
    }

    private readonly struct Ring(VkBuffer buffer, VmaAllocation memory, byte* mapped, ulong address, int records)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public ulong Address { get; } = address;

        public int Records { get; } = records;
    }

    // One body's transmittance and multi-scattering tables and its descriptor set.
    internal sealed class BodyTables : IDisposable
    {
        public const int NeverBuilt = int.MinValue;

        private readonly AtmospherePass _pass;

        public BodyTables(AtmospherePass pass)
        {
            _pass = pass;
            Transmittance = pass.CreateImage(TransmittanceFormat, AtmosphereReference.TransmittanceWidth, AtmosphereReference.TransmittanceHeight);
            MultiScattering = pass.CreateImage(TableFormat, AtmosphereReference.MultiScatteringSize, AtmosphereReference.MultiScatteringSize);
            var layout = pass._setLayout;
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pass._pool, DescriptorSetCount = 1, SetLayouts = &layout };
            VkDescriptorSet set;
            GpuDevice.Check(pass._device.PInvoke.vkAllocateDescriptorSets.Invoke(pass._device.Handle, &allocate, &set), "vkAllocateDescriptorSets");
            Set = set;

            // Both tables stay in GENERAL, written and read; the nearest sampler, since RGBA32F need not filter.
            var infos = stackalloc VkDescriptorImageInfo[4];
            infos[0] = new VkDescriptorImageInfo { ImageView = Transmittance.View, ImageLayout = VkImageLayout.General };
            infos[1] = new VkDescriptorImageInfo { ImageView = MultiScattering.View, ImageLayout = VkImageLayout.General };
            infos[2] = new VkDescriptorImageInfo { Sampler = pass._nearest, ImageView = Transmittance.View, ImageLayout = VkImageLayout.General };
            infos[3] = new VkDescriptorImageInfo { Sampler = pass._linear, ImageView = MultiScattering.View, ImageLayout = VkImageLayout.General };
            pass.Write(set, 0, infos, 4);
            pass.WriteGlow(set);
        }

        public OwnedImage Transmittance { get; }

        public OwnedImage MultiScattering { get; }

        public VkDescriptorSet Set { get; }

        // The AtmosphereInstance.Version the tables hold.
        public int BuiltVersion { get; set; } = NeverBuilt;

        public void Dispose()
        {
            var set = Set;
            _pass._device.PInvoke.vkFreeDescriptorSets.Invoke(_pass._device.Handle, _pass._pool, 1, &set);
            _pass.Destroy(Transmittance);
            _pass.Destroy(MultiScattering);
        }
    }

    internal readonly record struct SunAtCamera(double3 Direction, double3 Illuminance);

    internal readonly record struct OwnedImage(VkImage Image, VkImageView View, VmaAllocation Memory);

    private OwnedImage CreateImage(VkFormat format, int width, int height)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = format,
            Extent = new VkExtent3D(width, height, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferSrcBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        var view = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        return new OwnedImage(image, view, memory);
    }

    private void Destroy(in OwnedImage image)
    {
        _device.DestroyImageView(image.View, null);
        _gpu.Allocator.DestroyImage(image.Image, image.Memory);
    }
}

// How an Atmosphere's draw blends into the Scene Target (AtmospherePass.CreateGraphics).
internal enum SkyBlend
{
    // The haze over the surfaces: in-scattered light by their share of the pixel, their own light by the transmittance.
    Haze,

    // The sky and the bodies in it, by the share of the pixel no surface covers.
    Behind,
}
