using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Timings;

namespace CaelithasEngine.Rendering.Noise;

// The noise parity probe's GPU half (docs/research/gpu-noise.md, section 3): runs engine/shaders/noise-probe.slang over
// points from Procedural's NoiseProbe and reads the words back for NoiseProbe.Grade. Each run is one submit on the
// graphics queue that the calling thread waits for: the renderer runs 64 points at start-up, before the first Frame, and
// tests run 4,096 or time a kind between Frames. Every wait is bounded: a run that outlasts its timeout throws, and its
// buffers stay alive until Dispose finds the fence signalled. The timing pipeline is built at the first Time, and
// timestamps are written only there and only where the queue supports them. Owned by the thread that owns the renderer.
internal sealed unsafe class GpuNoiseProbe : IDisposable
{
    private const int Bindings = 3;
    private const int PushBytes = 2 * sizeof(uint);
    private const int Group = 64;
    private const long DisposeWaitNanoseconds = 1_000_000_000;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ShaderCompiler _compiler;
    private readonly ShaderRequest _timeShader;
    private readonly VkPipelineCache _cache;
    private readonly VkShaderModule[] _modules = new VkShaderModule[2];
    private readonly VkPipeline[] _pipelines = new VkPipeline[2];
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet _set;
    private readonly VkCommandPool _commandPool;
    private readonly VkCommandBuffer _commands;
    private readonly VkFence _fence;
    private readonly VkQueryPool _queries;
    private readonly double _timestampNanoseconds;
    private Buffer[]? _pending;
    private bool _timeBuilt;
    private bool _disposed;

