using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Lights;

// The Views' local lights on the GPU: per frame slot a host-visible buffer with each View's lights in its view axes, and one
// device buffer with each View's cells, a bit for each light (light-grid.slang), which the cull pass fills before any
// receiver reads them through set 1 (lights.slang). With no light near a View its constants say 0 and nothing is dispatched.
// Owned by the main thread.
internal sealed unsafe class LocalLights : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/light-grid.slang", "lightGrid");

    // A later View has none: more than a splitscreen needs.
    public const int MaxViews = 8;

    // What a light scatters inside the eye, in cd/m² for each lux on the pupil: Spencer et al. 1995's veil (weight 0.138 of
    // 72.37 / θ²), θ in degrees from the middle of the View. Nearer than 30 the eye wanders over the picture: 30 counts.
    private const double Veiling = 0.138 * 72.37;
    private const double VeilAngle = 30;

    private const int Bindings = 2;
    private const int GroupSize = 64;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkShaderModule _module;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _pipeline;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[Swapchain.FramesInFlight];
    private readonly Buffer[] _lists = new Buffer[Swapchain.FramesInFlight];
    private readonly Buffer _cells;
    private readonly Push[] _views = new Push[MaxViews];
    private readonly double[] _weights = new double[LightGrid.MaxLights];
    private bool _disposed;

    // Whether a View took a light in the Frame written last: one that is near enough, shines and isn't all behind it.
    public bool Any { get; private set; }

    // The light that the local lights scatter inside the eye at the first View, in cd/m²: what keeps the eye's cones, and so
    // colours, awake beside a flame. 0 with no light in reach or all of them behind; what stands before a light doesn't count.
    public double Veil { get; private set; }

    // Over how many metres before the grid's end a light fades out, so that a fire in a dark night doesn't pop in.
    private const double FarFade = 40;

    public LocalLights(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's light grid shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"light-grid.slang's push constants take {shader.Layout.PushConstantBytes} bytes and LocalLights.Push {sizeof(Push)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
            _module = module;
        }

        // 0: this slot's lights; 1: the cells.
        var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
        for (var i = 0; i < Bindings; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding { Binding = i, DescriptorType = VkDescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit };
        }

        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = Bindings, Bindings = bindings };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;
        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(Push) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;
        var size = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = Bindings * _sets.Length };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = _sets.Length, PoolSizeCount = 1, PoolSizes = &size };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;
        _cells = CreateBuffer(MaxViews * LightGrid.Cells * sizeof(ulong), host: false);
        var writes = stackalloc VkWriteDescriptorSet[Bindings];
        var infos = stackalloc VkDescriptorBufferInfo[Bindings];
        for (var slot = 0; slot < _sets.Length; slot++)
        {
            _lists[slot] = CreateBuffer(MaxViews * LightGrid.MaxLights * sizeof(LightRecord), host: true);
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
            VkDescriptorSet set;
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
            _sets[slot] = set;
            infos[0] = new VkDescriptorBufferInfo { Buffer = _lists[slot].Handle, Range = (Brutal.ByteSize64)_lists[slot].Bytes };
            infos[1] = new VkDescriptorBufferInfo { Buffer = _cells.Handle, Range = (Brutal.ByteSize64)_cells.Bytes };
            for (var i = 0; i < Bindings; i++)
            {
                writes[i] = new VkWriteDescriptorSet { DstSet = set, DstBinding = i, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageBuffer, BufferInfo = infos + i };
            }

            table.vkUpdateDescriptorSets.Invoke(handle, Bindings, writes, 0, null);
        }

        // A request with one entry point compiles it as main.
        fixed (byte* name = "main\0"u8)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _module, Name = name },
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(table.vkCreateComputePipelines.Invoke(handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            _pipeline = pipeline;
        }
    }

    // What the receivers' set names: this slot's lights, and the cells.
    public (VkBuffer Buffer, long Bytes) List(int slot) => (_lists[slot].Handle, _lists[slot].Bytes);

    public (VkBuffer Buffer, long Bytes) Cells => (_cells.Handle, _cells.Bytes);

    // Whether View v has lights in its last Write.
    public bool In(int v) => v < MaxViews && _views[v].Count > 0;

    // View v's lights into the slot's buffer, the ones that matter most where there are more than a cell has bits for; what
    // ViewConstants.localLights holds of them. Before Record.
    [HotPath]
    public float4 Write(int slot, int v, in CameraView camera, ViewContent content, FrameId shadowFrame, int taps, int shadowSize)
    {
        if (v >= MaxViews)
        {
            return default;
        }

        ref var push = ref _views[v];
        push = default;
        var lights = content.Lights;
        (Any, Veil) = v > 0 ? (Any, Veil) : (false, 0);
        if (lights.Count == 0)
        {
            return default;
        }

        var first = v * LightGrid.MaxLights;
        var records = (LightRecord*)_lists[slot].Mapped + first;
        var count = 0;
        var exposure = content.Exposure.Scale / Math.PI;
        for (var i = 0; i < lights.Count; i++)
        {
            var light = lights[i];
            var toCamera = content.ToCamera(light.Position.Frame, camera.Frame);
            var offset = toCamera.Apply(light.Position.Offset) - camera.Origin;
            var distance = Math.Sqrt((offset.X * offset.X) + (offset.Y * offset.Y) + (offset.Z * offset.Z));
            var depth = -((camera.AxisZ.X * offset.X) + (camera.AxisZ.Y * offset.Y) + (camera.AxisZ.Z * offset.Z));

            // Its light at the eye, faded to nothing at its reach as on every surface.
            if (v == 0 && light.Candela > 0 && distance < light.Reach)
            {
                var square = distance * distance;
                var reach = square / (light.Reach * light.Reach);
                var window = 1 - (reach * reach);
                var cosine = Math.Clamp(depth / Math.Max(distance, 1e-6), 0, 1);
                var angle = Math.Max(Math.Acos(cosine) * 180 / Math.PI, VeilAngle);
                Veil += Veiling / (angle * angle) * light.Candela * cosine * window * window / Math.Max(square, light.SourceRadius * light.SourceRadius);
            }

            // Out of the grid, or all behind the camera: nothing the View shows is lit by it.
            if (!(light.Candela > 0) || !(distance - light.Reach < LightGrid.Far) || depth < -light.Reach)
            {
                continue;
            }

            // How much it lights the camera's surroundings, and beyond its reach how near that comes.
            var weight = light.Candela / Math.Max(distance * distance, 1);
            var at = count;
            if (count == LightGrid.MaxLights)
            {
                at = 0;
                for (var k = 1; k < count; k++)
                {
                    at = _weights[k] < _weights[at] ? k : at;
                }

                if (_weights[at] >= weight)
                {
                    continue;
                }
            }
            else
            {
                count++;
            }

            _weights[at] = weight;
            var place = camera.ToView(new float3((float)offset.X, (float)offset.Y, (float)offset.Z));
            var strength = (float)(light.Candela * exposure * Math.Min((LightGrid.Far - (distance - light.Reach)) / FarFade, 1));
            var record = new LightRecord
            {
                Place = new float4(place, (float)(1 / (light.Reach * light.Reach))),
                Color = new float4(light.Color * strength, (float)(light.SourceRadius * light.SourceRadius)),
                More = new float4(1, 0, 0, 0),
            };
            if (light.Cone is { } cone)
            {
                var (inner, outer) = (Math.Cos(cone.Inner), Math.Cos(cone.Outer));
                var scale = 1 / Math.Max(inner - outer, 1e-4);
                record.Cone = new float4(camera.Direction(toCamera, cone.Direction), (float)scale);
                record.More = new float4((float)(-outer * scale), 0, 0, 0);
            }

            // Its shadow: the cube, the side of a texel a metre off, and how much of it shows. Its faces lie along the
            // shadows' frame, which a View in another frame doesn't know.
            if (light.ShadowSlot >= 0 && light.ShadowShare > 0 && camera.Frame == shadowFrame)
            {
                record.More = new float4(record.More.X, light.ShadowSlot + 1, 2f / Math.Max(shadowSize, 1), light.ShadowShare);
            }

            records[at] = record;
        }

        Any |= count > 0;
        push = new Push { Projection = camera.Projection, First = (uint)(v * LightGrid.Cells), FirstLight = (uint)first, Count = (uint)count };
        return new float4(count, v * LightGrid.Cells, first, taps);
    }

    // In the cull pass, after every View's Write: the cells of the Views that have lights.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot, int views)
    {
        var any = false;
        for (var v = 0; v < Math.Min(views, MaxViews); v++)
        {
            any |= _views[v].Count > 0;
        }

        if (!any)
        {
            return;
        }

        ref var table = ref _device.PInvoke;

        // The last Frame's receivers may still read the cells.
        Barrier(commands, VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit, default, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit);
        var set = _sets[slot];
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _pipeline);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        for (var v = 0; v < Math.Min(views, MaxViews); v++)
        {
            if (_views[v].Count > 0)
            {
                var push = _views[v];
                table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
                table.vkCmdDispatch.Invoke(commands, (LightGrid.Cells + GroupSize - 1) / GroupSize, 1, 1);
            }
        }

        Barrier(
            commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var list in _lists)
        {
            _gpu.Allocator.DestroyBuffer(list.Handle, list.Memory);
        }

        _gpu.Allocator.DestroyBuffer(_cells.Handle, _cells.Memory);
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyPipeline.Invoke(handle, _pipeline, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    [HotPath]
    private void Barrier(VkCommandBuffer commands, VkPipelineStageFlags2 from, VkAccessFlags2 wrote, VkPipelineStageFlags2 to, VkAccessFlags2 access)
    {
        var barrier = new VkMemoryBarrier2 { SrcStageMask = from, SrcAccessMask = wrote, DstStageMask = to, DstAccessMask = access };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private Buffer CreateBuffer(int bytes, bool host)
    {
        var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.StorageBufferBit, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = host ? VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit : default,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        return new Buffer(buffer, memory, host ? (byte*)allocated.PMappedData : null, bytes);
    }

    private readonly struct Buffer(VkBuffer handle, VmaAllocation memory, byte* mapped, int bytes)
    {
        public readonly VkBuffer Handle = handle;
        public readonly VmaAllocation Memory = memory;
        public readonly byte* Mapped = mapped;
        public readonly int Bytes = bytes;
    }

    // local-light.slang's LocalLight.
    [StructLayout(LayoutKind.Sequential)]
    private struct LightRecord
    {
        public float4 Place;
        public float4 Color;
        public float4 Cone;
        public float4 More;
    }

    // light-grid.slang's push constants.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public float4 Projection;
        public uint First;
        public uint FirstLight;
        public uint Count;
        public uint Unused;
    }
}
