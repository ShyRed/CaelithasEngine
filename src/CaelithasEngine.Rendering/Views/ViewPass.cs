using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// What the Views pass and the Atmosphere draw, owned by the main thread: the renderer fills it, the passes read it
// while recording.
internal sealed class ViewContent
{
    public readonly List<View> Views = [];
    public readonly List<MeshInstance> Meshes = [];
    public readonly List<InstanceGroup> Groups = [];
    public readonly List<LocalLight> Lights = [];

    // Whether a mesh with bones was ever made: the posing pass runs from then on.
    public bool HasBones;

    // Every CPU Scatter variant slot's row (CpuScatterLayers), resolved each Frame (ViewPass.ResolveProxies).
    public readonly List<Mesh> Proxies = [];
    public readonly List<AtmosphereInstance> Atmospheres = [];
    public readonly List<TerrainInstance> Terrains = [];
    public ReferenceFrames? Frames;
    public DirectionalLight Light = new(default, new double3(0.4, 1, 0.6), new float3(1, 1, 1), 0.15f);
    public Wind Wind;
    public readonly GustDrift Gusts = new();

    // The air whose gusts the maps hold, once a game hands it in; nothing reads them yet but tests.
    public AirField? Air;
    public GustMaps? GustMaps;

    // Seconds into the wind's period (FoliageWind.Period) to sway at, in place of the clock's: a golden holds it.
    public double? WindSeconds;
    public Exposure Exposure = Exposure.Daylight;
    public readonly SkyObjects SkyObjects = new();

    // The app's clock, for what moves on screen without game time, such as twinkling stars.
    public TimeProvider Time = TimeProvider.System;

    // The Atmosphere pass while there is an Atmosphere and a View: it lights each View's meshes and draws its sky.
    public AtmospherePass? Atmosphere;

    // The sky as specular ambient reads it, once a View or an Atmosphere was added: the Atmosphere writes it, the
    // receivers' set names it either way.
    public SkyRadiance? SkyRadiance;

    // The forest canopy map, likewise: Renderer.AddCanopy's layer places its crowns.
    public Canopy? Canopy;

    // The Ground Cover map, likewise: the grass's drawn Nodes fill it.
    public GroundCover? GroundCover;

    // Where the grass is pressed down, once a grass layer was added, and the contacts that press it this Frame.
    public InteractionField? Interaction;
    public readonly GrassContacts Contacts = new();

    // How the clouds draw, from the settings each Frame.
    public CloudQuality Clouds = CloudQuality.High;

    // How finely GTAO searches, from the settings each Frame.
    public OcclusionQuality Occlusion = OcclusionQuality.Medium;

    // Whether the sun's contact shadows draw while it casts shadows, from the settings each Frame.
    public bool ContactShadows = true;

    // Whether one sees into the terrains' liquid, from the settings each Frame.
    public ClearWater ClearWater;

    // The terrain draw once a terrain was added: it streams in Prepare and draws inside each View after its meshes.
    public TerrainDraw? Terrain;

    // The GPU Scatter once a layer was added: it places Nodes in the cull pass and adds their groups when they finish.
    public GpuScatter? Scatter;

    // The grass blades once a grass layer was added: they grow in each View's foliage phase from the Nodes' fields.
    public GrassDraw? Grass;

    // How far the GPU Scatter's instances draw (RenderingSettings.Scatter).
    public ScatterQuality ScatterQuality = ScatterQuality.High;

    // RenderingSettings.DetailBias, clamped.
    public float DetailBias;

    // What one instance's bias makes of its switch heights: the two biases together are clamped, and DetailScale holds the first already.
    public float SwitchScaleOf(float bias) => InstanceCull.SwitchScale(DetailBias, bias);

    // RenderingSettings.DetailBias as the factor on every switch distance, 2^-bias, clamped.
    public float DetailScale = 1;

    // RenderingSettings.FarDetailBias as the factor on every switch height past Level 0's, 2^bias, clamped.
    public float FarSwitchScale = 1;

    // RenderingSettings.ParallaxSteps, clamped.
    public int ParallaxSteps = 32;

    // RenderingSettings.PlainImpostors: the Views' Impostors show their nearest baked view alone.
    public bool PlainImpostors;

    // RenderingSettings.HexTiling: ground that asks for it is read through hexagons.
    public bool HexTiling;

    // RenderingSettings.FineLight: rough ground is lit by its Light Tiles.
    public bool FineLight;

    // RenderingSettings.TerrainGrid as the step between the rows and columns every terrain draws: 1 or 2.
    public int TerrainStep = 1;

    // RenderingSettings.OrbitReach, 1 to 16.
    public double OrbitReach = 1;

    // How the sun's shadows draw, from the settings each Frame.
    public ShadowQuality Shadows = ShadowQuality.High;

    // The luminance, pre-exposed, from which local light holds its colour (PostEffects.HoldColorStops), each Frame.
    public float HoldColorStart = 1;

    // How many local lights cast, and how finely, from the settings each Frame.
    public LocalShadowQuality LocalShadows = LocalShadowQuality.High;

    // Whether TAA resolves the Views (RenderingSettings.TemporalAa), from the settings each Frame: their projections
    // then jitter (TemporalAa).
    public bool TemporalAa;

    // While TAA is on: how many jitter phases a View cycles through (TemporalAa.PhasesAt), and the factor on every
    // texture's gradients, 2^mip bias (TemporalAa.GradientScale), from the Render Scale each Frame; 8 and 1 at 100%.
    public int JitterPhases = CaelithasEngine.Rendering.Views.TemporalAa.Phases;
    public float GradientScale = 1;


    // How many samples the Views keep, from the settings each Frame (off while TAA is on), and what their multisampled
    // colour starts as: the Scene Target's clear colour.
    public Msaa Msaa;
    public float4 ClearColor;

    // Removed Instance Groups, reused by the next ones added.
    private readonly Stack<InstanceGroup> _freeGroups = [];

    public InstanceGroup RentGroup() => _freeGroups.TryPop(out var group) ? group : new InstanceGroup();

    public void ReturnGroup(InstanceGroup group) => _freeGroups.Push(group);

    // Where removed groups last cast into the cached shadow cascades, in the cascades' frame, for the next Frame's
    // invalidation (ViewPass.InvalidateCasters), which empties it.
    public readonly List<(double3 Centre, double Radius)> DepartedShadows = [];

    public void Departed(InstanceGroup group)
    {
        if (group.ShadowRadius > 0)
        {
            DepartedShadows.Add((group.ShadowCentre, group.ShadowRadius));
        }
    }

    // The transform from a draw's frame into a camera's.
    [HotPath]
    public FrameTransform ToCamera(FrameId from, FrameId camera)
    {
        if (from == camera)
        {
            return FrameTransform.Identity;
        }

        var frames = Frames;
        if (frames is null)
        {
            ThrowNoFrames(from, camera);
        }

        return frames.Between(from, camera);
    }

    // The Wind's direction in a frame's axes, at a speed; none for still air.
    [HotPath]
    public double3 WindIn(FrameId frame, double speed)
    {
        if (!(speed > 0 && Wind.Strength > 0))
        {
            return default;
        }

        var d = Wind.Frame == default || Wind.Frame == frame ? Wind.Direction : ToCamera(Wind.Frame, frame).ApplyDirection(Wind.Direction);
        return d * (speed / d.Length());
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowNoFrames(FrameId from, FrameId camera) => throw new InvalidOperationException(
        $"A mesh, the light or an Atmosphere is in frame {from} and a camera in frame {camera}. Set Renderer.Frames to the Reference Frame chain that holds both.");
}

// The cull and Views passes (engine/shaders/cull.slang and mesh.slang). The cull pass, first, writes each View's
// constants, every Instance Group's camera-relative transform per View, the mesh table and one draw command per mesh,
// Detail Level and Submesh into the frame slot's ring; then per View one compute dispatch culls every instance and
// appends the visible ones to their commands' runs of the View's visible list, and a second compacts the commands that
// drew any into their pipeline bucket's run (vertex kind, fragment shader, sidedness).
// The Views pass draws each View twice. First the depth pre-pass, in dynamic-rendering scopes over the depth target,
// which the first clears to 0 (reversed-Z, D32_SFLOAT), and the thin G-buffer (ThinGBuffer): each View sets its
// viewport and scissor, clears its area so Views may overlap, and draws its instances with one
// vkCmdDrawIndexedIndirectCount per bucket that has commands, then, if its preset has outlines, each solid bucket again as
// an inverted hull, then every terrain (TerrainDraw); cut-outs and Detail Level fades discard here and nowhere else.
// Then one shading scope over the Scene Target, which it keeps, replays the same commands with depth EQUAL and writes
// off, shading each pixel once from the material table (MaterialTable) with the View's Shading Preset's pipelines (one
// shader module per preset, linked with its model), and draws the sky fill last at clip z = 0 with GREATER_OR_EQUAL,
// unless an Atmosphere draws the sky after it and lights its meshes. A preset with outlines then gets its lines from the
// View's own depth (ViewEdges) before the next View draws. Views share the passes and their targets
// (docs/design/views-and-depth.md, docs/design/rendering.md#gpu-driven-pipeline).
// Prepare runs before the Frame acquires its image and does everything a user's mistake can make throw; recording only
// reads what it prepared, so it cannot leave the frame slot's fence reset and unsubmitted. Neither allocates once the
// arrays, the ring and the work buffer have grown.
internal sealed unsafe partial class ViewPass : IDisposable
{
    // One per Shading Preset, by its Index: mesh.slang linked with the preset's module. Precise, as for the cull, the
    // Impostors and terrain: a driver that reorders the camera-relative sum (hi + M · local) + lo rounds at the scale of
    // the group's origin.
    public static readonly ImmutableArray<ShaderRequest> Shaders = [.. ShadingPreset.All.Select(static preset =>
        new ShaderRequest(
            "engine/shaders/mesh.slang", "meshVertex", "meshFragment", "prepassVertex", "prepassFragment", "prepassVertexFaded", "prepassFragmentFaded",
            "prepassVertexMasked", "prepassFragmentMasked", "shadowVertexMasked", "shadowFragmentMasked", "skyVertex", "skyFragment", "outlineVertex",
            "outlineFragment", "outlinePrepassVertex", "outlinePrepass", "outlinePrepassVertexFaded", "outlinePrepassFaded")
        {
            Links = [preset.Module],
            Floats = ShaderFloats.Precise,
        })];