    // Compiles and builds the probe pipeline only; timestamps need GpuTimings.IsSupported.
    public GpuNoiseProbe(GpuDevice gpu, ShaderCompiler compiler, VkPipelineCache cache, GpuTimings timings)
    {
        var (probeShader, timeShader) = Shaders(gpu);
        var probe = Checked(compiler.Compile(probeShader));
        _gpu = gpu;
        _device = gpu.Device;
        _compiler = compiler;
        _timeShader = timeShader;
        _cache = cache;
        _timestampNanoseconds = timings.IsSupported ? timings.TimestampPeriodNanoseconds : 0;
        Floats = probe.Request.Floats;
        try
        {
            ref var table = ref _device.PInvoke;
            var handle = _device.Handle;

            // 0: the setup words, 1: the points, 2: the results.
            var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
            for (var i = 0; i < Bindings; i++)
            {
                bindings[i] = new VkDescriptorSetLayoutBinding
                {
                    Binding = i, DescriptorType = VkDescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit,
                };
            }

            var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = Bindings, Bindings = bindings };
            VkDescriptorSetLayout setLayout;
            GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
            _setLayout = setLayout;

            var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)PushBytes };
            var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
            VkPipelineLayout layout;
            GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
            _layout = layout;

            var size = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = Bindings };
            var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 1, PoolSizeCount = 1, PoolSizes = &size };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
            VkDescriptorSet set;
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
            _set = set;

            Build(0, probe);
            _commandPool = _device.CreateCommandPool(new VkCommandPoolCreateInfo { QueueFamilyIndex = gpu.QueueFamily }, null);
            _commands = _device.AllocateCommandBuffer(new VkCommandBufferAllocateInfo { CommandPool = _commandPool, Level = VkCommandBufferLevel.Primary }).Handle;
            _fence = _device.CreateFence(new VkFenceCreateInfo(), null);
            if (_timestampNanoseconds > 0)
            {
                var queryInfo = new VkQueryPoolCreateInfo { QueryType = VkQueryType.Timestamp, QueryCount = 2 };
                VkQueryPool queries;
                GpuDevice.Check(table.vkCreateQueryPool.Invoke(handle, &queryInfo, null, &queries), "vkCreateQueryPool");
                _queries = queries;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // How the probe shader was compiled: precise, and with denormals kept where the device offers it.
    public ShaderFloats Floats { get; }

    // The probe and timing shaders for a device: denormals are kept only where it offers DenormPreserve for 32 bits.
    public static (ShaderRequest Probe, ShaderRequest Time) Shaders(GpuDevice gpu)
    {
        var floats = KeepsDenormals(gpu) ? ShaderFloats.PreciseKeepDenormals : ShaderFloats.Precise;
        return (new ShaderRequest("engine/shaders/noise-probe.slang", "probeMain") { Floats = floats },
            new ShaderRequest("engine/shaders/noise-probe.slang", "timeMain") { Floats = floats });
    }

    // Whether the device may run the DenormPreserve execution mode on 32-bit floats.
    public static bool KeepsDenormals(GpuDevice gpu)
    {
        var controls = new VkPhysicalDeviceFloatControlsProperties();
        var properties = new VkPhysicalDeviceProperties2 { Next = &controls };
        gpu.Physical.PInvoke.vkGetPhysicalDeviceProperties2.Invoke(gpu.Physical.Handle, &properties);
        return controls.ShaderDenormPreserveFloat32;
    }

    // Runs the first `points` points of the probe set and grades them; throws TimeoutException past `timeout`.
    public NoiseProbeReport Probe(int points, TimeSpan timeout)
    {
        var set = new float4[points];
        NoiseProbe.WritePoints(set);
        var words = new uint[points * NoiseProbe.WordsPerPoint];
        Dispatch(0, set, points, 0, words, timeout);
        return NoiseProbe.Grade(set, words);
    }

    // Times `samples` samples of one kind (noise-probe.slang's timeMain): the GPU nanoseconds of the dispatch, or 0
    // where the queue has no timestamps.
    public double Time(int kind, int samples, TimeSpan timeout)
    {
        if (!_timeBuilt)
        {
            Build(1, Checked(_compiler.Compile(_timeShader)));
            _timeBuilt = true;
        }

        var words = new uint[samples];
        return Dispatch(1, [], samples, (uint)kind, words, timeout);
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
        if (_pending is not null)
        {
            // A run outlasted its timeout. Destroying what the GPU may still use is worse than leaking it.
            var fence = _fence;
            if (_gpu.IsLost || table.vkWaitForFences.Invoke(handle, 1, &fence, true, (nint)DisposeWaitNanoseconds) != VkResult.Success)
            {
                return;
            }

            foreach (var buffer in _pending)
            {
                buffer.Dispose();
            }
        }

        table.vkDestroyQueryPool.Invoke(handle, _queries, null);
        _device.DestroyFence(_fence, null);
        _device.DestroyCommandPool(_commandPool, null);
        foreach (var pipeline in _pipelines)
        {
            table.vkDestroyPipeline.Invoke(handle, pipeline, null);
        }

        foreach (var module in _modules)
        {
            table.vkDestroyShaderModule.Invoke(handle, module, null);
        }

        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
    }

    private static CompiledShader Checked(CompiledShader shader)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's noise probe shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != PushBytes)
        {
            throw new InvalidOperationException(
                $"noise-probe.slang's push constants take {shader.Layout.PushConstantBytes} bytes and GpuNoiseProbe {PushBytes}: make the two layouts match.");
        }

        return shader;
    }

    // Module and pipeline `which` (0 probe, 1 timing) from its shader.
    private void Build(int which, CompiledShader shader)
    {
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
            _modules[which] = module;
        }

        // A module with one entry point names it "main".
        var name = "main\0"u8;
        fixed (byte* entry = name)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _modules[which], Name = entry },
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(table.vkCreateComputePipelines.Invoke(handle, _cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            _pipelines[which] = pipeline;
        }
    }

    // One submit: uploads the setup and points, runs `count` threads of pipeline `which`, copies the results back and
    // waits up to `timeout`. Returns the dispatch's GPU nanoseconds for the timing pipeline, else 0.
    private double Dispatch(int which, ReadOnlySpan<float4> points, int count, uint kind, Span<uint> results, TimeSpan timeout)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_pending is not null)
        {
            throw new InvalidOperationException("An earlier noise probe run never finished: the GPU may be hung.");
        }

        var stamp = which == 1 && _timestampNanoseconds > 0;
        var setup = new Buffer(_gpu, NoiseProbe.SetupWords * sizeof(uint), host: true);
        var input = new Buffer(_gpu, Math.Max(points.Length, 1) * sizeof(float) * 4, host: true);
        var output = new Buffer(_gpu, results.Length * sizeof(uint), host: false);
        var readback = new Buffer(_gpu, results.Length * sizeof(uint), host: true);
        try
        {
            NoiseProbe.WriteSetup(setup.Words(NoiseProbe.SetupWords));
            points.CopyTo(new Span<float4>(input.Mapped, points.Length));
            setup.Flush();
            input.Flush();

            ref var table = ref _device.PInvoke;
            var handle = _device.Handle;
            var infos = stackalloc VkDescriptorBufferInfo[Bindings];
            infos[0] = new VkDescriptorBufferInfo { Buffer = setup.Handle, Range = (Brutal.ByteSize64)setup.Bytes };
            infos[1] = new VkDescriptorBufferInfo { Buffer = input.Handle, Range = (Brutal.ByteSize64)input.Bytes };
            infos[2] = new VkDescriptorBufferInfo { Buffer = output.Handle, Range = (Brutal.ByteSize64)output.Bytes };
            var writes = stackalloc VkWriteDescriptorSet[Bindings];
            for (var i = 0; i < Bindings; i++)
            {
                writes[i] = new VkWriteDescriptorSet { DstSet = _set, DstBinding = i, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageBuffer, BufferInfo = &infos[i] };
            }

            table.vkUpdateDescriptorSets.Invoke(handle, Bindings, writes, 0, null);

            var commands = _commands;
            GpuDevice.Check(table.vkResetCommandPool.Invoke(handle, _commandPool, 0), "vkResetCommandPool");
            var begin = new VkCommandBufferBeginInfo { Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit };
            GpuDevice.Check(table.vkBeginCommandBuffer.Invoke(commands, &begin), "vkBeginCommandBuffer");
            if (stamp)
            {
                table.vkCmdResetQueryPool.Invoke(commands, _queries, 0, 2);
            }

            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _pipelines[which]);
            var set = _set;
            table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
            var push = stackalloc uint[2] { (uint)count, kind };
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, PushBytes, push);
            if (stamp)
            {
                table.vkCmdWriteTimestamp2.Invoke(commands, VkPipelineStageFlags2.AllCommandsBit, _queries, 0);
            }

            table.vkCmdDispatch.Invoke(commands, (count + Group - 1) / Group, 1, 1);
            if (stamp)
            {
                table.vkCmdWriteTimestamp2.Invoke(commands, VkPipelineStageFlags2.AllCommandsBit, _queries, 1);
            }

            var written = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
                DstStageMask = VkPipelineStageFlags2.CopyBit, DstAccessMask = VkAccessFlags2.TransferReadBit,
            };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &written };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
            var region = new VkBufferCopy { Size = (Brutal.ByteSize64)output.Bytes };
            table.vkCmdCopyBuffer.Invoke(commands, output.Handle, readback.Handle, 1, &region);

            // A fence makes device writes available to the device only: the host read needs its own barrier.
            var copied = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
            };
            dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &copied };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
            GpuDevice.Check(table.vkEndCommandBuffer.Invoke(commands), "vkEndCommandBuffer");

            var buffer = new VkCommandBufferSubmitInfo { CommandBuffer = commands };
            var submit = new VkSubmitInfo2 { CommandBufferInfoCount = 1, CommandBufferInfos = &buffer };
            var fence = _fence;
            _gpu.CheckDevice(table.vkQueueSubmit2.Invoke(_gpu.Queue.Handle, 1, &submit, fence), "vkQueueSubmit2");
            var waited = table.vkWaitForFences.Invoke(handle, 1, &fence, true, (nint)(timeout.TotalMilliseconds * 1e6));
            if (waited == VkResult.Timeout)
            {
                _pending = [readback, output, input, setup];
                throw new TimeoutException($"The noise probe took over {timeout.TotalSeconds:0.#} s: the GPU may be hung.");
            }

            _gpu.CheckDevice(waited, "vkWaitForFences");
            GpuDevice.Check(table.vkResetFences.Invoke(handle, 1, &fence), "vkResetFences");

            readback.Invalidate();
            new ReadOnlySpan<uint>(readback.Mapped, results.Length).CopyTo(results);
            if (!stamp)
            {
                return 0;
            }

            var stamps = stackalloc ulong[2];
            var stamped = table.vkGetQueryPoolResults.Invoke(
                handle, _queries, 0, 2, (nuint)(2 * sizeof(ulong)), stamps, (Brutal.ByteSize64)sizeof(ulong), VkQueryResultFlags._64Bit);
            return stamped == VkResult.Success && stamps[1] >= stamps[0] ? (stamps[1] - stamps[0]) * _timestampNanoseconds : 0;
        }
        finally
        {
            if (_pending is null)
            {
                readback.Dispose();
                output.Dispose();
                input.Dispose();
                setup.Dispose();
            }
        }
    }

    // A storage buffer: host-visible and mapped, or device-local.
    private sealed class Buffer : IDisposable
    {
        private readonly GpuDevice _gpu;
        private readonly VmaAllocation _memory;

        public Buffer(GpuDevice gpu, int bytes, bool host)
        {
            _gpu = gpu;
            Bytes = Math.Max(bytes, 16);
            var info = new VkBufferCreateInfo
            {
                Size = (Brutal.ByteSize64)Bytes,
                Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferSrcBit | VkBufferUsageFlags.TransferDstBit,
                SharingMode = VkSharingMode.Exclusive,
            };
            var allocation = host
                ? new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto, Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit }
                : new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
            GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out var handle, out _memory, out var allocated), "vmaCreateBuffer");
            Handle = handle;
            Mapped = host ? allocated.PMappedData : null;
        }

        public VkBuffer Handle { get; }

        public int Bytes { get; }

        public void* Mapped { get; }

        public Span<uint> Words(int count) => new(Mapped, count);

        public void Flush() =>
            GpuDevice.Check(_gpu.Allocator.FlushAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)(nuint)Bytes), "vmaFlushAllocation");

        public void Invalidate() =>
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)(nuint)Bytes), "vmaInvalidateAllocation");

        public void Dispose() => _gpu.Allocator.DestroyBuffer(Handle, _memory);
    }
}
