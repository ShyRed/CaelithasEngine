using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Views;

// Where a mesh's Impostor stands. Only Ready draws; until then its last mesh level draws at every size.
internal enum ImpostorState
{
    None,
    WaitingForMaterials,
    Probing,
    Queued,
    Baking,
    Finishing,
    Uploading,
    Ready,
    Failed,
}

// A mesh's Impostor: what to bake it from, and how far it has come. Owned by the main thread; the worker gets only
// the immutable inputs and hands back its result through Work.
internal sealed class MeshImpostor(ImpostorRequest request, DetailLevel source)
{
    public ImpostorRequest Request { get; } = request;

    // Level 0 of the bundle: the bake draws the mesh's own copy of it; the cache key hashes this one.
    public DetailLevel Source { get; } = source;

    // The frames' sphere and the card's: Level 0's own, tighter than the mesh's, which spans every level.
    public float4 Sphere { get; } = new(source.Sphere.X, source.Sphere.Y, source.Sphere.Z, source.Sphere.W);

    public ImpostorState State { get; set; }

    public Task<ImpostorProbe>? Work { get; set; }

    public AssetCacheKey Key { get; set; }

    public Texture? Albedo { get; set; }

    public Texture? NormalDepth { get; set; }

    // The atlases as a material: base colour the albedo, normal the normal and depth, the factors Level 0's.
    public Material? Material { get; set; }

    // The mesh's materials when its probe began: the key hashes them and the bake draws them, so a swap meanwhile
    // (Mesh.SetMaterials) never bakes other materials under that key.
    public Material[] Baked { get; set; } = [];

    // The mesh row's word once Ready (ImpostorFrames.Word), else 0.
    public uint Word { get; set; }

    // The next row of frames to draw, and the baker's recorded Frame of the last.
    public int NextRow { get; set; }

    public long LastRowFrame { get; set; }
}

// What a probe or a finish hands back: the cache key and the atlas, or none to bake.
internal sealed record ImpostorProbe(AssetCacheKey Key, ImpostorAtlasLevels? Atlas, string? Problem = null);

// Bakes the Impostors of meshes drawn with one on the GPU, one mesh at a time, without stalling a Frame
// (docs/design/impostors.md). On first use a worker hashes the mesh's Level 0, request and materials into an Asset
// Cache key and reads the atlas if a bake is cached. Otherwise, once the materials' textures are on the GPU in full,
// the cull pass draws one row of frames per Frame into a strip at twice the atlas's resolution and halves it into a
// host-visible copy of the atlas (impostor-bake.slang, impostor-resolve.slang). When every row has finished, a worker
// dilates, mips and encodes it (ImpostorAtlas) and writes the cache; then its two textures stream in like any other,
// and the mesh draws its Impostor once both are whole.
internal sealed unsafe partial class ImpostorBaker : IDisposable
{
    public static readonly ShaderRequest BakeShader = new("engine/shaders/impostor-bake.slang", "bakeVertex", "bakeFragment");

    public static readonly ShaderRequest ResolveShader = new("engine/shaders/impostor-resolve.slang", "bakeResolve");

    // Rows of frames drawn per Frame: a row is one strip, about 0.25 ms on the RTX 5090 for a 20,000-triangle Level 0.
    public const int RowsPerFrame = 1;

    private const VkShaderStageFlags GraphicsStages = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;
    // UNorm, not SRGB: impostor-bake.slang encodes sRGB itself. llvmpipe's own conversion on an sRGB store rounds some
    // colours one step apart on Intel and AMD CPUs, and BC7 carries that into a texel's coverage, flipping cut-out edge
    // pixels between CI runners (docs/research/reference-image-ci.md section 5).
    private const VkFormat AlbedoFormat = VkFormat.R8G8B8A8UNorm;
    private const VkFormat NormalFormat = VkFormat.R8G8B8A8UNorm;
    private const VkFormat DepthFormat = VkFormat.D32SFloat;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly MaterialTable _materials;
    private readonly MeshBuffer _meshes;
    private readonly GpuStreaming _streaming;
    private readonly AssetCache _cache;
    private readonly ILogger _logger;
    private readonly ImpostorWorkers _workers;
    private readonly List<Mesh> _pending = [];
    private readonly VkShaderModule _bakeModule;
    private readonly VkShaderModule _resolveModule;
    private readonly VkPipelineLayout _bakeLayout;
    private readonly VkPipeline[] _bakePipelines = new VkPipeline[2];
    private readonly VkDescriptorSetLayout _resolveSetLayout;
    private readonly VkPipelineLayout _resolveLayout;
    private readonly VkPipeline _resolvePipeline;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet _resolveSet;
    private Mesh? _current;