    public static readonly ShaderRequest CullShader = new("engine/shaders/cull.slang", "cull") { Floats = ShaderFloats.Precise };

    public static readonly ShaderRequest CompactShader = new("engine/shaders/compact.slang", "compactCommands");

    public static readonly ShaderRequest HiZShader = new("engine/shaders/hiz.slang", "reduce", "reduceSamples");

    // Reversed-Z float depth and a stencil plane for the ground bit. Every Vulkan device draws into D24S8 or D32S8, and
    // AMD's lack D24S8.
    public const VkFormat DepthFormat = VkFormat.D32SFloatS8UInt;

    // The depth target's stencil bit that marks ground. Terrain and grass set it where they win the depth test and every
    // other surface clears it there, so the bit belongs to whatever a pixel shows, whatever order they drew in. The Anime
    // lines (ViewEdges) skip pixels that have it.
    internal const int GroundStencil = 1;

    // The aspects a barrier or a clear of the whole depth target names: depth and stencil.
    internal static readonly VkImageAspectFlags DepthAspects = RenderTargets.AspectOf(DepthFormat);

    private const VkShaderStageFlags Stages = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewContent _content;
    private readonly GraphResource _scene;
    private readonly GraphResource _depth;
    private readonly GraphResource _gbufferNormals;
    private readonly GraphResource _gbufferMaterials;
    private readonly GraphResource _gbufferMotion;
    // One per Shading Preset, by its Index.
    private readonly PipelineShader[] _modules = new PipelineShader[ShadingPreset.All.Length];
    private readonly VkPipelineLayout _layout;
    // The mesh module's SPIR-V, whose vertex entry points say which attributes each pipeline gives (SpirvInterface).
    private readonly ReadOnlyMemory<byte> _meshSpirv;
    // The pre-pass's, per preset, vertex kind and fragment shader, preset * 9 + kind * 3 + shader (MeshShading): a
    // bucket's pipeline in its preset's nine is bucket / 2. The posed kind's only once a mesh has bones (AddPosing).
    private readonly VkPipeline[] _prepassPipelines = new VkPipeline[ShadingPreset.All.Length * MeshBuckets / 2];
    // The shading draws', per preset and vertex kind, preset * 2 + kind: every bucket of a kind shares one, and the posed
    // kind shades as Static (ShadedAs).
    private readonly VkPipeline[] _meshPipelines = new VkPipeline[ShadingPreset.All.Length * 2];
    // Per preset with outlines: the hulls' pre-pass by vertex kind and solid or faded, preset * 6 + kind * 2 + faded,
    // and their shading by vertex kind, preset * 2 + kind; none for the rest.
    private readonly VkPipeline[] _outlinePrepassPipelines = new VkPipeline[ShadingPreset.All.Length * 6];
    private readonly VkPipeline[] _outlinePipelines = new VkPipeline[ShadingPreset.All.Length * 2];
    private VkPipeline _skyPipeline;
    private readonly VkPipelineCache _cache;
    private readonly ViewEdges? _edges;
    private readonly VkFormat _sceneFormat;
    private readonly GpuStreaming _streaming;
    private readonly Mesh _fallback;
    private readonly MeshBuffer _meshes;
    private readonly BiasedRows _biased;

    // For the test that they come and go.
    internal int BiasedRows => _biased.Count;
    private readonly InstancePool _pool;
    private readonly MaterialTable _materials;

    // The material table the Views draw from, which the grass's cards sample too.
    internal MaterialTable Materials => _materials;

    // What Prepare worked out for this Frame: per View its lights and what its ambient reads, and per View and group
    // its camera-relative transform, MeshInstances first.
    private ViewLighting[] _lighting = [];
    private float4[] _wind = [];
    private GustField[] _grassFields = [];
    private double _windSeconds;
    private float4 _windTime;
    private long _windStarted = -1;
    private GroupView[] _groupViews = [];
    private CullView[] _cullViews = [];
    private int _preparedViews;
    private int _preparedGroups;
    private long _frame;
    private bool _disposed;

    public ViewPass(
        GpuDevice gpu, ReadOnlySpan<CompiledShader> shaders, CompiledShader cullShader, CompiledShader compactShader, CompiledShader hizShader, CompiledShader edgeShader, CompiledShader occlusionShader, CompiledShader contactShader, CompiledShader lightGridShader, CompiledShader stillShader, CompiledShader clearWaterShader, CompiledShader behindShader, VkPipelineCache cache, GraphResource scene, VkFormat sceneFormat,
        GraphResource depth, ThinGBuffer gbuffer, ViewContent content, GpuStreaming streaming, Mesh fallback, MeshBuffer meshes, InstancePool pool,
        MaterialTable materials, ImpostorParts impostors)
    {
        foreach (var shader in shaders)
        {
            if (!shader.Succeeded)
            {
                throw new InvalidOperationException($"The engine's mesh shader {shader.Request} failed to compile:\n{shader.Diagnostics}");
            }

            if (shader.Layout.PushConstantBytes != sizeof(DrawPush))
            {
                throw new InvalidOperationException(
                    $"mesh.slang's push constants take {shader.Layout.PushConstantBytes} bytes and ViewPass.DrawPush {sizeof(DrawPush)}: make the two layouts match.");
            }
        }

        var formatProperties = default(VkFormatProperties);
        gpu.Physical.PInvoke.vkGetPhysicalDeviceFormatProperties.Invoke(gpu.Physical.Handle, DepthFormat, &formatProperties);
        // Drawing into it is all Vulkan requires of a depth-stencil format; the Hi-Z build, the lines and glare also sample it.
        var needed = VkFormatFeatureFlags.DepthStencilAttachmentBit | VkFormatFeatureFlags.SampledImageBit;
        if ((formatProperties.OptimalTilingFeatures & needed) != needed)
        {
            throw new NotSupportedException($"{gpu.Info.Name} can't draw into and sample a {DepthFormat} depth target, which the Views pass needs.");
        }

        (_clearWaterShader, _behindShader) = (clearWaterShader, behindShader);
        _gpu = gpu;
        _device = gpu.Device;
        _content = content;
        _streaming = streaming;
        _fallback = fallback;
        _meshes = meshes;
        _biased = new BiasedRows(meshes);
        _pool = pool;
        _materials = materials;
        _scene = scene;
        _sceneFormat = sceneFormat;
        _depth = depth;
        _gbufferNormals = gbuffer.Normals;
        _gbufferMaterials = gbuffer.Materials;
        _gbufferMotion = gbuffer.Motion;
        _meshSpirv = shaders[0].Spirv;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        try
        {
            for (var i = 0; i < _modules.Length; i++)
            {
                _modules[i] = new PipelineShader(_device, shaders[i]);
            }

            // Set 0 the material table, set 1 the receivers' set: the shadow maps and the ambient's images.
            _shadowMaps = new ShadowMaps(gpu);
            _stillMaps = new StillMaps(gpu, stillShader, cache, content.Time, impostors.Logger);
            _occlusion = new AmbientOcclusion(gpu, occlusionShader, cache);
            _contact = new ContactShadows(gpu, contactShader, cache);
            _lights = new Lights.LocalLights(gpu, lightGridShader, cache);
            _localMaps = new Lights.LocalShadowMaps(gpu);
            var range = new VkPushConstantRange { StageFlags = Stages, Size = (Brutal.ByteSize32)sizeof(DrawPush) };
            var setLayouts = stackalloc VkDescriptorSetLayout[2];
            setLayouts[0] = materials.SetLayout;
            setLayouts[1] = _shadowMaps.SetLayout;
            var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 2, SetLayouts = setLayouts, PushConstantRangeCount = 1, PushConstantRanges = &range };
            VkPipelineLayout layout;
            GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
            _layout = layout;
            _cache = cache;
            CreateMultisampling();
            CreateDrawPipelines();
            _edges = new ViewEdges(gpu, edgeShader, cache, sceneFormat);
            CreateCull(cullShader, compactShader, cache);
            CreateHiZ(hizShader, cache);
            CreateImpostors(impostors, cache);
            CreateCasters(cache);
        }
        catch
        {
            // Whatever was made before the failure; destroying a null handle does nothing.
            Dispose();
            throw;
        }
    }

    public static void Record(in PassContext pass) => ((ViewPass)pass.State!).RecordInto(pass);

    public static void RecordCull(in PassContext pass) => ((ViewPass)pass.State!).RecordCullInto(pass);

    // The Ground Cover map's pass, before the cull: its first barrier, then a redraw if Prepare asked for one. Its own pass
    // so the GPU timings name its cost ("ground cover").
    public static void RecordGroundCover(in PassContext pass) => ((ViewPass)pass.State!)._content.GroundCover?.Record(pass.Commands, pass.Slot);

