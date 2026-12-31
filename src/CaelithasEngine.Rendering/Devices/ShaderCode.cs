using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Brutal.VulkanApi;

namespace CaelithasEngine.Rendering.Devices;

// One stage of a pipeline as AMD's driver made it: its machine code as text, the vector registers it takes and the bytes it spills to scratch memory.
internal readonly record struct StageCode(string Name, string Text, int VectorRegisters, long ScratchBytes);

// What an AMD driver makes of every pipeline of a device (VK_AMD_shader_info), for tests: its compiler has faults that no other GPU shows and that lose the
// device or draw nonsense (docs/design/gpu-workarounds.md). Set as RenderingOptions.ShaderCode before the device is made. It stands before the device's own
// functions, so every pass is seen and none knows of it.
//
// One at a time in a process, as Vulkan's functions carry no state. Any thread may make pipelines meanwhile.
internal sealed unsafe class ShaderCode
{
    public const string Extension = "VK_AMD_shader_info";

    private const int Statistics = 0;
    private const int Disassembly = 2;

    private static ShaderCode? _current;

    private readonly Lock _lock = new();
    private readonly List<StageCode> _stages = [];
    private readonly List<(int EntryPoints, string Hash)> _modules = [];
    private VkDevice _device;
    private delegate* unmanaged[Cdecl]<VkDevice, VkPipeline, VkShaderStageFlags, int, nuint*, void*, VkResult> _query;
    private delegate* unmanaged[Cdecl]<VkDevice, VkPipelineCache, int, VkGraphicsPipelineCreateInfo*, VkAllocationCallbacks*, VkPipeline*, VkResult> _createGraphics;
    private delegate* unmanaged[Cdecl]<VkDevice, VkPipelineCache, int, VkComputePipelineCreateInfo*, VkAllocationCallbacks*, VkPipeline*, VkResult> _createCompute;
    private delegate* unmanaged[Cdecl]<VkDevice, VkShaderModuleCreateInfo*, VkAllocationCallbacks*, VkShaderModule*, VkResult> _createModule;

    // Whether the GPU does no work at all: pipelines are made, and every submit fails. For shaders that may lose the device.
    public bool CompilesOnly { get; init; }

    // Called with the device once its functions are replaced, so a test may put its own before them.
    public Action<Device>? Attached { get; init; }

    // Whether the device has the extension. Without it nothing is collected.
    public bool IsSupported => _query != null;

    // Submits refused so far.
    public int Refused { get; private set; }

    public StageCode[] Stages
    {
        get
        {
            lock (_lock)
            {
                return [.. _stages];
            }
        }
    }

    // Each shader module that Vulkan was given, on any device: how many entry points it held, and the SHA-256 of its SPIR-V.
    public (int EntryPoints, string Hash)[] Modules
    {
        get
        {
            lock (_lock)
            {
                return [.. _modules];
            }
        }
    }

    // Once the device is there, before it makes its first pipeline.
    public void Attach(Device device, bool hasExtension)
    {
        ref var table = ref device.PInvoke;
        (_device, _current) = (device.Handle, this);
        _createModule = table.vkCreateShaderModule.Invoke;
        table.vkCreateShaderModule = new VkCreateShaderModule(&CreateModule);
        if (hasExtension)
        {
            _query = (delegate* unmanaged[Cdecl]<VkDevice, VkPipeline, VkShaderStageFlags, int, nuint*, void*, VkResult>)Function(device, "vkGetShaderInfoAMD\0"u8);
            _createGraphics = table.vkCreateGraphicsPipelines.Invoke;
            _createCompute = table.vkCreateComputePipelines.Invoke;
            table.vkCreateGraphicsPipelines = new VkCreateGraphicsPipelines(&CreateGraphics);
            table.vkCreateComputePipelines = new VkCreateComputePipelines(&CreateCompute);
        }

        if (CompilesOnly)
        {
            table.vkQueueSubmit2 = new VkQueueSubmit2(&Refuse);
        }

        Attached?.Invoke(device);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static VkResult CreateModule(VkDevice device, VkShaderModuleCreateInfo* info, VkAllocationCallbacks* allocator, VkShaderModule* module)
    {
        // OpEntryPoint (15) after SPIR-V's five words of header.
        var words = new ReadOnlySpan<uint>(info->Code, (int)(info->CodeSize.Value / sizeof(uint)));
        var entryPoints = 0;
        for (var at = 5; at < words.Length; at += Math.Max(1, (int)(words[at] >> 16)))
        {
            entryPoints += (words[at] & 0xFFFF) == 15 ? 1 : 0;
        }

        lock (_current!._lock)
        {
            _current._modules.Add((entryPoints, Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(words)))));
        }

