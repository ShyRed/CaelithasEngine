using System.Collections.ObjectModel;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Logging;
using CaelithasEngine.Core.Settings;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Trees;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Bodies;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Effects;
using CaelithasEngine.Rendering.Exposures;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Noise;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Pipelines;
using CaelithasEngine.Rendering.Post;
using CaelithasEngine.Rendering.Screenshots;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Timings;
using CaelithasEngine.Rendering.Ui;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering;

/// <summary>The renderer: the GPU, the main window and its swapchain, and the render graph that draws each Frame.</summary>
/// <remarks>
/// <para>
/// Created by <c>UseRendering()</c> on the main thread, which owns it. It declares the scene target (FP16, linear,
/// 1.0 = paper white), the UI target (RGBA8, sRGB-encoded, premultiplied alpha) and the swapchain image in
/// <see cref="Graph"/>, with two passes: a scene clear and the final pass, which tonemaps, composites the UI at paper
/// white and encodes for the swapchain. Features add their passes to <see cref="Graph"/>; the order comes from their
/// <see cref="RenderPhase"/>, not from the order Features start.
/// </para>
/// <para>
/// Each Frame acquires, walks the plan (compiled again only when the graph changed), submits and presents, and
/// allocates nothing. A new plan or a new swapchain size waits for the GPU to go idle and resolves the pooled targets.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var renderer = game.Rendering;
/// renderer.Hdr = HdrMode.Sdr;   // recreates the swapchain before the next Frame
/// renderer.Graph.AddPass("ui", RenderPhase.Ui, static (in PassContext p) => { /* draw */ })
///     .Use(renderer.UiTarget, ResourceAccess.ColorWrite);
/// </code>
/// </example>
public sealed unsafe partial class Renderer : IDisposable
{
    private readonly ILogger _logger;
    private readonly SettingsSection<RenderingSettings> _settings;

    // A Scripted Run's HDR mode (--hdr, else SDR), which wins over the settings without being saved; null for theirs.
    private HdrMode? _hdrPin;
    private bool _hdrPinnedByCommandLine;
    private bool _hdrSetInCode;

    // A cost, not game time: measured on the real clock even when a test fakes the app's TimeProvider.
    private readonly long _started = TimeProvider.System.GetTimestamp();
    // The start-up probe's 64 points take well under a millisecond; a GPU that takes this long is hung. A CPU device
    // compiles the shader for the processor inside the first dispatch, 1 to 3 s in a process's first Renderer on
    // lavapipe, so there the wait covers a compile too, with ten times the room (#358).
    private static readonly TimeSpan NoiseProbeTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan NoiseProbeCpuTimeout = TimeSpan.FromSeconds(30);

    private readonly GraphImages _images = new();
    private readonly RenderTargets _targets = null!;
    private readonly PipelineCache _pipelineCache = null!;
    private readonly OutputPass _output = null!;
    private readonly GraphPass _outputPass = null!;
    private readonly ScreenshotReadback _screenshots = null!;
    private GraphPass? _screenshotPass;

    // A recording's pixel arrays: enough for its two encoders to write while the main thread fills the next.
    private const int RecordingBuffers = 6;

    // The main window's swapchain image; under an output size the Frame renders into an output target instead, which
    // the present pass scales into it.
    private readonly GraphResource _swapchainImage;
    private readonly PresentPass? _present;
    private int2 _preparedOutput;
    private readonly CompiledShader _uiShader = null!;
    private readonly CompiledShader[] _meshShaders = null!;
    private readonly CompiledShader[] _impostorShaders = null!;
    private readonly CompiledShader _bakeShader = null!;
    private readonly CompiledShader _resolveShader = null!;
    private readonly CompiledShader _scatterShader = null!;
    private readonly AssetCache _cache = null!;
    private readonly CompiledShader _edgeShader = null!;
    private readonly CompiledShader _occlusionShader = null!;
    private readonly CompiledShader _contactShader = null!;
    private readonly CompiledShader _lightGridShader = null!;
    private readonly CompiledShader _posingShader = null!;
    private readonly CompiledShader _stillShader = null!;
    private readonly CompiledShader _effectsShader = null!;
    private readonly CompiledShader _canopyShader = null!;
    private readonly CompiledShader _groundCoverShader = null!;
    private readonly CompiledShader _interactionShader = null!;
    private readonly CompiledShader _cullShader = null!;
    private readonly CompiledShader _compactShader = null!;
    private readonly CompiledShader _hizShader = null!;
    private readonly CompiledShader _terrainCullShader = null!;
    private readonly CompiledShader _atmosphereShader = null!;
    private readonly CompiledShader _skyObjectsShader = null!;
    private readonly CompiledShader _cloudsShader = null!;
    private readonly CompiledShader _cloudsNoiseShader = null!;
    private readonly CompiledShader[] _terrainShaders = null!;
    private readonly CompiledShader[] _waterShaders = null!;

    // Only once the setting asks for them (NeedClearWater): one is all of water.slang once more, which every first start would wait for.
    private static readonly ShaderRequest[] ClearWaterRequests = [TerrainDraw.ClearWaterShader, SceneBehind.Shader];
    private readonly ShaderCompiler _compiler = null!;
    private (CompiledShader Water, CompiledShader Behind)? _clearWaterShaders;
    private readonly CompiledShader[] _grassShaders = null!;
    private readonly CompiledShader _exposureShader = null!;
    private readonly CompiledShader _bloomShader = null!;
    private readonly CompiledShader _glareShader = null!;
    private readonly CompiledShader _mistShader = null!;
    private readonly CompiledShader _localExposureShader = null!;
    private readonly CompiledShader _taaShader = null!;
    private readonly CompiledShader _taaHalfShader = null!;
    private readonly CompiledShader _taaFleetingShader = null!;
    private readonly CompiledShader _taaFleetingHalfShader = null!;
    private readonly CompiledShader _inputsFleetingShader = null!;
    private readonly CompiledShader _sharpenShader = null!;
    private readonly CompiledShader _inputsShader = null!;
    private TemporalAa? _taa;
    private Upscaling? _upscaling;
    private UpscalerInputs? _inputs;
    private GraphPass? _inputsPass;

    private readonly UpscalerPlugins _plugins = null!;
    private ViewArea[] _areas = [];
    private GraphPass? _sceneCopyPass;
    private GraphPass? _taaPass;
    private GraphPass? _sharpenPass;
    private GraphPass? _postClearPass;
    private BloomPass? _bloom;
    private GraphPass? _bloomPass;
    private GlarePass? _glare;
    private GraphPass? _glarePass;
    private MistPass? _mist;
    private MistQuality _mistQuality;
    private GraphPass? _mistLightPass;
    private GraphPass? _mistPass;
    private EffectWorld? _effectWorld;
    private EffectsPass? _effects;
    private GraphPass? _effectsPass;
    private LocalExposurePass? _localExposure;
    private GraphPass? _localExposurePass;
    private PostEffects _postEffects = PostEffects.Photoreal;
    private ExposurePass? _exposure;
    private GpuNoiseProbe? _noise;
    private GraphPass? _exposurePass;
    private AutoExposure? _autoExposure;
    private readonly ReadOnlyCollection<TerrainInstance> _terrainList;
    private AtmospherePass? _atmosphere;
    private GraphPass? _atmospherePass;
    private GraphPass? _cloudsPass;
    private GraphPass? _skyPass;
    private GraphPass? _skyObjectsPass;
    private readonly ReadOnlyCollection<AtmosphereInstance> _atmosphereList;
    private readonly ViewContent _content = new();
    private readonly List<Mesh> _meshes = [];
    private readonly StagingRing _ring = null!;
    private readonly Mesh _fallbackMesh = null!;

    // The Impostor's card: four corners at (+-1, +-1, 0), turned and sized in its shader.
    private readonly Mesh _cardMesh = null!;
    private readonly MeshBuffer _meshBuffer = null!;
    private readonly InstancePool _instances = null!;
    private readonly MaterialTable _materials = null!;
    private int _createdTextures;

    // AddInstances' count of records per mesh row, reused.
    private readonly Dictionary<int, int> _groupRows = [];
    private UiPass? _ui;
    private ViewPass? _views;
    private GraphPass? _viewsPass;
    private GraphPass? _posingPass;
    private GraphPass? _cullPass;
    private GraphPass? _groundCoverPass;
    private GraphPass? _interactionPass;
    private GraphPass? _shadowsPass;
    private readonly ReadOnlyCollection<View> _viewList;
    private RenderPlan _plan = null!;
    private int _preparedVersion = -1;
    private int _preparedGeneration;
    private readonly GenerationPool _generation;

    // The threads that generate, for parts of the renderer that place or make things.
    internal GenerationPool Generation => _generation;
    private readonly RunStep _frameStep;
    private int2 _preparedRenderSize;
    private bool _disposed;

    internal Renderer(IPlatform platform, AssetLibrary assets, RenderingOptions options, SettingsSection<RenderingSettings> section, ILogger logger, TimeProvider time, GenerationPool generation, RunLog runLog)
    {
        _logger = logger;
        _generation = generation;
        _frameStep = runLog.Frame;
        _content.Time = time;
        _content.HasBones = options.PosedMeshes;
        _viewList = _content.Views.AsReadOnly();
        _atmosphereList = _content.Atmospheres.AsReadOnly();
        _terrainList = _content.Terrains.AsReadOnly();
        _settings = section;
        _plugins = new UpscalerPlugins(logger);
        var settings = section.Value;
        var engineAssets = new EmbeddedAssetSource(typeof(Renderer).Assembly);
        assets.AddSource(engineAssets);
        var compiler = new ShaderCompiler([engineAssets], assets.Cache, logger);
        var shaders = compiler.CompileAll([OutputPass.Shader, UiPass.Shader, ViewEdges.Shader, AtmospherePass.Shader, TerrainDraw.CullShader, AtmospherePass.SkyObjectsShader, ExposurePass.Shader, BloomPass.Shader, GlarePass.Shader, LocalExposurePass.Shader, ViewPass.CullShader, ViewPass.CompactShader, ViewPass.HiZShader, ImpostorBaker.BakeShader, ImpostorBaker.ResolveShader, GpuScatter.Shader, AmbientOcclusion.Shader, Canopy.Shader, TemporalAa.Shader, TemporalAa.HalfShader, TemporalAa.SharpenShader, UpscalerInputs.Shader, ContactShadows.Shader, AtmospherePass.CloudsShader, AtmospherePass.CloudsNoiseShader, GroundCover.Shader, InteractionField.Shader, MistPass.Shader, Lights.LocalLights.Shader, TemporalAa.FleetingShader, TemporalAa.FleetingHalfShader, UpscalerInputs.FleetingShader, ViewPass.PosingShader, EffectsPass.Shader, StillMaps.Shader, .. ViewPass.Shaders, .. ViewPass.ImpostorShaders, .. TerrainDraw.Shaders, .. TerrainDraw.WaterShaders, .. GrassDraw.Shaders, .. settings.ClearWater != ClearWater.Off ? ClearWaterRequests : []]);
        var shader = shaders[0];
        _uiShader = shaders[1];
        _edgeShader = shaders[2];
        _atmosphereShader = shaders[3];
        _terrainCullShader = shaders[4];
        _skyObjectsShader = shaders[5];
        _exposureShader = shaders[6];
        _bloomShader = shaders[7];
        _glareShader = shaders[8];
        _localExposureShader = shaders[9];
        _cullShader = shaders[10];
        _compactShader = shaders[11];
        _hizShader = shaders[12];
        _bakeShader = shaders[13];
        _resolveShader = shaders[14];
        _scatterShader = shaders[15];
        _occlusionShader = shaders[16];
        _canopyShader = shaders[17];
        _taaShader = shaders[18];
        _taaHalfShader = shaders[19];
        _sharpenShader = shaders[20];
        _inputsShader = shaders[21];
        _contactShader = shaders[22];
        _cloudsShader = shaders[23];
        _cloudsNoiseShader = shaders[24];
        _groundCoverShader = shaders[25];
        _interactionShader = shaders[26];
        _mistShader = shaders[27];
        _lightGridShader = shaders[28];
        _taaFleetingShader = shaders[29];
        _taaFleetingHalfShader = shaders[30];
        _inputsFleetingShader = shaders[31];
        _posingShader = shaders[32];
        _effectsShader = shaders[33];
        _stillShader = shaders[34];
        _meshShaders = [.. shaders.Skip(35).Take(ViewPass.Shaders.Length)];
        _impostorShaders = [.. shaders.Skip(35 + ViewPass.Shaders.Length).Take(ViewPass.ImpostorShaders.Length)];
        _terrainShaders = [.. shaders.Skip(35 + ViewPass.Shaders.Length + ViewPass.ImpostorShaders.Length).Take(TerrainDraw.Shaders.Length)];
        _waterShaders = [.. shaders.Skip(35 + ViewPass.Shaders.Length + ViewPass.ImpostorShaders.Length + TerrainDraw.Shaders.Length).Take(TerrainDraw.WaterShaders.Length)];
        _grassShaders = [.. shaders.Skip(35 + ViewPass.Shaders.Length + ViewPass.ImpostorShaders.Length + TerrainDraw.Shaders.Length + TerrainDraw.WaterShaders.Length).Take(GrassDraw.Shaders.Length)];
        _compiler = compiler;
        _clearWaterShaders = settings.ClearWater != ClearWater.Off ? (shaders[^2], shaders[^1]) : null;
        _cache = assets.Cache;

        MainWindow = platform.CreateWindow(options.MainWindow);
        var cleanup = new List<IDisposable> { MainWindow };
        try
        {
            Gpu = GpuDevice.Create(
                platform, MainWindow, new GpuOptions { Validation = options.Validation, PreferredDevice = settings.Device, RequiredDevice = options.RequiredDevice, TransferQueue = options.TransferQueue, TraceDeviceLoss = options.TraceDeviceLoss, WaitLimit = options.WaitLimit, ShaderCode = options.ShaderCode }, logger);
            cleanup.Add(Gpu);
            Gpu.ReportTo(runLog);
            MainSwapchain = Gpu.CreateSwapchain(MainWindow, settings.Hdr);
            MainSwapchain.VSync = settings.VSync;
            MainSwapchain.Careful = options.CarefulSubmits;
            cleanup.Add(MainSwapchain);
            _pipelineCache = new PipelineCache(Gpu, assets.Cache, shaders, logger);
            cleanup.Add(_pipelineCache);
            Timings = CreateTimings(Gpu);
            cleanup.Add(Timings);
            NoiseReport = ProbeNoise(compiler);
            if (_noise is not null)
            {
                cleanup.Add(_noise);
            }

            _targets = new RenderTargets(Gpu);
            cleanup.Add(_targets);
            _ring = new StagingRing(Gpu, StagingRing.DefaultBudgetBytes, StagingRing.DefaultBudgetTime);
            cleanup.Add(_ring);
            _meshBuffer = new MeshBuffer(Gpu);
            cleanup.Add(_meshBuffer);
            _instances = new InstancePool(Gpu);
            cleanup.Add(_instances);
            Streaming = new GpuStreaming(Gpu, _ring, _meshBuffer, options.StreamingBudgetBytes, logger);
            cleanup.Add(Streaming);
            _materials = new MaterialTable(Gpu, Streaming, assets);
            cleanup.Add(_materials);
            _meshBuffer.Materials = _materials;
            _fallbackMesh = CreateMesh(MeshLoader.CubeVertices(), MeshLoader.CubeIndices());
            cleanup.Add(_fallbackMesh);
            _cardMesh = CreateMesh(
                [new MeshVertex(new float3(-1, -1, 0), new float3(0, 0, 1)), new MeshVertex(new float3(1, -1, 0), new float3(0, 0, 1)),
                    new MeshVertex(new float3(1, 1, 0), new float3(0, 0, 1)), new MeshVertex(new float3(-1, 1, 0), new float3(0, 0, 1))],
                [0, 1, 2, 0, 2, 3]);
            cleanup.Add(_cardMesh);
            var checker = TextureLoader.Checker();
            Streaming.Arrive(checker);
            assets.AddLoader(new TextureLoader(Streaming, checker));
            assets.AddLoader(new MeshLoader(Streaming, _fallbackMesh));

            SceneTarget = Graph.CreateTarget("scene", VkFormat.R16G16B16A16SFloat, TargetSize.Scaled);
            PostTarget = Graph.CreateTarget("post", VkFormat.R16G16B16A16SFloat);
            UiTarget = Graph.CreateTarget("ui", VkFormat.R8G8B8A8UNorm);
            DepthTarget = Graph.CreateTarget("depth", ViewPass.DepthFormat, TargetSize.Scaled);
            GBuffer = new ThinGBuffer(
                Graph.CreateTarget("normals", ThinGBuffer.NormalFormat, TargetSize.Scaled),
                Graph.CreateTarget("materials", ThinGBuffer.MaterialFormat, TargetSize.Scaled),
                Graph.CreateTarget("motion", ThinGBuffer.MotionFormat, TargetSize.Scaled));
            ReactiveTarget = Graph.CreateTarget("reactive", UpscalerTargets.ReactiveFormat, TargetSize.Scaled);
            FleetingMask = new FleetingMask(Graph.CreateTarget("fleeting", FleetingMask.Format, TargetSize.Scaled));
            _swapchainImage = Graph.Import("swapchain", ImportedImage.Swapchain);
            OutputSize = CheckOutputSize(options.OutputSize);
            OutputImage = OutputSize == default ? _swapchainImage : Graph.CreateOutputTarget("output");
            BloomTarget = Graph.CreateTarget("bloom", BloomPass.Format, TargetSize.Half);
            GridAtlas = Graph.CreateTarget("grid atlas", LocalExposurePass.AtlasFormat, LocalExposurePass.AtlasSize);
            _output = new OutputPass(Gpu, shader, _pipelineCache.Handle, PostTarget, UiTarget, OutputImage, BloomTarget, GridAtlas);
            cleanup.Add(_output);
            _screenshots = new ScreenshotReadback(Gpu, OutputImage, assets);
            cleanup.Add(_screenshots);
            Graph.AddPass("scene clear", RenderPhase.Scene, ClearScene, this).Use(SceneTarget, ResourceAccess.ColorWrite);
            UpdateTemporalAa();
            _outputPass = Graph.AddPass("output", RenderPhase.Output, OutputPass.Record, _output)
                .Use(PostTarget, ResourceAccess.Sampled)
                .UseIfWritten(UiTarget, ResourceAccess.Sampled)
                .UseIfWritten(BloomTarget, ResourceAccess.Sampled)
                .UseIfWritten(GridAtlas, ResourceAccess.Sampled)
                .Use(OutputImage, ResourceAccess.ColorWrite);
            if (OutputSize != default)
            {
                _present = new PresentPass(OutputImage, _swapchainImage);
                Graph.AddPass("present", RenderPhase.Present, PresentPass.Record, _present)
                    .Use(OutputImage, ResourceAccess.TransferSource)
                    .Use(_swapchainImage, ResourceAccess.TransferDestination);
            }

            Compile();
        }
        catch
        {
            // Only the noise probe has submitted, and it waited for its run or keeps what a late run still uses.
            for (var i = cleanup.Count - 1; i >= 0; i--)
            {
                cleanup[i].Dispose();
            }

            throw;
        }
    }