    // Before the Frame acquires its image: every View's camera and light, every MeshInstance's record if it changed,
    // every drawn mesh's materials in the material table, and every group's transform relative to each camera, in
    // double. A missing or unknown frame, a disposed mesh or a camera in a Sector throws here.
    [HotPath]
    public void Prepare(int2 target)
    {
        _preparedViews = 0;
        _preparedGroups = 0;
        _frame++;

        // Before the groups are counted: Nodes whose counts are back join them.
        _content.Scatter?.Update();
        _content.Grass?.Adopt();
        ResolveProxies();
        PrepareGroupArrivals();
        _materials.Use(Material.Default, _frame);
        UseMaterials(_fallback);
        var views = _content.Views;
        var meshes = _content.Meshes;
        var groups = _content.Groups;
        var groupCount = meshes.Count + groups.Count;
        if (_lighting.Length < views.Count || _groupViews.Length < (views.Count + CasterRoom) * groupCount)
        {
            Grow(views.Count, groupCount);
        }

        for (var i = 0; i < meshes.Count; i++)
        {
            var instance = meshes[i];
            var mesh = instance.Mesh;
            mesh.ThrowIfDisposed();
            if (mesh.IsStreamed)
            {
                _streaming.Want(mesh);
            }

            UseMaterials(mesh);

            // A posed one draws its shape's row, whose materials are its mesh's; a rigid one with a bias a row with switches of its own.
            var rigid = mesh;
            mesh = instance.Drawn;
            if (mesh.Shape is not null)
            {
                mesh.SwitchScale = _content.SwitchScaleOf(instance.DetailBias);
            }
            else if (instance.DetailBias != 0 && mesh.IsResident)
            {
                mesh = _biased.RowFor(mesh, instance.DetailBias, _content.SwitchScaleOf(instance.DetailBias), _frame);
            }

            // A loaded mesh gets its row when it arrives on the main thread; until then it draws as the fallback.
            // A Foliage mesh sways, so it draws with the foliage and never feeds the Hi-Z pyramid.
            var record = new InstanceRecord(
                default, doubleQuat.Identity, 1, mesh.Row >= 0 ? mesh.Row : _fallback.Row, instance.Albedo, foliage: rigid.VertexKind == VertexKind.Foliage);
            if (!record.Same(instance.Written))
            {
                _pool.Write(instance.Slot, record);
                instance.Written = record;
            }
        }

        _biased.Sweep(_frame);
        var rows = _meshes.Rows;
        foreach (var group in groups)
        {
            foreach (var row in group.MeshRows)
            {
                if (rows[row] is { IsProxy: true } proxy)
                {
                    // A variant slot draws its target, and the mesh it replaced while the target fades in.
                    Use(proxy.Target);
                    Use(proxy.Arrival != 0 ? proxy.Previous : null);
                    Use(proxy.Own);
                }
                else
                {
                    Use(rows[row]);
                }
            }
        }

        for (var v = 0; v < views.Count; v++)
        {
            // The aspect only sets the projection, which recording works out for the View's area.
            var camera = new CameraView(views[v].Camera, 1);
            PrepareLights(v, camera);
            PrepareFollows(v, views[v], camera);
            WriteGroupViews(camera, v * groupCount);
            PreparePreviousGroups(v, v * groupCount);
            _wind[v] = WindIn(camera.Frame);
            PrepareGrassField(v, camera);
        }

        PreparePosing(views.Count, groupCount);
        PrepareBakeOrder(views.Count);
        PrepareWind(views.Count > 0 ? new CameraView(views[0].Camera, 1).Projection.Y * _content.DetailScale : 0);
        PrepareInteraction();
        _content.GustMaps?.Update(_content);
        if (_content.Grass is { } grass)
        {
            var atlas = grass.CardMaterial;
            grass.Prepare(meshes.Count, atlas is null ? -1 : _materials.Use(atlas, _frame));
        }
        _preparedViews = views.Count;
        _preparedGroups = groupCount;
        PrepareMultisampling();
        PrepareClearWater(target);
        _content.Terrain?.Prepare(target, _frame, _windSeconds, Follows, LastCameras);
        PrepareShadows(target, groupCount);
        PrepareOcclusion();
        PrepareCanopy();
        PrepareGroundCover();
        _baker!.Frame = _frame;
        _baker.Update();
    }

    // A mesh a group draws: streamed in while drawn, its materials and Impostor wanted.
    [HotPath]
    private void Use(Mesh? mesh)
    {
        if (mesh is null || mesh.IsDisposed)
        {
            return;
        }

        if (mesh.IsStreamed)
        {
            _streaming.Want(mesh);
        }

        UseMaterials(mesh);
    }

    // What each CPU Scatter variant slot draws this Frame (docs/design/progressive-content.md): its own mesh once
    // resident, else its resident Stand-in, else nothing. A change under placed instances starts an arrival: the new
    // target fades in over InstanceCull.ArrivalSeconds by the content's clock while the one it replaced fades out.
    [HotPath]
    private void ResolveProxies()
    {
        var now = _content.Time.GetTimestamp();
        foreach (var proxy in _content.Proxies)
        {
            // A Stand-in or an earlier own mesh that shows keeps showing until the own mesh is resident: no extra arrival.
            var target = proxy.Own is { IsResident: true, IsDisposed: false } own ? own
                : proxy.Target is { IsResident: true, IsDisposed: false } shown ? shown
                : proxy.StandIn is { IsResident: true, IsDisposed: false } standIn ? standIn
                : null;
            if (target != proxy.Target)
            {
                proxy.Previous = proxy.Placed > 0 ? proxy.Target : null;
                proxy.ArrivedAt = proxy.Placed > 0 ? now : long.MinValue;
                proxy.Target = target;
            }

            proxy.Arrival = target is null || proxy.ArrivedAt == long.MinValue
                ? (byte)0
                : InstanceCull.ArrivalThreshold(_content.Time.GetElapsedTime(proxy.ArrivedAt, now));
            if (proxy.Arrival == 0)
            {
                proxy.Previous = null;
                proxy.ArrivedAt = long.MinValue;
            }
        }
    }

    // Each fading group's arrival threshold: from the first Frame it is drawn, over InstanceCull.ArrivalSeconds by the
    // content's clock, so a placed CPU Scatter Node dissolves in rather than popping (cull.slang).
    [HotPath]
    private void PrepareGroupArrivals()
    {
        var now = _content.Time.GetTimestamp();
        foreach (var group in _content.Groups)
        {
            if (!group.Fades || !group.Uploaded)
            {
                continue;
            }

            if (group.ArrivedAt == long.MinValue)
            {
                group.ArrivedAt = now;
            }

            group.Arrival = InstanceCull.ArrivalThreshold(_content.Time.GetElapsedTime(group.ArrivedAt, now));
        }
    }

    // The Impostor bake order's inputs (ImpostorBaker): per mesh with an Impostor that a group draws, its largest
    // projected size from the first View, its bounding radius times the group's scale over the group's distance, and
    // the group's instances of it.
    [HotPath]
    private void PrepareBakeOrder(int views)
    {
        if (views == 0)
        {
            return;
        }

        var rows = _meshes.Rows;
        var groups = _content.Groups;
        var first = _content.Meshes.Count;
        for (var j = 0; j < groups.Count; j++)
        {
            var group = groups[j];
            if (group.Scatter)
            {
                continue;
            }

            ref readonly var seen = ref _groupViews[first + j];
            var offset = new float3(seen.High.X + seen.Low.X, seen.High.Y + seen.Low.Y, seen.High.Z + seen.Low.Z);
            var distance = MathF.Max(1, MathF.Sqrt((offset.X * offset.X) + (offset.Y * offset.Y) + (offset.Z * offset.Z)));
            var meshRows = group.MeshRows;
            var counts = group.MeshCounts;
            for (var k = 0; k < meshRows.Length; k++)
            {
                var mesh = rows[meshRows[k]];
                mesh = mesh is { IsProxy: true } ? mesh.Own : mesh;
                if (mesh?.Impostor is null)
                {
                    continue;
                }

                if (mesh.BakeFrame != _frame)
                {
                    mesh.BakeFrame = _frame;
                    mesh.WantedSize = 0;
                    mesh.WantedCount = 0;
                }

                mesh.WantedSize = MathF.Max(mesh.WantedSize, mesh.Sphere.W * seen.Row0.W / distance);
                mesh.WantedCount += counts[k];
            }
        }
    }

    // A View's two lights in its view axes and its sky's local axes: the Atmosphere's sun and moon, the stronger one
    // casting; without one, the DirectionalLight alone, its ambient a flat colour.
    [HotPath]
    private void PrepareLights(int v, in CameraView camera)
    {
        ref var lighting = ref _lighting[v];
        if (_content.Atmosphere is { } atmosphere)
        {
            var lights = atmosphere.Lights(v);
            var identity = FrameTransform.Identity;
            lighting.ToLight = new float4(camera.Direction(identity, lights.Caster), lights.Strength);
            lighting.Light = new float4(lights.CasterColor, _content.Light.Ambient);
            var second = lights.SecondColor;
            lighting.ToLight2 = second.X > 0 || second.Y > 0 || second.Z > 0 ? new float4(camera.Direction(identity, lights.Second), 0) : default;
            lighting.Light2 = new float4(second, 0);
            lighting.Local0 = new float4(camera.Direction(identity, lights.LocalX), 0);
            lighting.Local1 = new float4(camera.Direction(identity, lights.LocalY), 0);
            lighting.Local2 = new float4(camera.Direction(identity, lights.Up), 0);
            return;
        }

        var light = _content.Light;
        var toLight = light.Frame == default
            ? camera.Direction(FrameTransform.Identity, light.Direction)
            : camera.Direction(_content.ToCamera(light.Frame, camera.Frame), light.Direction);
        lighting.ToLight = new float4(toLight, 1);
        lighting.Light = new float4(light.Color, light.Ambient);
        lighting.ToLight2 = default;
        lighting.Light2 = default;

        // The flat ambient's harmonics are band 0 alone, so any axes serve: the view's own.
        lighting.Local0 = new float4(1, 0, 0, 0);
        lighting.Local1 = new float4(0, 1, 0, 0);
        lighting.Local2 = new float4(0, 0, 1, 0);
    }