        return _current._createModule(device, info, allocator, module);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static VkResult CreateGraphics(VkDevice device, VkPipelineCache cache, int count, VkGraphicsPipelineCreateInfo* infos, VkAllocationCallbacks* allocator, VkPipeline* pipelines)
    {
        var code = _current!;
        var result = code._createGraphics(device, cache, count, infos, allocator, pipelines);
        for (var i = 0; i < count && result == VkResult.Success; i++)
        {
            for (var s = 0; s < infos[i].StageCount; s++)
            {
                code.Read(pipelines[i], infos[i].Stages[s], NameOf(infos[i].Stages[infos[i].StageCount - 1]));
            }
        }

        return result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static VkResult CreateCompute(VkDevice device, VkPipelineCache cache, int count, VkComputePipelineCreateInfo* infos, VkAllocationCallbacks* allocator, VkPipeline* pipelines)
    {
        var code = _current!;
        var result = code._createCompute(device, cache, count, infos, allocator, pipelines);
        for (var i = 0; i < count && result == VkResult.Success; i++)
        {
            code.Read(pipelines[i], infos[i].Stage, NameOf(infos[i].Stage));
        }

        return result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static VkResult Refuse(VkQueue queue, int count, VkSubmitInfo2* submits, VkFence fence)
    {
        _current!.Refused++;
        return VkResult.ErrorFeatureNotPresent;
    }

    // A stage's entry point and its specialization constants, by id, which tell its forms apart. A pipeline goes by its last stage's.
    public static string NameOf(in VkPipelineShaderStageCreateInfo stage)
    {
        var name = new StringBuilder(Marshal.PtrToStringUTF8((nint)stage.Name));
        if (stage.SpecializationInfo is var values && values != null)
        {
            for (var i = 0; i < values->MapEntryCount; i++)
            {
                var entry = values->MapEntries[i];
                name.Append(System.Globalization.CultureInfo.InvariantCulture, $" {entry.ConstantID}={*(uint*)((byte*)values->Data + *(int*)&entry.Offset)}");
            }
        }

        return name.ToString();
    }

    private void Read(VkPipeline pipeline, in VkPipelineShaderStageCreateInfo stage, string name)
    {
        // VkShaderStatisticsInfoAMD: the stage and four bytes of padding, the vector and scalar registers, then sizes, the scratch memory's last.
        var statistics = stackalloc ulong[32];
        new Span<ulong>(statistics, 32).Clear();
        nuint size = 32 * sizeof(ulong);
        nuint length = 0;
        if (_query(_device, pipeline, stage.Stage, Statistics, &size, statistics) != VkResult.Success
            || _query(_device, pipeline, stage.Stage, Disassembly, &length, null) != VkResult.Success)
        {
            return;
        }

        var text = new byte[(int)length];
        fixed (byte* start = text)
        {
            if (_query(_device, pipeline, stage.Stage, Disassembly, &length, start) != VkResult.Success)
            {
                return;
            }
        }

        var code = new StageCode($"{name} ({stage.Stage})", Encoding.UTF8.GetString(text), (int)(uint)statistics[1], (long)statistics[4]);
        lock (_lock)
        {
            _stages.Add(code);
        }
    }

    private static void* Function(Device device, ReadOnlySpan<byte> name)
    {
        fixed (byte* start = name)
        {
            return Unsafe.BitCast<PfnVkVoidFunction, nint>(device.PInvoke.vkGetDeviceProcAddr.Invoke(device.Handle, start)) is var found && found != 0 ? (void*)found : null;
        }
    }
}