    /// <summary>The Vulkan device rendering runs on.</summary>
    public GpuDevice Gpu { get; } = null!;

    /// <summary>Texture and mesh residency: what streams in through the Staging Ring each Frame and what is evicted to keep within the budget.</summary>
    public GpuStreaming Streaming { get; } = null!;

    // The Staging Ring, for other Rendering uploads (terrain tiles). Copy only between its BeginFrame and EndFrame, which
    // RenderFrame calls around GpuStreaming.Update: add the call there.
    internal StagingRing Staging => _ring;

    // The cull and Views passes' state once a View was added, for tests that read the cull back.
    internal ViewPass? ViewPass => _views;

    // The upscaler seam once TAA was first turned on, where a plug-in sets its upscaler.
    internal Upscaling? Upscaling => _upscaling;

    // TAA's own resolve, the default upscaler, once TAA was first turned on.
    internal TemporalAa? TemporalAaResolve => _taa;

    // The bloom pass, once an effect that has it was first drawn.
    internal BloomPass? BloomPass => _bloom;

    /// <summary>
    /// How long the last Frame waited on the main thread at the swapchain: to begin, for its slot's earlier commands to
    /// finish and for the next image, and to submit and present, where a driver may block for the display (vsync with
    /// FIFO presentation). A Frame's main-thread work is the time between Frames less this.
    /// </summary>
    public TimeSpan FrameWait { get; private set; }

    /// <summary>
    /// What the latest Frame the GPU has finished drew: instances, triangles and draws, in the Views and in the shadow
    /// cascades. Zero until a View has drawn.
    /// </summary>
    /// <example>
    /// <code>
    /// var counts = renderer.DrawCounts;
    /// log.LogInformation("{Triangles} triangles in {Commands} draws", counts.Triangles, counts.Commands);
    /// </code>
    /// </example>
    public DrawCounts DrawCounts
    {
        get
        {
            if (_views is null)
            {
                return default;
            }

            var views = _views.LastViewDraws;
            var cascades = _views.LastShadowDraws;
            var terrain = _content.Terrain;
            var ground = terrain?.LastGroundTriangles ?? 0;
            var shadows = terrain?.ShadowTrianglesDrawn ?? 0;
            // The shading draws: every command, the Anime hulls and the terrain's. The depth pre-pass draws them all again.
            // The grass blades: 13 triangles a near blade, 5 a far one, in two counted indirect draws.
            var grass = _content.Grass;
            // Cards: a stemmed head's stem and head, 4 triangles; a quad card's 2; their two commands in one draw.
            var bladeTriangles = grass is null ? 0L : (grass.Near * 13L) + (grass.Far * 5L) + (grass.StemmedCards * 4L) + (grass.QuadCards * 2L);
            var bladeCommands = grass is { Near: > 0 } or { Far: > 0 } ? 2 : 0;
            bladeCommands += grass is { CardCount: > 0 } ? 2 : 0;
            var water = terrain?.LastWaterTriangles ?? 0;
            var viewTriangles = views.Triangles + views.OutlineTriangles + ground + water + bladeTriangles;
            var viewCommands = views.Commands + views.OutlineCommands + (terrain?.LastCommands ?? 0) + bladeCommands;
            return new DrawCounts(
                views.Instances, viewTriangles, viewCommands,
                cascades.Instances, cascades.Triangles + shadows, cascades.Commands + (terrain?.ShadowDraws ?? 0),
                ground + water + shadows, viewTriangles, viewCommands)
            {
                ShadowCascadesRedrawn = _views.Sun.FrameFullRedraws,
                LiquidTriangles = water,
                GrassBlades = grass is null ? 0 : grass.Near + grass.Far,
                GrassCards = grass?.CardCount ?? 0,
                GroundCoverRecentres = _content.GroundCover?.RedrawsForCentre ?? 0,
                GroundCoverNodeRedraws = _content.GroundCover?.RedrawsForNodes ?? 0,
                GrassOverflowed = grass?.Overflowed ?? false,
            };
        }
    }

    // Draws the generated bodies, where the app uses that (BodyDrawingFeature).
    internal BodyDrawing? Bodies { get; set; }

    internal View? FirstView => _content.Views.Count > 0 ? _content.Views[0] : null;

    // The Atmosphere pass once an Atmosphere was added, for tests that read its sky light back.
    internal AtmospherePass? AtmospherePass => _atmosphere;

    // The GPU Scatter once a layer was added, for tests that wait for its placements.
    internal GpuScatter? Scatter => _content.Scatter;

    // The grass blades once a grass layer was added, for the Gpu test that compares them with their CPU twin.
    internal GrassDraw? Grass => _content.Grass;

    internal GroundCover? GroundCover => _content.GroundCover;

    internal InteractionField? Interaction => _content.Interaction;

    /// <summary>The window the renderer opened at start.</summary>
    public IWindow MainWindow { get; }

    /// <summary>The main window's swapchain.</summary>
    public Swapchain MainSwapchain { get; } = null!;

    /// <summary>The Frame's GPU work. Add passes to it; the plan is compiled again before the next Frame.</summary>
    public RenderGraph Graph { get; } = new();

    /// <summary>The plan the Frames run, compiled from <see cref="Graph"/>.</summary>
    public RenderPlan Plan => _plan;

    /// <summary>The scene target, which the Scene passes draw into: <c>R16G16B16A16_SFLOAT</c>, linear Rec. 709, 1.0 = paper white, 0.18 = middle grey.</summary>
    /// <remarks>
    /// Its size is <see cref="TargetSize.Scaled"/>: the output's times <see cref="RenderingSettings.RenderScale"/> while
    /// TAA is on. Post passes read <see cref="PostTarget"/> instead.
    /// </remarks>
    public GraphResource SceneTarget { get; }

    /// <summary>The Post Target: <see cref="SceneTarget"/> at the output's size, anti-aliased and upscaled by TAA, or copied while TAA is off.</summary>
    /// <remarks>
    /// <c>R16G16B16A16_SFLOAT</c> in the same units. The exposure histogram, the sun's glare, bloom, local exposure and
    /// the final pass read it; a pass in <see cref="RenderPhase.PostProcess"/> reads or writes it.
    /// </remarks>
    public GraphResource PostTarget { get; }

    /// <summary>The UI target: <c>R8G8B8A8_UNORM</c>, sRGB-encoded, premultiplied alpha, composited at paper white.</summary>
    /// <remarks>Allocated only while a pass writes it; the final pass reads it with <see cref="GraphPass.UseIfWritten"/>.</remarks>
    public GraphResource UiTarget { get; }

    /// <summary>The depth target: <c>D32_SFLOAT_S8_UINT</c>, reversed-Z with an infinite far plane, cleared to 0 (infinitely far).</summary>
    /// <remarks>
    /// The size of <see cref="SceneTarget"/>. Allocated only while a pass uses it, as the Views pass does once there is a View. Nearer is greater: the near plane
    /// is 1 and depth is <c>near / distance</c>. Draw with <c>GREATER</c>; the sky draws at 0 with <c>GREATER_OR_EQUAL</c>.
    /// Stencil bit 0 marks ground, which terrain sets and every other surface clears. A shader samples depth through
    /// <see cref="GraphImages.SampledView"/>, the depth aspect alone; a copy names one aspect, such as
    /// <see cref="Brutal.VulkanApi.VkImageAspectFlags.DepthBit"/>, while barriers name both.
    /// </remarks>
    public GraphResource DepthTarget { get; }

    // The depth pre-pass's thin G-buffer beside the depth target: its normal and material targets, allocated while the
    // Views pass draws.
    internal ThinGBuffer GBuffer { get; }

    // The reactive mask a plug-in upscaler reads (UpscalerTargets.Reactive), at the Render Scale.
    internal GraphResource ReactiveTarget { get; }

    // How much of each pixel is something without motion of its own, at the Render Scale: allocated while a pass that draws such
    // things writes it, which TAA and a plug-in upscaler's inputs then read.
    internal FleetingMask FleetingMask { get; }

    // The Effects' pass, for tests.
    internal EffectsPass? Effects => _effects;

    /// <summary>The Reference Frame chain that places meshes, cameras and the light, read on the main thread before each Frame records.</summary>
    /// <remarks>
    /// Needed only when a mesh or the light is in another frame than a camera. Until the Extract carries frame transforms
    /// to the renderer (docs/design/threading.md), this must be a chain only the main thread touches, never the
    /// Authority's: <see cref="ReferenceFrames"/> is not thread-safe, and even <see cref="ReferenceFrames.Between"/>
    /// writes its cache. A game whose frames live on the Authority keeps its meshes and light in the cameras' frames
    /// and leaves this null.
    /// </remarks>
    public ReferenceFrames? Frames
    {
        get => _content.Frames;
        set => _content.Frames = value;
    }

    /// <summary>The directional light every View shades meshes with; by default from above, in each camera's frame.</summary>
    public DirectionalLight Light
    {
        get => _content.Light;
        set => _content.Light = value;
    }

    /// <summary>The wind that sways every <see cref="VertexKind.Foliage"/> mesh. Still air by default.</summary>
    public Wind Wind
    {
        get => _content.Wind;
        set => _content.Wind = value;
    }

    /// <summary>The air of the body that the Views look at: each View then keeps a map of its gusts round the camera. Set it anew each Frame, with
    /// the Frame's time; null for none, the default, which costs nothing.</summary>
    /// <remarks>Grass and <see cref="WindAt"/> take their wind from it, and then none from <see cref="Wind"/>, which still sways trees, clouds and
    /// Effects: set both to the same wind. A map takes 131 KB for each View and up to some 40 µs a Frame
    /// for all of them together, most of it only just after a camera has jumped.</remarks>
    public AirField? Air
    {
        get => _content.Air;
        set
        {
            _content.Air = value;
            if (value is not null)
            {
                _content.GustMaps ??= new GustMaps(Gpu);
            }
        }
    }

    internal GustMaps? GustMaps => _content.GustMaps;

    /// <summary>How the air moves at a place now, gusts included, in m/s in the axes of that place's frame: for what hangs or flies there.</summary>
    /// <remarks>
    /// The gusts are those that travel over the grass, so a banner fills as the grass below it bends. With <see cref="Air"/> they are its own at that
    /// very place. Without it they are <see cref="Wind"/>'s as the last Frame drew them, and there are none before a View was drawn. For looks only:
    /// Gameplay takes no wind from the renderer. Allocates nothing; main thread only.
    /// </remarks>
    /// <param name="position">The place. One in another frame than the cameras' needs <see cref="Frames"/>.</param>
    /// <param name="altitude">Metres above the ground, which matters to <see cref="Air"/> alone.</param>
    public double3 WindAt(UniversePosition position, double altitude = 10) => _views?.WindAt(position, altitude) ?? _content.WindIn(position.Frame, _content.Wind.Strength * (double)FoliageWind.SpeedUnit);

    /// <summary>What presses on the grass this Frame: a game adds every foot, body and wheel on the ground, each Frame.</summary>
    public GrassContacts GrassContacts => _content.Contacts;

    /// <summary>The Views drawn each Frame, in the order they were added.</summary>
    public IReadOnlyList<View> Views => _viewList;

    /// <summary>The Atmospheres drawn, in the order they were added.</summary>
    public IReadOnlyList<AtmosphereInstance> Atmospheres => _atmosphereList;

    /// <summary>The sun disc, the moon, the stars and the galaxy glow drawn over each View's Atmosphere.</summary>
    /// <remarks>Drawn while an Atmosphere and a View exist, by the <c>sky objects</c> pass after the sky (docs/design/atmosphere-and-sky.md).</remarks>
    public SkyObjects SkyObjects => _content.SkyObjects;

