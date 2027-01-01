using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Tests.Devices;

/// <summary>Writes down every pipeline a device makes, as Vulkan gets it, and makes them again on another device (docs/design/gpu-tests.md).</summary>
/// <remarks>
/// AMD's driver compiles for a "null device" without a chip, but the engine can't start on one, which has no surface. So CI records on its software renderer,
/// and a development machine compiles the recording. Each pipeline is there once, with its layout and the SPIR-V of its stages. What the engine doesn't use
/// yet, such as another structure in a <c>Next</c> chain, throws when it is recorded, so nothing is left out in silence.
/// <para>One at a time in a process, as Vulkan's functions carry no state.</para>
/// </remarks>
internal sealed unsafe class PipelineRecording
{
    private const byte SetLayout = 1;
    private const byte Layout = 2;
    private const byte Module = 3;
    private const byte Compute = 4;
    private const byte Graphics = 5;
    private const byte Extra = 6;

    private static PipelineRecording? _current;

    private readonly Lock _lock = new();
    private readonly List<(byte Kind, byte[] Body)> _entries = [];
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private readonly Dictionary<VkDescriptorSetLayout, int> _setLayouts = [];
    private readonly Dictionary<VkPipelineLayout, int> _layouts = [];
    private readonly Dictionary<VkShaderModule, string> _modules = [];
    private int _setLayoutCount;
    private int _layoutCount;
    private Exception? _failure;
    private delegate* unmanaged[Cdecl]<VkDevice, VkDescriptorSetLayoutCreateInfo*, VkAllocationCallbacks*, VkDescriptorSetLayout*, VkResult> _createSetLayout;
    private delegate* unmanaged[Cdecl]<VkDevice, VkPipelineLayoutCreateInfo*, VkAllocationCallbacks*, VkPipelineLayout*, VkResult> _createLayout;
    private delegate* unmanaged[Cdecl]<VkDevice, VkShaderModuleCreateInfo*, VkAllocationCallbacks*, VkShaderModule*, VkResult> _createModule;
    private delegate* unmanaged[Cdecl]<VkDevice, VkPipelineCache, int, VkGraphicsPipelineCreateInfo*, VkAllocationCallbacks*, VkPipeline*, VkResult> _createGraphics;
    private delegate* unmanaged[Cdecl]<VkDevice, VkPipelineCache, int, VkComputePipelineCreateInfo*, VkAllocationCallbacks*, VkPipeline*, VkResult> _createCompute;

    /// <summary>The pipelines written down so far.</summary>
    public int Count { get; private set; }

    /// <summary>Puts the recording before the device's own functions; pass it as <see cref="ShaderCode.Attached"/>.</summary>
    public void Attach(Device device)
    {
        ref var table = ref device.PInvoke;
        _current = this;
        _createSetLayout = table.vkCreateDescriptorSetLayout.Invoke;
        _createLayout = table.vkCreatePipelineLayout.Invoke;
        _createModule = table.vkCreateShaderModule.Invoke;
        _createGraphics = table.vkCreateGraphicsPipelines.Invoke;
        _createCompute = table.vkCreateComputePipelines.Invoke;
        table.vkCreateDescriptorSetLayout = new VkCreateDescriptorSetLayout(&CreateSetLayout);
        table.vkCreatePipelineLayout = new VkCreatePipelineLayout(&CreateLayout);
        table.vkCreateShaderModule = new VkCreateShaderModule(&CreateModule);
        table.vkCreateGraphicsPipelines = new VkCreateGraphicsPipelines(&CreateGraphics);
        table.vkCreateComputePipelines = new VkCreateComputePipelines(&CreateCompute);
    }

    /// <summary>The recording so far, for <see cref="Replay"/>.</summary>
    /// <exception cref="InvalidOperationException">Something couldn't be written down.</exception>
    public byte[] ToArray()
    {
        lock (_lock)
        {
            if (_failure is not null)
            {
                throw new InvalidOperationException("The recording has a gap.", _failure);
            }

            using var file = new MemoryStream();
            using var writer = new BinaryWriter(file);
            foreach (var (kind, body) in _entries)
            {
                writer.Write(kind);
                writer.Write(body.Length);
                writer.Write(body);
            }

            return file.ToArray();
        }
    }

