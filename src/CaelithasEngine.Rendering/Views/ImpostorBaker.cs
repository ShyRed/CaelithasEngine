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

// Where a mesh's full Impostor stands. Until it is Ready its quick one draws (QuickState), or before that its last mesh
// level at every size.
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

// Where a mesh's quick Impostor stands, the small one that draws until the full one is Ready (docs/design/impostors.md,
// "Quick"). Done: it draws, failed, or the full one came first.
internal enum QuickState
{
    None,
    Baking,
    Uploading,
    Done,
}

// A bake that holds the strip: what it draws, and how far it is. Owned by the main thread but for Copied, which the
// worker sets once it has copied the atlas out, so the strip is free for the next bake while it finishes this one.
internal sealed class ImpostorBake(Mesh mesh, ImpostorRequest request, Material[] materials, bool quick)
{
    public Mesh Mesh { get; } = mesh;

    public ImpostorRequest Request { get; } = request;

    // The mesh's materials when the bake began, one per Submesh, whatever is swapped in meanwhile.
    public Material[] Materials { get; } = materials;

    public bool Quick { get; } = quick;

    // The next row of frames to draw, and the baker's recorded Frame of the last.
    public int NextRow { get; set; }

    public long LastRowFrame { get; set; }

    public bool Finishing { get; set; }

    public volatile bool Copied;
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

    // The atlases it draws as a material: base colour the albedo, normal the normal and depth, the factors Level 0's. The
    // quick ones, then the full ones.
    public Material? Material { get; private set; }

    // The same for atlases still on their way to the GPU, which replace Material once both are whole.
    public Material? Arriving { get; private set; }

    public QuickState Quick { get; set; }

    // The quick bake's finish, and the materials it draws while its rows are being recorded.
    public Task<ImpostorProbe>? QuickWork { get; set; }

    public Material[] QuickBaked { get; set; } = [];

    // The mesh's materials when its probe began: the key hashes them and the bake draws them, so a swap meanwhile
    // (Mesh.SetMaterials) never bakes other materials under that key.
    public Material[] Baked { get; set; } = [];

    // The mesh row's word for the atlases in Material (ImpostorFrames.Word), or 0 before the first.
    public uint Word { get; private set; }

    // Other atlases are on their way instead of those that were.
    public void Expect(Material arriving, MaterialTable materials)
    {
        Remove(Arriving, materials);
        Arriving = arriving;
    }

    // The atlases that arrived draw from this Frame on, and those before them go.
    public void Draw(in ImpostorRequest request, MaterialTable materials)
    {
        Remove(Material, materials);
        (Material, Arriving, Word) = (Arriving, null, ImpostorFrames.Word(request));
    }

    // The mesh was disposed: its atlases go. What a worker still makes of it nobody takes (ImpostorBaker.Update), so none come later.
    public void LetGo(MaterialTable materials)
    {
        Remove(Material, materials);
        Remove(Arriving, materials);
        (Material, Arriving, Word) = (null, null, 0);
        (Baked, QuickBaked) = ([], []);
    }

    private static void Remove(Material? atlases, MaterialTable materials)
    {
        if (atlases is not null)
        {
            materials.Remove(atlases);
        }
    }
}

// What a probe or a finish hands back: the cache key and the atlas, or none to bake.
internal sealed record ImpostorProbe(AssetCacheKey Key, ImpostorAtlasLevels? Atlas, string? Problem = null);

// Bakes the Impostors of meshes drawn with one on the GPU, one mesh at a time, without stalling a Frame
// (docs/design/impostors.md). On first use a worker hashes the mesh's Level 0, request and materials into an Asset
// Cache key and reads the atlas if a bake is cached. Otherwise, once the materials' textures are on the GPU in full,
// the cull pass draws one row of frames per Frame into a strip at twice the atlas's resolution and halves it into a
// host-visible copy of the atlas (impostor-bake.slang, impostor-resolve.slang). When every row has finished, a worker
// dilates, mips and encodes it (ImpostorAtlas) and writes the cache; then its two textures stream in like any other,
// and the mesh draws its Impostor once both are whole. A mesh whose full bake has to wait, for its fine materials or for
// other meshes', first gets a quick one: the same bake into a small atlas from the materials it has, never cached.
internal sealed unsafe partial class ImpostorBaker : IDisposable
{
    public static readonly ShaderRequest BakeShader = new("engine/shaders/impostor-bake.slang", "bakeVertex", "bakeFragment");