    // The gusts' clock this Frame, in seconds, after Prepare: Effects drift in the wind the trees sway in.
    internal double WindClock => _windSeconds;

    // The Wind in a camera frame's axes, its direction times its strength, and its gusts: what ViewConstants.wind holds.
    [HotPath]
    private float4 WindIn(FrameId frame)
    {
        var wind = _content.Wind;
        var strength = wind.Strength;
        if (strength <= 0)
        {
            return default;
        }

        var d = wind.Frame == default ? wind.Direction : _content.ToCamera(wind.Frame, frame).ApplyDirection(wind.Direction);
        var scale = strength / Math.Sqrt((d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z));
        return new float4((float)(d.X * scale), (float)(d.Y * scale), (float)(d.Z * scale), wind.GustShare);
    }

    // The wind's clock, wrapped at its period in double so the shader's float keeps its precision, and the first
    // View's focal length times the Detail Level bias's factor, which calms far instances as the cull picks their
    // Impostor, in the shadow cascades as that View sees them. Each Foliage mesh's
    // row then grows by the most this wind moves it.
    [HotPath]
    private void PrepareWind(double focal)
    {
        double seconds;
        if (_content.WindSeconds is { } held)
        {
            seconds = held;
        }
        else
        {
            if (_windStarted < 0)
            {
                _windStarted = _content.Time.GetTimestamp();
            }

            seconds = _content.Time.GetElapsedTime(_windStarted).TotalSeconds;
        }

        _windSeconds = seconds;
        _content.Gusts.Advance(_content.Wind.Speed, seconds);
        var wrapped = seconds % FoliageWind.Period;
        _windTime = new float4((float)(wrapped < 0 ? wrapped + FoliageWind.Period : wrapped), (float)focal, _content.ParallaxSteps, 1);
    }

    // Every MeshInstance's and group's transform relative to a View's camera, from first on.
    [HotPath]
    private void WriteGroupViews(in CameraView camera, int first)
    {
        var meshes = _content.Meshes;
        var groups = _content.Groups;
        for (var i = 0; i < meshes.Count; i++)
        {
            _groupViews[first + i] = ViewOf(camera, meshes[i]);
        }

        for (var g = 0; g < groups.Count; g++)
        {
            _groupViews[first + meshes.Count + g] = ViewOf(camera, groups[g]);
        }
    }

    [HotPath]
    private GroupView ViewOf(in CameraView camera, MeshInstance instance)
    {
        var position = instance.Position;
        var relative = camera.Relative(_content.ToCamera(position.Frame, camera.Frame), position.Offset, instance.Rotation, instance.Scale);
        return new GroupView(relative, (float)Math.Abs(instance.Scale));
    }

    [HotPath]
    private GroupView ViewOf(in CameraView camera, InstanceGroup group)
    {
        var origin = group.Origin;
        var relative = camera.Relative(_content.ToCamera(origin.Frame, camera.Frame), origin.Offset, doubleQuat.Identity, 1);
        return new GroupView(relative, 1, group.Arrival);
    }

