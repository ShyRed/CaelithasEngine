using System.Runtime.InteropServices;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Shaders;

// A compiled shader that pipelines are made from, and the only place that makes Vulkan's shader modules. Each stage gets a module of its own that
// holds its entry point alone (SpirvEntryPoint), made for that pipeline and destroyed right after it, so there is nothing to dispose and any thread
// may make pipelines from one. The stages name their entry points and leave Module unset.
internal sealed unsafe class PipelineShader(Device device, CompiledShader shader)
{
    // The most stages a graphics pipeline here has.
    private const int MaxStages = 2;

    private readonly ReadOnlyMemory<byte> _spirv = shader.Spirv;

    public VkPipeline CreateCompute(VkPipelineCache cache, VkComputePipelineCreateInfo info)
    {
        ref var table = ref device.PInvoke;
        info.Stage.Module = CreateModule(info.Stage.Name);
        try
        {
            VkPipeline pipeline;
            GpuDevice.Check(table.vkCreateComputePipelines.Invoke(device.Handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            return pipeline;
        }
        finally
        {
            table.vkDestroyShaderModule.Invoke(device.Handle, info.Stage.Module, null);
        }
    }

    public VkPipeline CreateGraphics(VkPipelineCache cache, VkGraphicsPipelineCreateInfo info)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(info.StageCount, MaxStages, nameof(info));
        ref var table = ref device.PInvoke;
        var stages = stackalloc VkPipelineShaderStageCreateInfo[MaxStages];
        for (var i = 0; i < info.StageCount; i++)
        {
            stages[i] = info.Stages[i];
            stages[i].Module = default;
        }

        info.Stages = stages;
        try
        {
            for (var i = 0; i < info.StageCount; i++)
            {
                stages[i].Module = CreateModule(stages[i].Name);
            }

            VkPipeline pipeline;
            GpuDevice.Check(table.vkCreateGraphicsPipelines.Invoke(device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
            return pipeline;
        }
        finally
        {
            // Vulkan ignores the null handle of a module that wasn't made.
            for (var i = 0; i < info.StageCount; i++)
            {
                table.vkDestroyShaderModule.Invoke(device.Handle, stages[i].Module, null);
            }
        }
    }

    private VkShaderModule CreateModule(byte* entryPoint)
    {
        var spirv = SpirvEntryPoint.Only(_spirv, MemoryMarshal.CreateReadOnlySpanFromNullTerminated(entryPoint));
        fixed (byte* code = spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(device.PInvoke.vkCreateShaderModule.Invoke(device.Handle, &info, null, &module), "vkCreateShaderModule");
            return module;
        }
    }
}
