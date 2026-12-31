using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Exposures;

// Auto exposure (docs/design/exposure.md). The "exposure" pass (compute, RenderPhase.PostProcess, engine/shaders/
// exposure.slang) zeroes the frame slot's histogram, counts the Scene Target into it and copies it into the slot's
// host-visible buffer: the atomics stay in device memory, since over PCIe to host memory they cost 0.16 ms at 1440p.
// When the slot comes round again its fence has signalled: Collect meters it with the EV100 that Frame was drawn at
// (ExposureMeter) and adapts Ev100 by the time since the last Collect, on the app's clock. The renderer pre-exposes the
// next Frame with Ev100. The Frame never waits, and nothing allocates. Owned by the main thread.
internal sealed unsafe class ExposurePass : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/exposure.slang", "histogramMain");

    private const int Slots = Swapchain.FramesInFlight;
    // The bins, then the open light as float bits (exposure.slang).
    private const int Bytes = (ExposureMeter.Bins + 1) * sizeof(uint);

    // Each group counts 32 x 32 pixels: 16 x 16 threads of 2 x 2.
    private const int GroupPixels = 32;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly TimeProvider _time;
    private readonly GraphResource _scene;
    private readonly GraphResource _depth;
    private readonly VkShaderModule _module;
    private readonly VkSampler _sampler;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _pipeline;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[Slots];
    private readonly VkBuffer[] _counts = new VkBuffer[Slots];
    private readonly VmaAllocation[] _countsMemory = new VmaAllocation[Slots];
    private readonly VkBuffer[] _buffers = new VkBuffer[Slots];
    private readonly VmaAllocation[] _memory = new VmaAllocation[Slots];
    private readonly nint[] _mapped = new nint[Slots];
    private readonly bool[] _pending = new bool[Slots];
    private readonly double[] _drawnAt = new double[Slots];
    private readonly double[] _sunAltitude = new double[Slots];
    private long _collected;
    private bool _hasDepth;
    private bool _disposed;

    public ExposurePass(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, GraphResource scene, GraphResource depth, TimeProvider time)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's exposure shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"exposure.slang's push constants take {shader.Layout.PushConstantBytes} bytes and ExposurePass {sizeof(Push)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        _time = time;
        _scene = scene;
        _depth = depth;
        _collected = time.GetTimestamp();

        // A throw part way destroys what was made: Vulkan and VMA ignore the null handles not made yet.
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

            // 0: the Post Target, sampled; 1: the slot's histogram; 2: the depth, sampled.
            var bindings = stackalloc VkDescriptorSetLayoutBinding[3];
            bindings[0] = new VkDescriptorSetLayoutBinding
            {
                Binding = 0, DescriptorType = VkDescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit,
            };
            bindings[1] = bindings[0] with { Binding = 1, DescriptorType = VkDescriptorType.StorageBuffer };
            bindings[2] = bindings[0] with { Binding = 2 };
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
            sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 2 * Slots };
            sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = Slots };
            var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = Slots, PoolSizeCount = 2, PoolSizes = sizes };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;

            // A module with one entry point names it "main".
            var name = "main\0"u8;
            fixed (byte* entry = name)
            {
                var info = new VkComputePipelineCreateInfo
                {
                    Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _module, Name = entry },
                    Layout = _layout,
                };
                VkPipeline pipeline;
                GpuDevice.Check(table.vkCreateComputePipelines.Invoke(handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
                _pipeline = pipeline;
            }

            for (var slot = 0; slot < Slots; slot++)
            {
                var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
                VkDescriptorSet set;
                GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
                _sets[slot] = set;

                var countsInfo = new VkBufferCreateInfo
                {
                    Size = (Brutal.ByteSize64)Bytes,
                    Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit | VkBufferUsageFlags.TransferSrcBit,
                    SharingMode = VkSharingMode.Exclusive,
                };
                var deviceLocal = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
                GpuDevice.Check(_gpu.Allocator.CreateBuffer(countsInfo, deviceLocal, out var counts, out var countsMemory, out _), "vmaCreateBuffer");
                (_counts[slot], _countsMemory[slot]) = (counts, countsMemory);

                var bufferInfo = countsInfo with { Usage = VkBufferUsageFlags.TransferDstBit };
                var allocation = new VmaAllocationCreateInfo
                {
                    Usage = VmaMemoryUsage.Auto,
                    Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
                };
                GpuDevice.Check(_gpu.Allocator.CreateBuffer(bufferInfo, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
                (_buffers[slot], _memory[slot], _mapped[slot]) = (buffer, memory, (nint)allocated.PMappedData);

                var histogram = new VkDescriptorBufferInfo { Buffer = counts, Range = (Brutal.ByteSize64)Bytes };
                var write = new VkWriteDescriptorSet
                {
                    DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageBuffer, BufferInfo = &histogram,
                };
                table.vkUpdateDescriptorSets.Invoke(handle, 1, &write, 0, null);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // How the exposure follows the scene; the renderer sets it.
    public AutoExposure Settings { get; set; } = new();

    // Whether a View took a local light, which a night is then exposed for: not one behind the horizon.
    public bool HasLocalLights { get; set; }

    // PostEffects.HoldColorStops: from where the Scene Target has local light pressed.
    public double HoldColorStops { get; set; }

    // The adapted exposure, which the renderer pre-exposes the next Frame with.
    public double Ev100 { get; set; }

    // The EV100 this Frame is drawn at; the renderer sets it before the plan runs.
    public double FrameEv100 { get; set; }

    // The Atmosphere that lights the first View, whose sky ambient names the open light, and its sun's altitude the curve; null without one. The renderer
    // sets it before the plan runs.
    public AtmospherePass? OpenLight { get; set; }

    // Records the pass: the PassRecorder the graph calls, with this pass as the state.
    public static void Record(in PassContext pass) => ((ExposurePass)pass.State!).RecordInto(pass);

    // Points both slots' descriptors at the bound Post Target and depth. The GPU is idle. Without a View nothing writes the
    // depth: every pixel then counts alike, and the Post Target stands in for the unread descriptor.
    public void Bind(GraphImages images, bool hasDepth)
    {
        _hasDepth = hasDepth;
        var infos = stackalloc VkDescriptorImageInfo[2];
        infos[0] = new VkDescriptorImageInfo { Sampler = _sampler, ImageView = images.View(_scene), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[1] = hasDepth ? infos[0] with { ImageView = images.SampledView(_depth) } : infos[0];
        var writes = stackalloc VkWriteDescriptorSet[2];
        for (var slot = 0; slot < Slots; slot++)
        {
            writes[0] = new VkWriteDescriptorSet
            {
                DstSet = _sets[slot], DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = infos,
            };
            writes[1] = writes[0] with { DstBinding = 2, ImageInfo = infos + 1 };
            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 2, writes, 0, null);
        }
    }

    // After the slot's fence: meters what it counted and adapts towards it.
    [HotPath]
    public void Collect(int slot)
    {
        var now = _time.GetTimestamp();
        var seconds = _time.GetElapsedTime(_collected, now).TotalSeconds;
        _collected = now;
        var settings = Settings;
        if (_pending[slot])
        {
            _pending[slot] = false;
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory[slot], (Brutal.ByteSize)0, (Brutal.ByteSize)(nuint)Bytes), "vmaInvalidateAllocation");
            var histogram = new ReadOnlySpan<uint>((void*)_mapped[slot], ExposureMeter.Bins);
            var open = BitConverter.UInt32BitsToSingle(((uint*)_mapped[slot])[ExposureMeter.Bins]);
            if (ExposureMeter.TryMeter(histogram, _drawnAt[slot], settings, open, HasLocalLights && OpenLight is not null, out var target, HoldColorStops, _sunAltitude[slot]))
            {
                Ev100 = ExposureMeter.Adapt(Ev100, target, seconds, settings);
                return;
            }
        }

        // Nothing metered: still keep within the clamp, which may have changed.
        Ev100 = ExposureMeter.Adapt(Ev100, Math.Clamp(Ev100, settings.MinEv100, settings.MaxEv100), seconds, settings);
    }

    // The GPU is idle: forgets what Frames in flight counted, so a new plan starts clean.
    public void Reset()
    {
        Array.Clear(_pending);
        _collected = _time.GetTimestamp();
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
        for (var slot = 0; slot < Slots; slot++)
        {
            _gpu.Allocator.DestroyBuffer(_buffers[slot], _memory[slot]);
            _gpu.Allocator.DestroyBuffer(_counts[slot], _countsMemory[slot]);
        }

        table.vkDestroyPipeline.Invoke(handle, _pipeline, null);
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
        var slot = pass.Slot;
        var counts = _counts[slot];
        table.vkCmdFillBuffer.Invoke(commands, counts, (Brutal.ByteSize64)0, (Brutal.ByteSize64)Bytes, 0);

        // The fill is a transfer write the shader's atomics read and write; the sky-ambient pass wrote the open light.
        var cleared = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ClearBit | VkPipelineStageFlags2.CopyBit | VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit | VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit, DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &cleared };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var size = pass.Images.Size(_scene);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _pipeline);
        var set = _sets[slot];
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        var atmosphere = OpenLight;
        var push = new Push
        {
            Size = size, Open = atmosphere?.AmbientAddress(slot, 0) ?? _gpu.Zeros, HasOpen = atmosphere is null ? 0u : 1u,
            SkyWeight = _hasDepth ? (uint)Math.Round(Settings.SkyWeight * ExposureMeter.Weight) : ExposureMeter.Weight,
        };
        _gpu.CheckAddresses(push);
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
        table.vkCmdDispatch.Invoke(commands, (size.X + GroupPixels - 1) / GroupPixels, (size.Y + GroupPixels - 1) / GroupPixels, 1);

        var counted = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.CopyBit, DstAccessMask = VkAccessFlags2.TransferReadBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &counted };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        var region = new VkBufferCopy { Size = (Brutal.ByteSize64)Bytes };
        table.vkCmdCopyBuffer.Invoke(commands, counts, _buffers[slot], 1, &region);

        // A fence makes device writes available to the device only: the host read needs its own barrier.
        var copied = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &copied };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        _pending[slot] = true;
        _drawnAt[slot] = FrameEv100;
        _sunAltitude[slot] = atmosphere?.SunAltitude(0) ?? 0;
    }

    // exposure.slang's push constants.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Push : IAddressRecord
    {
        public int2 Size;
        public ulong Open;
        public uint HasOpen;
        public uint SkyWeight;

        public readonly string? NullAddress =>
            Open == 0 ? nameof(Open) : null;
    }
}