    /// <summary>The exposure Scene passes write the Scene Target with: physical light times <see cref="Exposure.Scale"/>.</summary>
    /// <remarks>
    /// The Scene Target is pre-exposed, so the final pass applies no exposure (docs/design/hdr-output.md). It applies to
    /// light in physical units, such as an Atmosphere's sky and sunlight, not to values already in Scene Target units,
    /// such as <see cref="ClearColor"/>. <see cref="Exposure.Daylight"/> by default. Fixed while <see cref="AutoExposure"/>
    /// is null; otherwise it is where adaptation stands, and setting it jumps there, as after a camera cut.
    /// </remarks>
    public Exposure Exposure
    {
        get => _autoExposure is null ? _content.Exposure : new Exposure(_exposure!.Ev100);
        set
        {
            if (!double.IsFinite(value.Ev100))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value.Ev100, "An EV100 is a finite number, such as 15 in full sun.");
            }

            _content.Exposure = value;
            if (_exposure is not null)
            {
                _exposure.Ev100 = value.Ev100;
            }
        }
    }

    /// <summary>How <see cref="Exposure"/> follows the scene, or null to keep it fixed (the default).</summary>
    /// <remarks>
    /// Setting it adds the <c>exposure</c> pass, which meters each Frame's Scene Target; the exposure adapts on the app's
    /// clock, starting from <see cref="Exposure"/>. Turning it on or off compiles the graph again, which idles the GPU,
    /// so set it per scene, not per Frame; changing only its values costs nothing (docs/design/exposure.md).
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range: see <see cref="Rendering.AutoExposure.Validate"/>.</exception>
    /// <example>
    /// <code>
    /// renderer.Exposure = new Exposure(-3);   // start from moonlight
    /// renderer.AutoExposure = new AutoExposure { MinEv100 = -4, MaxEv100 = 15 };
    /// </code>
    /// </example>
    public AutoExposure? AutoExposure
    {
        get => _autoExposure;
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            value?.Validate();
            if (value is null)
            {
                if (_exposurePass is not null)
                {
                    _content.Exposure = new Exposure(_exposure!.Ev100);
                    Graph.Remove(_exposurePass);
                    _exposurePass = null;
                }
            }
            else
            {
                _exposure ??= new ExposurePass(Gpu, _exposureShader, _pipelineCache.Handle, PostTarget, DepthTarget, _content.Time);
                _exposure.Settings = value;
                if (_exposurePass is null)
                {
                    _exposure.Ev100 = _content.Exposure.Ev100;
                    _exposure.Reset();
                    _exposurePass = Graph.AddPass("exposure", RenderPhase.PostProcess, ExposurePass.Record, _exposure)
                        .Use(PostTarget, ResourceAccess.Sampled)
                        .UseIfWritten(DepthTarget, ResourceAccess.Sampled)
                        .KeepAlive();
                }
            }

            _autoExposure = value;
        }
    }

    /// <summary>The Bloom Target: <c>R16G16B16A16_SFLOAT</c> at half size, the bloom chain's sum, which the final pass mixes into the scene.</summary>
    /// <remarks>Allocated only while the <c>bloom</c> pass runs, which it does while there is a View.</remarks>
    public GraphResource BloomTarget { get; }

    // Local exposure's Grid Atlas, allocated only while the "local exposure" pass runs.
    internal GraphResource GridAtlas { get; }

    /// <summary>What the Shading Preset does to the scene before and in the tonemap: bloom, the sun's glare, local exposure, night vision and the tone curve.</summary>
    /// <remarks>
    /// <see cref="PostEffects.Photoreal"/> by default. Each Frame takes it as it is, after the player's
    /// <see cref="RenderingSettings"/> turn effects off or pick the tone curve, so changing it costs nothing, except that turning local exposure
    /// on or off adds or removes its pass and so compiles the graph, which idles the GPU (docs/design/hdr-output.md).
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range: see <see cref="PostEffects.Validate"/>.</exception>
    /// <example>
    /// <code>
    /// renderer.PostEffects = PostEffects.Anime;
    /// </code>
    /// </example>
    public PostEffects PostEffects
    {
        get => _postEffects;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            ObjectDisposedException.ThrowIf(_disposed, this);
            value.Validate();
            _postEffects = value;
            UpdatePostPasses();
        }
    }

    /// <summary>
    /// The image the final pass writes and captures read: the main window's swapchain image, imported each Frame, or under
    /// <see cref="OutputSize"/> the output target, which the present pass then scales into the window.
    /// </summary>
    public GraphResource OutputImage { get; }

    /// <summary>
    /// The size the main window's Frames render at, whatever the window's size (<see cref="RenderingOptions.OutputSize"/>):
    /// zero renders at the window's size.
    /// </summary>
    public int2 OutputSize { get; }

    /// <summary>The size the main window's Frames render at: <see cref="OutputSize"/> when set, else the swapchain's.</summary>
    public int2 OutputExtent => OutputSize != default ? OutputSize : MainSwapchain.Extent;

    /// <summary>
    /// Whether each Frame goes to the GPU one pass at a time, with a wait after each and its name in the log before it
    /// (<see cref="RenderingOptions.CarefulSubmits"/>). Takes effect with the next Frame, so a game may turn it on for the first
    /// Frames of something new only.
    /// </summary>
    public bool CarefulSubmits
    {
        get => MainSwapchain.Careful;
        set => MainSwapchain.Careful = value;
    }

    /// <summary>Pass timings from GPU timestamps, read two Frames late without waiting.</summary>
    public GpuTimings Timings { get; } = null!;

    /// <summary>
    /// The colour the scene clear pass fills the scene target with, in its units; black by default. Under an Atmosphere,
    /// whose sky covers it, the scene clears to transparent black instead: its alpha is then the share of each pixel a
    /// surface covers, which the sky composites behind.
    /// </summary>
    public float4 ClearColor { get; set; } = new(0f, 0f, 0f, 1f);

    private float4 SceneClear => _content.Atmosphere is null ? ClearColor : default;

    /// <summary>The main window's HDR mode. Setting it recreates the swapchain before the next Frame and keeps it in <see cref="Settings"/>.</summary>
    /// <remarks>A Scripted Run renders in SDR, or in the mode <c>--hdr</c> names, whatever the settings say, and leaves them as they were (<see cref="RenderingFeature"/>).</remarks>
    public HdrMode Hdr
    {
        get => MainSwapchain.Mode;
        set => Settings = Settings with { Hdr = value };
    }

    /// <summary>The player's rendering settings, from the settings file's <c>RenderingSettings</c> section.</summary>
    /// <remarks>
    /// Setting them applies the HDR mode (recreating the swapchain), paper white, peak and tonemapper before the next
    /// Frame, and keeps them in the section, so <c>game.Settings.Save()</c> writes them. A new
    /// <see cref="RenderingSettings.Device"/> takes effect at the next start.
    /// </remarks>
    /// <example>
    /// <code>
    /// renderer.Settings = renderer.Settings with { PaperWhiteNits = 240f };
    /// game.Settings.Save();
    /// </code>
    /// </example>
    public RenderingSettings Settings
    {
        get => _settings.Value;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Hdr != _settings.Value.Hdr)
            {
                // Code chose a mode: it wins over a Scripted Run's default, never over --hdr.
                _hdrSetInCode = true;
                _hdrPin = _hdrPinnedByCommandLine ? _hdrPin : null;
            }

            _settings.Value = value;
            MainSwapchain.Mode = _hdrPin ?? value.Hdr;
            MainSwapchain.VSync = value.VSync;
            UpdateScenePasses();
            UpdatePostPasses();
        }
    }

    // Pins the main window's HDR mode for a Scripted Run without changing the settings, which the file saves: --hdr pins
    // it for the whole run; the default, SDR, only while code has not chosen a mode itself. Before the first Frame, the
    // swapchain is created once, in the pinned mode.
    internal void PinHdr(HdrMode mode, bool fromCommandLine)
    {
        if (!fromCommandLine && (_hdrSetInCode || _hdrPinnedByCommandLine))
        {
            return;
        }

        _hdrPin = mode;
        _hdrPinnedByCommandLine |= fromCommandLine;
        MainSwapchain.Mode = mode;
    }

    /// <summary>Adds an upscaler plug-in under a name, which <see cref="RenderingSettings.Upscaler"/> then picks in place of TAA's own.</summary>
    /// <remarks>
    /// The renderer creates it the first time the settings name it while TAA is on, and calls <c>create</c> with the
    /// device's Vulkan objects. If <c>create</c> or the upscaler's first <see cref="IUpscaler.Bind"/> throws
    /// <see cref="InvalidOperationException"/>, the renderer logs one warning and TAA's own resolve upscales for the rest
    /// of the run. A plug-in package's <c>Use…</c> call adds it, such as <c>UseFsr()</c>.
    /// </remarks>
    /// <param name="name">The name the settings use, such as <c>"fsr"</c>.</param>
    /// <param name="create">Makes the upscaler for the device; called once, on the main thread.</param>
    /// <exception cref="ArgumentException">The name is empty, or another upscaler has it.</exception>
    /// <example>
    /// <code>
    /// renderer.AddUpscaler("fsr", device => new FsrUpscaler(device));
    /// renderer.Settings = renderer.Settings with { TemporalAa = true, RenderScale = 0.67f, Upscaler = "fsr" };
    /// </code>
    /// </example>
    public void AddUpscaler(string name, Func<UpscalerDevice, IUpscaler> create)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(create);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _plugins.Add(name, create);
        UpdatePostPasses();
    }

    /// <summary>A test pattern the final pass draws over the scene and the UI at absolute nits, for an HDR calibration Screen; null for none.</summary>
    /// <remarks>
    /// It holds for one Frame: the Frame takes it and clears it, so whatever sets it sets it every Frame, as a Screen's
    /// <c>Draw</c> does, and the pattern goes away with the Screen. A value set while a Frame records shows in the next.
    /// </remarks>
    public CalibrationPattern? CalibrationPattern { get; set; }

    /// <summary>What the final pass encodes with now: the swapchain's encoding, paper white, peak and tonemapper.</summary>
    /// <remarks>Paper white and peak come from <see cref="RenderingSettings"/> when set, else from the window's display, else 203 and 1000 nits.</remarks>
    public OutputSettings Output
    {
        get
        {
            var display = MainWindow.Display;
            var settings = _settings.Value;
            var peak = settings.PeakNits > 0 ? settings.PeakNits : display.PeakNits > 0 ? display.PeakNits : 1000f;
            var paper = settings.PaperWhiteNits > 0 ? settings.PaperWhiteNits : display.PaperWhiteNits > 0 ? display.PaperWhiteNits : 203f;
            var encoding = MainSwapchain.Format.Encoding;
            if (encoding is OutputEncoding.Pq or OutputEncoding.ScRgb)
            {
                paper = MathF.Min(paper, peak);
            }

            // The player's tonemapper when they chose one, else the Post Effects' curve.
            var tonemapper = settings.Tonemapper ?? _postEffects.Tonemapper;
            return new OutputSettings(encoding, paper, peak, tonemapper);
        }
    }

    /// <summary>Whether the pipeline cache started from the driver data the last clean exit stored.</summary>
    public bool PipelineCacheLoaded => _pipelineCache.LoadedBytes > 0;

    /// <summary>How many Frames were presented so far.</summary>
    public long FramesPresented { get; private set; }

    /// <summary>
    /// How far this GPU's noise matches the CPU's, from the parity probe run at start-up over 64 points: GPU work that
    /// must match the CPU, such as GPU Scatter, uses the GPU only when this is <see cref="Procedural.Noise.NoiseParity.Exact"/>
    /// or <see cref="Procedural.Noise.NoiseParity.Bounded"/> (docs/research/gpu-noise.md).
    /// </summary>
    public NoiseParity NoiseParity => NoiseReport.Parity;

    // The start-up probe's report, and the probe itself for tests that run the full set or time a kind.
    internal NoiseProbeReport NoiseReport { get; } = null!;

    internal GpuNoiseProbe? Noise => _noise;

    /// <summary>The wall-clock time from the start of <c>UseRendering()</c> to the first present returning; zero before it.</summary>
    public TimeSpan FirstPresentTime { get; private set; }

    /// <summary>Saves the next Frame's output image, as the window shows it with the UI, as a PNG at <paramref name="path"/>.</summary>
    /// <remarks>
    /// <para>
    /// 8-bit sRGB in SDR, 16-bit Rec. 2020 PQ with a <c>cICP</c> chunk in HDR (<see cref="Screenshot"/>). A pass at
    /// <see cref="RenderPhase.Capture"/> copies the swapchain image into a buffer of the frame slot; two Frames later a
    /// Streaming worker (<see cref="AssetLibrary.QueueFileWork"/>) encodes and writes the file. The Frame never waits, and only the copy costs GPU time. The pass joins the
    /// graph at the first request, which compiles a new plan once and restarts <see cref="Timings"/>.
    /// </para>
    /// <para>Call it on the main thread. One request is served per Frame, in the order they came.</para>
    /// </remarks>
    /// <returns>A handle that finishes when the file is written, or with the reason it could not be.</returns>
    /// <example>
    /// <code>
    /// var saved = renderer.TakeScreenshot("out/menu.png");
    /// // Frames later: saved.IsWritten
    /// </code>
    /// </example>
    public ScreenshotHandle TakeScreenshot(string path) => TakeScreenshot(MainWindow, path);

    /// <summary>Saves the next Frame's output image of <paramref name="window"/> as a PNG at <paramref name="path"/>.</summary>
    /// <remarks>
    /// As <see cref="TakeScreenshot(string)"/>, for one window: each window's swapchain gets its own capture. The renderer
    /// presents only to <see cref="MainWindow"/> so far; more windows come with multi-window output (rendering.md).
    /// </remarks>
    /// <exception cref="ArgumentException">The renderer doesn't present to <paramref name="window"/>.</exception>
    public ScreenshotHandle TakeScreenshot(IWindow window, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ObjectDisposedException.ThrowIf(_disposed, this);
        CheckWindow(window);
        if (!EnableScreenshots())
        {
            var refused = new ScreenshotRequest(path);
            refused.Fail($"The main window's surface does not allow copying from its swapchain images (no transfer-source usage), so {path} can't be taken.");
            return new ScreenshotHandle(refused);
        }

        return _screenshots.Take(path);
    }

    /// <summary>
    /// Records the next <paramref name="frames"/> presented Frames of the main window's output image as a PNG sequence in
    /// <paramref name="folder"/>: <c>frame_00000.png</c>, <c>frame_00001.png</c> and on, as <see cref="TakeScreenshot(string)"/> encodes them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For clips made from the engine's own output, never from a grab of the screen: an encoder such as ffmpeg reads the
    /// sequence afterwards (<c>-framerate 30 -i frame_%05d.png</c>). The capture pass copies every Frame into a buffer of
    /// its frame slot, grown when the recording starts, and two encoder threads of the recording's own write each PNG from a
    /// pool of arrays made then too, never queueing ahead of streaming, so recording Frames allocate nothing. While every array encodes, the Frame waits for one: a recording
    /// slows the Frames rather than drop one, so give the game's clock a fixed step (<see cref="Core.Hosting.Client.FixedFrameStep"/>)
    /// for a clip that plays at real speed, as <c>--record</c> does. Screenshots wait while it records.
    /// </para>
    /// <para>
    /// It fails if the output changes size or format meanwhile: pin it with <see cref="OutputSize"/>. Starting it idles the
    /// GPU once; files named like its Frames already in the folder are deleted first, so an encoder never reads an older
    /// recording's. Call it on the main thread.
    /// </para>
    /// </remarks>
    /// <returns>A handle that finishes when the last PNG is written, or with the reason the recording failed.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frames"/> is below 1.</exception>
    /// <exception cref="InvalidOperationException">A recording runs already.</exception>
    /// <example>
    /// <code>
    /// game.Client.FixedFrameStep = TimeSpan.FromSeconds(1.0 / 30);
    /// var clip = renderer.Record("out/walk", frames: 600);
    /// // Frames later: clip.IsFinished, then game.Client.FixedFrameStep = TimeSpan.Zero
    /// </code>
    /// </example>
    public RecordingHandle Record(string folder, int frames) => Record(MainWindow, folder, frames);

    /// <summary>Records the next <paramref name="frames"/> presented Frames of <paramref name="window"/>'s output image as a PNG sequence.</summary>
    /// <remarks>As <see cref="Record(string, int)"/>, for one window: each window's swapchain gets its own capture.</remarks>
    /// <exception cref="ArgumentException">The renderer doesn't present to <paramref name="window"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frames"/> is below 1.</exception>
    /// <exception cref="InvalidOperationException">A recording runs already.</exception>
    public RecordingHandle Record(IWindow window, string folder, int frames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentOutOfRangeException.ThrowIfLessThan(frames, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);
        CheckWindow(window);
        if (_screenshots.IsRecording)
        {
            throw new InvalidOperationException($"The renderer already records. Wait for that recording to finish before recording into {folder}.");
        }

        var format = MainSwapchain.Format;
        var size = OutputExtent;
        string? refusal = null;
        try
        {
            _ = Screenshot.BytesPerPixel(format.Format, format.Encoding);
        }
        catch (ArgumentException exception)
        {
            refusal = exception.Message;
        }

        if (!EnableScreenshots())
        {
            refusal = $"The main window's surface does not allow copying from its swapchain images (no transfer-source usage), so {folder} can't be recorded. Set an output size to record its target instead.";
        }

        if (refusal is not null)
        {
            var refused = new Recording(folder, frames, size, format, 0);
            refused.Fail(refusal);
            return new RecordingHandle(refused);
        }

        Directory.CreateDirectory(folder);
        foreach (var old in Directory.EnumerateFiles(folder, "frame_*.png"))
        {
            File.Delete(old);
        }

        var recording = new Recording(folder, frames, size, format, RecordingBuffers);
        Gpu.WaitIdle();
        _screenshots.Start(recording);
        return new RecordingHandle(recording);
    }

    // The renderer presents only to the main window so far: each window will own its swapchain and its capture.
    private void CheckWindow(IWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!ReferenceEquals(window, MainWindow))
        {
            throw new ArgumentException("The renderer presents only to its MainWindow so far; capture that one.", nameof(window));
        }
    }

    // Checks an output size against the GPU and the main window's surface, which the present pass blits into.
    private int2 CheckOutputSize(int2 size)
    {
        if (size == default)
        {
            return size;
        }

        var largest = Gpu.MaxImageDimension2D;
        if (size.X < 1 || size.Y < 1 || size.X > largest || size.Y > largest)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, $"An output size is zero, for the window's size, or 1 to {largest} pixels a side.");
        }

        if (!MainSwapchain.CanTransferTo)
        {
            throw new NotSupportedException(
                "The main window's surface does not allow writing its swapchain images by transfer, so an output size can't be shown in it.");
        }

        if (!PresentPass.CanBlit(Gpu, MainSwapchain.Format.Format))
        {
            throw new NotSupportedException(
                $"The main window's format {MainSwapchain.Format.Format} can't be blitted with a linear filter on {Gpu.Info.Name}, so an output size can't be shown in it.");
        }

        return size;
    }

    /// <summary>Adds the UI pass, which builds <paramref name="source"/>'s UI each Frame and draws it into <see cref="UiTarget"/>.</summary>
    /// <remarks>
    /// The pass runs at <see cref="RenderPhase.Ui"/>, so the UI is built after the scene passes were recorded, whatever
    /// order Features started in. Its textures are bindless: the index a draw names is a slot in the pass's sampled-image
    /// table. Remove the returned pass from <see cref="Graph"/> to stop drawing UI.
    /// </remarks>
    /// <returns>The UI pass in <see cref="Graph"/>.</returns>
    /// <exception cref="InvalidOperationException">The renderer already draws a UI source.</exception>
    public GraphPass AddUi(IUiSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_ui is not null)
        {
            throw new InvalidOperationException("The renderer already draws a UI source. Draw every UI through the one source, such as Dear ImGui's.");
        }

        _ui = new UiPass(Gpu, _uiShader, _pipelineCache.Handle, UiTarget, source);
        return Graph.AddPass("ui", RenderPhase.Ui, UiPass.Record, _ui).Use(UiTarget, ResourceAccess.ColorWrite);
    }

    /// <summary>Adds a View: <paramref name="camera"/> drawing every mesh into <paramref name="area"/> of the Scene Target.</summary>
    /// <remarks>
    /// The first View adds the Views pass to <see cref="Graph"/> at <see cref="RenderPhase.Scene"/>, after the scene clear,
    /// with <see cref="DepthTarget"/>; removing the last removes it. Views draw in the order they were added.
    /// </remarks>
    /// <param name="camera">The camera; Views may share one.</param>
    /// <param name="area">The part of the target it fills; the whole of it by default.</param>
    /// <returns>The View.</returns>
    /// <example>
    /// <code>
    /// var camera = new Camera { Position = new UniversePosition(zone, new double3(0, 1.7, 5)) };
    /// var view = renderer.AddView(camera);
    /// </code>
    /// </example>
    public View AddView(Camera camera, ViewArea? area = null)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var view = new View(camera, area ?? ViewArea.Full);
        EnsureAmbientParts();
        _views ??= new ViewPass(
            Gpu, _meshShaders, _cullShader, _compactShader, _hizShader, _edgeShader, _occlusionShader, _contactShader, _lightGridShader, _stillShader, _pipelineCache.Handle, SceneTarget, Graph.Resources[SceneTarget.Index].Format, DepthTarget, GBuffer, _content, Streaming, _fallbackMesh, _meshBuffer, _instances, _materials,
            new ImpostorParts(_impostorShaders, _bakeShader, _resolveShader, _cardMesh, _cache, _generation, _logger)) { Marks = Timings };
        _content.Views.Add(view);
        UpdateScenePasses();
        return view;
    }

    /// <summary>Stops drawing <paramref name="view"/>.</summary>
    /// <returns>Whether it was drawn.</returns>
    public bool RemoveView(View view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (!_content.Views.Remove(view))
        {
            return false;
        }

        UpdateScenePasses();
        return true;
    }

    /// <summary>Adds an Orbital Body's Atmosphere around <paramref name="centre"/>: each View draws the sky of the nearest one.</summary>
    /// <remarks>
    /// <para>
    /// The first Atmosphere adds two passes around the Views pass: <c>atmosphere</c> (compute) builds the body's
    /// transmittance and multi-scattering tables when needed, then each View's sky-view table and aerial-perspective
    /// froxels; <c>sky</c> draws the sky where no mesh was drawn and the haze over what was. Views then light their
    /// meshes with the sun through the Atmosphere and no longer draw <see cref="View.SkyColor"/>. Light is pre-exposed
    /// with <see cref="Exposure"/>; the sun's direction is <see cref="Light"/>'s (docs/design/atmosphere-and-sky.md).
    /// </para>
    /// <para>At most 8 Views draw with an Atmosphere, and at most 16 Atmospheres are drawn at once.</para>
    /// </remarks>
    /// <param name="atmosphere">The Atmosphere's description, such as <see cref="IAtmosphere.Desc"/>.</param>
    /// <param name="centre">The body's centre.</param>
    /// <returns>The placed Atmosphere: set its centre, description and sun on the main thread.</returns>
    /// <exception cref="ArgumentException">The description is out of range: see <see cref="AtmosphereInstance.Description"/>.</exception>
    /// <exception cref="InvalidOperationException">16 Atmospheres are drawn already.</exception>
    /// <exception cref="NotSupportedException">The GPU lacks a storage or sampled format the tables need.</exception>
    /// <example>
    /// <code>
    /// var earth = AtmosphereDesc.Earth;
    /// renderer.AddAtmosphere(earth, new UniversePosition(zone, new double3(0, -earth.GroundRadius, 0)));
    /// renderer.Exposure = new Exposure(12);
    /// </code>
    /// </example>
    public AtmosphereInstance AddAtmosphere(AtmosphereDesc atmosphere, UniversePosition centre)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var instance = new AtmosphereInstance(atmosphere, centre);
        if (_atmosphere is null)
        {
            var skyView = Graph.CreateTarget(
                "sky view", AtmospherePass.TableFormat, new int3(Procedural.Atmospheres.AtmosphereReference.SkyViewWidth, Procedural.Atmospheres.AtmosphereReference.SkyViewHeight * AtmospherePass.MaxViews, 1));
            var slices = Procedural.Atmospheres.AtmosphereReference.AerialPerspectiveSlices;
            var aerial = Graph.CreateTarget("aerial perspective", AtmospherePass.TableFormat, new int3(slices * AtmospherePass.MaxViews, slices, slices));
            EnsureAmbientParts();
            _atmosphere = new AtmospherePass(
                Gpu, _atmosphereShader, _skyObjectsShader, _cloudsShader, _cloudsNoiseShader, _pipelineCache.Handle, _content, SceneTarget, Graph.Resources[SceneTarget.Index].Format, DepthTarget, skyView, aerial,
                _content.SkyRadiance!) { Marks = Timings };
        }

        _atmosphere.Add(instance);
        _content.Atmospheres.Add(instance);
        UpdateScenePasses();
        return instance;
    }

    /// <summary>Stops drawing <paramref name="atmosphere"/> and frees its tables; the GPU goes idle first.</summary>
    /// <returns>Whether it was drawn.</returns>
    public bool RemoveAtmosphere(AtmosphereInstance atmosphere)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        if (!_content.Atmospheres.Contains(atmosphere))
        {
            return false;
        }

        _atmosphere!.Remove(atmosphere);
        _content.Atmospheres.Remove(atmosphere);
        UpdateScenePasses();
        return true;
    }

    /// <summary>The terrains drawn, in the order they were added.</summary>
    public IReadOnlyList<TerrainInstance> Terrains => _terrainList;

    /// <summary>Adds a terrain: <paramref name="surface"/> around <paramref name="centre"/>, drawn in every View.</summary>
    /// <remarks>
    /// Each terrain owns a Tile Pool of <see cref="TerrainOptions.PoolSlots"/> Surface Chunks on the GPU (105 MiB at the
    /// default 1,024), whose Surface Chunks build on the host's Generation pool (<c>game.Generation</c>) ahead of every
    /// other kind of content. Every View selects its Nodes by screen-space error each
    /// Frame and draws them after its meshes, from the coarsest Nodes at first to full detail over a few Frames.
    /// </remarks>
    /// <param name="surface">The Surface, such as <see cref="Procedural.Terrain.TerrainSurface"/>.</param>
    /// <param name="centre">The body's centre in its body-fixed frame, whose axes the Surface uses.</param>
    /// <param name="options">How it streams and draws; <see cref="TerrainOptions"/>' defaults when null.</param>
    /// <returns>The terrain: set its centre and Debug Views on the main thread.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range: see <see cref="TerrainOptions"/>.</exception>
    /// <example>
    /// <code>
    /// var surface = new TerrainSurface(recipe);
    /// var ground = renderer.AddTerrain(surface, new UniversePosition(body, default));
    /// var walker = new GroundCamera(surface, ground.Centre, direction: double3.UnitY, heading: double3.UnitZ);
    /// renderer.AddView(walker.Camera);
    /// </code>
    /// </example>
    public TerrainInstance AddTerrain(ISurface surface, UniversePosition centre, TerrainOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ObjectDisposedException.ThrowIf(_disposed, this);
        options ??= new TerrainOptions();
        options.Validate();
        var draw = GetTerrainDraw();
        var wet = TerrainStreamer.MayBeWet(surface, options.CanChange);
        if (wet)
        {
            draw.AddWater(_waterShaders, _pipelineCache.Handle);
        }

        if (options.CanChange || DetailView.IsRoughAnywhere(surface))
        {
            draw.AddSteps(_pipelineCache.Handle);
        }

        var pool = new TilePool(Gpu, options.PoolSlots, options.MaxIntegrations, surface.Radius, wet, options.CanChange);
        TerrainStreamer streamer;
        try
        {
            streamer = new TerrainStreamer(surface, options, pool, _generation, logger: _logger);
        }
        catch
        {
            pool.Dispose();
            throw;
        }

        var instance = new TerrainInstance(centre, options, streamer, pool);
        _content.Terrains.Add(instance);
        return instance;
    }

    // Gets ready for terrains that can change: their pipelines are made on a thread of its own, as they would hold a Frame up
    // for seconds while the driver compiles, and with them those through hexagons if the settings have them, and those for ground by
    // Surface Class. Those every terrain needs are made here, unless one was drawn before. Returns
    // whether all is done. Allocates nothing once it is.
    internal bool PrepareChangingTerrain()
    {
        var draw = GetTerrainDraw();
        draw.AddWater(_waterShaders, _pipelineCache.Handle);
        return draw.PrepareSteps(_pipelineCache.Handle, _settings.Value.HexTiling, classes: true);
    }

    // Every form of the terrain's and its water's pipelines at once, for tests: with and without a far field, steps, hexagons and classes, by every Shading Preset.
    internal void MakeTerrainPipelines()
    {
        var draw = GetTerrainDraw();
        draw.AddWater(_waterShaders, _pipelineCache.Handle);
        draw.MakeAllPipelines(_pipelineCache.Handle);
        foreach (var water in (ClearWater[])[ClearWater.Blended, ClearWater.Bent])
        {
            draw.UseClearWater(_pipelineCache.Handle, NeedClearWater().Water, water);
        }
    }

    // Compiled here if the settings didn't ask for it at the start, which holds this Frame up once, unless the Asset Cache has it.
    private (CompiledShader Water, CompiledShader Behind) NeedClearWater()
    {
        if (_clearWaterShaders is not { } shaders)
        {
            var made = _compiler.CompileAll(ClearWaterRequests);
            _clearWaterShaders = shaders = (made[0], made[1]);
        }

        return shaders;
    }

    private TerrainDraw GetTerrainDraw() => _content.Terrain ??= new TerrainDraw(
        Gpu, _terrainShaders, _terrainCullShader, _pipelineCache.Handle, Graph.Resources[SceneTarget.Index].Format, ViewPass.DepthFormat, _content, _materials, _generation, _logger);

    /// <summary>Stops drawing <paramref name="terrain"/>, cancels its Surface Chunks still building and frees its Tile Pool; the GPU goes idle first. Materials you gave it stay until <see cref="RemoveMaterial"/>.</summary>
    /// <returns>Whether it was drawn.</returns>
    public bool RemoveTerrain(TerrainInstance terrain)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        if (!_content.Terrains.Remove(terrain))
        {
            return false;
        }

        Gpu.WaitIdle();
        Dispose(terrain);
        RemoveLayers(terrain);
        return true;
    }

    /// <summary>Puts triangles on the GPU, to draw with <see cref="AddMesh(Mesh, UniversePosition)"/>.</summary>
    /// <param name="vertices">The vertices, in the mesh's own axes.</param>
    /// <param name="indices">Three per triangle, counter-clockwise seen from the front.</param>
    /// <returns>The mesh. Dispose of it when nothing draws it any more; the renderer disposes of what is left.</returns>
    /// <exception cref="ArgumentException">No vertices, or the indices are not whole triangles.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An index names no vertex.</exception>
    public Mesh CreateMesh(ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices) => CreateMesh(vertices, indices, []);

    /// <summary>Puts triangles on the GPU in Detail Levels, finest first: each View draws an instance in the level its height on screen picks.</summary>
    /// <param name="vertices">The vertices, in the mesh's own axes, shared by every level.</param>
    /// <param name="indices">Three per triangle, counter-clockwise seen from the front: every level's runs.</param>
    /// <param name="levels">One to four runs of <paramref name="indices"/>, finest first, with falling switch heights; none draws all indices in one level at every size.</param>
    /// <returns>The mesh. Dispose of it when nothing draws it any more; the renderer disposes of what is left.</returns>
    /// <exception cref="ArgumentException">No vertices, the indices are not whole triangles, or more than four levels.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An index names no vertex, a level is not whole triangles within the indices, or switch heights rise.</exception>
    public Mesh CreateMesh(ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<MeshDetailLevel> levels) =>
        CreateMesh(vertices, indices, levels, Material.Default);

    /// <summary>Puts triangles on the GPU in Detail Levels, drawn with <paramref name="material"/> by the pipeline of their <paramref name="kind"/>.</summary>
    /// <param name="vertices">The vertices, in the mesh's own axes, shared by every level.</param>
    /// <param name="indices">Three per triangle, counter-clockwise seen from the front: every level's runs.</param>
    /// <param name="levels">One to four runs of <paramref name="indices"/>, finest first, with falling switch heights; none draws all indices in one level at every size.</param>
    /// <param name="material">The surface every triangle shows.</param>
    /// <param name="kind">What the vertices' <see cref="MeshVertex.Color"/> holds: a colour or a wind word.</param>
    /// <returns>The mesh. Dispose of it when nothing draws it any more; the renderer disposes of what is left.</returns>
    /// <exception cref="ArgumentException">No vertices, the indices are not whole triangles, or more than four levels.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An index names no vertex, a level is not whole triangles within the indices, switch heights rise, or an unknown kind.</exception>
    /// <example>
    /// <code>
    /// var bark = new Material { BaseColor = new float4(0.3f, 0.25f, 0.2f, 1), Roughness = 0.9f };
    /// var trunk = renderer.CreateMesh(vertices, indices, levels, bark, VertexKind.Foliage);
    /// </code>
    /// </example>
    public Mesh CreateMesh(ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<MeshDetailLevel> levels, Material material, VertexKind kind = VertexKind.Static)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mesh = new Mesh(_meshBuffer, vertices, indices, levels, material, kind);
        _meshes.RemoveAll(static m => m.IsDisposed);
        _meshes.Add(mesh);
        return mesh;
    }

    /// <summary>Puts triangles on the GPU that bend by <paramref name="bones"/>: <see cref="MeshInstance.SetPose"/> poses each instance.</summary>
    /// <remarks>
    /// Give each Detail Level vertices of its own, one level after another: the GPU then bends only those of the levels that may
    /// show. Levels that share vertices are bent whole. The first such mesh adds a pass to the Frame, which idles the GPU once:
    /// <see cref="RenderingOptions.PosedMeshes"/> has it there from the first View on.
    /// </remarks>
    /// <param name="vertices">The vertices at rest, in the mesh's own axes.</param>
    /// <param name="indices">Three per triangle, counter-clockwise seen from the front: every level's runs.</param>
    /// <param name="levels">One to four runs of <paramref name="indices"/>, finest first, with falling switch heights; none draws all indices in one level at every size.</param>
    /// <param name="material">The surface every triangle shows.</param>
    /// <param name="bones">Its bones at rest, and what each vertex hangs on.</param>
    /// <returns>The mesh. Dispose of it when nothing draws it any more; the renderer disposes of what is left.</returns>
    /// <exception cref="ArgumentException">There isn't one weight a vertex, or as for a mesh without bones.</exception>
    /// <exception cref="ArgumentOutOfRangeException">As for a mesh without bones.</exception>
    /// <example>
    /// <code>
    /// var mesh = renderer.CreateMesh(vertices, indices, levels, hide, new MeshBones(skeleton, weights));
    /// var animal = renderer.AddMesh(mesh, position);
    /// animal.SetPose(pose.Bones);   // each Frame it moves
    /// </code>
    /// </example>
    public Mesh CreateMesh(ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<MeshDetailLevel> levels, Material material, MeshBones bones)
    {
        ArgumentNullException.ThrowIfNull(bones);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mesh = new Mesh(_meshBuffer, vertices, indices, levels, material, VertexKind.Static, bones);
        _meshes.RemoveAll(static m => m.IsDisposed);
        _meshes.Add(mesh);
        EnsurePosing();
        return mesh;
    }

    /// <summary>
    /// Puts a procedural mesh bundle on the GPU: its four Detail Levels, each Submesh drawn with the material its slot
    /// names, and its Impostor past Level 3 if it asks for one.
    /// </summary>
    /// <remarks>
    /// The Impostor bakes on the GPU the first time a View draws the mesh, once its Level 0 materials' textures are on
    /// the GPU in full, a row of views per Frame, and is kept in the Asset Cache; until it is ready, Level 3 draws at
    /// every size (docs/design/impostors.md). A bundle with <see cref="MeshBundle.Joints"/> bends: <see cref="MeshInstance.SetPose"/>
    /// poses each instance, and the first such mesh idles the GPU once without <see cref="RenderingOptions.PosedMeshes"/>.
    /// </remarks>
    /// <param name="bundle">The bundle, such as a tree from <c>TreeGenerator</c>.</param>
    /// <param name="materials">One per material slot its Submeshes name, such as the tree's bark and leaves.</param>
    /// <param name="kind">What the vertices' colour word holds: <see cref="VertexKind.Foliage"/> for a tree's wind words.</param>
    /// <param name="finestLevel">
    /// The finest Detail Level to put on the GPU, 0 to 3; the ones before it take no memory, and this one draws in their place, as near
    /// and as far as they would. Nothing else changes: the coarser levels take over at the same distances, and shadows are cast by the
    /// same ones. A mesh keeps its levels in GPU memory until it is disposed, and Level 0 is often half of that, so a game may leave it
    /// out where memory is short. Create the mesh again to change it.
    /// </param>
    /// <returns>The mesh. Dispose of it when nothing draws it any more; the renderer disposes of what is left.</returns>
    /// <exception cref="ArgumentException">A Submesh names a slot past <paramref name="materials"/> or shares one in a level, or the Impostor request is one the renderer can't bake, or a mesh that bends is to be Foliage.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An unknown kind, or a level the bundle doesn't have.</exception>
    /// <example>
    /// <code>
    /// var tree = TreeGenerator.Generate(recipe);
    /// var mesh = renderer.CreateMesh(tree, [bark, leaves], VertexKind.Foliage);
    /// </code>
    /// </example>
    public Mesh CreateMesh(MeshBundle bundle, ReadOnlySpan<Material> materials, VertexKind kind = VertexKind.Static, int finestLevel = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mesh = new Mesh(_meshBuffer, bundle, materials, kind, finestLevel);
        _meshes.RemoveAll(static m => m.IsDisposed);
        _meshes.Add(mesh);
        if (mesh.BoneCount > 0)
        {
            EnsurePosing();
        }

        return mesh;
    }

    /// <summary>Puts a tree or a bush on the GPU as a <see cref="VertexKind.Foliage"/> mesh that sways in the <see cref="Wind"/> as stiffly as its Recipe asks.</summary>
    /// <param name="tree">The tree, such as one from <c>TreeGenerator</c> or <c>BushGenerator</c>.</param>
    /// <param name="materials">One per material slot its Submeshes name: bark, then leaves, usually <see cref="Material.Foliage"/> and <see cref="Material.DoubleSided"/>.</param>
    /// <returns>The mesh, its <see cref="Mesh.WindStiffness"/> the tree's.</returns>
    /// <exception cref="ArgumentException">A Submesh names a slot past <paramref name="materials"/> or shares one in a level, or the Impostor request is one the renderer can't bake.</exception>
    public Mesh CreateMesh(TreeBundle tree, ReadOnlySpan<Material> materials)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var mesh = CreateMesh(tree.Mesh, materials, VertexKind.Foliage);
        mesh.WindStiffness = tree.WindStiffness;
        return mesh;
    }

    /// <summary>Puts a block-compressed texture made in code on the GPU, such as a material Generator's map.</summary>
    /// <remarks>It streams through the Staging Ring like a cooked texture: its tail at once, its larger levels while a material in use wants them.</remarks>
    /// <param name="texture">The blocks, level 0 first.</param>
    /// <returns>The texture, for a <see cref="Material"/>'s slots.</returns>
    /// <exception cref="ArgumentException">A level's length does not fit its size and format.</exception>
    public Texture CreateTexture(CompressedTexture texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var made = TextureLoader.FromLevels(
            AssetName.Parse($"generated/texture-{++_createdTextures}.ktx2"), texture.Format, texture.Width, texture.Height, texture.Levels);
        Streaming.Arrive(made);
        return made;
    }

    /// <summary>A material showing a material Generator's maps: albedo, normal, occlusion-roughness-metallic and height.</summary>
    /// <param name="maps">The compressed maps, from <see cref="MaterialTextureGenerator"/>.</param>
    /// <param name="alphaMode"><see cref="AlphaMode.Mask"/> for a cut-out, such as a leaf, whose albedo alpha is its coverage.</param>
    /// <param name="textureScale">How many times the maps repeat per unit of texture coordinates.</param>
    /// <param name="heightScale">How deep the relief is, in repeats (<see cref="Material.HeightScale"/>).</param>
    /// <param name="hexJoin">What shows where two hexagons of a hex-tiled ground meet.</param>
    /// <returns>The material; its maps stream in as it is drawn.</returns>
    /// <example>
    /// <code>
    /// var bark = renderer.CreateMaterial(maps, textureScale: new float2(2, 2));
    /// var trunk = renderer.CreateMesh(vertices, indices, levels, bark, VertexKind.Foliage);
    /// </code>
    /// </example>
    public Material CreateMaterial(MaterialTextures maps, AlphaMode alphaMode = AlphaMode.Opaque, float2? textureScale = null, float heightScale = 0.02f, HexJoin hexJoin = HexJoin.Mixed)
    {
        ArgumentNullException.ThrowIfNull(maps);
        var orm = CreateTexture(maps.OcclusionRoughnessMetallic);
        return new Material
        {
            BaseColorTexture = CreateTexture(maps.Albedo),
            NormalTexture = CreateTexture(maps.Normal),
            MetallicRoughnessTexture = orm,
            OcclusionTexture = orm,
            HeightTexture = CreateTexture(maps.Height),

            // The map holds metalness; the factor multiplies it, as glTF's default of 1.
            Metallic = 1,
            AlphaMode = alphaMode,
            TextureScale = textureScale ?? new float2(1, 1),
            HeightScale = heightScale,
            HexJoin = hexJoin,
        };
    }

    /// <summary>Draws <paramref name="mesh"/> at <paramref name="position"/> in every View until it is removed.</summary>
    /// <returns>The instance: set its position, rotation, scale and albedo on the main thread.</returns>
    /// <example>
    /// <code>
    /// var rock = renderer.AddMesh(rockMesh, new UniversePosition(zone, new double3(3, 0, -2)));
    /// rock.Albedo = new float3(0.4f, 0.35f, 0.3f);
    /// </code>
    /// </example>
    public MeshInstance AddMesh(Mesh mesh, UniversePosition position)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.ThrowIfDisposed();
        return Add(new MeshInstance(mesh, position));
    }

    /// <summary>Draws the mesh <paramref name="mesh"/> loads at <paramref name="position"/> in every View until it is removed.</summary>
    /// <remarks>
    /// Until the mesh has loaded, and while it streams back in after an eviction, the Views draw a unit cube in its place.
    /// A drawn mesh is wanted each Frame, so it is never evicted.
    /// </remarks>
    /// <returns>The instance: set its position, rotation, scale and albedo on the main thread.</returns>
    /// <example>
    /// <code>
    /// var avocado = game.Assets.Load&lt;Mesh&gt;("props/avocado/avocado.mesh");
    /// renderer.AddMesh(avocado, new UniversePosition(zone, new double3(0, 1, -3)));
    /// </code>
    /// </example>
    /// <exception cref="InvalidOperationException"><paramref name="mesh"/> is default.</exception>
    public MeshInstance AddMesh(Handle<Mesh> mesh, UniversePosition position)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = mesh.Value; // a default handle throws here, not in the Frame
        return Add(new MeshInstance(mesh, position));
    }

    /// <summary>Adds a light at <paramref name="position"/>, such as a torch or a campfire, until it is removed.</summary>
    /// <returns>The light: set its strength, colour and reach, and its position to move it, on the main thread.</returns>
    /// <example>
    /// <code>
    /// var torch = renderer.AddLight(new UniversePosition(zone, new double3(0.3, 1.6, -0.5)));
    /// torch.Candela = 10;
    /// torch.Color = LocalLight.ColorOf(1_850);
    /// torch.Reach = 20;
    /// </code>
    /// </example>
    public LocalLight AddLight(UniversePosition position)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var light = new LocalLight(position);
        _content.Lights.Add(light);
        return light;
    }

    /// <summary>Puts <paramref name="light"/> out.</summary>
    /// <returns>Whether it was lit.</returns>
    public bool RemoveLight(LocalLight light)
    {
        ArgumentNullException.ThrowIfNull(light);
        return _content.Lights.Remove(light);
    }

    /// <summary>Starts an Effect at <paramref name="position"/>, such as a chimney's smoke, which goes on until it is stopped.</summary>
    /// <remarks>
    /// The first Effect or burst makes what draws them, which may cost a Frame: a game that has Effects starts one, or a burst of
    /// strength 0, while it loads. A game that never does pays nothing.
    /// </remarks>
    /// <param name="recipe">What it is made of. Keep one Recipe for all alike: each new one takes room on the GPU.</param>
    /// <param name="position">Where its particles are born.</param>
    /// <returns>The Effect: move it, change its strength and stop it on the main thread.</returns>
    /// <example>
    /// <code>
    /// var smoke = renderer.AddEffect(chimneySmoke, new UniversePosition(zone, new double3(0, 6, -20)));
    /// </code>
    /// </example>
    /// <exception cref="ArgumentException">A part of the Recipe has a value out of its range.</exception>
    /// <exception cref="InvalidOperationException">There are 1,024 Effects already, or 256 parts in Recipes in use.</exception>
    public Effect AddEffect(EffectRecipe recipe, UniversePosition position)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return StartEffects().Add(recipe, position);
    }

    /// <summary>Lets a burst of an Effect go off at <paramref name="position"/>, such as dust under a foot: all of it is born at once and is over by itself.</summary>
    /// <param name="recipe">What it is made of: only parts whose <see cref="EffectPart.Births"/> are <see cref="BirthKind.Once"/>. Keep one Recipe for all alike.</param>
    /// <param name="position">Where its particles are born.</param>
    /// <param name="burst">Which way it goes, its tint and its strength; the default is a whole one straight up.</param>
    /// <returns>Whether there was room for it: at most 1,024 Effects and bursts go on at once. That is all a game learns of it.</returns>
    /// <example>
    /// <code>
    /// renderer.TryBurst(EffectRecipes.FootDust, foot, new() { Way = ground.Normal, Tint = EffectRecipes.DustOf(ground.Color) });
    /// </code>
    /// </example>
    /// <exception cref="ArgumentException">A part goes on instead of being born at once, or has a value out of its range.</exception>
    public bool TryBurst(EffectRecipe recipe, UniversePosition position, in EffectBurst burst = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return StartEffects().TryBurst(recipe, position, burst);
    }

    /// <summary>Takes <paramref name="effect"/> away at once, with all that lives of it. <see cref="Effect.Stop"/> lets it end.</summary>
    /// <returns>Whether it was there.</returns>
    public bool RemoveEffect(Effect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        return _effectWorld?.Remove(effect) == true;
    }

    // The posing pass and its pipelines, for the first mesh with bones of a game that didn't ask for them (RenderingOptions.PosedMeshes). At
    // once, or with the first View if there is none, so the first Frame that draws it already bends it.
    private void EnsurePosing()
    {
        if (_content.HasBones)
        {
            return;
        }

        _content.HasBones = true;
        if (_viewsPass is not null && FramesPresented > 0)
        {
            LogLatePosing(_logger);
        }

        UpdateScenePasses();
    }

    // From the first Effect on they have a pass of their own.
    private EffectWorld StartEffects()
    {
        if (_effectWorld is null)
        {
            _effectWorld = new EffectWorld(_content);
            UpdateScenePasses();
        }

        return _effectWorld;
    }

    /// <summary>Stops drawing <paramref name="instance"/>.</summary>
    /// <returns>Whether it was drawn.</returns>
    public bool RemoveMesh(MeshInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!_content.Meshes.Remove(instance))
        {
            return false;
        }

        _instances.Free(instance.Slot, 1);
        instance.Shape?.Release();
        instance.Shape = null;
        instance.Slot = -1;
        instance.Written = default;
        return true;
    }

    /// <summary>
    /// Draws a visual-only layer of <paramref name="scatter"/>, such as grass, placed on the GPU Node by Node as
    /// <see cref="GpuScatterLayer.Place"/> gives them: the same cells and priorities as
    /// <see cref="SurfaceScatter.PlaceMirror"/>, thinned by distance as <see cref="RenderingSettings.Scatter"/> asks.
    /// </summary>
    /// <param name="scatter">The Scatter, from the Surface's radius and Detail Level.</param>
    /// <param name="layer">A layer of <paramref name="scatter"/> whose <see cref="ScatterLayer.Gpu"/> is set.</param>
    /// <param name="centre">The body's centre: chunk origins are offsets from it in its frame's axes.</param>
    /// <param name="variants">
    /// Per variant of the layer, its mesh, such as a grass Clump's: made with <see cref="VertexKind.Foliage"/> when its
    /// vertices carry Wind Words, as Clumps do, or they draw as colour. A loaded mesh must have arrived
    /// (<see cref="Mesh.IsResident"/>), so its instances never draw as the fallback.
    /// </param>
    /// <returns>The layer, to place Nodes on.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layer"/> is not one of the Scatter's GPU layers.</exception>
    /// <exception cref="ArgumentException">There is not one mesh per variant, or a mesh has not arrived.</exception>
    /// <exception cref="ObjectDisposedException">A mesh was disposed of.</exception>
    /// <example>
    /// <code>
    /// var grass = renderer.AddScatter(scatter, layer: 3, new UniversePosition(body, default), [clump]);
    /// scatter.Place(ground, chunk);   // the CPU layers: trees, bushes, rocks
    /// grass.Place(ground, chunk);     // grass around them, on the GPU
    /// </code>
    /// </example>
    public GpuScatterLayer AddScatter(SurfaceScatter scatter, int layer, UniversePosition centre, ReadOnlySpan<Mesh> variants)
    {
        ArgumentNullException.ThrowIfNull(scatter);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var layers = scatter.Recipe.Layers;
        if ((uint)layer >= (uint)layers.Length || !layers[layer].Gpu)
        {
            throw new ArgumentOutOfRangeException(nameof(layer), layer, "The layer must be one of the Scatter's GPU layers.");
        }

        if (variants.Length != layers[layer].Weights.Length)
        {
            throw new ArgumentException($"The layer has {layers[layer].Weights.Length} variants and {variants.Length} meshes were given.", nameof(variants));
        }

        foreach (var mesh in variants)
        {
            ArgumentNullException.ThrowIfNull(mesh, nameof(variants));
            mesh.ThrowIfDisposed();
            if (mesh.Row < 0)
            {
                throw new ArgumentException("A variant's mesh has not arrived: add the layer once it is resident.", nameof(variants));
            }
        }

        return new GpuScatterLayer(GetScatter(), scatter, layer, centre, variants.ToArray());
    }

    /// <summary>
    /// Grows grass blades on a body's Nodes from their Grass Fields: around every View's camera each Frame, denser near
    /// it, thinning with distance as <see cref="RenderingSettings.Scatter"/> sets, swayed by the <see cref="Wind"/>.
    /// </summary>
    /// <param name="centre">The body's centre: Node origins are offsets from it in its frame's axes.</param>
    /// <returns>The layer, to place Nodes' fields on.</returns>
    /// <exception cref="InvalidOperationException">No View was added yet.</exception>
    /// <example>
    /// <code>
    /// var grass = renderer.AddGrass(new UniversePosition(body, default));
    /// surfaceGrass.Build(ground, chunk, field);   // the Node's Grass Field, on a Generation thread
    /// grass.Place(ground, chunk, field);          // on the main thread
    /// </code>
    /// </example>
    public GrassLayer AddGrass(UniversePosition centre)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_views is null)
        {
            throw new InvalidOperationException("Add a View before grass: the blades grow in the Views pass.");
        }

        _content.Grass ??= new GrassDraw(
            Gpu, _grassShaders, _pipelineCache.Handle, Graph.Resources[SceneTarget.Index].Format, ViewPass.DepthFormat, _content, _views.CullSetLayout, _views.Materials);
        _content.Interaction ??= new InteractionField(Gpu, _interactionShader, _pipelineCache.Handle);
        return _content.Grass.AddLayer(centre);
    }

    /// <summary>Stops drawing a grass layer and frees its Nodes' fields.</summary>
    /// <returns>Whether the layer was drawing.</returns>
    public bool RemoveGrass(GrassLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (layer.Removed || _content.Grass is null)
        {
            return false;
        }

        _content.Grass.RemoveLayer(layer);
        return true;
    }

    /// <summary>
    /// Draws every CPU layer of <paramref name="scatter"/>, such as trees, bushes and rocks, Node by Node as
    /// <see cref="CpuScatterLayers.Place"/> gives them: one Instance Group per Node, culled and drawn like any other.
    /// Every variant starts empty, and <see cref="CpuScatterLayers.SetVariant"/> fills it once its mesh exists; meanwhile
    /// its instances draw a Stand-in of their species, or nothing.
    /// </summary>
    /// <param name="scatter">The Scatter, from the Surface's radius and Detail Level.</param>
    /// <param name="centre">The body's centre: chunk origins are offsets from it in its frame's axes.</param>
    /// <param name="variants">One per variant of every CPU layer, layer by layer in the Recipe's order: its species and
    /// vertex kind.</param>
    /// <returns>The layers, to place Nodes on and fill with meshes.</returns>
    /// <exception cref="ArgumentException">There is not one entry per variant, or a kind is not a mesh's.</exception>
    /// <example>
    /// <code>
    /// var forest = renderer.AddScatter(scatter, new UniversePosition(body, default), [new(0, VertexKind.Foliage), new(0, VertexKind.Foliage), new(1, VertexKind.Static)]);
    /// forest.SetVariant(0, oak);
    /// scatter.Place(ground, chunk);
    /// forest.Place(chunk);
    /// </code>
    /// </example>
    public CpuScatterLayers AddScatter(SurfaceScatter scatter, UniversePosition centre, ReadOnlySpan<ScatterVariant> variants)
    {
        ArgumentNullException.ThrowIfNull(scatter);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var layers = scatter.Recipe.Layers;
        var first = new int[scatter.CpuLayers];
        var total = 0;
        for (var layer = 0; layer < scatter.CpuLayers; layer++)
        {
            first[layer] = total;
            total += layers[layer].Weights.Length;
        }

        if (variants.Length != total)
        {
            throw new ArgumentException($"The CPU layers have {total} variants and {variants.Length} were given.", nameof(variants));
        }

        var slots = new Mesh[total];
        for (var v = 0; v < total; v++)
        {
            if (variants[v].Kind is not (VertexKind.Static or VertexKind.Foliage))
            {
                throw new ArgumentException($"Variant {v}'s vertices are Static or Foliage, not {variants[v].Kind}.", nameof(variants));
            }

            slots[v] = new Mesh(variants[v].Kind);
            _meshBuffer.Register(slots[v]);
            _content.Proxies.Add(slots[v]);
        }

        return new CpuScatterLayers(this, scatter, centre, slots, variants, first);
    }

    /// <summary>Stops drawing <paramref name="layers"/> on every Node and frees their instances.</summary>
    /// <returns>Whether they were drawn.</returns>
    public bool RemoveScatter(CpuScatterLayers layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        if (layers.Removed)
        {
            return false;
        }

        layers.Removed = true;
        layers.RemoveAll();
        foreach (var slot in layers.Slots)
        {
            _content.Proxies.Remove(slot);
            slot.ReleaseProxy(_meshBuffer);
        }

        return true;
    }

    /// <summary>
    /// Shades the ground beneath a body's forest from the sky: the crowns of its CPU Scatter's layers, placed Node by
    /// Node as <see cref="CanopyLayer.Place"/> gives them, dim the sky's light below their tops by their cover, within
    /// about 500 m of the first View's camera (docs/design/sky-ambient.md).
    /// </summary>
    /// <param name="centre">The body's centre: chunk origins are offsets from it in its frame's axes.</param>
    /// <param name="shapes">Per layer of the Scatter, in its order, its crown at scale 1; a zero radius for a layer with none.</param>
    /// <returns>The canopy, to place Nodes on.</returns>
    /// <exception cref="InvalidOperationException">The renderer draws a canopy already: remove it first.</exception>
    /// <example>
    /// <code>
    /// var canopy = renderer.AddCanopy(new UniversePosition(body, default), [new CanopyShape(3.5f, 18), default, default]);
    /// scatter.Place(ground, chunk);
    /// canopy.Place(chunk);
    /// </code>
    /// </example>
    public CanopyLayer AddCanopy(UniversePosition centre, ReadOnlySpan<CanopyShape> shapes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureAmbientParts();
        var canopy = _content.Canopy!;
        if (canopy.Layer is not null)
        {
            throw new InvalidOperationException("The renderer draws one canopy at a time: remove the one it draws first.");
        }

        var layer = new CanopyLayer(canopy, centre, shapes.ToArray());
        canopy.Layer = layer;
        return layer;
    }

    /// <summary>Stops shading the ground beneath <paramref name="layer"/>'s crowns.</summary>
    /// <returns>Whether it was drawn.</returns>
    public bool RemoveCanopy(CanopyLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (layer.Removed || _content.Canopy?.Layer != layer)
        {
            return false;
        }

        layer.Removed = true;
        _content.Canopy.RemoveAll();
        _content.Canopy.Layer = null;
        return true;
    }

    // What the receivers' set names whether or not their owners draw: the sky radiance image, the canopy map and the
    // Ground Cover map.
    private void EnsureAmbientParts()
    {
        _content.SkyRadiance ??= new SkyRadiance(Gpu);
        _content.Canopy ??= new Canopy(Gpu, _canopyShader, _pipelineCache.Handle);
        _content.GroundCover ??= new GroundCover(Gpu, _groundCoverShader, _pipelineCache.Handle);
    }

    /// <summary>Stops drawing <paramref name="layer"/> on every Node and frees its instances.</summary>
    /// <returns>Whether it was drawn.</returns>
    public bool RemoveScatter(GpuScatterLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (layer.Removed)
        {
            return false;
        }

        layer.Removed = true;
        layer.RemoveAll();
        return true;
    }

    // Adds an Instance Group: records with positions from origin, in its frame's axes, each naming its mesh by row. The
    // records reach the GPU over the next Frames, and Views draw the group once all have, fading it in when fades is set.
    internal InstanceGroup AddInstances(UniversePosition origin, ReadOnlySpan<InstanceRecord> records, bool fades = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (records.IsEmpty)
        {
            throw new ArgumentException("An Instance Group needs at least one instance.", nameof(records));
        }

        var rows = _groupRows;
        rows.Clear();
        var foliage = 0;
        foreach (var record in records)
        {
            foliage += record.IsFoliage ? 1 : 0;
            // A negative scale would give a negative bounding radius, and the cull would drop instances inside the frustum.
            if (!(record.Scale > 0) || !float.IsFinite(record.Scale))
            {
                throw new ArgumentOutOfRangeException(nameof(records), record.Scale, "An instance's scale must be positive and finite.");
            }

            var row = record.MeshRow;
            if (row >= _meshBuffer.Rows.Count || _meshBuffer.Rows[row] is null)
            {
                throw new ArgumentOutOfRangeException(nameof(records), row, "An instance names a mesh row that holds no mesh.");
            }

            rows[row] = rows.GetValueOrDefault(row) + 1;
        }

        var group = _content.RentGroup();
        group.Reset(origin, _instances.Allocate(records.Length), records.Length, foliage, scatter: false, fades);
        foreach (var (row, count) in rows)
        {
            group.AddRow(row, count);
        }

        group.Bound(records);
        _instances.Write(group, records);
        _content.Groups.Add(group);
        return group;
    }

    // Stops drawing group; its run of the pool is free once the Frames that may cull it finished, and the group object
    // is reused by a later AddInstances.
    internal bool RemoveInstances(InstanceGroup group)
    {
        if (!_content.Groups.Remove(group))
        {
            return false;
        }

        group.Removed = true;
        _content.Departed(group);
        _instances.Cancel(group);
        _instances.Free(group.Start, group.Count);
        _content.ReturnGroup(group);
        return true;
    }

    private MeshInstance Add(MeshInstance instance)
    {
        instance.Slot = _instances.Allocate(1);
        _content.Meshes.Add(instance);
        return instance;
    }

    /// <summary>Waits for the GPU, stores the pipeline cache, then closes the graph's targets, the swapchain, the device and the window.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Gpu.WaitIdle();
        (Bodies as IDisposable)?.Dispose();
        _content.Terrain?.StopSteps();
        _pipelineCache.Save();
        _screenshots.Dispose();
        _output.Dispose();
        _ui?.Dispose();
        _views?.Dispose();
        _atmosphere?.Dispose();
        _exposure?.Dispose();
        _bloom?.Dispose();
        _glare?.Dispose();
        _effects?.Dispose();
        _mist?.Dispose();
        _localExposure?.Dispose();
        _taa?.Dispose();
        _plugins.Current?.Dispose();
        _inputs?.Dispose();
        _noise?.Dispose();
        foreach (var terrain in _content.Terrains)
        {
            Dispose(terrain);
        }

        _content.Terrain?.Dispose();
        _content.Scatter?.Dispose();
        _content.Grass?.Dispose();
        _content.GustMaps?.Dispose();
        _content.Interaction?.Dispose();
        _content.Canopy?.Dispose();
        _content.GroundCover?.Dispose();
        _content.SkyRadiance?.Dispose();
        Streaming.Dispose();
        _ring.Dispose();
        foreach (var mesh in _meshes)
        {
            mesh.Dispose();
        }

        _instances.Dispose();
        _materials.Dispose();
        _meshBuffer.Dispose();

        _targets.Dispose();
        Timings.Dispose();
        _pipelineCache.Dispose();
        MainSwapchain.Dispose();
        Gpu.Dispose();
        MainWindow.Dispose();
    }

    private static void Dispose(TerrainInstance terrain)
    {
        terrain.Streamer.Dispose();
        terrain.Pool.Dispose();
        terrain.Light?.Tiles.Dispose();
        terrain.Light?.Pool.Dispose();
    }

    // Records and presents one Frame through the plan.
    [HotPath]
    internal void RenderFrame(long number)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // First, as it adds and takes away what the rest prepares.
        Bodies?.Advance(_content.Time);
        if (Graph.Version != _plan.Version)
        {
            // Before acquiring: a graph that fails to compile must not leave an acquired image behind.
            Compile();
        }

        // The exposure adapted so far pre-exposes this Frame, whose histogram records it.
        if (_exposurePass is not null)
        {
            _content.Exposure = new Exposure(_exposure!.Ev100);
            _exposure.FrameEv100 = _exposure.Ev100;
            _exposure.OpenLight = _content.Views.Count > 0 ? _content.Atmosphere : null;
            _exposure.HasLocalLights = _viewsPass is not null && _views!.HasLocalLight;
            _exposure.HoldColorStops = _postEffects.HoldColorStops;
        }

        // The Render Scale's size of the targets before TAA, this Frame.
        var output = OutputExtent;
        var render = RenderSizeOf(output);

        // Also before acquiring: a View that cannot draw throws here, not with the frame slot's fence reset. The
        // Atmosphere first, since it lights the Views' meshes.
        if (_atmospherePass is not null)
        {
            _content.Clouds = _settings.Value.Clouds;
            _atmosphere!.Prepare();
        }

        if (_viewsPass is not null)
        {
            _content.ScatterQuality = _settings.Value.Scatter;
            if (_content.Grass is { } grass)
            {
                grass.Enabled = _settings.Value.Grass;
                grass.Distances = BladeDistances.Of(_settings.Value.Scatter);
                grass.Cards = CardDistances.Of(_settings.Value.Scatter);
            }

            _content.DetailBias = Math.Clamp(_settings.Value.DetailBias, -2, 3);
            _content.DetailScale = MathF.Pow(2, -_content.DetailBias);
            _content.FarSwitchScale = MathF.Pow(2, Math.Clamp(_settings.Value.FarDetailBias, 0, 3));
            _content.PlainImpostors = _settings.Value.PlainImpostors;
            _content.HexTiling = _settings.Value.HexTiling;
            _content.FineLight = _settings.Value.FineLight;
            _content.ParallaxSteps = Math.Clamp(_settings.Value.ParallaxSteps, 0, 32);
            _content.TerrainStep = _settings.Value.TerrainGrid == TerrainGrid.Half ? 2 : 1;
            _content.OrbitReach = Math.Clamp(_settings.Value.OrbitReach, 1, 16);
            _content.Shadows = _settings.Value.Shadows;
            _content.LocalShadows = _settings.Value.LocalShadows;
            _content.HoldColorStart = CaelithasEngine.Rendering.Output.OutputColor.MiddleGrey * MathF.Pow(2, _postEffects.HoldColorStops);
            _content.TemporalAa = _taaPass is not null;
            _content.Msaa = _content.TemporalAa ? Msaa.Off : _settings.Value.Msaa;
            _content.JitterPhases = TemporalAa.PhasesAt(render, output);
            // The upscaler's extra bias while one upscales: a View TAA resolves beside a plug-in takes the plug-in's too.
            _content.GradientScale = TemporalAa.GradientScale(render, output, _taaPass is not null ? _upscaling!.Upscaler.MipBiasOffset : 0f);
            _content.Occlusion = _settings.Value.AmbientOcclusion;
            _content.ContactShadows = _settings.Value.ContactShadows;
            _content.ClearWater = _settings.Value.ClearWater;
            if (_content.ClearWater != ClearWater.Off)
            {
                _views!.ClearWaterShaders = NeedClearWater();
            }

            _content.ClearColor = SceneClear;
            _views!.Prepare(render);
        }

        // Taken, or no View was there to take them: none presses in a later Frame.
        _content.Contacts.Clear();

        var post = _postEffects;
        var settings = _settings.Value;
        if (_glarePass is not null)
        {
            _glare!.Strength = settings.SunGlare ? post.GlareStrength : 0f;
            _glare.Prepare(_atmosphere!, render, output);
        }

        if (_mistPass is not null)
        {
            _mist!.Prepare();
        }

        if (_effectsPass is not null)
        {
            (_effects!.Quality, _effects.MistPass) = (settings.Effects, _mistPass is null ? null : _mist);
            _effectWorld!.Advance(_views!.WindClock);
        }

        // A cost, so on the real clock: the game's clock may step a fixed step a Frame while recording.
        var waitStart = TimeProvider.System.GetTimestamp();
        var begun = MainSwapchain.TryBeginFrame(out var frame);
        FrameWait = TimeProvider.System.GetElapsedTime(waitStart);
        if (!begun)
        {
            return;
        }

        // A plug-in upscales alone until a View needs TAA's resolve beside it, which binds it then.
        var unbound = _taaPass is not null && !_upscaling!.FallbackBound && Upscaling.NeedsFallback(ViewAreas());
        var outputExtent = OutputSize != default ? OutputSize : frame.Extent;
        if (unbound || _preparedVersion != _plan.Version || _preparedGeneration != MainSwapchain.Generation || _preparedOutput != outputExtent
            || _preparedRenderSize != RenderSizeOf(outputExtent))
        {
            Prepare(frame);
        }

        _screenshots.Collect(frame.Slot);
        _content.Grass?.Collect(frame.Slot);
        if (_exposurePass is not null)
        {
            _exposure!.Collect(frame.Slot);
        }

        _screenshots.Format = frame.Format;

        _images.Bind(_swapchainImage, frame.Image, frame.View, frame.Extent);
        // Uploads first: the transfers' acquire barriers go ahead of every pass that may read what they wrote.
        const string Uploads = "uploads";
        _frameStep.Detail(Uploads);
        Gpu.Marks?.Begin(GpuMarkQueue.Frame, frame.Slot, number);
        Gpu.Marks?.Enter(GpuMarkQueue.Frame, frame.Commands, frame.Slot, Uploads);
        _ring.BeginFrame(frame.Slot, frame.Commands, number);
        Streaming.Update();
        _content.Grass?.Upload(_ring);
        var uploaded = _ring.EndFrame();

        // Then the meshes and instance records that changed, which the cull and the draws read.
        _meshBuffer.Record(frame.Commands);
        _instances.Record(frame.Commands, frame.Slot);
        _materials.Record(frame.Commands, frame.Slot);
        Gpu.Marks?.Leave(GpuMarkQueue.Frame, frame.Commands, frame.Slot);
        Timings.BeginFrame(frame.Commands, frame.Slot);
        _output.Settings = Output;
        var bloomStrength = settings.Bloom && _bloomPass is not null ? post.BloomStrength : 0f;
        if (_bloom is not null)
        {
            (_bloom.Strength, _bloom.Threshold, _bloom.Knee) = (bloomStrength, post.BloomThreshold, post.BloomKnee);
        }

        if (_upscaling is not null)
        {
            _upscaling.PreExposure = (float)_content.Exposure.Scale;
            _upscaling.ClearColor = SceneClear;
            _upscaling.Sharpness = settings.Sharpness;
        }

        _output.Post = new PostFrame(
            (float)_content.Exposure.Scale,
            settings.NightVision ? post.NightVision : 0f,
            _viewsPass is null ? 0f : (float)_views!.LightVeil,
            post.WarmLightAtNight,
            _viewsPass is not null && _views!.HasLocalLight ? _content.HoldColorStart : 0f,
            bloomStrength,
            post.BloomThreshold > 0f,
            post.BloomTint,
            _bloom?.Levels ?? 0,
            post.LocalExposureHighlights,
            post.LocalExposureShadows,
            post.LocalExposureDetail);
        _output.Pattern = CalibrationPattern;
        CalibrationPattern = null;
        var recorder = new VulkanRecorder(Gpu.Device, MainSwapchain.NextPart(frame.Slot), _images, Timings, frame.Slot, _frameStep, Gpu.Marks, MainSwapchain);
        _plan.Execute(ref recorder);
        var presentStart = TimeProvider.System.GetTimestamp();
        MainSwapchain.EndFrame(frame, _ring.Timeline, uploaded, number);
        FrameWait += TimeProvider.System.GetElapsedTime(presentStart);
        if (FramesPresented++ == 0)
        {
            FirstPresentTime = TimeProvider.System.GetElapsedTime(_started);
            LogFirstPresent(_logger, FirstPresentTime.TotalMilliseconds);
        }
    }

    // The Scene passes in their order: the Atmosphere's tables, the cull, the Views, then the sky over them. The Atmosphere's
    // passes run only while there is an Atmosphere and a View; re-adding keeps that order whichever came first.
    // Adds or removes the Scene passes only when the set changes: a rebuild compiles the graph, idles the GPU and resets the
    // timings, which a splitscreen player joining or leaving must not cost.
    private void UpdateScenePasses()
    {
        var wantsViews = _content.Views.Count > 0;
        var wantsSky = wantsViews && _content.Atmospheres.Count > 0;
        var wantsMist = wantsSky ? _settings.Value.Mist : MistQuality.Off;
        var wantsPosing = wantsViews && _content.HasBones;
        if ((_viewsPass is not null) == wantsViews && (_posingPass is not null) == wantsPosing && (_skyPass is not null) == wantsSky && _mistQuality == wantsMist)
        {
            if (wantsViews && _effectWorld is not null && _effectsPass is null)
            {
                // The first Effect: its pass comes after all there are.
                AddEffects();
            }

            return;
        }

        foreach (var pass in (ReadOnlySpan<GraphPass?>)[_atmospherePass, _cloudsPass, _groundCoverPass, _interactionPass, _posingPass, _cullPass, _shadowsPass, _viewsPass, _skyPass, _skyObjectsPass, _mistLightPass, _mistPass, _effectsPass, _glarePass, _bloomPass])
        {
            if (pass is not null)
            {
                Graph.Remove(pass);
            }
        }

        _atmospherePass = _cloudsPass = _groundCoverPass = _interactionPass = _posingPass = _cullPass = _shadowsPass = _viewsPass = _skyPass = _skyObjectsPass = _mistLightPass = _mistPass = _effectsPass = _glarePass = _bloomPass = null;
        _mistQuality = MistQuality.Off;
        if (wantsMist == MistQuality.Off && _mist is not null)
        {
            // Off holds nothing: its images and pipelines go, and with them the targets it was bound to.
            Gpu.WaitIdle();
            _mist.Dispose();
            _mist = null;
        }

        _content.Atmosphere = null;
        _atmosphere?.Unbind();
        if (_content.Views.Count == 0)
        {
            UpdatePostPasses();
            return;
        }

        var sky = _content.Atmospheres.Count > 0 ? _atmosphere : null;
        if (sky is not null)
        {
            _atmospherePass = Graph.AddPass("atmosphere", RenderPhase.Scene, AtmospherePass.RecordTables, sky)
                .Use(sky.SkyView, ResourceAccess.StorageWrite)
                .Use(sky.Aerial, ResourceAccess.StorageWrite);

            // The clouds' images live outside the graph (AtmospherePass.Clouds.cs): their pass carries its own barriers.
            _cloudsPass = Graph.AddPass("clouds", RenderPhase.Scene, AtmospherePass.RecordClouds, sky).KeepAlive();
        }

        // The Ground Cover map's images live outside the graph and carry their own barriers, as the cull's buffers do.
        _groundCoverPass = Graph.AddPass("ground cover", RenderPhase.Scene, ViewPass.RecordGroundCover, _views).KeepAlive();

        // The grass's Interaction Field, whose buffers carry their own barriers too.
        _interactionPass = Graph.AddPass("grass interaction", RenderPhase.Scene, ViewPass.RecordInteraction, _views).KeepAlive();

        // The meshes that bend, once there is one: into the mesh buffer, with barriers of its own, before anything draws them.
        if (wantsPosing)
        {
            _views!.AddPosing(_posingShader);
            _posingPass = Graph.AddPass("posing", RenderPhase.Scene, ViewPass.RecordPosing, _views).KeepAlive();
        }

        // The cull tracks no image: its buffers carry their own barriers.
        _cullPass = Graph.AddPass("cull", RenderPhase.Scene, ViewPass.RecordCull, _views).KeepAlive();

        // Nor do the sun's shadow maps, which the Views pass samples: the shadows pass makes them readable itself.
        _shadowsPass = Graph.AddPass("shadows", RenderPhase.Scene, ViewPass.RecordShadows, _views).KeepAlive();
        _viewsPass = Graph.AddPass("views", RenderPhase.Scene, ViewPass.Record, _views)
            .Use(SceneTarget, ResourceAccess.ColorBlend)
            .Use(DepthTarget, ResourceAccess.DepthWrite)
            .Use(GBuffer.Normals, ResourceAccess.ColorWrite)
            .Use(GBuffer.Materials, ResourceAccess.ColorWrite)
            .Use(GBuffer.Motion, ResourceAccess.ColorWrite);
        if (sky is not null)
        {
            _skyPass = Graph.AddPass("sky", RenderPhase.Scene, AtmospherePass.RecordComposite, sky)
                .Use(SceneTarget, ResourceAccess.ColorBlend)
                .Use(DepthTarget, ResourceAccess.Sampled)
                .Use(sky.SkyView, ResourceAccess.Sampled)
                .Use(sky.Aerial, ResourceAccess.Sampled);
            _skyObjectsPass = Graph.AddPass("sky objects", RenderPhase.Scene, AtmospherePass.RecordSkyObjects, sky)
                .Use(SceneTarget, ResourceAccess.ColorBlend)
                .Use(DepthTarget, ResourceAccess.Sampled)
                .Use(sky.SkyView, ResourceAccess.Sampled);
            _content.Atmosphere = sky;
            _mistQuality = wantsMist;
            if (_mistQuality != MistQuality.Off)
            {
                AddMist();
            }

            _glare ??= new GlarePass(Gpu, _glareShader, _pipelineCache.Handle, Graph.Resources[PostTarget.Index].Format, PostTarget, DepthTarget, _content);
            _glarePass = Graph.AddPass("glare", PostPhases.Glare, GlarePass.Record, _glare)
                .Use(DepthTarget, ResourceAccess.Sampled)
                .Use(PostTarget, ResourceAccess.ColorBlend);
        }

        if (_effectWorld is not null)
        {
            AddEffects();
        }

        _bloom ??= new BloomPass(Gpu, _bloomShader, _pipelineCache.Handle, PostTarget, BloomTarget);
        _bloomPass = Graph.AddPass("bloom", PostPhases.Bloom, BloomPass.Record, _bloom)
            .Use(PostTarget, ResourceAccess.Sampled)
            .Use(BloomTarget, ResourceAccess.StorageWrite);
        UpdatePostPasses();
    }

    // The mist's two passes, after the sky and its objects, which it veils; which is made at its first use. Another
    // quality makes it anew.
    private void AddMist()
    {
        var grid = new int3(160, 90, _mistQuality == MistQuality.High ? 128 : 64);
        if (_mist is null || _mist.Grid != grid)
        {
            Gpu.WaitIdle();
            _mist?.Dispose();
            _mist = new MistPass(Gpu, _mistShader, _pipelineCache.Handle, Graph.Resources[SceneTarget.Index].Format, _content, _views!, SceneTarget, DepthTarget, grid);
        }

        _mistLightPass = Graph.AddPass("mist light", RenderPhase.Scene, MistPass.RecordLight, _mist).KeepAlive();
        _mistPass = Graph.AddPass("mist", RenderPhase.Scene, MistPass.RecordOver, _mist)
            .Use(SceneTarget, ResourceAccess.ColorBlend)
            .Use(DepthTarget, ResourceAccess.Sampled);
    }

    // The Effects' pass, the last of the Scene's: after the mist, which they are in, and before TAA.
    private void AddEffects()
    {
        _effects ??= new EffectsPass(
            Gpu, _effectsShader, _pipelineCache.Handle, Graph.Resources[SceneTarget.Index].Format, _effectWorld!, _content, _views!, SceneTarget, DepthTarget, FleetingMask);
        _effectsPass = Graph.AddPass("effects", RenderPhase.Scene, EffectsPass.Record, _effects)
            .Use(SceneTarget, ResourceAccess.ColorBlend)
            .Use(FleetingMask.Target, ResourceAccess.ColorWrite)
            .Use(DepthTarget, ResourceAccess.Sampled);
    }

    // Adds TAA's passes while there is a View and the settings ask for it, and the local exposure pass while there is a
    // View and the Post Effects and settings ask for it, or removes them.
    private void UpdatePostPasses()
    {
        UpdateTemporalAa();
        var wants = _viewsPass is not null && _postEffects.HasLocalExposure && _settings.Value.LocalExposure;
        if (wants == (_localExposurePass is not null))
        {
            return;
        }

        if (!wants)
        {
            Graph.Remove(_localExposurePass!);
            _localExposurePass = null;
            return;
        }

        _localExposure ??= new LocalExposurePass(Gpu, _localExposureShader, _pipelineCache.Handle, PostTarget, GridAtlas);
        _localExposurePass = Graph.AddPass("local exposure", PostPhases.LocalExposure, LocalExposurePass.Record, _localExposure)
            .Use(PostTarget, ResourceAccess.Sampled)
            .Use(GridAtlas, ResourceAccess.StorageWrite);
    }

    // Between the Scene passes and the post passes (docs/design/render-scale.md): the upscaler's resolve of the Scene
    // Target into the Post Target and TAA's sharpening, while there is a View and the settings ask for TAA, with the
    // upscaler inputs pass first while a plug-in upscales; otherwise a copy of one into the other, which then have one
    // size. A change of upscaler idles the GPU once.
    private void UpdateTemporalAa()
    {
        var wants = _viewsPass is not null && _settings.Value.TemporalAa;
        if (!wants)
        {
            if (_taaPass is not null)
            {
                RemoveTemporalAaPasses();
                Gpu.WaitIdle();
                _upscaling!.Release();
            }

            _sceneCopyPass ??= Graph.AddPass("scene copy", PostPhases.TemporalAa, CopyScene, this)
                .Use(SceneTarget, ResourceAccess.TransferSource)
                .Use(PostTarget, ResourceAccess.TransferDestination);
            return;
        }

        if (_sceneCopyPass is not null)
        {
            Graph.Remove(_sceneCopyPass);
            _sceneCopyPass = null;
        }

        _taa ??= new TemporalAa(Gpu, _taaShader, _taaHalfShader, _sharpenShader, _taaFleetingShader, _taaFleetingHalfShader, _pipelineCache.Handle, _views!, SceneTarget, PostTarget, DepthTarget, GBuffer, FleetingMask);
        _upscaling ??= new Upscaling(_views!, UpscalerTargets, _content.Time, _taa);
        var upscaler = ChosenUpscaler();
        var plugin = upscaler != _taa;
        if (_taaPass is not null && _upscaling.Upscaler == upscaler && plugin == (_inputsPass is not null))
        {
            return;
        }

        if (_taaPass is not null)
        {
            RemoveTemporalAaPasses();
        }

        if (_upscaling.Upscaler != upscaler)
        {
            Gpu.WaitIdle();
            _upscaling.Swap(upscaler);
        }

        if (plugin)
        {
            _inputsPass = Graph.AddPass("upscaler inputs", PostPhases.UpscalerInputs, UpscalerInputs.Record, GetUpscalerInputs())
                .Use(DepthTarget, ResourceAccess.Sampled)
                .Use(GBuffer.Materials, ResourceAccess.Sampled)
                .Use(GBuffer.Motion, ResourceAccess.StorageWrite)
                .Use(ReactiveTarget, ResourceAccess.StorageWrite)
                .UseIfWritten(FleetingMask.Target, ResourceAccess.Sampled);
        }

        _postClearPass = Graph.AddPass("post clear", PostPhases.TemporalAaClear, Upscaling.RecordClear, _upscaling)
            .Use(PostTarget, ResourceAccess.TransferDestination);
        _taaPass = Graph.AddPass("taa", PostPhases.TemporalAa, Upscaling.Record, _upscaling)
            .Use(SceneTarget, ResourceAccess.Sampled)
            .Use(DepthTarget, ResourceAccess.Sampled)
            .Use(GBuffer.Motion, ResourceAccess.Sampled)
            .Use(GBuffer.Materials, ResourceAccess.Sampled)
            .Use(PostTarget, ResourceAccess.StorageWrite)
            .UseIfWritten(FleetingMask.Target, ResourceAccess.Sampled);
        if (plugin)
        {
            _taaPass.Use(ReactiveTarget, ResourceAccess.Sampled);
        }

        _sharpenPass = Graph.AddPass("taa sharpen", PostPhases.TemporalAaSharpen, TemporalAa.RecordSharpen, _taa)
            .Use(PostTarget, ResourceAccess.StorageWrite);
    }

    private void RemoveTemporalAaPasses()
    {
        if (_inputsPass is not null)
        {
            Graph.Remove(_inputsPass);
        }

        Graph.Remove(_postClearPass!);
        Graph.Remove(_taaPass!);
        Graph.Remove(_sharpenPass!);
        _inputsPass = _postClearPass = _taaPass = _sharpenPass = null;
    }

    // The upscaler RenderingSettings.Upscaler names: TAA's own resolve for none, or the plug-in added under that name.
    // A plug-in it replaces is disposed once the GPU is done with it.
    private IUpscaler ChosenUpscaler()
    {
        var chosen = _plugins.Choose(_settings.Value.Upscaler ?? "", () => Gpu.UpscalerDevice, out var replaced);
        if (replaced is not null)
        {
            Gpu.WaitIdle();
            if (_upscaling!.Upscaler == replaced)
            {
                _upscaling.Swap(_taa!);
            }

            replaced.Dispose();
        }

        return chosen ?? _taa!;
    }

    // The size the Scene Target and the targets before TAA have for an output of the given size: the Render Scale's
    // share while TAA resolves, the output's otherwise.
    private int2 RenderSizeOf(int2 output) => _taaPass is not null ? TemporalAa.RenderSizeOf(output, _settings.Value.RenderScale) : output;

    // The "scene copy" pass in TAA's place: the Scene Target into the Post Target, of one size.
    private static void CopyScene(in PassContext pass)
    {
        var renderer = (Renderer)pass.State!;
        var size = pass.Images.Size(renderer.PostTarget);
        var layers = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = 1 };
        var region = new VkImageCopy { SrcSubresource = layers, DstSubresource = layers, Extent = new VkExtent3D(size.X, size.Y, 1) };
        pass.Device!.PInvoke.vkCmdCopyImage.Invoke(
            pass.Commands, pass.Images.Image(renderer.SceneTarget), VkImageLayout.TransferSrcOptimal, pass.Images.Image(renderer.PostTarget), VkImageLayout.TransferDstOptimal, 1, &region);
    }

    // Adds the screenshot pass once, if the swapchain can be copied from. Scripted Runs call it at Build, so the plan and
    // the timings don't change in the middle of the run.
    internal bool EnableScreenshots()
    {
        // The output target always can; the swapchain only when its surface allows it.
        if (OutputSize == default && !MainSwapchain.CanCopyFrom)
        {
            return false;
        }

        _screenshotPass ??= Graph.AddPass("screenshot", RenderPhase.Capture, ScreenshotReadback.Record, _screenshots)
            .Use(OutputImage, ResourceAccess.TransferSource)
            .KeepAlive();
        return true;
    }

    private static void ClearScene(in PassContext pass)
    {
        var renderer = (Renderer)pass.State!;
        ref var table = ref pass.Device!.PInvoke;
        var size = pass.Images.Size(renderer.SceneTarget);
        var attachment = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(renderer.SceneTarget),
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var color = renderer.SceneClear;
        attachment.ClearValue.Color.Float32[0] = color.X;
        attachment.ClearValue.Color.Float32[1] = color.Y;
        attachment.ClearValue.Color.Float32[2] = color.Z;
        attachment.ClearValue.Color.Float32[3] = color.W;
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(size.X, size.Y) },
            LayerCount = 1,
            ColorAttachmentCount = 1,
            ColorAttachments = &attachment,
        };
        table.vkCmdBeginRendering.Invoke(pass.Commands, &rendering);
        table.vkCmdEndRendering.Invoke(pass.Commands);
    }

    // The noise parity probe at start-up, before any Frame: one submit of 64 points, waited for at most
    // NoiseProbeTimeout, or NoiseProbeCpuTimeout on a CPU device. A probe that cannot run or finish grades the device
    // Failed and never fails the start.
    private NoiseProbeReport ProbeNoise(ShaderCompiler compiler)
    {
        try
        {
            _noise = new GpuNoiseProbe(Gpu, compiler, _pipelineCache.Handle, Timings);
            if (CarefulSubmits)
            {
                Gpu.Announce("the noise probe", 0);
            }

            var report = _noise.Probe(NoiseProbe.StartupPoints, Gpu.Info.Kind == DeviceKind.Cpu ? NoiseProbeCpuTimeout : NoiseProbeTimeout);
            LogNoiseParity(_logger, Gpu.Info.Name, _noise.Floats, report);
            return report;
        }
#pragma warning disable CA1031 // The probe grades the device; whatever stops it, the grade is Failed, never a failed start.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            var report = new NoiseProbeReport(NoiseParity.Failed, 0, [], exception.Message);
            LogNoiseParity(_logger, Gpu.Info.Name, _noise?.Floats ?? ShaderFloats.Precise, report);
            return report;
        }
    }

    private static GpuTimings CreateTimings(GpuDevice gpu)
    {
        var count = gpu.Physical.GetQueueFamilyProperties_Count();
        Span<VkQueueFamilyProperties> families = stackalloc VkQueueFamilyProperties[count];
        families.Clear();
        gpu.Physical.GetQueueFamilyProperties_Write(families);
        return new GpuTimings(gpu, families[gpu.QueueFamily].TimestampValidBits, gpu.Physical.GetProperties().Limits.TimestampPeriod, DeviceQuery.Driver(gpu.Physical));
    }

    // A new plan: the GPU goes idle so no Frame in flight still uses the old one's targets or timestamps.
    private void Compile()
    {
        var plan = Graph.Compile();
        Gpu.WaitIdle();
        _plan = plan;
        Timings.Use(plan);
        LogPlan(_logger, plan.Passes.Length, plan.Culled.Length, plan.Barriers.Length, plan);
    }

    // Binds targets at the swapchain's size and picks the final pass's pipeline for its format. Rare: the GPU goes idle.
    private void Prepare(in SwapchainFrame frame)
    {
        Gpu.WaitIdle();

        // The output target, under an output size, takes the swapchain's format: an HDR toggle changes images, not the plan.
        var output = OutputSize != default ? OutputSize : frame.Extent;
        _preparedOutput = output;
        _preparedRenderSize = RenderSizeOf(output);
        _targets.Resolve(_plan, output, _images, _preparedRenderSize, frame.Format.Format);
        var (hasUi, hasBloom, hasGrid, hasFleeting) = (false, false, false, false);
        foreach (var planned in _plan.Passes)
        {
            foreach (var use in planned.Uses)
            {
                hasFleeting |= use.Resource == FleetingMask.Target;
            }

            if (planned.Pass == _outputPass)
            {
                foreach (var use in planned.Uses)
                {
                    hasUi |= use.Resource == UiTarget;
                    hasBloom |= use.Resource == BloomTarget;
                    hasGrid |= use.Resource == GridAtlas;
                }
            }
        }

        _output.Prepare(_images, frame.Format.Format, hasUi, hasBloom, hasGrid);
        if (_bloomPass is not null)
        {
            _bloom!.Bind(_images);
        }

        if (_glarePass is not null)
        {
            _glare!.Bind(_images);
        }

        if (_mistPass is not null)
        {
            _mist!.Bind(_images);
        }

        if (_effectsPass is not null)
        {
            _effects!.Bind();
        }

        if (_localExposurePass is not null)
        {
            _localExposure!.Bind(_images);
        }

        if (_taaPass is not null)
        {
            BindUpscaler(hasFleeting);
        }

        if (_atmospherePass is not null)
        {
            _atmosphere!.Bind(_images);
        }

        if (_exposurePass is not null)
        {
            _exposure!.Bind(_images, _viewsPass is not null);
        }

        if (_viewsPass is not null)
        {
            _views!.Bind(_images);
        }

        _preparedVersion = _plan.Version;
        _preparedGeneration = MainSwapchain.Generation;
    }

    // Binds the upscaler in use, and TAA's resolve where it is the fallback. A plug-in that cannot bind here is taken
    // out: TAA's resolve upscales this Frame, and the next plan drops the upscaler inputs pass.
    private void BindUpscaler(bool hasFleeting)
    {
        _taa!.HasMaskImage = hasFleeting;
        if (_inputsPass is not null)
        {
            _inputs!.Mask = hasFleeting ? FleetingMask : null;
            _inputs.Bind(_images);
        }

        try
        {
            _upscaling!.Bind(_images, Upscaling.NeedsFallback(ViewAreas()));
        }
        catch (InvalidOperationException e) when (_upscaling!.Upscaler != _taa)
        {
            _plugins.TakeOut(_plugins.CurrentName, e.Message);
            _upscaling.Swap(_taa!);
            UpdateTemporalAa();
        }
    }

    // The Views' areas this Frame, in a buffer reused across Frames.
    private ReadOnlySpan<ViewArea> ViewAreas()
    {
        if (_areas.Length < _viewList.Count)
        {
            Array.Resize(ref _areas, Math.Max(_viewList.Count, 4));
        }

        for (var v = 0; v < _viewList.Count; v++)
        {
            _areas[v] = _viewList[v].Area;
        }

        return _areas.AsSpan(0, _viewList.Count);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Noise parity on {Device} ({Floats}): {Report}")]
    private static partial void LogNoiseParity(ILogger logger, string device, ShaderFloats floats, NoiseProbeReport report);

    [LoggerMessage(Level = LogLevel.Information, Message = "The first mesh with bones came while Views were drawn, and making its pass idled the GPU. RenderingOptions.PosedMeshes makes it with the first View")]
    private static partial void LogLatePosing(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "First present {Milliseconds:F0} ms after rendering started")]
    private static partial void LogFirstPresent(ILogger logger, double milliseconds);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Render plan: {Passes} passes, {Culled} culled, {Barriers} barriers\n{Plan}")]
    private static partial void LogPlan(ILogger logger, int passes, int culled, int barriers, RenderPlan plan);
}