    // A mesh drawn this Frame: its glTF materials made Materials once it is resident, and each Material's record and
    // textures brought up to date, once per Frame. Until it is resident it draws as the fallback, with no textures.
    [HotPath]
    private void UseMaterials(Mesh mesh)
    {
        if (mesh.UsedFrame == _frame || !mesh.IsResident)
        {
            return;
        }

        mesh.UsedFrame = _frame;
        if (mesh.Cooked is not null)
        {
            _materials.Resolve(mesh);
        }

        foreach (var material in mesh.MaterialSlots)
        {
            _materials.Use(material, _frame);
        }

        if (mesh.Impostor is { } impostor)
        {
            // A bake under way draws the materials its probe hashed, which a swap may have replaced on the mesh.
            if (impostor.State is ImpostorState.Probing or ImpostorState.Queued or ImpostorState.Baking)
            {
                foreach (var material in impostor.Baked)
                {
                    _materials.Use(material, _frame);
                }
            }

            foreach (var material in impostor.QuickBaked)
            {
                _materials.Use(material, _frame);
            }

            _baker!.Want(mesh);

            // The atlases it draws, and those that will replace them once they are whole.
            if (impostor.Material is { } atlas)
            {
                _materials.Use(atlas, _frame);
            }

            if (impostor.Arriving is { } arriving)
            {
                _materials.Use(arriving, _frame);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeShadows();
        DisposeImpostors();
        DisposeHiZ();
        DisposeCull();
        DisposePosing();
        _edges?.Dispose();
        _occlusion?.Dispose();
        _contact?.Dispose();
        _behind?.Dispose();
        _lights?.Dispose();
        ref var table = ref _device.PInvoke;
        DestroyDrawPipelines();
        DestroyMultisampled();
        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _layout, null);
    }

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        var commands = pass.Commands;
        var color = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_scene),
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var depth = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_depth),
            ImageLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        depth.ClearValue.DepthStencil.Depth = 0f;
        var stencil = depth;

        // The thin G-buffer, cleared to 0 by the first pre-pass scope: no surface, no motion.
        var gbuffer = stackalloc VkRenderingAttachmentInfo[ThinGBuffer.Targets];
        gbuffer[0] = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_gbufferNormals),
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        gbuffer[1] = gbuffer[0] with { ImageView = pass.Images.View(_gbufferMaterials) };
        gbuffer[2] = gbuffer[0] with { ImageView = pass.Images.View(_gbufferMotion) };
        var resolved = pass.Images.Image(_depth);
        var size = pass.Images.Size(_scene);
        MatchMultisampled(size);
        var multisampled = Multisampled && !_msaaColor.IsNull();
        if (multisampled)
        {
            Multisample(ref color, ref depth, ref stencil, gbuffer, _content.ClearColor);
            RecordMultisampledStart(commands, resolved);
        }

        var target = new ViewTarget(size, resolved, pass.Images.View(_depth), multisampled ? _msaaDepthView : default, &color, &depth, &stencil, gbuffer);
        _sceneImage = pass.Images.Image(_scene);
        _occlusionDepthView = pass.Images.SampledView(_depth);
        _occlusionNormals = pass.Images.Image(_gbufferNormals);
        _occlusionNormalsView = pass.Images.View(_gbufferNormals);
        _contactMaterials = pass.Images.Image(_gbufferMaterials);
        _contactMaterialsView = pass.Images.View(_gbufferMaterials);
        _occlusionResolved = multisampled;
        _content.Grass?.BeginViews(pass.Slot, _culledViews);
        for (var v = 0; v < _culledViews; v++)
        {
            RecordView(commands, _content.Views[v], v, target, pass.Slot);
        }

        if (multisampled)
        {
            RecordMultisampledEnd(commands, resolved);
        }

        _content.Terrain?.Finish(commands, pass.Slot);
        _content.Grass?.CopyCounts(commands, pass.Slot);
    }

    // The wind at a place, in m/s in its frame's axes: the mean one times the gust that passes there, as the grass below has it in the first
    // View. Before a View was drawn there are no gusts yet.
    [HotPath]
    internal double3 WindAt(UniversePosition position, double altitude)
    {
        if (_content.Air is { } air)
        {
            var isThere = air.Frame == default || position.Frame == air.Frame;
            var wind = GustMaps.WindAt(air, isThere ? position.Offset : _content.ToCamera(position.Frame, air.Frame).Apply(position.Offset), altitude);
            return isThere ? wind : _content.ToCamera(air.Frame, position.Frame).ApplyDirection(wind);
        }

        var speed = _content.Wind.Strength * (double)FoliageWind.SpeedUnit;
        if (speed > 0 && _grassFields.Length > 0 && _grassFields[0].AlongD != default)
        {
            ref readonly var field = ref _grassFields[0];
            var place = position.Frame == field.Frame ? position.Offset : _content.ToCamera(position.Frame, field.Frame).Apply(position.Offset);
            var cells = new double2((Dot(place, field.AlongD) / GrassWind.Cell) - _content.Gusts.Offset, Dot(place, field.AcrossD) / GrassWind.Cell);
            var gust = GrassWind.Gust(new float2((float)(cells.X % GrassWind.Period), (float)(cells.Y % GrassWind.Period)));
            speed *= GrassWind.Factor(_content.Wind.GustShare, gust);
        }

        return _content.WindIn(position.Frame, speed);
    }

    // The grass's gust field for a View: its x axis along the wind, its y square to it across the ground, both fixed
    // in the camera frame's axes once chosen, and the camera's place on them in metres, in double (GrassDraw). Fixed
    // axes make the field a projection of the ground itself, so gusts stay where they are as the camera walks; they
    // are chosen again only when the wind turns or the camera has gone 2 km, where the curve of a body would tilt them.
    [HotPath]
    private void PrepareGrassField(int v, in CameraView camera)
    {
        if (_grassFields.Length <= v)
        {
            Array.Resize(ref _grassFields, (v + 1) * 2);
        }

        var origin = camera.Origin;
        var w = _wind[v];
        var wind = new double3(w.X, w.Y, w.Z);
        ref var field = ref _grassFields[v];
        var moved = origin - field.Anchor;
        // Turned: against the wind as it was when the axes were chosen, raw, so a wind that is not horizontal here
        // never makes them be chosen again each Frame.
        var turned = Dot(wind, wind) > 1e-12
            && (Dot(field.Wind, field.Wind) <= 1e-12 || Dot(wind, field.Wind) < 0.999 * Math.Sqrt(Dot(wind, wind) * Dot(field.Wind, field.Wind)));
        var chosen = field.Frame != camera.Frame || field.AlongD == default || turned || Dot(moved, moved) > 2_000.0 * 2_000.0;
        if (chosen)
        {
            var length = Math.Sqrt(Dot(origin, origin));
            var up = length > 1 ? origin * (1 / length) : new double3(0, 1, 0);
            var along = wind - (up * Dot(wind, up));
            if (Dot(along, along) < 1e-12)
            {
                along = Math.Abs(up.X) < 0.9 ? new double3(1, 0, 0) : new double3(0, 0, 1);
                along -= up * Dot(along, up);
            }

            along *= 1 / Math.Sqrt(Dot(along, along));
            var across = new double3((up.Y * along.Z) - (up.Z * along.Y), (up.Z * along.X) - (up.X * along.Z), (up.X * along.Y) - (up.Y * along.X));
            field = field with { Frame = camera.Frame, Anchor = origin, AlongD = along, AcrossD = across, Wind = wind };
        }

        var place = new double2(Dot(origin, field.AlongD), Dot(origin, field.AcrossD));
        var a = field.AlongD;
        var c = field.AcrossD;
        field = field with { AxisX = new float3((float)a.X, (float)a.Y, (float)a.Z), AxisY = new float3((float)c.X, (float)c.Y, (float)c.Z), Place = place, Chosen = chosen };
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    // One View's grass inputs this Frame: its constants and groups, frustum, size and pyramid, and its gust field.
    private GrassInputs GrassInputsFor(int slot, int view)
    {
        var (_, area) = _content.Views[view].Area.Pixels(_targetSize);
        var field = _grassFields[view];
        return new GrassInputs(
            ViewAddress(slot, view), _rings[slot].Address + (ulong)_ringLayout.Groups + (ulong)(view * _preparedGroups * sizeof(GroupView)), _cullViews[view].Planes, area,
            (uint)HiZ.Levels(area), field.AxisX, field.AxisY, field.Place, field.Chosen, _follows[view]);
    }

    // One View. The pre-pass: its early instances and terrain Nodes, then, while there are either, the pyramid, the late
    // culls and draws, and for foliage the pyramid again, its cull and draws. Then its GTAO from the pre-pass's depth and
    // normals, the shading draws of every phase in one scope, which read it, the sky last, then its preset's lines if it
    // has outlines. Each draw step is a rendering scope.
    [HotPath]
    private void RecordView(VkCommandBuffer commands, View view, int index, in ViewTarget target, int slot)
    {
        ref var table = ref _device.PInvoke;
        var (offset, size) = view.Area.Pixels(target.Size);
        var marks = Marks;
        marks?.Mark(commands, slot, ViewStep.Start);
        var instances = _commandCount > 0;
        var terrain = _content.Terrain;
        var nodes = terrain is not null && terrain.Draws(index);
        var grass = _content.Grass is { HasNodes: true } blades && (instances || nodes) ? blades : null;
        var foliageInstances = instances && HasFoliagePhase;
        var foliage = foliageInstances || grass is not null;
        var preset = view.ShadingPreset;
        var multisampled = !target.Multisampled.IsNull();
        BeginPrepass(commands, target, offset, size, last: !(instances || nodes));
        if (index > 0)
        {
            // The first scope cleared the whole of the targets for the first View; a later one may overlap it, so it
            // starts from clear depth and no surface over its own area. Clears inside the rendering scope run in
            // rasterization order.
            var clears = stackalloc VkClearAttachment[1 + ThinGBuffer.Targets];
            clears[0] = new VkClearAttachment { AspectMask = DepthAspects };
            clears[0].ClearValue.DepthStencil.Depth = 0f;
            for (var t = 0; t < ThinGBuffer.Targets; t++)
            {
                clears[1 + t] = new VkClearAttachment { AspectMask = VkImageAspectFlags.ColorBit, ColorAttachment = t };
            }

            var rect = new VkClearRect { Rect = Scissor(offset, size), LayerCount = 1 };
            table.vkCmdClearAttachments.Invoke(commands, 1 + ThinGBuffer.Targets, clears, 1, &rect);
        }

        var address = ViewAddress(slot, index);
        var draw = instances ? DrawPushFor(slot, index) : SkyPushFor(address);
        if (instances)
        {
            DrawPhase(commands, slot, index, draw, CullMode.Early, preset, prepass: true);
        }

        // Terrain is solid: its early Nodes feed the pyramid with the early instances, its late ones the foliage's.
        if (nodes)
        {
            terrain!.Draw(commands, index, address, slot, _shadowMaps.Set(slot), late: false, preset, prepass: true);
        }

        // Liquid one sees into comes after all else (RecordClearWater).
        var opaqueWater = nodes && terrain!.HasWater && !terrain.SeesInto(index);
        marks?.Mark(commands, slot, ViewStep.EarlySolid);
        if (opaqueWater)
        {
            terrain!.DrawWater(commands, index, address, slot, _shadowMaps.Set(slot), late: false, preset, prepass: true);
        }

        table.vkCmdEndRendering.Invoke(commands);
        if (instances || nodes)
        {
            marks?.Mark(commands, slot, ViewStep.EarlyDrawn);
            RecordPyramid(commands, target.Depth, multisampled, offset, size);
            marks?.Mark(commands, slot, ViewStep.PyramidBuilt);
            if (instances)
            {
                RecordCullPhase(commands, slot, index, CullMode.Late);
            }

            if (nodes)
            {
                terrain!.CullLate(commands, slot, index, _cullSet);
            }

            marks?.Mark(commands, slot, ViewStep.LateCulled);
            RecordBackToDrawing(commands, target.Depth, multisampled);
            BeginPrepass(commands, target, offset, size, last: !foliage);
            if (instances)
            {
                DrawPhase(commands, slot, index, draw, CullMode.Late, preset, prepass: true);
            }

            if (nodes)
            {
                terrain!.Draw(commands, index, address, slot, _shadowMaps.Set(slot), late: true, preset, prepass: true);
            }

            marks?.Mark(commands, slot, ViewStep.LateSolid);
            if (opaqueWater)
            {
                terrain!.DrawWater(commands, index, address, slot, _shadowMaps.Set(slot), late: true, preset, prepass: true);
            }

            table.vkCmdEndRendering.Invoke(commands);
            marks?.Mark(commands, slot, ViewStep.LateDrawn);
            if (foliage)
            {
                RecordPyramid(commands, target.Depth, multisampled, offset, size);
                marks?.Mark(commands, slot, ViewStep.FoliagePyramidBuilt);
                if (foliageInstances)
                {
                    RecordCullPhase(commands, slot, index, CullMode.Foliage);
                }

                marks?.Mark(commands, slot, ViewStep.FoliageCulled);
                grass?.Record(commands, slot, index, GrassInputsFor(slot, index), _cullSet, _shadowMaps.Set(slot));
                marks?.Mark(commands, slot, ViewStep.GrassGrown);
                RecordBackToDrawing(commands, target.Depth, multisampled);
                BeginPrepass(commands, target, offset, size, last: true);
                if (foliageInstances)
                {
                    DrawPhase(commands, slot, index, draw, CullMode.Foliage, preset, prepass: true);
                }

                marks?.Mark(commands, slot, ViewStep.FoliageDrawn);
                grass?.Draw(commands, slot, index, GrassInputsFor(slot, index), _shadowMaps.Set(slot), preset, prepass: true);
                table.vkCmdEndRendering.Invoke(commands);
                marks?.Mark(commands, slot, ViewStep.GrassDrawn);
            }
        }

        // Its GTAO and contact shadows from this Frame's depth and normals, before a later View draws over its area and
        // before its own shading reads them.
        RecordDepthReads(commands, slot, index, target.Depth, marks);
        marks?.Mark(commands, slot, ViewStep.ContactShadowed);

        // The shading draws: every phase's commands again, each pixel shaded once where its depth is EQUAL to the
        // pre-pass's, then the solid instances' share of the time is marked apart from the foliage's.
        RecordPrepassToShading(commands);
        BeginShading(commands, target, offset, size);
        if (instances)
        {
            DrawPhase(commands, slot, index, draw, CullMode.Early, preset, prepass: false);
        }

        if (nodes)
        {
            terrain!.Draw(commands, index, address, slot, _shadowMaps.Set(slot), late: false, preset, prepass: false);
        }

        if (instances)
        {
            DrawPhase(commands, slot, index, draw, CullMode.Late, preset, prepass: false);
        }

        if (nodes)
        {
            terrain!.Draw(commands, index, address, slot, _shadowMaps.Set(slot), late: true, preset, prepass: false);
        }

        marks?.Mark(commands, slot, ViewStep.SolidShaded);
        if (opaqueWater)
        {
            terrain!.DrawWater(commands, index, address, slot, _shadowMaps.Set(slot), late: false, preset, prepass: false);
            terrain.DrawWater(commands, index, address, slot, _shadowMaps.Set(slot), late: true, preset, prepass: false);
            marks?.Mark(commands, slot, ViewStep.WaterShaded);
        }

        if (foliage)
        {
            if (foliageInstances)
            {
                DrawPhase(commands, slot, index, draw, CullMode.Foliage, preset, prepass: false);
            }

            marks?.Mark(commands, slot, ViewStep.FoliageShaded);
            grass?.Draw(commands, slot, index, GrassInputsFor(slot, index), _shadowMaps.Set(slot), preset, prepass: false);
            marks?.Mark(commands, slot, ViewStep.GrassShaded);
        }

        // An Atmosphere draws the sky in its own pass, after this one. Otherwise the sky goes last, so it fills only
        // what nothing covered: depth still at the clear value 0. It reads only the View constants' address.
        if (_content.Atmosphere is null)
        {
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _skyPipeline);
            _gpu.CheckAddresses(draw);
            table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(DrawPush), &draw);
            table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
        }

        table.vkCmdEndRendering.Invoke(commands);
        if (nodes && terrain!.SeesInto(index))
        {
            RecordClearWater(commands, slot, index, address, target, offset, size);
            marks?.Mark(commands, slot, ViewStep.ClearWaterDrawn);
        }

        // The preset's lines from this View's own depth, before a later View draws over part of its area.
        if (preset.Outlines)
        {
            _edges!.Record(commands, target.Color, target.Size, target.Depth, target.DepthView, target.Multisampled, offset, size, (float)view.Camera.Near);
        }

        marks?.Mark(commands, slot, ViewStep.End);
    }

    // A View's liquid one sees into, once all else is shaded (docs/design/clear-water.md): what lies behind is copied where it will be read, then the liquid goes into depth and the thin
    // G-buffer and is shaded where it won, as all else before. So whatever follows this pass finds the liquid's surface there, as with opaque one.
    [HotPath]
    private void RecordClearWater(VkCommandBuffer commands, int slot, int index, ulong address, in ViewTarget target, int2 offset, int2 size)
    {
        ref var table = ref _device.PInvoke;
        var behind = _behind!;
        if (_content.ClearWater == ClearWater.Bent)
        {
            behind.Record(commands, slot, _sceneImage, target.Color->ImageView, target.Depth, _occlusionDepthView, offset, size);
        }
        else
        {
            // The same between the shading and this pre-pass.
            RecordPrepassToShading(commands);
        }

        var terrain = _content.Terrain!;
        BeginPrepass(commands, target, offset, size, last: true);
        terrain.DrawClearWater(commands, index, address, slot, _shadowMaps.Set(slot), behind.Read(slot), prepass: true);
        table.vkCmdEndRendering.Invoke(commands);
        RecordPrepassToShading(commands);
        BeginShading(commands, target, offset, size);
        terrain.DrawClearWater(commands, index, address, slot, _shadowMaps.Set(slot), behind.Read(slot), prepass: false);
        table.vkCmdEndRendering.Invoke(commands);
    }

    // Before the terrains prepare: what the setting needs to see into their liquid, made with the first that is on.
    private void PrepareClearWater(int2 target)
    {
        if (_content.Terrain is not { } terrain)
        {
            return;
        }

        terrain.UseClearWater(_cache, _clearWaterShader, _content.ClearWater);
        var water = terrain.ClearWaterInUse;
        if (water != ClearWater.Off)
        {
            _behind ??= new SceneBehind(_gpu, _behindShader, _cache);
        }

        _behind?.Match(water == ClearWater.Bent ? target : new int2(1, 1));
    }

    private readonly CompiledShader _clearWaterShader;
    private readonly CompiledShader _behindShader;
    private SceneBehind? _behind;

    // The copies for water one sees into, for tests; null before any was asked for.
    internal SceneBehind? Behind => _behind;

    // This Frame's Scene Target.
    private VkImage _sceneImage;

    // A pre-pass scope over the whole target with the View's viewport and scissor: the thin G-buffer and depth. The first
    // clears them; the rest load what the scopes before left. Under MSAA a View's last pre-pass scope resolves the
    // G-buffer, depth and stencil, which GTAO reads before the shading.
    [HotPath]
    private void BeginPrepass(VkCommandBuffer commands, in ViewTarget target, int2 offset, int2 size, bool last)
    {
        if (!target.Multisampled.IsNull())
        {
            SetPrepassResolves(target, last);
        }

        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(target.Size.X, target.Size.Y) },
            LayerCount = 1,
            ColorAttachmentCount = ThinGBuffer.Targets,
            ColorAttachments = target.GBuffer,
            DepthAttachment = target.DepthAttachment,
            StencilAttachment = target.StencilAttachment,
        };
        _device.PInvoke.vkCmdBeginRendering.Invoke(commands, &rendering);
        for (var t = 0; t < ThinGBuffer.Targets; t++)
        {
            target.GBuffer[t].LoadOp = VkAttachmentLoadOp.Load;
        }

        target.DepthAttachment->LoadOp = VkAttachmentLoadOp.Load;
        target.StencilAttachment->LoadOp = VkAttachmentLoadOp.Load;
        SetArea(commands, offset, size);
    }

    // The shading scope over the whole target with the View's viewport and scissor: the Scene Target, and depth, which it
    // only tests. Under MSAA the first clears colour, and it resolves colour: it is the View's last.
    [HotPath]
    private void BeginShading(VkCommandBuffer commands, in ViewTarget target, int2 offset, int2 size)
    {
        if (!target.Multisampled.IsNull())
        {
            SetResolves(target);
        }

        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(target.Size.X, target.Size.Y) },
            LayerCount = 1,
            ColorAttachmentCount = 1,
            ColorAttachments = target.Color,
            DepthAttachment = target.DepthAttachment,
            StencilAttachment = target.StencilAttachment,
        };
        _device.PInvoke.vkCmdBeginRendering.Invoke(commands, &rendering);
        target.Color->LoadOp = VkAttachmentLoadOp.Load;
        SetArea(commands, offset, size);
    }

    private void SetArea(VkCommandBuffer commands, int2 offset, int2 size)
    {
        ref var table = ref _device.PInvoke;
        var viewport = new VkViewport { X = offset.X, Y = offset.Y, Width = size.X, Height = size.Y, MinDepth = 0, MaxDepth = 1 };
        var scissor = Scissor(offset, size);
        table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
        table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
    }

    // Between a View's pre-pass and its shading: the depth and stencil the pre-pass wrote, which the shading draws test,
    // and the G-buffer's writes and resolves before the next View's pre-pass writes them again.
    [HotPath]
    private void RecordPrepassToShading(VkCommandBuffer commands)
    {
        var barrier = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | VkPipelineStageFlags2.ColorAttachmentOutputBit,
            SrcAccessMask = VkAccessFlags2.DepthStencilAttachmentWriteBit | VkAccessFlags2.ColorAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | VkPipelineStageFlags2.ColorAttachmentOutputBit,
            DstAccessMask = VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit
                | VkAccessFlags2.ColorAttachmentReadBit | VkAccessFlags2.ColorAttachmentWriteBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    // Every instance a phase culled into the View, of every mesh, Detail Level and Submesh, in one draw per bucket, with
    // the preset's pre-pass or shading pipelines: the cull left each bucket's non-empty commands, their materials and
    // their count in the View's work. A preset with outlines then draws each solid and faded bucket again as its
    // inverted hull, front faces culled; cut-outs get none, since the hull of a card is the card.
    [HotPath]
    private void DrawPhase(VkCommandBuffer commands, int slot, int view, DrawPush draw, CullMode phase, ShadingPreset preset, bool prepass)
    {
        ref var table = ref _device.PInvoke;
        BindReceiverSets(commands, _layout, slot);
        var buffer = _meshes.Buffer;
        var zero = default(Brutal.ByteSize64);
        table.vkCmdBindVertexBuffers.Invoke(commands, 0, 1, &buffer, &zero);
        table.vkCmdBindIndexBuffer.Invoke(commands, buffer, zero, VkIndexType.UInt32);
        var (work, compact, count, materials) = IndirectFor(slot, view, phase);
        var bound = -1;
        for (var b = 0; b < MeshBuckets; b++)
        {
            var bucketCommands = _bucketCommands[b];
            if (bucketCommands == 0)
            {
                continue;
            }

            // bucket = kind * 6 + shading * 2 + doubleSided: the pre-pass's pipeline is bucket / 2 of its preset's nine,
            // the shading draws' the vertex kind's.
            var pipeline = prepass ? (preset.Index * (MeshBuckets / 2)) + (b / 2) : (preset.Index * 2) + ShadedAs(b);
            if (pipeline != bound)
            {
                bound = pipeline;
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, prepass ? _prepassPipelines[pipeline] : _meshPipelines[pipeline]);
            }

            table.vkCmdSetCullMode.Invoke(commands, (b & 1) != 0 ? VkCullModeFlags.None : VkCullModeFlags.BackBit);
            DrawBucket(commands, draw, b, work, compact, count, materials);
        }

        DrawImpostors(commands, slot, view, draw, phase, preset, prepass);
        if (!preset.Outlines)
        {
            return;
        }

        // An Impostor gets no outline: its card has no hull. The mesh pipelines' sets go back for the hulls.
        BindReceiverSets(commands, _layout, slot);
        bound = -1;
        for (var b = 0; b < MeshBuckets; b++)
        {
            // bucket = kind * 6 + shading * 2 + doubleSided
            var shading = (MeshShading)(b / 2 % 3);
            if (_bucketCommands[b] == 0 || shading == MeshShading.Masked)
            {
                continue;
            }

            var outline = prepass ? (preset.Index * 6) + (b / 6 * 2) + (shading == MeshShading.Faded ? 1 : 0) : (preset.Index * 2) + ShadedAs(b);
            if (outline != bound)
            {
                bound = outline;
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, prepass ? _outlinePrepassPipelines[outline] : _outlinePipelines[outline]);
                table.vkCmdSetCullMode.Invoke(commands, VkCullModeFlags.FrontBit);
            }

            DrawBucket(commands, draw, b, work, compact, count, materials);
        }
    }

    // The vertex kind a mesh bucket shades and casts as: a posed mesh's vertices are bent already, so as Static.
    private static int ShadedAs(int bucket) => bucket / 6 is var kind && kind == (int)Mesh.Posed ? (int)VertexKind.Static : kind;

    // One bucket's run of the compact commands, with its materials.
    [HotPath]
    private void DrawBucket(VkCommandBuffer commands, DrawPush draw, int bucket, VkBuffer work, long compact, long count, ulong materials)
    {
        ref var table = ref _device.PInvoke;
        var start = _bucketStarts[bucket];
        draw.DrawMaterials = materials + (start * sizeof(uint));
        _gpu.CheckAddresses(draw);
        table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(DrawPush), &draw);
        table.vkCmdDrawIndexedIndirectCount.Invoke(
            commands, work, (Brutal.ByteSize64)(compact + (start * sizeof(DrawCommand))), work,
            (Brutal.ByteSize64)(count + (bucket * sizeof(uint))), (int)_bucketCommands[bucket], sizeof(DrawCommand));
    }

    private static VkRect2D Scissor(int2 offset, int2 size) =>
        new() { Offset = new VkOffset2D { X = offset.X, Y = offset.Y }, Extent = new VkExtent2D(size.X, size.Y) };

    private void Grow(int views, int groups)
    {
        _lighting = new ViewLighting[Math.Max(views * 2, _lighting.Length)];
        _wind = new float4[_lighting.Length];
        _cullViews = new CullView[_lighting.Length];
        _receivers = new ShadowConstants[_lighting.Length];
        GrowMotion(_lighting.Length);
        _groupViews = new GroupView[Math.Max((views + CasterRoom) * groups * 2, _groupViews.Length)];
        _previousGroupViews = new GroupView[_groupViews.Length];
        _mayCast = new bool[_groupViews.Length];
    }

    // Every pipeline that draws into the Views' targets but the Impostors' and terrain's: the meshes' and the hulls',
    // pre-pass and shading, and the sky's, for the current samples per pixel.
    private void CreateDrawPipelines()
    {
        CreatePrepassPipelines(posed: false);

        for (var i = 0; i < _meshPipelines.Length; i++)
        {
            _meshPipelines[i] = CreatePipeline(_cache, i / 2, DrawnAs.Mesh, (VertexKind)(i % 2), MeshShading.Solid, prepass: false);
        }

        for (var i = 0; i < _outlinePipelines.Length; i++)
        {
            if (ShadingPreset.All[i / 2].Outlines)
            {
                _outlinePipelines[i] = CreatePipeline(_cache, i / 2, DrawnAs.Outline, (VertexKind)(i % 2), MeshShading.Solid, prepass: false);
            }
        }

        _skyPipeline = CreatePipeline(_cache, 0, DrawnAs.Sky, VertexKind.Static, MeshShading.Solid, prepass: false);
        if (_hasPosing)
        {
            CreatePrepassPipelines(posed: true);
        }
    }

    // The pre-pass's pipelines, meshes' and hulls', of the posed vertex kind or of the others.
    private void CreatePrepassPipelines(bool posed)
    {
        for (var i = 0; i < _prepassPipelines.Length; i++)
        {
            var kind = (VertexKind)(i / 3 % 3);
            if ((kind == Mesh.Posed) == posed)
            {
                _prepassPipelines[i] = CreatePipeline(_cache, i / 9, DrawnAs.Mesh, kind, (MeshShading)(i % 3), prepass: true);
            }
        }

        for (var i = 0; i < _outlinePrepassPipelines.Length; i++)
        {
            var kind = (VertexKind)(i / 2 % 3);
            if (ShadingPreset.All[i / 6].Outlines && (kind == Mesh.Posed) == posed)
            {
                _outlinePrepassPipelines[i] = CreatePipeline(_cache, i / 6, DrawnAs.Outline, kind, (i & 1) != 0 ? MeshShading.Faded : MeshShading.Solid, prepass: true);
            }
        }
    }

    private void DestroyDrawPipelines()
    {
        ref var table = ref _device.PInvoke;
        table.vkDestroyPipeline.Invoke(_device.Handle, _skyPipeline, null);
        _skyPipeline = default;
        foreach (var pipelines in (VkPipeline[][])[_prepassPipelines, _meshPipelines, _outlinePrepassPipelines, _outlinePipelines])
        {
            for (var i = 0; i < pipelines.Length; i++)
            {
                table.vkDestroyPipeline.Invoke(_device.Handle, pipelines[i], null);
                pipelines[i] = default;
            }
        }
    }

    // The entry points a pipeline draws with: the sky's, or a mesh's or a hull's for the pre-pass or the shading draws.
    private static (string Vertex, string Fragment) EntryPoints(DrawnAs drawn, MeshShading shading, bool prepass) => (drawn, prepass, shading) switch
    {
        (DrawnAs.Sky, _, _) => ("skyVertex", "skyFragment"),
        (DrawnAs.Outline, false, _) => ("outlineVertex", "outlineFragment"),
        (DrawnAs.Outline, true, MeshShading.Faded) => ("outlinePrepassVertexFaded", "outlinePrepassFaded"),
        (DrawnAs.Outline, true, _) => ("outlinePrepassVertex", "outlinePrepass"),
        (_, false, _) => ("meshVertex", "meshFragment"),
        (_, true, MeshShading.Faded) => ("prepassVertexFaded", "prepassFragmentFaded"),
        (_, true, MeshShading.Masked) => ("prepassVertexMasked", "prepassFragmentMasked"),
        _ => ("prepassVertex", "prepassFragment"),
    };

    // The sky's pipeline, or a mesh or outline pipeline from a preset's module for one vertex kind and preset
    // (specialisation constants) and fragment entry, with the cull mode dynamic so double-sided materials share it. The
    // pre-pass's draw into the thin G-buffer and write depth and the ground bit; the shading draws' into the Scene
    // Target, testing depth EQUAL and writing neither.
    private VkPipeline CreatePipeline(VkPipelineCache cache, int preset, DrawnAs drawn, VertexKind kind, MeshShading shading, bool prepass)
    {
        var sky = drawn == DrawnAs.Sky;
        var (vertexName, fragmentName) = EntryPoints(drawn, shading, prepass);

        // PackedVertex: position, octahedral normal and tangent, texture coordinates, then colour or wind word. A
        // pipeline gives exactly the attributes its vertex entry point reads.
        var inputs = sky ? 0u : SpirvInterface.InputLocations(_meshSpirv.Span, vertexName);
        var vertex = Encoding.UTF8.GetBytes(vertexName + "\0");
        var fragment = Encoding.UTF8.GetBytes(fragmentName + "\0");
        fixed (byte* vertexEntry = vertex)
        fixed (byte* fragmentEntry = fragment)
        {
            // A cut-out under MSAA covers its share of its pixel's samples, a mask it writes itself in the pre-pass,
            // instead of dithering (mesh.slang's Coverage): hardware alpha-to-coverage would store its alpha, and the sky
            // reads alpha as the share of the pixel's samples a surface covers.
            var coverage = prepass && drawn == DrawnAs.Mesh && shading == MeshShading.Masked && _samples != VkSampleCountFlags._1Bit;
            var values = stackalloc uint[3];
            values[0] = (uint)kind;
            values[1] = coverage ? (uint)_samples : 0u;
            values[2] = (uint)preset;
            var entries = stackalloc VkSpecializationMapEntry[3];
            for (var i = 0; i < 3; i++)
            {
                entries[i] = new VkSpecializationMapEntry { ConstantID = i, Offset = (Brutal.ByteSize32)(i * sizeof(uint)), Size = (Brutal.ByteSize64)sizeof(uint) };
            }

            var specialization = new VkSpecializationInfo { MapEntryCount = 3, MapEntries = entries, DataSize = (Brutal.ByteSize64)(3 * sizeof(uint)), Data = values };
            var module = _modules[sky ? 0 : preset];
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Name = vertexEntry, SpecializationInfo = &specialization };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Name = fragmentEntry, SpecializationInfo = &specialization };

            var binding = new VkVertexInputBindingDescription { Binding = 0, Stride = (Brutal.ByteSize32)PackedVertex.Bytes, InputRate = VkVertexInputRate.Vertex };
            var attributes = stackalloc VkVertexInputAttributeDescription[5];
            var attributeCount = 0;
            for (var location = 0; location < 5; location++)
            {
                if ((inputs & (1u << location)) != 0)
                {
                    attributes[attributeCount++] = Attribute(location);
                }
            }

            var vertexInput = sky
                ? new VkPipelineVertexInputStateCreateInfo()
                : new VkPipelineVertexInputStateCreateInfo
                {
                    VertexBindingDescriptionCount = 1,
                    VertexBindingDescriptions = &binding,
                    VertexAttributeDescriptionCount = attributeCount,
                    VertexAttributeDescriptions = attributes,
                };
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };

            // The projection flips y, so counter-clockwise in view space stays counter-clockwise on screen. Depth clamp
            // stays off: clamping would draw what lies nearer than the near plane (slice 1a). A mesh's cull mode is
            // set per bucket.
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = VkPolygonMode.Fill,
                CullMode = sky ? VkCullModeFlags.None : VkCullModeFlags.BackBit,
                FrontFace = VkFrontFace.CounterClockwise,
                LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = _samples };

            // Reversed-Z: nearer is greater. The pre-pass's meshes and hulls write depth and clear the ground bit where
            // they win; the shading draws test EQUAL and write neither; the sky tests at z = 0 against the clear value.
            var depthState = new VkPipelineDepthStencilStateCreateInfo
            {
                DepthTestEnable = true,
                DepthWriteEnable = prepass,
                DepthCompareOp = sky ? VkCompareOp.GreaterOrEqual : prepass ? VkCompareOp.Greater : VkCompareOp.Equal,
                StencilTestEnable = prepass,
                Front = StencilWrite(ground: false),
                Back = StencilWrite(ground: false),
            };
            var blendAttachments = stackalloc VkPipelineColorBlendAttachmentState[ThinGBuffer.Targets];
            blendAttachments[0] = new VkPipelineColorBlendAttachmentState
            {
                ColorWriteMask = prepass
                    ? VkColorComponentFlags.RBit | VkColorComponentFlags.GBit
                    : VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            blendAttachments[1] = blendAttachments[0];
            blendAttachments[2] = blendAttachments[0];
            var colorCount = prepass ? ThinGBuffer.Targets : 1;
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = colorCount, Attachments = blendAttachments };
            var dynamicStates = stackalloc VkDynamicState[3];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            dynamicStates[2] = VkDynamicState.CullMode;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = sky ? 2 : 3, DynamicStates = dynamicStates };
            var colorFormats = stackalloc VkFormat[ThinGBuffer.Targets];
            colorFormats[0] = prepass ? ThinGBuffer.NormalFormat : _sceneFormat;
            colorFormats[1] = ThinGBuffer.MaterialFormat;
            colorFormats[2] = ThinGBuffer.MotionFormat;
            var rendering = new VkPipelineRenderingCreateInfo
            {
                ColorAttachmentCount = colorCount,
                ColorAttachmentFormats = colorFormats,
                DepthAttachmentFormat = DepthFormat,
                StencilAttachmentFormat = DepthFormat,
            };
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
                Layout = _layout,
            };
            return module.CreateGraphics(cache, info);
        }
    }

    // PackedVertex's attribute at a location: position, octahedral normal and tangent, texture coordinates, then colour
    // or wind word.
    internal static VkVertexInputAttributeDescription Attribute(int location) => location switch
    {
        0 => new VkVertexInputAttributeDescription { Location = 0, Binding = 0, Format = VkFormat.R32G32B32SFloat, Offset = (Brutal.ByteSize32)0 },
        1 => new VkVertexInputAttributeDescription { Location = 1, Binding = 0, Format = VkFormat.R32UInt, Offset = (Brutal.ByteSize32)12 },
        2 => new VkVertexInputAttributeDescription { Location = 2, Binding = 0, Format = VkFormat.R32UInt, Offset = (Brutal.ByteSize32)16 },
        3 => new VkVertexInputAttributeDescription { Location = 3, Binding = 0, Format = VkFormat.R32G32SFloat, Offset = (Brutal.ByteSize32)20 },
        _ => new VkVertexInputAttributeDescription { Location = 4, Binding = 0, Format = VkFormat.R8G8B8A8UNorm, Offset = (Brutal.ByteSize32)28 },
    };

    // The stencil state of a pipeline that writes a View's depth: it always passes, and where the fragment wins the depth
    // test it sets the ground bit for ground and clears it for anything else.
    internal static VkStencilOpState StencilWrite(bool ground) => new()
    {
        FailOp = VkStencilOp.Keep,
        PassOp = VkStencilOp.Replace,
        DepthFailOp = VkStencilOp.Keep,
        CompareOp = VkCompareOp.Always,
        WriteMask = GroundStencil,
        Reference = ground ? GroundStencil : 0,
    };

    // What a pipeline draws: the sky fill, a mesh's surface, or its outline's inverted hull.
    private enum DrawnAs
    {
        Mesh,
        Outline,
        Sky,
    }

    // instances.slang's ViewConstants, in the ring.
    [StructLayout(LayoutKind.Sequential)]
    private struct ViewConstants : IAddressRecord
    {
        public float4 View0;
        public float4 View1;
        public float4 View2;
        public float4 Projection;
        public float4 ToLight;
        public float4 Light;
        public float4 Sky;
        public float4 Scatter;
        public float4 Depth;
        public float4 Origin;
        public ShadowConstants Shadow;
        public ulong Materials;
        public ulong Ambient;
        public float4 Wind;
        public float4 WindTime;
        public float4 ToLight2;
        public float4 Light2;
        public float4 Local0;
        public float4 Local1;
        public float4 Local2;
        public float4 OcclusionArea;
        public float4 Canopy0;
        public float4 Canopy1;
        public float4 Canopy2;
        public float4 CanopyInfo;
        public float4 Previous0;
        public float4 Previous1;
        public float4 Previous2;
        public float4 PreviousProjection;
        public float4 PreviousWind;
        public float4 PreviousWindTime;
        public ulong PreviousGroups;
        public ulong TerrainMotion;
        public float4 Jitter;
        public float4 ContactArea;
        public AtmospherePass.CloudShadowRows Clouds;
        public float4 GroundCover0;
        public float4 GroundCover1;
        public float4 GroundCover2;
        public float4 GroundCover3;
        public float4 GroundCoverInfo;
        public float4 GroundCoverFade;
        public float4 GroundCoverShift;
        public ulong TerrainLooks;
        public ulong MeshData;
        public ulong Placements;
        public ulong PlacementsLeft;
        public float4 LocalLights;
        public float4 LocalLook;

        public readonly string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(Materials) ? nameof(Materials) :
            GpuDevice.IsNull(Ambient) ? nameof(Ambient) :
            GpuDevice.IsNull(PreviousGroups) ? nameof(PreviousGroups) :
            GpuDevice.IsNull(TerrainMotion) ? nameof(TerrainMotion) :
            GpuDevice.IsNull(TerrainLooks) ? nameof(TerrainLooks) :
            GpuDevice.IsNull(MeshData) ? nameof(MeshData) :
            GpuDevice.IsNull(Placements) || Placements == zeros ? nameof(Placements) :
            GpuDevice.IsNull(PlacementsLeft) || PlacementsLeft == zeros ? nameof(PlacementsLeft) :
            GpuDevice.IsNull(Clouds.SunThrough) ? "Clouds.SunThrough" :
            GpuDevice.IsNull(Clouds.TerrainWater) ? "Clouds.TerrainWater" : null;
    }

    // What a View's constants hold of its lights and ambient, worked out in Prepare: ViewConstants' fields of the same
    // names.
    private struct ViewLighting
    {
        public float4 ToLight;
        public float4 Light;
        public float4 ToLight2;
        public float4 Light2;
        public float4 Local0;
        public float4 Local1;
        public float4 Local2;
        public float4 OcclusionArea;
        public float4 Canopy0;
        public float4 Canopy1;
        public float4 Canopy2;
        public float4 CanopyInfo;
        public float4 GroundCover0;
        public float4 GroundCover1;
        public float4 GroundCover2;
        public float4 GroundCover3;
        public float4 GroundCoverInfo;
        public float4 GroundCoverFade;
        public float4 GroundCoverShift;
    }

    // sky-light.slang's AmbientLight, 320 bytes: the Atmosphere's sky-ambient pass writes it on the GPU, or the cull
    // pass a flat one into the ring when no Atmosphere draws.
    [StructLayout(LayoutKind.Sequential)]
    internal struct AmbientLight
    {
        public Harmonics Sh;
        public float4 Ground;
        public float4 Horizon;
        public Harmonics Clouds;
    }

    [System.Runtime.CompilerServices.InlineArray(9)]
    internal struct Harmonics
    {
        private float4 _first;
    }

    // What every View of the pass draws into: the target's size, the depth target's image and view, the multisampled
    // depth's view under MSAA (null otherwise), and the attachments its scopes begin with, whose loads turn from clear
    // to load after the first. Depth and stencil name one view: the depth target's, or under MSAA the multisampled one,
    // resolving into the depth target.
    private readonly struct ViewTarget(
        int2 size, VkImage depth, VkImageView depthView, VkImageView multisampled, VkRenderingAttachmentInfo* color, VkRenderingAttachmentInfo* depthAttachment,
        VkRenderingAttachmentInfo* stencilAttachment, VkRenderingAttachmentInfo* gbuffer)
    {
        // The thin G-buffer's attachments, normal, material, then motion.
        public readonly VkRenderingAttachmentInfo* GBuffer = gbuffer;

        public readonly int2 Size = size;
        public readonly VkImage Depth = depth;
        public readonly VkImageView DepthView = depthView;
        public readonly VkImageView Multisampled = multisampled;
        public readonly VkRenderingAttachmentInfo* Color = color;
        public readonly VkRenderingAttachmentInfo* DepthAttachment = depthAttachment;
        public readonly VkRenderingAttachmentInfo* StencilAttachment = stencilAttachment;
    }

    // mesh.slang's push constants, cbuffer Draw: device addresses. Materials and Dfg are both the material table's.
    [StructLayout(LayoutKind.Sequential)]
    private struct DrawPush : IAddressRecord
    {
        public ulong View;
        public ulong Instances;
        public ulong Groups;
        public ulong Visible;
        public ulong Materials;
        public ulong Dfg;
        public ulong DrawMaterials;
        public ulong Meshes;

        public readonly string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(View) ? nameof(View) :
            GpuDevice.IsNull(Instances) ? nameof(Instances) :
            GpuDevice.IsNull(Groups) ? nameof(Groups) :
            GpuDevice.IsNull(Visible) ? nameof(Visible) :
            GpuDevice.IsNull(Materials) ? nameof(Materials) :
            GpuDevice.IsNull(Dfg) ? nameof(Dfg) :
            GpuDevice.IsNull(DrawMaterials) ? nameof(DrawMaterials) :
            GpuDevice.IsNull(Meshes) ? nameof(Meshes) : null;
    }
}

// A View's grass gust field (ViewPass.PrepareGrassField): its axes, fixed in a camera frame's axes once chosen, where
// they were chosen, and the camera's place on them this Frame.
internal readonly record struct GustField(
    FrameId Frame, double3 Anchor, double3 AlongD, double3 AcrossD, double3 Wind, float3 AxisX, float3 AxisY, double2 Place, bool Chosen);