    public static readonly ShaderRequest ResolveShader = new("engine/shaders/impostor-resolve.slang", "bakeResolve");

    // Rows of frames drawn per Frame: a row is one strip, about 0.25 ms on the RTX 5090 for a 20,000-triangle Level 0.
    public const int RowsPerFrame = 1;

    // How many times smaller across a quick atlas is than the full one: 512 texels for the default 2048.
    private const int QuickDivisor = 4;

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

    // The bake that holds the strip: from StartBake until its rows are no longer in flight and its worker has copied the
    // atlas out, whatever becomes of its mesh. No other bake starts meanwhile.
    private ImpostorBake? _bake;

    // The last finish of each kind: one full and one quick finish run at a time, as each takes many cores.
    private Task _fullFinish = Task.CompletedTask;
    private Task _quickFinish = Task.CompletedTask;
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

    // How many full bakes ran on the GPU, for tests that check a cached atlas skips the bake, and how many quick ones.
    internal int GpuBakes { get; private set; }

    internal int QuickBakes { get; private set; }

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

    // Before the Frame acquires its image, on the main thread: moves the bake in the strip and each pending Impostor on by
    // at most one step. A free strip goes to a quick bake before any full one, and of each kind to the mesh a View wants
    // most: its largest projected size, then its instances (ViewPass's PrepareBakeOrder), so the trees nearest their
    // Impostor's switch bake first.
    public void Update()
    {
        UpdateStrip();
        if (_bake is null && !Hold)
        {
            StartNext();
        }

        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            var mesh = _pending[i];
            var impostor = mesh.Impostor!;
            if (mesh.IsDisposed)
            {
                // Its bake lets go of the strip by itself (UpdateStrip), and nobody takes what a worker still makes of it.
                impostor.State = ImpostorState.Failed;
                _pending.RemoveAt(i);
                continue;
            }

            UpdateQuick(impostor);
            switch (impostor.State)
            {
                case ImpostorState.WaitingForMaterials when mesh.IsResident && TexturesWhole(mesh):
                    StartProbe(mesh);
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
                case ImpostorState.Finishing when impostor.Work!.IsCompleted:
                    var finished = impostor.Work.Result;
                    impostor.Work = null;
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
                case ImpostorState.Uploading when Whole(impostor.Arriving!):
                    impostor.Draw(impostor.Request, _materials);
                    impostor.State = ImpostorState.Ready;
                    break;
            }

            // A quick one still on its way draws even when the full bake failed.
            if (impostor.State == ImpostorState.Ready
                || (impostor.State == ImpostorState.Failed && impostor.Quick is QuickState.None or QuickState.Done))
            {
                _pending.RemoveAt(i);
            }
        }

