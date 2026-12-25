using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Post;

// The "bloom" pass (compute, PostPhases.Bloom, engine/shaders/bloom.slang): BloomChain on the GPU. It reads the Scene
// Target, runs the down chain into its own levels (one FP16 image each, half the one before, rounded up, always in
// GENERAL), then the up chain back into them, and writes level 0's sum into the graph's half-size Bloom Target, which
// the final pass mixes in. A memory barrier separates each step; the first also orders the previous Frame's reads
// before this Frame's writes, since both Frames run on one queue. The levels are made again when the Scene Target's
// size changes (Bind, with the GPU idle). With strength 0 it records nothing and the final pass skips the mix.
// Owned by the main thread.
internal sealed unsafe class BloomPass : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/bloom.slang", "downMain", "downSharedMain", "upMain");

    public const VkFormat Format = VkFormat.R16G16B16A16SFloat;

    // Down steps, then up steps: one descriptor set each.
    private const int Sets = 2 * BloomChain.MaxLevels;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkShaderModule _module;
    private readonly VkSampler _sampler;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _down;
    private readonly VkPipeline _downShared;
    private readonly VkPipeline _up;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[Sets];
    private readonly Level[] _levels = new Level[BloomChain.MaxLevels];
    private int2 _sceneSize;
    private int _count;
    private bool _fresh;
    private bool _disposed;

    public BloomPass(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, GraphResource scene, GraphResource bloom)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's bloom shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"bloom.slang's push constants take {shader.Layout.PushConstantBytes} bytes and BloomPass {sizeof(Push)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        Scene = scene;
        Target = bloom;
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
                MagFilter = VkFilter.Linear,
                MinFilter = VkFilter.Linear,
                MipmapMode = VkSamplerMipmapMode.Nearest,
                AddressModeU = VkSamplerAddressMode.ClampToEdge,
                AddressModeV = VkSamplerAddressMode.ClampToEdge,
                AddressModeW = VkSamplerAddressMode.ClampToEdge,
            };
            VkSampler sampler;
            GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
            _sampler = sampler;

            // 0: the level read, sampled; 1: the level written; 2: up only, this level's down texels.
            var bindings = stackalloc VkDescriptorSetLayoutBinding[3];
            bindings[0] = new VkDescriptorSetLayoutBinding
            {
                Binding = 0, DescriptorType = VkDescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit,
            };
            bindings[1] = bindings[0] with { Binding = 1, DescriptorType = VkDescriptorType.StorageImage };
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

            var sizes = stackalloc VkDescriptorPoolSize[2];
            sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = Sets };
            sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = 2 * Sets };
            var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = Sets, PoolSizeCount = 2, PoolSizes = sizes };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;
            for (var s = 0; s < Sets; s++)
            {
                var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
                VkDescriptorSet set;
                GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
                _sets[s] = set;
            }

            _down = CreateCompute(cache, "downMain\0"u8);
            _downShared = CreateCompute(cache, "downSharedMain\0"u8);
            _up = CreateCompute(cache, "upMain\0"u8);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public GraphResource Scene { get; }

    // The half-size Bloom Target: level 0 of the up chain, the sum of every level.
    public GraphResource Target { get; }

    // How many levels the chain has at the bound size; the final pass divides by it.
    public int Levels => _count;

    // What the next Frames bloom with; the renderer sets it before each Frame. Strength 0 records nothing.
    public float Strength { get; set; }

    public float Threshold { get; set; }

    public float Knee { get; set; }

    // For tests: whether every down step takes its 13 taps a texel by itself, as one from an odd size must.
    internal bool Unshared { get; set; }

    // How many of the last Frame's down steps shared their taps, for tests.
    internal int SharedSteps { get; private set; }

    public static void Record(in PassContext pass) => ((BloomPass)pass.State!).RecordInto(pass);

    // Makes the levels for the bound Scene Target's size and points the steps' descriptors at them. The GPU is idle.
    public void Bind(GraphImages images)
    {
        var size = images.Size(Scene);
        if (size != _sceneSize)
        {
            DestroyLevels();
            _sceneSize = size;
            _count = BloomChain.Levels(size.Y);
            var levelSize = BloomChain.Half(size);
            for (var k = 0; k < _count; k++)
            {
                _levels[k] = CreateLevel(levelSize);
                levelSize = BloomChain.Half(levelSize);
            }

            _fresh = true;
        }

        var sceneView = images.View(Scene);
        var targetView = images.View(Target);
        for (var k = 0; k < _count; k++)
        {
            // Down step k reads the scene or level k - 1 and writes level k.
            Write(_sets[k], k == 0 ? sceneView : _levels[k - 1].View, k == 0 ? VkImageLayout.ShaderReadOnlyOptimal : VkImageLayout.General, _levels[k].View, _levels[k].View);

            // Up step k reads level k + 1 (or nothing, the last) and its own down texels, and writes level k, or level 0's into the target.
            var coarser = k + 1 < _count ? _levels[k + 1].View : _levels[k].View;
            Write(_sets[BloomChain.MaxLevels + k], coarser, VkImageLayout.General, k == 0 ? targetView : _levels[k].View, _levels[k].View);
        }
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
        DestroyLevels();
        table.vkDestroyPipeline.Invoke(handle, _down, null);
        table.vkDestroyPipeline.Invoke(handle, _downShared, null);
        table.vkDestroyPipeline.Invoke(handle, _up, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _sampler, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        if (!(Strength > 0f) || _count == 0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;

        // New levels enter GENERAL; old ones wait for the previous Frame's reads before this Frame writes them.
        if (_fresh)
        {
            var barriers = stackalloc VkImageMemoryBarrier2[BloomChain.MaxLevels];
            for (var k = 0; k < _count; k++)
            {
                barriers[k] = new VkImageMemoryBarrier2
                {
                    DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
                    DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
                    OldLayout = VkImageLayout.Undefined,
                    NewLayout = VkImageLayout.General,
                    SrcQueueFamilyIndex = -1,
                    DstQueueFamilyIndex = -1,
                    Image = _levels[k].Image,
                    SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
                };
            }

            var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = _count, ImageMemoryBarriers = barriers };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
            _fresh = false;
        }
        else
        {
            Barrier(commands, VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit, VkAccessFlags2.ShaderStorageWriteBit);
        }

        var push = new Push { Threshold = Threshold, Knee = Knee, Share = 1f / _count };
        var readSize = _sceneSize;
        var size = BloomChain.Half(_sceneSize);
        bool? bound = null;
        SharedSteps = 0;
        for (var k = 0; k < _count; k++)
        {
            // From exactly twice the size, neighbours' taps fall on the same points, and a group takes them once.
            var shared = !Unshared && readSize.X == size.X * 2 && readSize.Y == size.Y * 2;
            SharedSteps += shared ? 1 : 0;
            if (shared != bound)
            {
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, shared ? _downShared : _down);
                bound = shared;
            }

            push.Size = size;
            push.Texel = new float2(1f / readSize.X, 1f / readSize.Y);
            push.First = k == 0 ? 1u : 0u;
            Dispatch(commands, _sets[k], push);
            Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit);
            readSize = size;
            size = BloomChain.Half(size);
        }

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _up);
        for (var k = _count - 1; k >= 0; k--)
        {
            var levelSize = _levels[k].Size;
            var coarser = k + 1 < _count ? _levels[k + 1].Size : levelSize;
            push.Size = levelSize;
            push.Texel = new float2(1f / coarser.X, 1f / coarser.Y);
            push.First = k + 1 < _count ? 1u : 0u;
            Dispatch(commands, _sets[BloomChain.MaxLevels + k], push);
            if (k > 0)
            {
                Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit);
            }
        }
    }

    private void Dispatch(VkCommandBuffer commands, VkDescriptorSet set, in Push push)
    {
        ref var table = ref _device.PInvoke;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        var constants = push;
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &constants);
        table.vkCmdDispatch.Invoke(commands, (push.Size.X + 7) / 8, (push.Size.Y + 7) / 8, 1);
    }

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

    private void Write(VkDescriptorSet set, VkImageView read, VkImageLayout readLayout, VkImageView written, VkImageView down)
    {
        var infos = stackalloc VkDescriptorImageInfo[3];
        infos[0] = new VkDescriptorImageInfo { Sampler = _sampler, ImageView = read, ImageLayout = readLayout };
        infos[1] = new VkDescriptorImageInfo { ImageView = written, ImageLayout = VkImageLayout.General };
        infos[2] = new VkDescriptorImageInfo { ImageView = down, ImageLayout = VkImageLayout.General };
        var writes = stackalloc VkWriteDescriptorSet[3];
        for (var b = 0; b < 3; b++)
        {
            writes[b] = new VkWriteDescriptorSet
            {
                DstSet = set, DstBinding = b, DescriptorCount = 1,
                DescriptorType = b == 0 ? VkDescriptorType.CombinedImageSampler : VkDescriptorType.StorageImage,
                ImageInfo = &infos[b],
            };
        }

        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 3, writes, 0, null);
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

    private Level CreateLevel(int2 size)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = Format,
            Extent = new VkExtent3D(size.X, size.Y, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit,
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
                Format = Format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        return new Level(image, view, memory, size);
    }

    private void DestroyLevels()
    {
        for (var k = 0; k < _count; k++)
        {
            _device.DestroyImageView(_levels[k].View, null);
            _gpu.Allocator.DestroyImage(_levels[k].Image, _levels[k].Memory);
            _levels[k] = default;
        }

        _count = 0;
        _sceneSize = default;
    }

    private readonly record struct Level(VkImage Image, VkImageView View, VmaAllocation Memory, int2 Size);

    // The shader's push constants (bloom.slang, cbuffer Push).
    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public int2 Size;
        public float2 Texel;
        public uint First;
        public float Threshold;
        public float Knee;
        public float Share;
    }
}
