using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Views;

// TAA (docs/design/temporal-aa.md, docs/design/render-scale.md): while RenderingSettings.TemporalAa is on, every View's
// projection moves by a sub-pixel Halton (2, 3) jitter each Frame (ViewConstants.jitter), and after the Scene passes
// "taa" (compute, engine/shaders/taa.slang) blends each View's area of the Scene Target, drawn at the Render Scale, into
// that View's history at the output's size, reprojected by the pre-pass's motion, and writes the result into the Post
// Target and the history: it is the upscaler (TAAU). Then "taa sharpen" sharpens the Post Target from the history it
// just wrote, so the sharpening never feeds back. Bloom, Glare, local exposure, the exposure histogram and the UI all
// come after, so TAA is their firewall against aliasing.
//
// The history is two pairs of images the size of the Post Target, ping-ponged by Frame: colour with its accumulated
// sample weight in alpha, and the front-most motion and distance each pixel had, which tell a disoccluded pixel. Views
// share them, each in its own area. They stay in GENERAL; the first barrier of each Frame orders the last Frame's reads
// and writes before this Frame's. A View's history restarts when it has no last Frame (ViewPass.Follows: added, moved,
// cut, its camera in another Reference Frame or jumped), when its area or its Render Scale changed, when TAA was off in
// the last Frame and when the images are new. A pixel's restarts when the nearer surface it saw has moved off, by more
// than CalmMotion against what it shows now. A View that something fleeting shows in, or just did (FleetingMask), takes a resolve
// compiled for it. Owned by the main thread; recording allocates nothing.
internal sealed unsafe class TemporalAa : IUpscaler
{
    public static readonly ShaderRequest Shader = new("engine/shaders/taa.slang", "resolveMain") { Floats = ShaderFloats.Precise };

    // The same at a Render Scale of exactly 50%, a thread for each 2 x 2 pixels, which there share their sample.
    public static readonly ShaderRequest HalfShader = new("engine/shaders/taa.slang", "resolveHalfMain") { Floats = ShaderFloats.Precise };

    public static readonly ShaderRequest SharpenShader = new("engine/shaders/taa.slang", "sharpenMain") { Floats = ShaderFloats.Precise };

    // Both for a View that something fleeting shows in, or just did (FleetingMask).
    public static readonly ShaderRequest FleetingShader = new("engine/shaders/taa.slang", "resolveMain") { Floats = ShaderFloats.Precise, Defines = [new("FLEETING", "1")] };

    public static readonly ShaderRequest FleetingHalfShader = new("engine/shaders/taa.slang", "resolveHalfMain") { Floats = ShaderFloats.Precise, Defines = [new("FLEETING", "1")] };

    // The jitter's phases at a Render Scale of 100%: Halton (2, 3) from index 1, as Unreal and Bevy
    // (docs/research/nature-taa.md). Also the period of the cut-out and fade thresholds' offsets at any Render Scale.
    public const int Phases = 8;

    // The most phases, at a Render Scale of 50%.
    public const int MostPhases = 32;

    // The Render Scale's range: TAA upscales from at most half the output's width and height.
    public const float LeastRenderScale = 0.5f;

    // How far apart, in pixels of the output a Frame, a surface the history saw and what its pixel shows now may move and
    // still count as at rest, so the jitter only missed it and the history stays (#320). Wider keeps more of a swaying
    // crown's history, and trails behind it on a textured background (docs/design/temporal-aa.md).
    public const float CalmMotion = 0.1f;

    public const VkFormat HistoryFormat = VkFormat.R16G16B16A16SFloat;

    private const int Bindings = 10;
    private const int Sampled = 6;

    // The Fleeting Mask, which only the resolve for fleeting things reads.
    private const int Fleeting = 9;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewPass _views;
    private readonly GraphResource _scene;
    private readonly GraphResource _post;
    private readonly GraphResource _depth;
    private readonly ThinGBuffer _gbuffer;
    private readonly VkShaderModule _module;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _pipeline;
    private readonly VkShaderModule _halfModule;
    private readonly VkPipeline _halfPipeline;
    private readonly VkShaderModule _sharpenModule;
    private readonly VkPipeline _sharpenPipeline;
    private readonly VkPipelineCache _cache;
    private readonly CompiledShader _fleetingShader;
    private readonly CompiledShader _fleetingHalfShader;