        if (_bake is null)
        {
            ReleaseStrip();
        }
    }

    // Whether nobody takes what a bake makes any more: its mesh is gone, or the full atlas came from the cache first.
    private static bool Abandoned(ImpostorBake bake) =>
        bake.Mesh.IsDisposed || (bake.Quick && bake.Mesh.Impostor!.Quick != QuickState.Baking);

    private void StartProbe(Mesh mesh)
    {
        var impostor = mesh.Impostor!;
        impostor.Baked = [.. mesh.MaterialSlots];
        var inputs = Inputs(mesh);
        impostor.Work = Task.Run(() => Probe(inputs, _cache));
        impostor.State = ImpostorState.Probing;
    }

    // Moves the bake in the strip on: its finish starts once every row is on the host, and the strip is free again once
    // the worker has copied the atlas out, or the bake is abandoned and no Frame in flight draws into it.
    private void UpdateStrip()
    {
        if (_bake is not { } bake)
        {
            return;
        }

        if (!bake.Finishing)
        {
            if (_recorded - bake.LastRowFrame < Swapchain.FramesInFlight)
            {
                return;
            }

            if (!Abandoned(bake))
            {
                if (bake.NextRow >= bake.Request.Views)
                {
                    FinishBake(bake);
                }

                return;
            }
        }
        else if (!bake.Copied)
        {
            return;
        }

        _bake = null;
    }

    // Moves a mesh's quick Impostor on, from its finish to its textures being whole.
    private void UpdateQuick(MeshImpostor impostor)
    {
        if (impostor.Quick == QuickState.Baking && impostor.QuickWork is { IsCompleted: true } work)
        {
            impostor.QuickWork = null;
            var finished = work.Result;
            if (finished.Atlas is null)
            {
                LogQuickFailed(_logger, finished.Problem ?? "no atlas");
                impostor.Quick = QuickState.Done;
            }
            else
            {
                impostor.Expect(AtlasMaterial(impostor.Source, impostor.QuickBaked, finished.Atlas), _materials);
                impostor.Quick = QuickState.Uploading;
            }

            impostor.QuickBaked = [];
        }
        else if (impostor.Quick == QuickState.Uploading && Whole(impostor.Arriving!))
        {
            impostor.Draw(QuickRequest(impostor.Request), _materials);
            impostor.Quick = QuickState.Done;
        }
    }

    // Gives the free strip to the next bake: the quick one wanted most, and with none wanted or finishing, the full one.
    private void StartNext()
    {
        var queued = 0;
        foreach (var mesh in _pending)
        {
            queued += mesh.Impostor!.State == ImpostorState.Queued && !mesh.IsDisposed ? 1 : 0;
        }

        // A lone mesh with fine materials needs no quick one: its full bake starts now. With others about, of whatever
        // state, it waits: quick bakes go first.
        var waits = queued > 1 || !_fullFinish.IsCompleted;
        foreach (var mesh in _pending)
        {
            waits = waits || (!mesh.IsDisposed && WantsQuick(mesh, waits: false));
        }

        Mesh? quick = null, full = null;
        foreach (var mesh in _pending)
        {
            if (mesh.IsDisposed)
            {
                continue;
            }

            if (WantsQuick(mesh, waits))
            {
                quick = MoreWanted(mesh, quick);
            }
            else if (mesh.Impostor!.State == ImpostorState.Queued)
            {
                full = MoreWanted(mesh, full);
            }
        }

        if (quick is not null)
        {
            if (_quickFinish.IsCompleted)
            {
                var impostor = quick.Impostor!;
                impostor.QuickBaked = impostor.State == ImpostorState.Queued ? impostor.Baked : [.. quick.MaterialSlots];
                impostor.Quick = QuickState.Baking;
                QuickBakes++;
                StartBake(new ImpostorBake(quick, QuickRequest(impostor.Request), impostor.QuickBaked, quick: true));
            }
        }
        else if (full is not null && _quickFinish.IsCompleted && _fullFinish.IsCompleted)
        {
            var impostor = full.Impostor!;
            impostor.State = ImpostorState.Baking;
            GpuBakes++;
            StartBake(new ImpostorBake(full, impostor.Request, impostor.Baked, quick: false));
        }
    }

    // Whether a mesh's quick bake can start and is worth it: its full one has to wait, for the fine materials or, with
    // waits, for other meshes' bakes.
    private static bool WantsQuick(Mesh mesh, bool waits)
    {
        var impostor = mesh.Impostor!;
        if (impostor.Quick != QuickState.None || !HasQuick(impostor.Request))
        {
            return false;
        }

        return impostor.State switch
        {
            ImpostorState.WaitingForMaterials => mesh.IsResident && AnyCoarse(mesh) && TexturesWhole(mesh, coarse: true),
            ImpostorState.Queued => waits,
            _ => false,
        };
    }

    // The mesh a View wants more: the larger wanted projected size, then the more instances, then the first queued.
    private Mesh MoreWanted(Mesh mesh, Mesh? best)
    {
        if (best is null)
        {
            return mesh;
        }

        var (size, count) = mesh.BakeFrame == Frame ? (mesh.WantedSize, mesh.WantedCount) : (0f, 0);
        var (bestSize, bestCount) = best.BakeFrame == Frame ? (best.WantedSize, best.WantedCount) : (0f, 0);
        return size > bestSize || (size == bestSize && count > bestCount) ? mesh : best;
    }

    // The quick bake's request: a quarter of the side, a sixteenth of the texels to encode.
    private static ImpostorRequest QuickRequest(in ImpostorRequest request) => request with { AtlasSize = request.AtlasSize / QuickDivisor };

    // Whether an atlas that small is still one the renderer bakes (Mesh.Bakeable).
    private static bool HasQuick(in ImpostorRequest request) =>
        request.AtlasSize / QuickDivisor >= 64 && request.AtlasSize / QuickDivisor / request.Views >= 4;

    // In the cull pass, before any cull: the current bake's next rows of frames, each resolved into the atlas copy.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot)
    {
        _recorded++;
        if (_bake is not { } bake || Abandoned(bake) || bake.NextRow >= bake.Request.Views)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        if (bake.NextRow == 0)
        {
            // The atlas copy starts empty: the border past the last whole frame is never drawn.
            table.vkCmdFillBuffer.Invoke(commands, _strip.Buffer, default, (Brutal.ByteSize64)AtlasBytes(bake.Request), 0);
            GpuArena.Barrier(_device, commands, VkPipelineStageFlags2.AllTransferBit, VkAccessFlags2.TransferWriteBit, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit);
        }

        for (var r = 0; r < RowsPerFrame && bake.NextRow < bake.Request.Views; r++)
        {
            RecordRow(commands, slot, bake, bake.NextRow++);
        }

        bake.LastRowFrame = _recorded;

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

        _fullFinish.Wait();
        _quickFinish.Wait();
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

    private static bool AnyCoarse(Mesh mesh)
    {
        foreach (var material in mesh.MaterialSlots)
        {
            if (material.Coarse)
            {
                return true;
            }
        }

        return false;
    }

    // What the bake samples must be whole on the GPU: each Submesh material's base colour and normal at level 0. coarse:
    // whether a coarse rung's will do, as for a quick bake.
    private static bool TexturesWhole(Mesh mesh, bool coarse = false)
    {
        foreach (var material in mesh.MaterialSlots)
        {
            // Nothing made from a coarse rung is cached: the full bake waits for the fine material's swap.
            if ((material.Coarse && !coarse) || !Whole(material))
            {
                return false;
            }
        }

        return true;
    }

    // Whether a material's base colour and normal textures are on the GPU at level 0.
    private static bool Whole(Material material)
    {
        return Whole(material.BaseColorTexture) && Whole(material.NormalTexture);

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

    private void StartBake(ImpostorBake bake)
    {
        var cell = ImpostorFrames.CellSize(bake.Request);
        EnsureStrip(bake.Request.Views * cell * 2, cell * 2, AtlasBytes(bake.Request));
        bake.LastRowFrame = _recorded;
        _bake = bake;
    }

    // Every row is on the host: a worker copies the atlas out of the strip and finishes it. Only a full one is cached.
    private void FinishBake(ImpostorBake bake)
    {
        GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_strip.Memory, (Brutal.ByteSize)0, (Brutal.ByteSize)(nuint)AtlasBytes(bake.Request)), "vmaInvalidateAllocation");
        var impostor = bake.Mesh.Impostor!;
        var mapped = (nint)_strip.Mapped;
        var key = impostor.Key;
        var cache = _cache;
        var options = bake.Quick ? _workers.QuickOptions : _workers.Options;
        var work = _workers.Run(() => Finish(bake, mapped, key, cache, options));
        bake.Finishing = true;
        if (bake.Quick)
        {
            impostor.QuickWork = work;
            _quickFinish = work;
        }
        else
        {
            impostor.Work = work;
            _fullFinish = work;
            impostor.State = ImpostorState.Finishing;
        }
    }

    // Both atlases as RGBA8, as the strip's host copy holds them.
    private static long AtlasBytes(in ImpostorRequest request) => 2L * request.AtlasSize * request.AtlasSize * 4;

    private static ImpostorProbe Finish(ImpostorBake bake, nint mapped, AssetCacheKey key, AssetCache cache, ParallelOptions options)
    {
        try
        {
            var request = bake.Request;
            var bytes = (int)(AtlasBytes(request) / 2);
            byte[] albedo, normal;
            try
            {
                albedo = new ReadOnlySpan<byte>((byte*)mapped, bytes).ToArray();
                normal = new ReadOnlySpan<byte>((byte*)mapped + bytes, bytes).ToArray();
            }
            finally
            {
                bake.Copied = true;
            }

            var (a, n) = ImpostorAtlas.FinishRgba(albedo, normal, request.AtlasSize, ImpostorFrames.CellSize(request), request.Views, options);
            var atlas = ImpostorAtlas.Encode(request.AtlasSize, a, n, options);
            if (!bake.Quick)
            {
                cache.Write(key, ImpostorAtlas.Write(atlas));
            }

            return new ImpostorProbe(key, atlas);
        }
        catch (OperationCanceledException)
        {
            // The baker is being disposed, and nobody takes the atlas.
            return new ImpostorProbe(key, null);
        }
        catch (Exception e) when (e is AggregateException or InvalidOperationException or IOException)
        {
            // AggregateException: what a loop's body threw.
            return new ImpostorProbe(key, null, e.Message);
        }
    }

    // The full atlas is on its way. A quick one that does not draw yet never will: its bake is abandoned.
    private void Arrive(Mesh mesh, ImpostorAtlasLevels atlas)
    {
        var impostor = mesh.Impostor!;
        impostor.Expect(AtlasMaterial(impostor.Source, impostor.Baked, atlas), _materials);
        impostor.Quick = QuickState.Done;
        impostor.QuickWork = null;
        impostor.QuickBaked = [];
        impostor.State = ImpostorState.Uploading;
    }

    // The atlas's two textures stream in; the material names them with Level 0's mean factors.
    private Material AtlasMaterial(DetailLevel source, Material[] baked, ImpostorAtlasLevels atlas)
    {
        var side = atlas.Side;
        var name = ++_created;
        var albedo = TextureLoader.FromLevels(AssetName.Parse($"generated/impostor-{name}-albedo.ktx2"), Ktx2Format.Bc7Srgb, side, side, atlas.Albedo);
        var normalDepth = TextureLoader.FromLevels(AssetName.Parse($"generated/impostor-{name}-normal.ktx2"), Ktx2Format.Bc7Unorm, side, side, atlas.NormalDepth);
        _streaming.Arrive(albedo);
        _streaming.Arrive(normalDepth);
        var (metallic, roughness) = MeanFactors(source, baked);
        return new Material
        {
            BaseColorTexture = albedo,
            NormalTexture = normalDepth,
            AlphaMode = AlphaMode.Mask,
            AlphaCutoff = ImpostorAtlas.Threshold,
            Metallic = metallic,
            Roughness = roughness,
            // Its leaves shine through as the mesh's do; the atlas does not tell leaf from bark, so its bark does too.
            Foliage = Array.Exists(baked, static material => material.Foliage),
        };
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
    private void RecordRow(VkCommandBuffer commands, int slot, ImpostorBake bake, int row)
    {
        ref var table = ref _device.PInvoke;
        var mesh = bake.Mesh;
        var request = bake.Request;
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
            RenderArea = new VkRect2D { Extent = new VkExtent2D(request.Views * frame, frame) },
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
        var slots = bake.Materials;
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
                _gpu.CheckAddresses(push);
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
        _gpu.CheckAddresses(resolve);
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

    // The strip's targets and the atlas copy, at least as large as a bake needs: kept for the next waiting bake, and a
    // smaller one draws into their corner, so quick and full bakes in turn never make them anew.
    private void EnsureStrip(int width, int height, long bytes)
    {
        if (_strip.Width >= width && _strip.Height >= height && _strip.Bytes >= bytes)
        {
            return;
        }

        (width, height, bytes) = (Math.Max(width, _strip.Width), Math.Max(height, _strip.Height), Math.Max(bytes, _strip.Bytes));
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

    // With no bake in the strip and nothing left that may need one, it goes; no worker reads it by now.
    private void ReleaseStrip()
    {
        if (_strip.Bytes == 0)
        {
            return;
        }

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

    [LoggerMessage(Level = LogLevel.Warning, Message = "An Impostor bake failed, so its mesh keeps drawing its quick Impostor or its last Detail Level at every size: {Problem}")]
    private static partial void LogBakeFailed(ILogger logger, string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A quick Impostor bake failed, so its mesh draws its last Detail Level at every size until the full one is done: {Problem}")]
    private static partial void LogQuickFailed(ILogger logger, string problem);

    private sealed record BakeInputs(DetailLevel Level, ImpostorRequest Request, VertexKind Kind, byte[][] Materials);

    // impostor-bake.slang's push constants, cbuffer Bake.
    [StructLayout(LayoutKind.Sequential)]
    private struct BakePush : IAddressRecord
    {
        public ulong Materials;
        public uint Material;
        private readonly uint _pad;
        public float4 Sphere;
        public float4 Direction;
        public float4 Right;
        public float4 Up;

        public readonly string? NullAddress =>
            Materials == 0 ? nameof(Materials) : null;
    }

    // impostor-resolve.slang's push constants, cbuffer Resolve.
    [StructLayout(LayoutKind.Sequential)]
    private struct ResolvePush : IAddressRecord
    {
        public ulong Albedo;
        public ulong NormalDepth;
        public uint Width;
        public uint Rows;
        public uint FirstRow;
        public uint Side;

        public readonly string? NullAddress =>
            Albedo == 0 ? nameof(Albedo) :
            NormalDepth == 0 ? nameof(NormalDepth) : null;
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