    /// <summary>The recording with a note of which modules, by SHA-256, belong to a test and not to the engine.</summary>
    public static byte[] WithExtras(byte[] recording, IEnumerable<string> modules) =>
        [.. recording, .. modules.SelectMany(module => (byte[])[Extra, .. BitConverter.GetBytes(SHA256.HashSizeInBytes), .. Convert.FromHexString(module)])];

    /// <summary>The recording with each pipeline of one shader once more, made of another form of it that this device doesn't take but another may.</summary>
    /// <param name="recording">What <see cref="ToArray"/> gave.</param>
    /// <param name="module">The recorded form's SPIR-V, by SHA-256.</param>
    /// <param name="spirv">The other form's.</param>
    public static byte[] WithForm(byte[] recording, string module, ReadOnlySpan<byte> spirv)
    {
        // A pipeline names its modules by their hashes, which are all of one length.
        var (from, to) = (Encoding.UTF8.GetBytes(module), Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(spirv))));
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write(recording);
        Write(Module, spirv);
        foreach (var (kind, body) in Entries(recording).Where(entry => entry.Kind is Compute or Graphics))
        {
            var isOf = false;
            for (int at; (at = body.AsSpan().IndexOf(from)) >= 0; isOf = true)
            {
                to.CopyTo(body, at);
            }

            if (isOf)
            {
                Write(kind, body);
            }
        }

        return file.ToArray();

        void Write(byte kind, ReadOnlySpan<byte> body)
        {
            writer.Write(kind);
            writer.Write(body.Length);
            writer.Write(body);
        }
    }

    /// <summary>The SHA-256 of each stage's SPIR-V in a recording, without those noted as a test's own.</summary>
    public static HashSet<string> ModulesOf(byte[] recording)
    {
        var (found, extras) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        foreach (var (kind, body) in Entries(recording))
        {
            if (kind == Module)
            {
                found.Add(Convert.ToHexString(SHA256.HashData(body)));
            }
            else if (kind == Extra)
            {
                extras.Add(Convert.ToHexString(body));
            }
        }

        found.ExceptWith(extras);
        return found;
    }

    /// <summary>Each pipeline's stages in a recording: the SHA-256 of the SPIR-V, and the value it gives to each specialization constant, by id.</summary>
    public static List<(string Module, Dictionary<int, uint> Constants)> StagesOf(byte[] recording)
    {
        var found = new List<(string, Dictionary<int, uint>)>();
        foreach (var (kind, body) in Entries(recording))
        {
            using var tape = new Tape(new BinaryReader(new MemoryStream(body)));
            var modules = new List<string>();
            if (kind == Compute)
            {
                var compute = new VkComputePipelineCreateInfo();
                Follow(tape, ref compute, _ => default, Seen);
                found.Add((modules[0], Constants(compute.Stage)));
            }
            else if (kind == Graphics)
            {
                var graphics = new VkGraphicsPipelineCreateInfo();
                Follow(tape, ref graphics, _ => default, Seen);
                for (var s = 0; s < graphics.StageCount; s++)
                {
                    found.Add((modules[s], Constants(graphics.Stages[s])));
                }
            }

            VkShaderModule Seen(string hash)
            {
                modules.Add(hash);
                return default;
            }
        }

        return found;

        static Dictionary<int, uint> Constants(in VkPipelineShaderStageCreateInfo stage)
        {
            var values = new Dictionary<int, uint>();
            for (var i = 0; stage.SpecializationInfo != null && i < stage.SpecializationInfo->MapEntryCount; i++)
            {
                var entry = stage.SpecializationInfo->MapEntries[i];
                values.Add(entry.ConstantID, *(uint*)((byte*)stage.SpecializationInfo->Data + *(int*)&entry.Offset));
            }

            return values;
        }
    }

    /// <summary>Makes every pipeline of a recording on a device, one after another, without a pipeline cache.</summary>
    /// <param name="recording">What <see cref="ToArray"/> gave.</param>
    /// <param name="device">The device; it draws nothing.</param>
    /// <param name="starts">Called with each pipeline's number and entry points before it is made, so that a log names the one a driver falls over.</param>
    /// <returns>The pipelines and stages that were made, and those the driver refused.</returns>
    public static (int Pipelines, int Stages, List<string> Refused) Replay(byte[] recording, Device device, Action<string> starts)
    {
        ref var table = ref device.PInvoke;
        var (sets, layouts, modules) = (new List<VkDescriptorSetLayout>(), new List<VkPipelineLayout>(), new Dictionary<string, byte[]>(StringComparer.Ordinal));
        var (pipelines, stages, refused) = (0, 0, new List<string>());
        foreach (var (kind, body) in Entries(recording))
        {
            using var tape = new Tape(new BinaryReader(new MemoryStream(body)));
            switch (kind)
            {
                case SetLayout:
                    var set = new VkDescriptorSetLayoutCreateInfo();
                    Follow(tape, ref set);
                    VkDescriptorSetLayout setLayout;
                    GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(device.Handle, &set, null, &setLayout), "vkCreateDescriptorSetLayout");
                    sets.Add(setLayout);
                    break;
                case Layout:
                    var info = new VkPipelineLayoutCreateInfo();
                    Follow(tape, ref info, number => sets[number], null);
                    VkPipelineLayout layout;
                    GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(device.Handle, &info, null, &layout), "vkCreatePipelineLayout");
                    layouts.Add(layout);
                    break;
                case Extra:
                    break;
                case Module:
                    modules.Add(Convert.ToHexString(SHA256.HashData(body)), body);
                    break;
                default:
                    var made = new List<VkShaderModule>();
                    var names = new List<string>();
                    VkPipeline pipeline;
                    VkResult result;
                    if (kind == Compute)
                    {
                        var compute = new VkComputePipelineCreateInfo();
                        Follow(tape, ref compute, Layouts, Modules);
                        names.Add(ShaderCode.NameOf(compute.Stage));
                        starts($"{pipelines + refused.Count}: {names[0]}");
                        result = table.vkCreateComputePipelines.Invoke(device.Handle, default, 1, &compute, null, &pipeline);
                    }
                    else
                    {
                        var graphics = new VkGraphicsPipelineCreateInfo();
                        Follow(tape, ref graphics, Layouts, Modules);
                        for (var s = 0; s < graphics.StageCount; s++)
                        {
                            names.Add(ShaderCode.NameOf(graphics.Stages[s]));
                        }

                        starts($"{pipelines + refused.Count}: {string.Join(", ", names)}");
                        result = table.vkCreateGraphicsPipelines.Invoke(device.Handle, default, 1, &graphics, null, &pipeline);
                    }

                    foreach (var module in made)
                    {
                        table.vkDestroyShaderModule.Invoke(device.Handle, module, null);
                    }

                    if (result != VkResult.Success)
                    {
                        refused.Add($"{string.Join(", ", names)}: {result}");
                        break;
                    }

                    table.vkDestroyPipeline.Invoke(device.Handle, pipeline, null);
                    pipelines++;
                    stages += names.Count;
                    break;

                    VkPipelineLayout Layouts(int number) => layouts[number];

                    VkShaderModule Modules(string hash)
                    {
                        fixed (byte* code = modules[hash])
                        {
                            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)modules[hash].Length, Code = (int*)code };
                            VkShaderModule module;
                            GpuDevice.Check(device.PInvoke.vkCreateShaderModule.Invoke(device.Handle, &info, null, &module), "vkCreateShaderModule");
                            made.Add(module);
                            return module;
                        }
                    }
            }
        }

        foreach (var layout in layouts)
        {
            table.vkDestroyPipelineLayout.Invoke(device.Handle, layout, null);
        }

        foreach (var set in sets)
        {
            table.vkDestroyDescriptorSetLayout.Invoke(device.Handle, set, null);
        }

        return (pipelines, stages, refused);
    }

    private static string NameOf(in VkPipelineShaderStageCreateInfo stage) => Marshal.PtrToStringUTF8((nint)stage.Name) ?? "";

    private static IEnumerable<(byte Kind, byte[] Body)> Entries(byte[] recording)
    {
        using var reader = new BinaryReader(new MemoryStream(recording));
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var kind = reader.ReadByte();
            yield return (kind, reader.ReadBytes(reader.ReadInt32()));
        }
    }

    // Each module and pipeline once. Returns whether it is new. Layouts are told apart by number, so each of them is kept.
    private bool Add(byte kind, byte[] body)
    {
        var isNew = _known.Add($"{kind} {Convert.ToHexString(SHA256.HashData(body))}");
        if (isNew)
        {
            _entries.Add((kind, body));
        }

        return isNew;
    }

    // Vulkan's functions are called from native code's side, where an exception would end the process: it waits for ToArray.
    private static void Record(Action<PipelineRecording> write)
    {
        var recording = _current!;
        lock (recording._lock)
        {
            try
            {
                write(recording);
            }
#pragma warning disable CA1031 // It is thrown again by ToArray.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                recording._failure ??= exception;
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static VkResult CreateSetLayout(VkDevice device, VkDescriptorSetLayoutCreateInfo* info, VkAllocationCallbacks* allocator, VkDescriptorSetLayout* layout)
    {
        var result = _current!._createSetLayout(device, info, allocator, layout);
        if (result == VkResult.Success)
        {
            Record(recording =>
            {
                using var tape = new Tape();
                Follow(tape, ref *info);
                recording._entries.Add((SetLayout, tape.ToArray()));
                recording._setLayouts[*layout] = recording._setLayoutCount++;
            });
        }

        return result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static VkResult CreateLayout(VkDevice device, VkPipelineLayoutCreateInfo* info, VkAllocationCallbacks* allocator, VkPipelineLayout* layout)
    {
        var result = _current!._createLayout(device, info, allocator, layout);
        if (result == VkResult.Success)
        {
            Record(recording =>
            {
                using var tape = new Tape();
                Follow(tape, ref *info, null, set => recording._setLayouts[set]);
                recording._entries.Add((Layout, tape.ToArray()));
                recording._layouts[*layout] = recording._layoutCount++;
            });
        }

        return result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static VkResult CreateModule(VkDevice device, VkShaderModuleCreateInfo* info, VkAllocationCallbacks* allocator, VkShaderModule* module)
    {
        var result = _current!._createModule(device, info, allocator, module);
        if (result == VkResult.Success)
        {
            Record(recording =>
            {
                var spirv = new ReadOnlySpan<byte>(info->Code, (int)info->CodeSize.Value).ToArray();
                recording.Add(Module, spirv);
                recording._modules[*module] = Convert.ToHexString(SHA256.HashData(spirv));
            });
        }

        return result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static VkResult CreateGraphics(VkDevice device, VkPipelineCache cache, int count, VkGraphicsPipelineCreateInfo* infos, VkAllocationCallbacks* allocator, VkPipeline* pipelines)
    {
        Record(recording =>
        {
            for (var i = 0; i < count; i++)
            {
                using var tape = new Tape { LayoutNumbers = recording._layouts, ModuleHashes = recording._modules };
                Follow(tape, ref infos[i], null, null);
                recording.Count += recording.Add(Graphics, tape.ToArray()) ? 1 : 0;
            }
        });
        return _current!._createGraphics(device, cache, count, infos, allocator, pipelines);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static VkResult CreateCompute(VkDevice device, VkPipelineCache cache, int count, VkComputePipelineCreateInfo* infos, VkAllocationCallbacks* allocator, VkPipeline* pipelines)
    {
        Record(recording =>
        {
            for (var i = 0; i < count; i++)
            {
                using var tape = new Tape { LayoutNumbers = recording._layouts, ModuleHashes = recording._modules };
                Follow(tape, ref infos[i], null, null);
                recording.Count += recording.Add(Compute, tape.ToArray()) ? 1 : 0;
            }
        });
        return _current!._createCompute(device, cache, count, infos, allocator, pipelines);
    }

    // The structures, field by field, the same way for writing and reading: the tape does one or the other.
    private static void Follow(Tape tape, ref VkDescriptorSetLayoutCreateInfo info)
    {
        tape.Value(ref info.Flags);
        tape.Value(ref info.BindingCount);
        info.Bindings = tape.Values(info.Bindings, info.BindingCount);
        for (var i = 0; i < info.BindingCount; i++)
        {
            Unused(info.Bindings[i].ImmutableSamplers == null, "a fixed sampler");
        }

        var flags = tape.One((VkDescriptorSetLayoutBindingFlagsCreateInfo*)tape.Chain(info.Next, VkStructureType.DescriptorSetLayoutBindingFlagsCreateInfo));
        info.Next = flags;
        if (flags != null)
        {
            tape.Value(ref flags->BindingCount);
            flags->BindingFlags = tape.Values(flags->BindingFlags, flags->BindingCount);
        }
    }

    private static void Follow(Tape tape, ref VkPipelineLayoutCreateInfo info, Func<int, VkDescriptorSetLayout>? setOf, Func<VkDescriptorSetLayout, int>? numberOf)
    {
        Unused(info.Next == null, "a chain on a pipeline layout");
        tape.Value(ref info.Flags);
        tape.Value(ref info.SetLayoutCount);
        info.SetLayouts = tape.Reads ? tape.New<VkDescriptorSetLayout>(info.SetLayoutCount) : info.SetLayouts;
        for (var i = 0; i < info.SetLayoutCount; i++)
        {
            var number = tape.Reads ? 0 : numberOf!(info.SetLayouts[i]);
            tape.Value(ref number);
            if (tape.Reads)
            {
                info.SetLayouts[i] = setOf!(number);
            }
        }

        tape.Value(ref info.PushConstantRangeCount);
        info.PushConstantRanges = tape.Values(info.PushConstantRanges, info.PushConstantRangeCount);
    }

    private static void Follow(Tape tape, ref VkComputePipelineCreateInfo info, Func<int, VkPipelineLayout>? layoutOf, Func<string, VkShaderModule>? moduleOf)
    {
        Unused(info.Next == null, "a chain on a compute pipeline");
        tape.Value(ref info.Flags);
        Follow(tape, ref info.Layout, layoutOf);
        Follow(tape, ref info.Stage, moduleOf);
    }

    private static void Follow(Tape tape, ref VkGraphicsPipelineCreateInfo info, Func<int, VkPipelineLayout>? layoutOf, Func<string, VkShaderModule>? moduleOf)
    {
        Unused(info.TessellationState == null, "tessellation");
        tape.Value(ref info.Flags);
        Follow(tape, ref info.Layout, layoutOf);
        tape.Value(ref info.StageCount);
        info.Stages = tape.Reads ? tape.New<VkPipelineShaderStageCreateInfo>(info.StageCount) : info.Stages;
        for (var i = 0; i < info.StageCount; i++)
        {
            Follow(tape, ref info.Stages[i], moduleOf);
        }

        var rendering = tape.One((VkPipelineRenderingCreateInfo*)tape.Chain(info.Next, VkStructureType.PipelineRenderingCreateInfo));
        info.Next = rendering;
        if (rendering != null)
        {
            tape.Value(ref rendering->ViewMask);
            tape.Value(ref rendering->ColorAttachmentCount);
            rendering->ColorAttachmentFormats = tape.Values(rendering->ColorAttachmentFormats, rendering->ColorAttachmentCount);
            tape.Value(ref rendering->DepthAttachmentFormat);
            tape.Value(ref rendering->StencilAttachmentFormat);
        }

        var vertices = info.VertexInputState = tape.One(info.VertexInputState);
        if (vertices != null)
        {
            Unused(vertices->Next == null, "a chain on the vertex input");
            tape.Value(ref vertices->VertexBindingDescriptionCount);
            vertices->VertexBindingDescriptions = tape.Values(vertices->VertexBindingDescriptions, vertices->VertexBindingDescriptionCount);
            tape.Value(ref vertices->VertexAttributeDescriptionCount);
            vertices->VertexAttributeDescriptions = tape.Values(vertices->VertexAttributeDescriptions, vertices->VertexAttributeDescriptionCount);
        }

        var assembly = info.InputAssemblyState = tape.One(info.InputAssemblyState);
        if (assembly != null)
        {
            tape.Value(ref assembly->Topology);
            tape.Value(ref assembly->PrimitiveRestartEnable);
        }

        var viewport = info.ViewportState = tape.One(info.ViewportState);
        if (viewport != null)
        {
            tape.Value(ref viewport->ViewportCount);
            viewport->Viewports = tape.Values(viewport->Viewports, viewport->ViewportCount);
            tape.Value(ref viewport->ScissorCount);
            viewport->Scissors = tape.Values(viewport->Scissors, viewport->ScissorCount);
        }

        var raster = info.RasterizationState = tape.One(info.RasterizationState);
        if (raster != null)
        {
            Unused(raster->Next == null, "a chain on the rasterization");
            tape.Value(ref raster->DepthClampEnable);
            tape.Value(ref raster->RasterizerDiscardEnable);
            tape.Value(ref raster->PolygonMode);
            tape.Value(ref raster->CullMode);
            tape.Value(ref raster->FrontFace);
            tape.Value(ref raster->DepthBiasEnable);
            tape.Value(ref raster->DepthBiasConstantFactor);
            tape.Value(ref raster->DepthBiasClamp);
            tape.Value(ref raster->DepthBiasSlopeFactor);
            tape.Value(ref raster->LineWidth);
        }

        var samples = info.MultisampleState = tape.One(info.MultisampleState);
        if (samples != null)
        {
            Unused(samples->SampleMask == null && samples->Next == null, "a sample mask or a chain on the samples");
            tape.Value(ref samples->RasterizationSamples);
            tape.Value(ref samples->SampleShadingEnable);
            tape.Value(ref samples->MinSampleShading);
            tape.Value(ref samples->AlphaToCoverageEnable);
            tape.Value(ref samples->AlphaToOneEnable);
        }

        var depth = info.DepthStencilState = tape.One(info.DepthStencilState);
        if (depth != null)
        {
            tape.Value(ref depth->DepthTestEnable);
            tape.Value(ref depth->DepthWriteEnable);
            tape.Value(ref depth->DepthCompareOp);
            tape.Value(ref depth->DepthBoundsTestEnable);
            tape.Value(ref depth->StencilTestEnable);
            tape.Value(ref depth->Front);
            tape.Value(ref depth->Back);
            tape.Value(ref depth->MinDepthBounds);
            tape.Value(ref depth->MaxDepthBounds);
        }

        var blend = info.ColorBlendState = tape.One(info.ColorBlendState);
        if (blend != null)
        {
            Unused(blend->Next == null, "a chain on the blending");
            tape.Value(ref blend->LogicOpEnable);
            tape.Value(ref blend->LogicOp);
            tape.Value(ref blend->AttachmentCount);
            blend->Attachments = tape.Values(blend->Attachments, blend->AttachmentCount);
            tape.Value(ref blend->BlendConstants);
        }

        var dynamic = info.DynamicState = tape.One(info.DynamicState);
        if (dynamic != null)
        {
            tape.Value(ref dynamic->DynamicStateCount);
            dynamic->DynamicStates = tape.Values(dynamic->DynamicStates, dynamic->DynamicStateCount);
        }
    }

    private static void Follow(Tape tape, ref VkPipelineLayout layout, Func<int, VkPipelineLayout>? layoutOf)
    {
        var number = tape.Reads ? 0 : tape.LayoutNumbers![layout];
        tape.Value(ref number);
        if (tape.Reads)
        {
            layout = layoutOf!(number);
        }
    }

    private static void Follow(Tape tape, ref VkPipelineShaderStageCreateInfo stage, Func<string, VkShaderModule>? moduleOf)
    {
        Unused(stage.Next == null, "a chain on a stage");
        tape.Value(ref stage.Flags);
        tape.Value(ref stage.Stage);
        var hash = tape.Text(tape.Reads ? "" : tape.ModuleHashes![stage.Module]);
        var name = tape.Text(tape.Reads ? "" : NameOf(stage));
        if (tape.Reads)
        {
            stage.Module = moduleOf!(hash);
            stage.Name = tape.Native(name);
        }

        var constants = stage.SpecializationInfo = tape.One(stage.SpecializationInfo);
        if (constants != null)
        {
            tape.Value(ref constants->MapEntryCount);
            constants->MapEntries = tape.Values(constants->MapEntries, constants->MapEntryCount);
            tape.Value(ref constants->DataSize);
            constants->Data = tape.Values((byte*)constants->Data, (int)constants->DataSize.Value);
        }
    }

    private static void Unused(bool isUnused, string what)
    {
        if (!isUnused)
        {
            throw new NotSupportedException($"{nameof(PipelineRecording)} doesn't write down {what} yet.");
        }
    }

    // Writes what it is given, or fills it with what was written. What it fills lives until it is disposed.
    private sealed class Tape(BinaryReader? from = null) : IDisposable
    {
        private readonly MemoryStream _written = new();
        private readonly List<nint> _memory = [];

        public bool Reads => from is not null;

        public Dictionary<VkPipelineLayout, int>? LayoutNumbers { get; init; }

        public Dictionary<VkShaderModule, string>? ModuleHashes { get; init; }

        public byte[] ToArray() => _written.ToArray();

        public void Value<T>(ref T value)
            where T : unmanaged
        {
            var bytes = MemoryMarshal.AsBytes(new Span<T>(ref value));
            if (from is null)
            {
                _written.Write(bytes);
            }
            else
            {
                from.BaseStream.ReadExactly(bytes);
            }
        }

        public T* Values<T>(T* values, int count)
            where T : unmanaged
        {
            var isThere = values != null;
            Value(ref isThere);
            if (!isThere)
            {
                return null;
            }

            values = Reads ? New<T>(count) : values;
            for (var i = 0; i < count; i++)
            {
                Value(ref values[i]);
            }

            return values;
        }

        // Whether there is one, and room for it; its fields are followed by the caller.
        public T* One<T>(T* value)
            where T : unmanaged
        {
            var isThere = value != null;
            Value(ref isThere);
            return !isThere ? null : Reads ? New<T>(1) : value;
        }

        public T* New<T>(int count)
            where T : unmanaged
        {
            var values = (T*)NativeMemory.AllocZeroed((nuint)Math.Max(1, count), (nuint)sizeof(T));
            _memory.Add((nint)values);
            for (var i = 0; i < count; i++)
            {
                // Vulkan's structures name their own type there.
                values[i] = new T();
            }

            return values;
        }

        // The one structure a chain may have.
        public void* Chain(void* next, VkStructureType type)
        {
            // Every structure starts with its type, and the next one's address follows at byte 8.
            Unused(next == null || (*(VkStructureType*)next == type && ((nint*)next)[1] == 0), "that structure in a chain");
            return next;
        }

        public string Text(string text)
        {
            if (from is not null)
            {
                return from.ReadString();
            }

            using var writer = new BinaryWriter(_written, Encoding.UTF8, leaveOpen: true);
            writer.Write(text);
            return text;
        }

        public byte* Native(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text + '\0');
            var start = New<byte>(bytes.Length);
            bytes.CopyTo(new Span<byte>(start, bytes.Length));
            return start;
        }

        public void Dispose()
        {
            from?.Dispose();
            _written.Dispose();
            foreach (var memory in _memory)
            {
                NativeMemory.Free((void*)memory);
            }
        }
    }
}