    // Made with the first Fleeting Mask.
    private VkShaderModule _fleetingModule;
    private VkPipeline _fleetingPipeline;
    private VkShaderModule _fleetingHalfModule;
    private VkPipeline _fleetingHalfPipeline;
    private FleetingMask? _mask;

    // By parity: set p reads history p ^ 1 and writes history p.
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[2];
    private readonly History[] _colour = new History[2];
    private readonly History[] _info = new History[2];

    // Per View, the area its history holds and the area of the Scene Target it was drawn from, (0, 0) for none; and how
    // much the sharpening pass sharpens it this Frame.
    private int4[] _areas = [];
    private int4[] _inputs = [];
    private float[] _sharpness = [];
    private int2 _size;
    private int _parity;
    private long _recordedFrame = -1;
    private float _recordedExposure;
    private bool _fresh;
    private bool _disposed;

    public TemporalAa(
        GpuDevice gpu, CompiledShader shader, CompiledShader halfShader, CompiledShader sharpenShader, CompiledShader fleetingShader, CompiledShader fleetingHalfShader, VkPipelineCache cache, ViewPass views, GraphResource scene, GraphResource post, GraphResource depth, ThinGBuffer gbuffer)
    {
        foreach (var compiled in (ReadOnlySpan<CompiledShader>)[shader, halfShader, sharpenShader, fleetingShader, fleetingHalfShader])
        {
            if (!compiled.Succeeded)
            {
                throw new InvalidOperationException($"The engine's TAA shader failed to compile:\n{compiled.Diagnostics}");
            }

            if (compiled.Layout.PushConstantBytes != sizeof(Push))
            {
                throw new InvalidOperationException(
                    $"taa.slang's push constants take {compiled.Layout.PushConstantBytes} bytes and TemporalAa.Push {sizeof(Push)}: make the two layouts match.");
            }
        }

        (_cache, _fleetingShader, _fleetingHalfShader) = (cache, fleetingShader, fleetingHalfShader);
        _gpu = gpu;
        _device = gpu.Device;
        _views = views;
        _scene = scene;
        _post = post;
        _depth = depth;
        _gbuffer = gbuffer;
        try
        {
            ref var table = ref _device.PInvoke;
            var handle = _device.Handle;
            _module = CreateModule(shader);
            _halfModule = CreateModule(halfShader);
            _sharpenModule = CreateModule(sharpenShader);

            // 0 to 5: the Scene Target, depth, motion and material targets and the history read, loaded; 6 to 8: the
            // Post Target and the history written; 9: the Fleeting Mask, loaded. The sharpening reads the history written and writes the Post Target.
            var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
            for (var b = 0; b < Bindings; b++)
            {
                bindings[b] = new VkDescriptorSetLayoutBinding
                {
                    Binding = b,
                    DescriptorType = TypeOf(b),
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
            sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = 2 * (Sampled + 1) };
            sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = 2 * (Bindings - Sampled - 1) };
            var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 2, PoolSizeCount = 2, PoolSizes = sizes };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;
            for (var s = 0; s < 2; s++)
            {
                var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
                VkDescriptorSet set;
                GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
                _sets[s] = set;
            }

            _pipeline = CreatePipeline(_module, cache);
            _halfPipeline = CreatePipeline(_halfModule, cache);
            _sharpenPipeline = CreatePipeline(_sharpenModule, cache);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // The Fleeting Mask while a pass writes it, else null. Set before Bind.
    public FleetingMask? Mask
    {
        get => _mask;
        set
        {
            _mask = value;
            if (value is not null && _fleetingPipeline.IsNull())
            {
                _fleetingModule = CreateModule(_fleetingShader);
                _fleetingPipeline = CreatePipeline(_fleetingModule, _cache);
                _fleetingHalfModule = CreateModule(_fleetingHalfShader);
                _fleetingHalfPipeline = CreatePipeline(_fleetingHalfModule, _cache);
            }
        }
    }

    // For tests: whether a View at exactly 50% takes the resolve every other Render Scale does, a thread a pixel.
    internal bool PerPixel { get; set; }

    // Whether the last View resolved took a thread a block, for tests.
    internal bool ByBlocks { get; private set; }

    // Whether the last View resolved took the resolve for fleeting things, for tests.
    internal bool Lingers { get; private set; }

    // TAA's resolve takes no extra mip bias: log2(render / output) keeps the mips the output would pick.
    public float MipBiasOffset => 0f;

    // A phase's jitter in pixels of the Scene Target, +y down, each axis in [-0.5, 0.5): Halton (2, 3) at index
    // phase + 1, less a half.
    [HotPath]
    public static float2 JitterOf(int phase) => new(Halton(phase + 1, 2) - 0.5f, Halton(phase + 1, 3) - 0.5f);

    // The size the Views draw at for an output of the given size at a Render Scale, clamped to 50 to 100%: each axis
    // rounded, at least one pixel.
    public static int2 RenderSizeOf(int2 output, float scale)
    {
        var s = float.IsNaN(scale) ? 1f : Math.Clamp(scale, LeastRenderScale, 1f);
        return new int2(Math.Max(1, (int)MathF.Round(output.X * s)), Math.Max(1, (int)MathF.Round(output.Y * s)));
    }

    // How many jitter phases a View cycles through when drawn at render for an output: at least FSR's ceil(8 r^2) for
    // the ratio r of the widths, so each output pixel sees about eight samples a cycle, rounded up to whole periods of
    // the cut-out and fade offsets (Phases), so each offset comes as often; 8 at 100%, 24 at 67%, 32 at 50%.
    public static int PhasesAt(int2 render, int2 output)
    {
        var ratio = output.X / (double)Math.Max(render.X, 1);
        return Math.Clamp(Phases * (int)Math.Ceiling((ratio * ratio) - 1e-9), Phases, MostPhases);
    }

    // The factor on every texture's gradients when drawn at render for an output: 2^mip bias with a bias of
    // log2(render / output) plus the upscaler's offset, so a lower Render Scale samples the mips the output would; 1 at
    // 100% with no offset.
    public static float GradientScale(int2 render, int2 output, float offset = 0f)
    {
        var ratio = render.X >= output.X ? 1f : render.X / (float)output.X;
        return offset == 0f ? ratio : ratio * MathF.Pow(2f, offset);
    }

    // How much RCAS sharpens a View drawn at render for an output (docs/research/nature-render-scale.md): a quarter at
    // 100%, where the history softens only in motion, rising to half at 67% and below, where it also holds back the
    // upscale's softness.
    public static float SharpnessOf(int2 render, int2 output)
    {
        var scale = output.X > 0 ? Math.Min(render.X / (float)output.X, 1f) : 1f;
        return Math.Clamp(0.25f + ((1f - scale) * 0.75f), 0.25f, 0.5f);
    }

    // The jitter of a View of size pixels in NDC units, which ViewConstants.jitter holds: a pixel is 2 / size wide.
    [HotPath]
    public static float2 NdcJitterOf(int phase, int2 size)
    {
        var pixels = JitterOf(phase);
        return new float2(2f * pixels.X / size.X, 2f * pixels.Y / size.Y);
    }

    // A phase's offset of every cut-out's threshold (ViewConstants.jitter.z, instances.slang's cutoutThreshold): the
    // eight multiples of 1/8 in bit-reversed order, Halton base 2 at index phase, so over the phases each pixel's
    // thresholds are stratified and its coverage averages to within 1/8 (docs/research/nature-temporal-dither.md).
    [HotPath]
    public static float CutoutOffset(int phase) => Halton(phase & (Phases - 1), 2);

    // A phase's offset of the Detail Level fade's dither in 1/128ths (ViewConstants.jitter.w, instances.slang's dither,
    // InstanceCull.Dither): sixteenths 3k mod 8, which visit all eight 16 apart with neighbours far apart.
    [HotPath]
    public static uint FadeOffset(int phase) => (uint)((3 * phase) & 7) * 16;

    public static void RecordSharpen(in PassContext pass) => ((TemporalAa)pass.State!).RecordSharpenInto(pass);

    // Makes the history for the bound Post Target's size and points both sets at the targets. The GPU is idle.
    public void Bind(GraphImages images, in UpscalerTargets targets)
    {
        var size = images.Size(_post);
        if (size != _size)
        {
            DestroyHistory();
            _size = size;
            for (var p = 0; p < 2; p++)
            {
                _colour[p] = CreateHistory(size);
                _info[p] = CreateHistory(size);
            }

            _fresh = true;
        }

        var infos = stackalloc VkDescriptorImageInfo[Bindings];
        var writes = stackalloc VkWriteDescriptorSet[Bindings];
        for (var p = 0; p < 2; p++)
        {
            infos[0] = new VkDescriptorImageInfo { ImageView = images.View(_scene), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[1] = new VkDescriptorImageInfo { ImageView = images.SampledView(_depth), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[2] = new VkDescriptorImageInfo { ImageView = images.View(_gbuffer.Motion), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[3] = new VkDescriptorImageInfo { ImageView = images.View(_gbuffer.Materials), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[4] = new VkDescriptorImageInfo { ImageView = _colour[p ^ 1].View, ImageLayout = VkImageLayout.General };
            infos[5] = new VkDescriptorImageInfo { ImageView = _info[p ^ 1].View, ImageLayout = VkImageLayout.General };
            infos[6] = new VkDescriptorImageInfo { ImageView = images.View(_post), ImageLayout = VkImageLayout.General };
            infos[7] = new VkDescriptorImageInfo { ImageView = _colour[p].View, ImageLayout = VkImageLayout.General };
            infos[8] = new VkDescriptorImageInfo { ImageView = _info[p].View, ImageLayout = VkImageLayout.General };

            // Without a mask nothing reads it, and the Scene Target stands in.
            infos[Fleeting] = new VkDescriptorImageInfo { ImageView = images.View(_mask?.Target ?? _scene), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            for (var b = 0; b < Bindings; b++)
            {
                writes[b] = new VkWriteDescriptorSet
                {
                    DstSet = _sets[p], DstBinding = b, DescriptorCount = 1,
                    DescriptorType = TypeOf(b),
                    ImageInfo = &infos[b],
                };
            }

            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, Bindings, writes, 0, null);
        }
    }

    // Frees the history when TAA turns off, once the GPU has finished the Frames that read it: four full-size images.
    // Bind makes it again when TAA turns on, which restarts every View.
    public void Release()
    {
        if (_colour[0].Image.IsNull())
        {
            return;
        }

        _gpu.WaitIdle();
        DestroyHistory();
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
        DestroyHistory();
        table.vkDestroyPipeline.Invoke(handle, _pipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _halfPipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _sharpenPipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _fleetingPipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _fleetingHalfPipeline, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
        table.vkDestroyShaderModule.Invoke(handle, _halfModule, null);
        table.vkDestroyShaderModule.Invoke(handle, _sharpenModule, null);
        table.vkDestroyShaderModule.Invoke(handle, _fleetingModule, null);
        table.vkDestroyShaderModule.Invoke(handle, _fleetingHalfModule, null);
    }

    // The resolve of its Views: their dispatches (views) in the seam's terms, and what only TAA's resolve reads of them,
    // their projections and turns (ViewPass.TemporalViews), by each dispatch's View index. A View a plug-in upscaled this
    // Frame is neither resolved nor sharpened, and restarts when it comes back.
    [HotPath]
    public void Record(in PassContext pass, in UpscalerTargets targets, ReadOnlySpan<UpscalerView> views)
    {
        var temporal = _views.TemporalViews;
        if (_colour[0].Image.IsNull())
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var frame = _views.Frame;

        // The whole history restarts when it is new or missed a Frame: TAA off, or a Frame never recorded.
        var restart = _fresh || _recordedFrame != frame - 1;
        if (_fresh)
        {
            var barriers = stackalloc VkImageMemoryBarrier2[4];
            for (var p = 0; p < 2; p++)
            {
                barriers[2 * p] = Fresh(_colour[p].Image);
                barriers[(2 * p) + 1] = Fresh(_info[p].Image);
            }

            var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 4, ImageMemoryBarriers = barriers };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
            _fresh = false;
        }
        else
        {
            // The last Frame read one pair and wrote the other; this Frame writes the first and reads the second.
            Barrier(commands);
        }

        if (_areas.Length < temporal.Length)
        {
            Array.Resize(ref _areas, Math.Max(temporal.Length, 4));
            Array.Resize(ref _inputs, _areas.Length);
            Array.Resize(ref _sharpness, _areas.Length);
        }

        // Every View this resolve does not take this Frame: no sharpening, and a restart when it comes back.
        for (var v = 0; v < _areas.Length; v++)
        {
            _sharpness[v] = -1f;
        }

        // A View that left its area or moved leaves its pixels in the history of the View under it, at rest like what
        // that View shows there: this Frame every nearer surface that vanished restarts its pixel.
        var calm = Uncovers(views) ? 0f : CalmMotion;
        var exposure = views.Length > 0 ? views[0].PreExposure : 1f;
        var ratio = !restart && _recordedExposure > 0f ? exposure / _recordedExposure : 1f;
        var parity = _parity ^ 1;
        var set = _sets[parity];
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        for (var i = 0; i < views.Length; i++)
        {
            ref readonly var dispatch = ref views[i];
            var v = dispatch.View;
            ref readonly var view = ref temporal[v];
            var (offset, size) = (dispatch.OutputOffset, dispatch.OutputSize);
            var area = new int4(offset.X, offset.Y, size.X, size.Y);
            var input = new int4(dispatch.RenderOffset.X, dispatch.RenderOffset.Y, dispatch.RenderSize.X, dispatch.RenderSize.Y);
            var reset = restart || dispatch.Reset || !Same(_areas[v], area) || !Same(_inputs[v], input);
            _areas[v] = area;
            _inputs[v] = input;
            _sharpness[v] = Math.Clamp(dispatch.Sharpness, 0f, 1f);
            var lingers = _mask?.Lingers(frame, v) == true;
            Lingers = lingers;
            var push = new Push
            {
                Offset = offset,
                Size = size,
                Input = input,
                Jitter = new float4(dispatch.Jitter.X, dispatch.Jitter.Y, 0, calm),
                Projection = view.Projection,
                Previous = new float4(view.PreviousScales.X, view.PreviousScales.Y, ratio, reset ? 1f : 0f),
                Turn0 = lingers ? view.Turn0 with { W = _mask!.Shows(frame, v) ? 1 : 0 } : view.Turn0,
                Turn1 = view.Turn1,
                Turn2 = view.Turn2,
            };
            if (i > 0)
            {
                // A later View may overlap an earlier one, such as an inset: its writes follow the earlier one's.
                Barrier(commands);
            }

            // At exactly 50% a thread takes a block of 2 x 2 pixels. In a Frame whose jitter shifts the blocks, one more
            // covers the area.
            var half = !PerPixel && size.X == input.Z * 2 && size.Y == input.W * 2;
            ByBlocks = half;
            var threads = half ? new int2(input.Z + 1, input.W + 1) : size;
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, (half, lingers) switch
            {
                (false, false) => _pipeline,
                (true, false) => _halfPipeline,
                (false, true) => _fleetingPipeline,
                (true, true) => _fleetingHalfPipeline,
            });
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
            table.vkCmdDispatch.Invoke(commands, (threads.X + 7) / 8, (threads.Y + 7) / 8, 1);
        }

        for (var v = 0; v < _areas.Length; v++)
        {
            if (_sharpness[v] < 0f)
            {
                _areas[v] = default;
                _inputs[v] = default;
                _sharpness[v] = 0;
            }
        }

        _parity = parity;
        _recordedFrame = frame;
        _recordedExposure = exposure;
    }

    // RCAS over each View's area of the history the resolve just wrote, into the Post Target, whose alpha it keeps; a View
    // with a sharpness of 0 keeps the resolve's result.
    [HotPath]
    private void RecordSharpenInto(in PassContext pass)
    {
        var count = _views.TemporalViews.Length;
        if (_colour[0].Image.IsNull() || _recordedFrame != _views.Frame || count > _areas.Length)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var bound = false;
        for (var v = 0; v < count; v++)
        {
            if (_sharpness[v] <= 0f)
            {
                continue;
            }

            // After the resolve's writes of the history and the Post Target, and an earlier View's.
            Barrier(commands);
            if (!bound)
            {
                var set = _sets[_parity];
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _sharpenPipeline);
                table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
                bound = true;
            }

            var area = _areas[v];
            var size = new int2(area.Z, area.W);
            var push = new Push { Offset = new int2(area.X, area.Y), Size = size, Jitter = new float4(0, 0, _sharpness[v], 0) };
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
            table.vkCmdDispatch.Invoke(commands, (size.X + 7) / 8, (size.Y + 7) / 8, 1);
        }
    }

    // Whether a View whose area the history holds is not resolved into that area this Frame.
    [HotPath]
    private bool Uncovers(ReadOnlySpan<UpscalerView> views)
    {
        for (var v = 0; v < _areas.Length; v++)
        {
            var stays = _areas[v].Z == 0;
            foreach (ref readonly var view in views)
            {
                stays |= view.View == v && Same(_areas[v], new int4(view.OutputOffset.X, view.OutputOffset.Y, view.OutputSize.X, view.OutputSize.Y));
            }

            if (!stays)
            {
                return true;
            }
        }

        return false;
    }

    private static VkDescriptorType TypeOf(int binding) => binding is < Sampled or Fleeting ? VkDescriptorType.SampledImage : VkDescriptorType.StorageImage;

    private static bool Same(int4 a, int4 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.W == b.W;

    private VkShaderModule CreateModule(CompiledShader shader)
    {
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(_device.PInvoke.vkCreateShaderModule.Invoke(_device.Handle, &info, null, &module), "vkCreateShaderModule");
            return module;
        }
    }

    // A module of one entry point names it "main", as Slang emits it.
    private VkPipeline CreatePipeline(VkShaderModule module, VkPipelineCache cache)
    {
        fixed (byte* name = "main\0"u8)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = module, Name = name },
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateComputePipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            return pipeline;
        }
    }

    // Compute reads and writes of the history and the Post Target before the next ones.
    private void Barrier(VkCommandBuffer commands)
    {
        var barrier = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private static VkImageMemoryBarrier2 Fresh(VkImage image) => new()
    {
        DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
        DstAccessMask = VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageWriteBit,
        OldLayout = VkImageLayout.Undefined,
        NewLayout = VkImageLayout.General,
        SrcQueueFamilyIndex = -1,
        DstQueueFamilyIndex = -1,
        Image = image,
        SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
    };

    private History CreateHistory(int2 size)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = HistoryFormat,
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
                Format = HistoryFormat,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        return new History(image, view, memory);
    }

    private void DestroyHistory()
    {
        for (var p = 0; p < 2; p++)
        {
            Destroy(ref _colour[p]);
            Destroy(ref _info[p]);
        }

        _size = default;
    }

    private void Destroy(ref History history)
    {
        if (history.Image.IsNull())
        {
            return;
        }

        _device.DestroyImageView(history.View, null);
        _gpu.Allocator.DestroyImage(history.Image, history.Memory);
        history = default;
    }

    // The radical inverse of index in base: Halton's sequence.
    private static float Halton(int index, int @base)
    {
        var fraction = 1f;
        var result = 0f;
        while (index > 0)
        {
            fraction /= @base;
            result += fraction * (index % @base);
            index /= @base;
        }

        return result;
    }

    private readonly record struct History(VkImage Image, VkImageView View, VmaAllocation Memory);

    // taa.slang's push constants, cbuffer Taa: 128 bytes, Vulkan's least limit.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public int2 Offset;
        public int2 Size;
        public int4 Input;
        public float4 Jitter;
        public float4 Projection;
        public float4 Previous;
        public float4 Turn0;
        public float4 Turn1;
        public float4 Turn2;
    }
}

// What TAA's resolve needs of one View this Frame (ViewPass.TemporalViews): its area in the Scene Target in pixels, its
// area of the output (which TAA upscales to), its jitter in pixels of the Scene Target, its unjittered projection
// (x = f / aspect, y = f, z = near) with how far its camera moved since the last Frame in w, the last Frame's
// projection scales, the turn from this Frame's view axes into the last Frame's as rows, and whether its history
// restarts: it has no last Frame.
internal readonly record struct TemporalView(
    int2 Offset, int2 Size, ViewArea Area, float2 Jitter, float4 Projection, float2 PreviousScales, float4 Turn0, float4 Turn1, float4 Turn2, bool Cut);
