using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Views;

// The "upscaler inputs" pass (engine/shaders/upscaler-inputs.slang), before "taa" while a plug-in upscales: per View, it
// writes the sky's motion into the motion target where nothing drew, and the reactive mask, which TAA's own resolve
// works out for itself and FSR needs given (docs/design/render-scale.md). Owned by the main thread; recording allocates
// nothing.
internal sealed unsafe class UpscalerInputs : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/upscaler-inputs.slang", "main") { Floats = ShaderFloats.Precise };

    private const int Bindings = 4;
    private const int Sampled = 2;

    private readonly Device _device;
    private readonly ViewPass _views;
    private readonly UpscalerTargets _targets;
    private readonly VkShaderModule _module;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _pipeline;
    private readonly VkDescriptorSet _set;
    private readonly GraphResource _materials;
    private bool _disposed;

    public UpscalerInputs(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, ViewPass views, UpscalerTargets targets, GraphResource materials)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's upscaler inputs shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"upscaler-inputs.slang's push constants take {shader.Layout.PushConstantBytes} bytes and UpscalerInputs.Push {sizeof(Push)}: make the two layouts match.");
        }

        _device = gpu.Device;
        _views = views;
        _targets = targets;
        _materials = materials;
        try
        {
            ref var table = ref _device.PInvoke;
            var handle = _device.Handle;
            fixed (byte* code = shader.Spirv.Span)
            {
                var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
                VkShaderModule module;
                GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
                _module = module;
            }

            // 0, 1: depth and materials, loaded; 2, 3: motion and reactive, written.
            var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
            for (var b = 0; b < Bindings; b++)
            {
                bindings[b] = new VkDescriptorSetLayoutBinding
                {
                    Binding = b,
                    DescriptorType = b < Sampled ? VkDescriptorType.SampledImage : VkDescriptorType.StorageImage,
                    DescriptorCount = 1,
                    StageFlags = VkShaderStageFlags.ComputeBit,
                };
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

            var sizes = stackalloc VkDescriptorPoolSize[2];
            sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = Sampled };
            sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = Bindings - Sampled };
            var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 1, PoolSizeCount = 2, PoolSizes = sizes };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
            VkDescriptorSet set;
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
            _set = set;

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
        catch
        {
            Dispose();
            throw;
        }
    }

    public static void Record(in PassContext pass) => ((UpscalerInputs)pass.State!).RecordInto(pass);

    // Points the set at the bound targets. The GPU is idle.
    public void Bind(GraphImages images)
    {
        var infos = stackalloc VkDescriptorImageInfo[Bindings];
        infos[0] = new VkDescriptorImageInfo { ImageView = images.SampledView(_targets.Depth), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[1] = new VkDescriptorImageInfo { ImageView = images.View(_materials), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[2] = new VkDescriptorImageInfo { ImageView = images.View(_targets.Motion), ImageLayout = VkImageLayout.General };
        infos[3] = new VkDescriptorImageInfo { ImageView = images.View(_targets.Reactive), ImageLayout = VkImageLayout.General };
        var writes = stackalloc VkWriteDescriptorSet[Bindings];
        for (var b = 0; b < Bindings; b++)
        {
            writes[b] = new VkWriteDescriptorSet
            {
                DstSet = _set, DstBinding = b, DescriptorCount = 1,
                DescriptorType = b < Sampled ? VkDescriptorType.SampledImage : VkDescriptorType.StorageImage,
                ImageInfo = &infos[b],
            };
        }

        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, Bindings, writes, 0, null);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyPipeline.Invoke(handle, _pipeline, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        var temporal = _views.TemporalViews;
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var set = _set;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _pipeline);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        for (var v = 0; v < temporal.Length; v++)
        {
            ref readonly var view = ref temporal[v];
            var push = new Push
            {
                Offset = view.Offset,
                Size = view.Size,
                Projection = view.Projection,
                Previous = new float4(view.PreviousScales.X, view.PreviousScales.Y, 0, 0),
                Turn0 = view.Turn0,
                Turn1 = view.Turn1,
                Turn2 = view.Turn2,
            };
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
            table.vkCmdDispatch.Invoke(commands, (view.Size.X + 7) / 8, (view.Size.Y + 7) / 8, 1);
        }
    }

    // upscaler-inputs.slang's push constants, cbuffer UpscalerInputs: 96 bytes.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public int2 Offset;
        public int2 Size;
        public float4 Projection;
        public float4 Previous;
        public float4 Turn0;
        public float4 Turn1;
        public float4 Turn2;
    }
}
