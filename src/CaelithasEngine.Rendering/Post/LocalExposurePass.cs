using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Post;

// The "local exposure" pass (compute, PostPhases.LocalExposure, engine/shaders/local-exposure.slang): zeroes the cells,
// counts the Scene Target into the bilateral grid (one pixel of each 2 x 2), then blurs it into the graph's Grid Atlas,
// which the final pass slices at each pixel (OutputColor.LocalExposure). Only in the graph while the Post Effects'
// local exposure is not the identity. Owned by the main thread.
internal sealed unsafe class LocalExposurePass : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/local-exposure.slang", "gridMain", "blurMain");

    public const int GridX = 64;
    public const int GridY = 32;
    public const int Bins = 64;
    public const VkFormat AtlasFormat = VkFormat.R16G16B16A16SFloat;

    // Bins slabs and the Gaussian layer.
    public static readonly int3 AtlasSize = new(GridX, GridY * (Bins + 1), 1);

    private const int CellBytes = GridX * GridY * Bins * 2 * sizeof(uint);

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkShaderModule _module;
    private readonly VkSampler _sampler;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet _set;
    private readonly VkPipeline _grid;
    private readonly VkPipeline _blur;
    private readonly VkBuffer _cells;
    private readonly VmaAllocation _cellsMemory;
    private bool _disposed;

    public LocalExposurePass(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, GraphResource scene, GraphResource atlas)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's local exposure shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"local-exposure.slang's push constants take {shader.Layout.PushConstantBytes} bytes and LocalExposurePass {sizeof(Push)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        Scene = scene;
        Atlas = atlas;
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

            var samplerInfo = new VkSamplerCreateInfo
            {
                MagFilter = VkFilter.Nearest,
                MinFilter = VkFilter.Nearest,
                MipmapMode = VkSamplerMipmapMode.Nearest,
                AddressModeU = VkSamplerAddressMode.ClampToEdge,
                AddressModeV = VkSamplerAddressMode.ClampToEdge,
                AddressModeW = VkSamplerAddressMode.ClampToEdge,
            };
            VkSampler sampler;
            GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
            _sampler = sampler;

            // 0: the Scene Target, sampled; 1: the cells; 2: the Grid Atlas.
            var bindings = stackalloc VkDescriptorSetLayoutBinding[3];
            bindings[0] = new VkDescriptorSetLayoutBinding
            {
                Binding = 0, DescriptorType = VkDescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit,
            };
            bindings[1] = bindings[0] with { Binding = 1, DescriptorType = VkDescriptorType.StorageBuffer };
            bindings[2] = bindings[0] with { Binding = 2, DescriptorType = VkDescriptorType.StorageImage };
            var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 3, Bindings = bindings };
            VkDescriptorSetLayout setLayout;
            GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
            _setLayout = setLayout;

            var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(Push) };
            var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
            VkPipelineLayout layout;
            GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
            _layout = layout;

            var sizes = stackalloc VkDescriptorPoolSize[3];
            sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 1 };
            sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = 1 };
            sizes[2] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = 1 };
            var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 1, PoolSizeCount = 3, PoolSizes = sizes };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
            VkDescriptorSet set;
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
            _set = set;

            var cellsInfo = new VkBufferCreateInfo
            {
                Size = (Brutal.ByteSize64)CellBytes,
                Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit,
                SharingMode = VkSharingMode.Exclusive,
            };
            var deviceLocal = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
            GpuDevice.Check(_gpu.Allocator.CreateBuffer(cellsInfo, deviceLocal, out var cells, out var cellsMemory, out _), "vmaCreateBuffer");
            (_cells, _cellsMemory) = (cells, cellsMemory);
            var buffer = new VkDescriptorBufferInfo { Buffer = cells, Range = (Brutal.ByteSize64)CellBytes };
            var write = new VkWriteDescriptorSet { DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageBuffer, BufferInfo = &buffer };
            table.vkUpdateDescriptorSets.Invoke(handle, 1, &write, 0, null);

            _grid = CreateCompute(cache, "gridMain\0"u8);
            _blur = CreateCompute(cache, "blurMain\0"u8);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public GraphResource Scene { get; }

    // The Grid Atlas the final pass slices.
    public GraphResource Atlas { get; }

    public static void Record(in PassContext pass) => ((LocalExposurePass)pass.State!).RecordInto(pass);

    // Points the descriptors at the bound Scene Target and Grid Atlas. The GPU is idle.
    public void Bind(GraphImages images)
    {
        var infos = stackalloc VkDescriptorImageInfo[2];
        infos[0] = new VkDescriptorImageInfo { Sampler = _sampler, ImageView = images.View(Scene), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[1] = new VkDescriptorImageInfo { ImageView = images.View(Atlas), ImageLayout = VkImageLayout.General };
        var writes = stackalloc VkWriteDescriptorSet[2];
        writes[0] = new VkWriteDescriptorSet { DstSet = _set, DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = &infos[0] };
        writes[1] = new VkWriteDescriptorSet { DstSet = _set, DstBinding = 2, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageImage, ImageInfo = &infos[1] };
        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 2, writes, 0, null);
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
        _gpu.Allocator.DestroyBuffer(_cells, _cellsMemory);
        table.vkDestroyPipeline.Invoke(handle, _grid, null);
        table.vkDestroyPipeline.Invoke(handle, _blur, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _sampler, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;

        // The previous Frame's blur read the cells: the fill waits for it, and the counts wait for the fill.
        var reused = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageReadBit,
            DstStageMask = VkPipelineStageFlags2.ClearBit, DstAccessMask = VkAccessFlags2.TransferWriteBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &reused };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        table.vkCmdFillBuffer.Invoke(commands, _cells, (Brutal.ByteSize64)0, (Brutal.ByteSize64)CellBytes, 0);
        var cleared = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ClearBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit, DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &cleared };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var size = pass.Images.Size(Scene);
        var push = new Push { Size = size, Normalise = (float)(GridX * GridY) * 4f / MathF.Max(1f, (float)size.X * size.Y) };
        var set = _set;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _grid);
        table.vkCmdDispatch.Invoke(commands, (size.X + 31) / 32, (size.Y + 31) / 32, 1);

        var counted = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit, DstAccessMask = VkAccessFlags2.ShaderStorageReadBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &counted };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _blur);
        table.vkCmdDispatch.Invoke(commands, GridX / 8, (AtlasSize.Y + 7) / 8, 1);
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

    // The shader's push constants (local-exposure.slang, cbuffer Push).
    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public int2 Size;
        public float Normalise;
        public uint Unused;
    }
}