    // The mesh whose bake holds the strip: from StartBake until its rows are no longer in flight and its worker has
    // copied the atlas out. No other bake starts meanwhile.
    private Mesh? _stripOwner;
    private Strip _strip;
    private long _recorded;
    private int _created;
    private bool _disposed;

    public ImpostorBaker(
        GpuDevice gpu, CompiledShader bake, CompiledShader resolve, VkPipelineCache cache, MaterialTable materials, MeshBuffer meshes,
        GpuStreaming streaming, AssetCache assetCache, GenerationPool generation, ILogger logger)
    {
        Check(bake, sizeof(BakePush), "BakePush");
        Check(resolve, sizeof(ResolvePush), "ResolvePush");
        _gpu = gpu;
        _device = gpu.Device;
        _materials = materials;
        _meshes = meshes;
        _streaming = streaming;
        _cache = assetCache;
        _logger = logger;
        _workers = new ImpostorWorkers(generation);
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        try
        {
            _bakeModule = CreateModule(bake);
            _resolveModule = CreateModule(resolve);
            var range = new VkPushConstantRange { StageFlags = GraphicsStages, Size = (Brutal.ByteSize32)sizeof(BakePush) };
            var setLayout = materials.SetLayout;
            var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
            VkPipelineLayout layout;
            GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
            _bakeLayout = layout;
            _bakePipelines[0] = CreateBakePipeline(cache, VertexKind.Static);
            _bakePipelines[1] = CreateBakePipeline(cache, VertexKind.Foliage);

            var bindings = stackalloc VkDescriptorSetLayoutBinding[2];
            bindings[0] = new VkDescriptorSetLayoutBinding { Binding = 0, DescriptorType = VkDescriptorType.SampledImage, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit };
            bindings[1] = bindings[0] with { Binding = 1 };
            var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 2, Bindings = bindings };
            VkDescriptorSetLayout resolveSetLayout;
            GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &resolveSetLayout), "vkCreateDescriptorSetLayout");
            _resolveSetLayout = resolveSetLayout;
            var computeRange = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(ResolvePush) };
            var computeInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &resolveSetLayout, PushConstantRangeCount = 1, PushConstantRanges = &computeRange };
            VkPipelineLayout computeLayout;
            GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &computeInfo, null, &computeLayout), "vkCreatePipelineLayout");
            _resolveLayout = computeLayout;
            fixed (byte* name = "main\0"u8)
            {
                var info = new VkComputePipelineCreateInfo
                {
                    Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _resolveModule, Name = name },
                    Layout = computeLayout,
                };
                VkPipeline pipeline;
                GpuDevice.Check(table.vkCreateComputePipelines.Invoke(handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
                _resolvePipeline = pipeline;
            }

            var size = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = 2 };
            var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 1, PoolSizeCount = 1, PoolSizes = &size };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &resolveSetLayout };
            VkDescriptorSet set;
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
            _resolveSet = set;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // How many bakes ran on the GPU, for tests that check a cached atlas skips the bake.
    internal int GpuBakes { get; private set; }

    // The Frame ViewPass prepares: a mesh's wanted size counts only if a View wanted it in this one.
    internal long Frame { get; set; }

    // For tests: queued bakes wait while set, so a View shows the fallback level at the switch distance.
    internal bool Hold { get; set; }

    // A mesh with an Impostor that a View draws this Frame: its bake starts on first use.
    [HotPath]
    public void Want(Mesh mesh)
    {
        var impostor = mesh.Impostor;
        if (impostor is not null && impostor.State == ImpostorState.None)
        {
            impostor.State = ImpostorState.WaitingForMaterials;
            _pending.Add(mesh);
        }
    }

    // Before the Frame acquires its image, on the main thread: moves each pending Impostor on by at most one step. The
    // strip goes to the queued mesh a View wants most: its largest projected size, then its instances (ViewPass's
    // PrepareBakeOrder), so the trees nearest their Impostor's switch bake first.
    public void Update()
    {
        var next = _stripOwner is null && !Hold ? NextBake() : null;
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            var mesh = _pending[i];
            var impostor = mesh.Impostor!;
            if (mesh.IsDisposed)
            {
                // A bake in progress stops; the strip goes once no Frame in flight draws into it and no worker reads it.
                if (_current == mesh)
                {
                    _current = null;
                }

                var stripBusy = impostor.State switch
                {
                    ImpostorState.Baking => _recorded - impostor.LastRowFrame < Swapchain.FramesInFlight,
                    ImpostorState.Finishing => !impostor.Work!.IsCompleted,
                    _ => false,
                };
                if (stripBusy)
                {
                    continue;
                }

                impostor.State = ImpostorState.Failed;
                if (_stripOwner == mesh)
                {
                    _stripOwner = null;
                    ReleaseStrip();
                }

                _pending.RemoveAt(i);
                continue;
            }

            switch (impostor.State)
            {
                case ImpostorState.WaitingForMaterials when mesh.IsResident && TexturesWhole(mesh):
                    impostor.Baked = [.. mesh.MaterialSlots];
                    var inputs = Inputs(mesh);
                    impostor.Work = Task.Run(() => Probe(inputs, _cache));
                    impostor.State = ImpostorState.Probing;
                    break;
                case ImpostorState.Probing when impostor.Work!.IsCompleted:
                    var probe = impostor.Work.Result;
                    impostor.Work = null;
                    impostor.Key = probe.Key;
                    if (probe.Atlas is not null)
                    {
                        Arrive(mesh, probe.Atlas);
                    }
                    else
                    {
                        impostor.State = ImpostorState.Queued;
                    }

                    break;
                case ImpostorState.Queued when mesh == next && _stripOwner is null:
                    StartBake(mesh);
                    break;
                case ImpostorState.Baking when impostor.NextRow >= impostor.Request.Views && _recorded - impostor.LastRowFrame >= Swapchain.FramesInFlight:
                    FinishBake(impostor);
                    break;
                case ImpostorState.Finishing when impostor.Work!.IsCompleted:
                    var finished = impostor.Work.Result;
                    impostor.Work = null;
                    _stripOwner = null;
                    ReleaseStrip();
                    if (finished.Atlas is null)
                    {
                        LogBakeFailed(_logger, finished.Problem ?? "no atlas");
                        impostor.State = ImpostorState.Failed;
                    }
                    else
                    {
                        Arrive(mesh, finished.Atlas);
                    }

                    break;
                case ImpostorState.Uploading when impostor.Albedo!.ResidentLevel == 0 && impostor.NormalDepth!.ResidentLevel == 0:
                    impostor.Word = ImpostorFrames.Word(impostor.Request);
                    impostor.State = ImpostorState.Ready;
                    break;
            }

            if (impostor.State is ImpostorState.Ready or ImpostorState.Failed)
            {
                _pending.RemoveAt(i);
            }
        }
    }

    // The queued mesh to bake next: the largest wanted projected size, then the most instances, then the first queued.
    private Mesh? NextBake()
    {
        Mesh? best = null;
        var bestSize = 0f;
        var bestCount = 0;
        foreach (var mesh in _pending)
        {
            if (mesh.Impostor!.State != ImpostorState.Queued || mesh.IsDisposed)
            {
                continue;
            }

            var size = mesh.BakeFrame == Frame ? mesh.WantedSize : 0;
            var count = mesh.BakeFrame == Frame ? mesh.WantedCount : 0;
            if (best is null || size > bestSize || (size == bestSize && count > bestCount))
            {
                (best, bestSize, bestCount) = (mesh, size, count);
            }
        }

        return best;
    }

    // In the cull pass, before any cull: the current bake's next rows of frames, each resolved into the atlas copy.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot)
    {
        _recorded++;
        var mesh = _current;
        if (mesh is null || mesh.IsDisposed)
        {
            return;
        }

        var impostor = mesh.Impostor!;
        if (impostor.State != ImpostorState.Baking || impostor.NextRow >= impostor.Request.Views)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        if (impostor.NextRow == 0)
        {
            // The atlas copy starts empty: the border past the last whole frame is never drawn.
            table.vkCmdFillBuffer.Invoke(commands, _strip.Buffer, default, (Brutal.ByteSize64)_strip.Bytes, 0);
            GpuArena.Barrier(_device, commands, VkPipelineStageFlags2.AllTransferBit, VkAccessFlags2.TransferWriteBit, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit);
        }

        for (var r = 0; r < RowsPerFrame && impostor.NextRow < impostor.Request.Views; r++)
        {
            RecordRow(commands, slot, mesh, impostor, impostor.NextRow++);
        }

        impostor.LastRowFrame = _recorded;

        // The rows to the host, which reads them once this Frame's fence has passed.
        GpuArena.Barrier(_device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit, VkPipelineStageFlags2.HostBit, VkAccessFlags2.HostReadBit);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gpu.WaitIdle();
        _workers.Stop();
        foreach (var mesh in _pending)
        {
            mesh.Impostor!.Work?.Wait();
        }

        _workers.Dispose();

        DestroyStrip();
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipeline.Invoke(handle, _resolvePipeline, null);
        foreach (var pipeline in _bakePipelines)
        {
            table.vkDestroyPipeline.Invoke(handle, pipeline, null);
        }

        table.vkDestroyPipelineLayout.Invoke(handle, _resolveLayout, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _bakeLayout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _resolveSetLayout, null);
        table.vkDestroyShaderModule.Invoke(handle, _resolveModule, null);
        table.vkDestroyShaderModule.Invoke(handle, _bakeModule, null);
    }

    // What the bake samples must be whole on the GPU: each Submesh material's base colour and normal at level 0.
    private static bool TexturesWhole(Mesh mesh)
    {
        foreach (var material in mesh.MaterialSlots)
        {
            // Nothing made from a coarse rung is baked or cached (ADR 0031): wait for the fine material's swap.
            if (material.Coarse || !Whole(material.BaseColorTexture) || !Whole(material.NormalTexture))
            {
                return false;
            }
        }

        return true;

        static bool Whole(MaterialTexture slot) => !slot.Exists || slot.Current is { ResidentLevel: 0 };
    }

    // The immutable inputs the cache key hashes: Level 0, the request, the vertex kind, and per Submesh its material's
    // record without texture slots and each sampled texture's header and resident tail.
    private static BakeInputs Inputs(Mesh mesh)
    {
        var slots = mesh.Impostor!.Baked;
        var materials = new byte[slots.Length][];
        for (var s = 0; s < slots.Length; s++)
        {
            var material = slots[s];
            var record = new MaterialRecord(material, 0, 0, 0, 0, 0, 0);
            using var stream = new MemoryStream();
            stream.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<MaterialRecord>(in record)));
            foreach (var texture in (ReadOnlySpan<MaterialTexture>)[material.BaseColorTexture, material.NormalTexture])
            {
                if (texture.Current is { } t)
                {
                    stream.Write(BitConverter.GetBytes((int)t.Format));
                    stream.Write(BitConverter.GetBytes(t.Width));
                    stream.Write(BitConverter.GetBytes(t.Height));
                    stream.Write(BitConverter.GetBytes(t.Levels));
                    stream.Write(t.TailBytes);
                }
            }

            materials[s] = stream.ToArray();
        }

        return new BakeInputs(mesh.Impostor!.Source, mesh.Impostor.Request, mesh.VertexKind, materials);
    }

    private static ImpostorProbe Probe(BakeInputs inputs, AssetCache cache)
    {
        using var builder = new AssetCacheKeyBuilder(AssetCacheSection.Generated, "impostor-atlas", ImpostorAtlas.Version);
        var request = inputs.Request;
        builder.Add((int)request.Layout).Add(request.Views).Add(request.AtlasSize).Add((int)request.Channels).Add((int)inputs.Kind);
        var sphere = inputs.Level.Sphere;
        builder.Add(BitConverter.SingleToInt32Bits(sphere.X)).Add(BitConverter.SingleToInt32Bits(sphere.Y))
            .Add(BitConverter.SingleToInt32Bits(sphere.Z)).Add(BitConverter.SingleToInt32Bits(sphere.W));
        builder.AddBytes(MemoryMarshal.AsBytes(inputs.Level.Vertices)).AddBytes(MemoryMarshal.AsBytes(inputs.Level.Indices))
            .AddBytes(MemoryMarshal.AsBytes(inputs.Level.Submeshes));
        foreach (var material in inputs.Materials)
        {
            builder.AddBytes(material);
        }

        var key = builder.Build();
        try
        {
            return cache.TryRead(key, out var entry) && ImpostorAtlas.TryRead(entry, request.AtlasSize, out var atlas)
                ? new ImpostorProbe(key, atlas)
                : new ImpostorProbe(key, null);
        }
        catch (IOException)
        {
            // An entry that can't be read is baked again.
            return new ImpostorProbe(key, null);
        }
    }

    private void StartBake(Mesh mesh)
    {
        var impostor = mesh.Impostor!;
        var request = impostor.Request;
        var cell = ImpostorFrames.CellSize(request);
        CreateStrip(request.Views * cell * 2, cell * 2, request.AtlasSize);
        impostor.NextRow = 0;
        impostor.State = ImpostorState.Baking;
        _current = mesh;
        _stripOwner = mesh;
        GpuBakes++;
    }

    // Every row is on the host: a worker copies the atlas out of the strip, which stays until it is done, finishes it
    // and writes the cache.
    private void FinishBake(MeshImpostor impostor)
    {
        GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_strip.Memory, (Brutal.ByteSize)0, (Brutal.ByteSize)(nuint)_strip.Bytes), "vmaInvalidateAllocation");
        var request = impostor.Request;
        var mapped = (nint)_strip.Mapped;
        var key = impostor.Key;
        var cache = _cache;
        var options = _workers.Options;
        impostor.Work = _workers.Run(() => Finish(mapped, request, key, cache, options));
        impostor.State = ImpostorState.Finishing;
        _current = null;
    }

    private static ImpostorProbe Finish(nint mapped, ImpostorRequest request, AssetCacheKey key, AssetCache cache, ParallelOptions options)
    {
        try
        {
            var bytes = request.AtlasSize * request.AtlasSize * 4;
            var albedo = new ReadOnlySpan<byte>((byte*)mapped, bytes).ToArray();
            var normal = new ReadOnlySpan<byte>((byte*)mapped + bytes, bytes).ToArray();
            var (a, n) = ImpostorAtlas.FinishRgba(albedo, normal, request.AtlasSize, ImpostorFrames.CellSize(request), request.Views, options);
            var atlas = ImpostorAtlas.Encode(request.AtlasSize, a, n, options);
            cache.Write(key, ImpostorAtlas.Write(atlas));
            return new ImpostorProbe(key, atlas);
        }
        catch (OperationCanceledException)
        {
            // The baker is being disposed, and nobody takes the atlas.
            return new ImpostorProbe(key, null);
        }
        catch (InvalidOperationException e)
        {
            return new ImpostorProbe(key, null, e.Message);
        }
        catch (IOException e)
        {
            return new ImpostorProbe(key, null, e.Message);
        }
    }

    // The atlas's two textures stream in; the material names them with Level 0's mean factors.
    private void Arrive(Mesh mesh, ImpostorAtlasLevels atlas)
    {
        var impostor = mesh.Impostor!;
        var side = atlas.Side;
        var name = ++_created;
        impostor.Albedo = TextureLoader.FromLevels(AssetName.Parse($"generated/impostor-{name}-albedo.ktx2"), Ktx2Format.Bc7Srgb, side, side, atlas.Albedo);
        impostor.NormalDepth = TextureLoader.FromLevels(AssetName.Parse($"generated/impostor-{name}-normal.ktx2"), Ktx2Format.Bc7Unorm, side, side, atlas.NormalDepth);
        _streaming.Arrive(impostor.Albedo);
        _streaming.Arrive(impostor.NormalDepth);
        var (metallic, roughness) = MeanFactors(impostor.Source, impostor.Baked);
        impostor.Material = new Material
        {
            BaseColorTexture = impostor.Albedo,
            NormalTexture = impostor.NormalDepth,
            AlphaMode = AlphaMode.Mask,
            AlphaCutoff = ImpostorAtlas.Threshold,
            Metallic = metallic,
            Roughness = roughness,
            // Its leaves shine through as the mesh's do; the atlas does not tell leaf from bark, so its bark does too.
            Foliage = Array.Exists(impostor.Baked, static material => material.Foliage),
        };
        impostor.State = ImpostorState.Uploading;
    }

    // The atlas keeps no metalness or roughness, so the Impostor takes one of each: Level 0's factors weighted by index
    // count. A factor that multiplies a metallic-roughness map counts as dielectric, since a generated map's factor of
    // 1 says nothing of the map: an Impostor of bark lit as metal turns black.
    private static (float Metallic, float Roughness) MeanFactors(DetailLevel level, Material[] slots)
    {
        double metallic = 0, roughness = 0, weight = 0;
        foreach (var submesh in level.Submeshes)
        {
            if (submesh.Material < slots.Length)
            {
                var material = slots[submesh.Material];
                metallic += (material.MetallicRoughnessTexture.Exists ? 0 : material.Metallic) * submesh.IndexCount;
                roughness += material.Roughness * submesh.IndexCount;
                weight += submesh.IndexCount;
            }
        }

        return weight > 0 ? ((float)(metallic / weight), (float)(roughness / weight)) : (0f, 1f);
    }

    // One row of frames into the strip, then halved into the atlas copy.
    [HotPath]
    private void RecordRow(VkCommandBuffer commands, int slot, Mesh mesh, MeshImpostor impostor, int row)
    {
        ref var table = ref _device.PInvoke;
        var request = impostor.Request;
        var full = request.Layout == ImpostorLayout.Octahedral;
        var cell = ImpostorFrames.CellSize(request);
        var frame = cell * 2;
        var images = stackalloc VkImageMemoryBarrier2[3];
        images[0] = Transition(_strip.Albedo, VkImageAspectFlags.ColorBit, VkImageLayout.Undefined, VkImageLayout.ColorAttachmentOptimal,
            VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.None, VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentWriteBit);
        images[1] = images[0] with { Image = _strip.Normal };
        images[2] = Transition(_strip.Depth, VkImageAspectFlags.DepthBit, VkImageLayout.Undefined, VkImageLayout.DepthAttachmentOptimal,
            VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit, VkAccessFlags2.DepthStencilAttachmentWriteBit,
            VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit, VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit);
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 3, ImageMemoryBarriers = images };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var colors = stackalloc VkRenderingAttachmentInfo[2];
        colors[0] = new VkRenderingAttachmentInfo { ImageView = _strip.AlbedoView, ImageLayout = VkImageLayout.ColorAttachmentOptimal, LoadOp = VkAttachmentLoadOp.Clear, StoreOp = VkAttachmentStoreOp.Store };
        colors[1] = colors[0] with { ImageView = _strip.NormalView };
        var depth = new VkRenderingAttachmentInfo { ImageView = _strip.DepthView, ImageLayout = VkImageLayout.DepthAttachmentOptimal, LoadOp = VkAttachmentLoadOp.Clear, StoreOp = VkAttachmentStoreOp.DontCare };
        depth.ClearValue.DepthStencil.Depth = 1f;
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(_strip.Width, _strip.Height) },
            LayerCount = 1,
            ColorAttachmentCount = 2,
            ColorAttachments = colors,
            DepthAttachment = &depth,
        };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _bakePipelines[mesh.VertexKind == VertexKind.Foliage ? 1 : 0]);
        var set = _materials.Set(slot);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _bakeLayout, 0, 1, &set, 0, null);
        var buffer = _meshes.Buffer;
        var zero = default(Brutal.ByteSize64);
        table.vkCmdBindVertexBuffers.Invoke(commands, 0, 1, &buffer, &zero);
        table.vkCmdBindIndexBuffer.Invoke(commands, buffer, zero, VkIndexType.UInt32);
        var placement = mesh.Placement;
        var firstIndex = (placement.Start + mesh.VertexCount) * (MeshBuffer.UnitBytes / sizeof(uint));
        var sphere = mesh.Impostor!.Sphere;
        var slots = mesh.Impostor.Baked;
        for (var column = 0; column < request.Views; column++)
        {
            var d = ImpostorFrames.Direction(column, row, request.Views, full);
            var (right, up) = ImpostorFrames.Basis(d);
            var viewport = new VkViewport { X = column * frame, Y = 0, Width = frame, Height = frame, MinDepth = 0, MaxDepth = 1 };
            var scissor = new VkRect2D { Offset = new VkOffset2D { X = column * frame }, Extent = new VkExtent2D(frame, frame) };
            table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
            table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
            for (var submesh = 0; submesh < slots.Length; submesh++)
            {
                var (first, count) = mesh.Draw(0, submesh);
                if (count == 0)
                {
                    continue;
                }

                var material = slots[submesh];
                var push = new BakePush
                {
                    Materials = _materials.Address,
                    Material = (uint)Math.Max(_materials.RowOf(material), 0),
                    Sphere = sphere,
                    Direction = new float4(d.X, d.Y, d.Z, 0),
                    Right = new float4(right.X, right.Y, right.Z, 0),
                    Up = new float4(up.X, up.Y, up.Z, 0),
                };
                table.vkCmdPushConstants.Invoke(commands, _bakeLayout, GraphicsStages, 0, sizeof(BakePush), &push);
                table.vkCmdSetCullMode.Invoke(commands, material.DoubleSided ? VkCullModeFlags.None : VkCullModeFlags.BackBit);
                table.vkCmdDrawIndexed.Invoke(commands, count, 1, (int)(firstIndex + first), (int)placement.Start, 0);
            }
        }

        table.vkCmdEndRendering.Invoke(commands);

        images[0] = Transition(_strip.Albedo, VkImageAspectFlags.ColorBit, VkImageLayout.ColorAttachmentOptimal, VkImageLayout.ShaderReadOnlyOptimal,
            VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentWriteBit, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderSampledReadBit);
        images[1] = images[0] with { Image = _strip.Normal };
        dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 2, ImageMemoryBarriers = images };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _resolvePipeline);
        var resolveSet = _resolveSet;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _resolveLayout, 0, 1, &resolveSet, 0, null);
        var side = request.AtlasSize;
        var resolve = new ResolvePush
        {
            Albedo = _strip.Address,
            NormalDepth = _strip.Address + (ulong)(side * side * 4),
            Width = (uint)(cell * request.Views),
            Rows = (uint)cell,
            FirstRow = (uint)(row * cell),
            Side = (uint)side,
        };
        table.vkCmdPushConstants.Invoke(commands, _resolveLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(ResolvePush), &resolve);
        table.vkCmdDispatch.Invoke(commands, (int)((resolve.Width + 7) / 8), (cell + 7) / 8, 1);
    }

    private static VkImageMemoryBarrier2 Transition(
        VkImage image, VkImageAspectFlags aspect, VkImageLayout from, VkImageLayout to, VkPipelineStageFlags2 srcStage, VkAccessFlags2 srcAccess,
        VkPipelineStageFlags2 dstStage, VkAccessFlags2 dstAccess) => new()
        {
            SrcStageMask = srcStage,
            SrcAccessMask = srcAccess,
            DstStageMask = dstStage,
            DstAccessMask = dstAccess,
            OldLayout = from,
            NewLayout = to,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = image,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = aspect, LevelCount = 1, LayerCount = 1 },
        };

    // The strip's targets and the atlas copy, for one bake; kept for the next queued bake of the same size.
    private void CreateStrip(int width, int height, int side)
    {
        var bytes = 2L * side * side * 4;
        if (_strip.Width == width && _strip.Height == height && _strip.Bytes == bytes)
        {
            return;
        }

        DestroyStrip();
        var (albedo, albedoMemory, albedoView) = CreateImage(AlbedoFormat, width, height, VkImageUsageFlags.ColorAttachmentBit | VkImageUsageFlags.SampledBit, VkImageAspectFlags.ColorBit);
        var (normal, normalMemory, normalView) = CreateImage(NormalFormat, width, height, VkImageUsageFlags.ColorAttachmentBit | VkImageUsageFlags.SampledBit, VkImageAspectFlags.ColorBit);
        var (depth, depthMemory, depthView) = CreateImage(DepthFormat, width, height, VkImageUsageFlags.DepthStencilAttachmentBit, VkImageAspectFlags.DepthBit);
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto, Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        _strip = new Strip
        {
            Width = width,
            Height = height,
            Albedo = albedo,
            AlbedoMemory = albedoMemory,
            AlbedoView = albedoView,
            Normal = normal,
            NormalMemory = normalMemory,
            NormalView = normalView,
            Depth = depth,
            DepthMemory = depthMemory,
            DepthView = depthView,
            Buffer = buffer,
            Memory = memory,
            Mapped = (byte*)allocated.PMappedData,
            Address = System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address),
            Bytes = bytes,
        };

        var infos = stackalloc VkDescriptorImageInfo[2];
        infos[0] = new VkDescriptorImageInfo { ImageView = albedoView, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[1] = new VkDescriptorImageInfo { ImageView = normalView, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        var writes = stackalloc VkWriteDescriptorSet[2];
        writes[0] = new VkWriteDescriptorSet { DstSet = _resolveSet, DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.SampledImage, ImageInfo = &infos[0] };
        writes[1] = new VkWriteDescriptorSet { DstSet = _resolveSet, DstBinding = 1, DescriptorCount = 1, DescriptorType = VkDescriptorType.SampledImage, ImageInfo = &infos[1] };
        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 2, writes, 0, null);
    }

    // With nothing left to bake, the strip goes; the worker has copied the atlas out by now.
    private void ReleaseStrip()
    {
        foreach (var mesh in _pending)
        {
            if (mesh.Impostor!.State is ImpostorState.Queued or ImpostorState.Baking or ImpostorState.Probing or ImpostorState.WaitingForMaterials)
            {
                return;
            }
        }

        // Frames still in flight may read the descriptor set, never the strip: the last row finished Frames ago.
        DestroyStrip();
    }

    private (VkImage Image, VmaAllocation Memory, VkImageView View) CreateImage(VkFormat format, int width, int height, VkImageUsageFlags usage, VkImageAspectFlags aspect)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = format,
            Extent = new VkExtent3D(width, height, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = usage,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        var view = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = aspect, LevelCount = 1, LayerCount = 1 },
            },
            null);
        return (image, memory, view);
    }

    private void DestroyStrip()
    {
        if (_strip.Bytes == 0)
        {
            return;
        }

        _device.DestroyImageView(_strip.AlbedoView, null);
        _device.DestroyImageView(_strip.NormalView, null);
        _device.DestroyImageView(_strip.DepthView, null);
        _gpu.Allocator.DestroyImage(_strip.Albedo, _strip.AlbedoMemory);
        _gpu.Allocator.DestroyImage(_strip.Normal, _strip.NormalMemory);
        _gpu.Allocator.DestroyImage(_strip.Depth, _strip.DepthMemory);
        _gpu.Allocator.DestroyBuffer(_strip.Buffer, _strip.Memory);
        _strip = default;
    }

    private VkPipeline CreateBakePipeline(VkPipelineCache cache, VertexKind kind)
    {
        fixed (byte* vertex = "bakeVertex\0"u8)
        fixed (byte* fragment = "bakeFragment\0"u8)
        {
            var kindValue = (uint)kind;
            var entry = new VkSpecializationMapEntry { ConstantID = 0, Offset = (Brutal.ByteSize32)0, Size = (Brutal.ByteSize64)sizeof(uint) };
            var specialization = new VkSpecializationInfo { MapEntryCount = 1, MapEntries = &entry, DataSize = (Brutal.ByteSize64)sizeof(uint), Data = &kindValue };
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = _bakeModule, Name = vertex, SpecializationInfo = &specialization };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = _bakeModule, Name = fragment, SpecializationInfo = &specialization };
            var binding = new VkVertexInputBindingDescription { Binding = 0, Stride = (Brutal.ByteSize32)PackedVertex.Bytes, InputRate = VkVertexInputRate.Vertex };
            var attributes = stackalloc VkVertexInputAttributeDescription[5];
            attributes[0] = new VkVertexInputAttributeDescription { Location = 0, Binding = 0, Format = VkFormat.R32G32B32SFloat, Offset = (Brutal.ByteSize32)0 };
            attributes[1] = new VkVertexInputAttributeDescription { Location = 1, Binding = 0, Format = VkFormat.R32UInt, Offset = (Brutal.ByteSize32)12 };
            attributes[2] = new VkVertexInputAttributeDescription { Location = 2, Binding = 0, Format = VkFormat.R32UInt, Offset = (Brutal.ByteSize32)16 };
            attributes[3] = new VkVertexInputAttributeDescription { Location = 3, Binding = 0, Format = VkFormat.R32G32SFloat, Offset = (Brutal.ByteSize32)20 };
            attributes[4] = new VkVertexInputAttributeDescription { Location = 4, Binding = 0, Format = VkFormat.R8G8B8A8UNorm, Offset = (Brutal.ByteSize32)28 };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo
            {
                VertexBindingDescriptionCount = 1,
                VertexBindingDescriptions = &binding,
                VertexAttributeDescriptionCount = 5,
                VertexAttributeDescriptions = attributes,
            };
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = VkPolygonMode.Fill,
                CullMode = VkCullModeFlags.BackBit,
                FrontFace = VkFrontFace.CounterClockwise,
                LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };
            var depthState = new VkPipelineDepthStencilStateCreateInfo { DepthTestEnable = true, DepthWriteEnable = true, DepthCompareOp = VkCompareOp.Less };
            var blendAttachments = stackalloc VkPipelineColorBlendAttachmentState[2];
            blendAttachments[0] = new VkPipelineColorBlendAttachmentState
            {
                ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            blendAttachments[1] = blendAttachments[0];
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 2, Attachments = blendAttachments };
            var dynamicStates = stackalloc VkDynamicState[3];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            dynamicStates[2] = VkDynamicState.CullMode;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 3, DynamicStates = dynamicStates };
            var formats = stackalloc VkFormat[2];
            formats[0] = AlbedoFormat;
            formats[1] = NormalFormat;
            var rendering = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 2, ColorAttachmentFormats = formats, DepthAttachmentFormat = DepthFormat };
            var info = new VkGraphicsPipelineCreateInfo
            {
                Next = &rendering,
                StageCount = 2,
                Stages = stages,
                VertexInputState = &vertexInput,
                InputAssemblyState = &assembly,
                ViewportState = &viewport,
                RasterizationState = &raster,
                MultisampleState = &multisample,
                DepthStencilState = &depthState,
                ColorBlendState = &blend,
                DynamicState = &dynamic,
                Layout = _bakeLayout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateGraphicsPipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
            return pipeline;
        }
    }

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

    private static void Check(CompiledShader shader, int pushBytes, string push)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's Impostor shader {shader.Request} failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != pushBytes)
        {
            throw new InvalidOperationException(
                $"{shader.Request}'s push constants take {shader.Layout.PushConstantBytes} bytes and ImpostorBaker.{push} {pushBytes}: make the two layouts match.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "An Impostor bake failed, so its mesh keeps drawing its last Detail Level at every size: {Problem}")]
    private static partial void LogBakeFailed(ILogger logger, string problem);

    private sealed record BakeInputs(DetailLevel Level, ImpostorRequest Request, VertexKind Kind, byte[][] Materials);

    // impostor-bake.slang's push constants, cbuffer Bake.
    [StructLayout(LayoutKind.Sequential)]
    private struct BakePush
    {
        public ulong Materials;
        public uint Material;
        private readonly uint _pad;
        public float4 Sphere;
        public float4 Direction;
        public float4 Right;
        public float4 Up;
    }

    // impostor-resolve.slang's push constants, cbuffer Resolve.
    [StructLayout(LayoutKind.Sequential)]
    private struct ResolvePush
    {
        public ulong Albedo;
        public ulong NormalDepth;
        public uint Width;
        public uint Rows;
        public uint FirstRow;
        public uint Side;
    }

    private struct Strip
    {
        public int Width;
        public int Height;
        public VkImage Albedo;
        public VmaAllocation AlbedoMemory;
        public VkImageView AlbedoView;
        public VkImage Normal;
        public VmaAllocation NormalMemory;
        public VkImageView NormalView;
        public VkImage Depth;
        public VmaAllocation DepthMemory;
        public VkImageView DepthView;
        public VkBuffer Buffer;
        public VmaAllocation Memory;
        public byte* Mapped;
        public ulong Address;
        public long Bytes;
    }
}
