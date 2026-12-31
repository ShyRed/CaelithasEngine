using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Clouds;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Timings;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Atmospheres;

// The "clouds" pass (engine/shaders/clouds.slang, after "atmosphere", whose sky light it reads), docs/design/clouds-and-weather-look.md
// and docs/research/nature-cumulus.md: per View whose Atmosphere names a CloudRecipe, the low layer is traced into a
// buffer a third of the Scene Target's width and height, one pixel of each 4 x 4 block a Frame in Bayer order, and
// the rest reprojected from the last Frame's buffer: the clouds' own history, never TAA's. "sky" composites it behind
// the surfaces and over far ones, and "sky objects" and the glare dim by it.
// - The noise volumes (clouds-noise.slang) are Visual Output from the GPU noise, baked when the Seed of the first View
//   that draws clouds changes; CloudsLookRevision counts their look.
// - The images live outside the graph, in GENERAL, as TAA's history: two buffers ping-ponged by Frame, a trace image
//   and the volumes. Each View has its own tile of the buffers, down the images, so an inset never shares pixels or
//   history with the View under it. Bind sizes them to the Scene Target with the GPU idle. Each Frame's first barrier
//   orders the last Frame's composite reads before this Frame's writes; its last makes the buffer readable by the
//   composite, the sky objects and the glare.
// - A View's history restarts on its first Frame, a missed Frame, a cut (its camera in another Reference Frame or
//   moved over JumpMetres), a change of its area, the buffer's size, its body, the body's description or clouds, or
//   when clouds turn on; that Frame traces every pixel.
// - The noise is anchored per body at a point of its first View's camera frame with a tangent basis fixed there, moved
//   into another camera's frame once when needed, so the clouds stay put as cameras walk and turn. The wind
//   (Renderer.Wind, twice as fast aloft, on the wind's clock) drifts the noise by an offset accumulated each Frame.
// Owned by the main thread; recording allocates nothing.
internal sealed unsafe partial class AtmospherePass
{
    public static readonly ShaderRequest CloudsShader = new("engine/shaders/clouds.slang", "traceMain", "reprojectMain", "edgeMain", "sunMain", "shadowMain", "skyCloudsTraceMain", "skyCloudsMain", "flatMain", "flatNearMain", "flatTraceMain", "flatKeepMain");

    public static readonly ShaderRequest CloudsNoiseShader = new("engine/shaders/clouds-noise.slang", "shapeMain", "detailMain", "weatherMain")
    {
        Floats = ShaderFloats.Precise,
    };

    // The look of the clouds' noise volumes and density (Visual Output, ADR 0029): bump it with any change to either.
    public const int CloudsLookRevision = 4;

    public const VkFormat CloudFormat = VkFormat.R16G16B16A16SFloat;
    public const VkFormat CloudDistanceFormat = VkFormat.R16SFloat;

    // The cloud buffer's pixels per Scene Target pixel, each axis.
    public const int CloudDivisor = 3;

    // How far a View's camera may move, or the wind carry the clouds, in one Frame before its clouds' history restarts,
    // in metres.
    private const double JumpMetres = 200;

    // How far above the layer, in metres, the clouds and their shadows fade out as a whole. They must be gone before a
    // picture straight down reaches past clouds.slang's FadeStart, or they would show as a disc under the eye: at 18 km
    // the corners of a 65 degree one are 30 km away.
    private const double HighFrom = 18_000;
    private const double HighTo = 30_000;

    // A typical distance to the clouds, for how far the wind carries them in buffer pixels: the layer's middle seen
    // about 30 degrees up.
    private const double ReferenceDistance = 3_000;

    // The most buffer pixels the wind may carry the clouds in a 16-Frame cycle for their traced pixels to blend: each
    // Frame resamples the drifting history, and past this a held blend ends blurrier than a history written whole (the
    // LocalGpu footprint test: 2.3 times it at 2 buffer pixels a cycle). The sample's default breeze, 7 m/s, moves about a
    // quarter of a buffer pixel a cycle at 60 Frames a second.
    private const double MostDrift = 1;

    // The weather noise's tile, the noise origin's wrap (clouds.slang's WeatherTile).
    private const double WeatherTile = 38_400;

    // The wind at the clouds' base against Renderer.Wind's, near the ground.
    private const double WindAloft = 2;

    private const int CloudBindingCount = 20;

    // The sky light's lattice of directions over the upper hemisphere (clouds.slang's SkyCloudDirections), and how
    // many Frames refresh every one of them: 16 a Frame.
    private const int SkyDirections = 128;
    private const int SkyCycle = 8;

    // A turn of the light past this cosine since a View's sky light last traced every direction traces them again: one
    // degree.
    private static readonly double SkyLightTurn = Math.Cos(Math.PI / 180);

    // The clouds' shadow map (shadowMain, N10b): a ring of CloudShadowSide² texels of ShadowTexel metres, in the noise's
    // axes, around the point the light casts the first drawing View's camera to on the layer's base.
    public const int CloudShadowSide = 1024;
    private const double ShadowTexel = 20;
    private const double FlatShadowTexel = 80;

    // Its jobs a Frame: a fresh trace, or the refreshed texels plus the bands a moving window uncovers across and down.
    private const int MostShadowJobs = 3;

    // A light this far up or less casts the shadow of a slant through the layer, so its up part is clamped there; the
    // map fades out between the lower of these and the higher, to the camera's transmittance towards the sun (low sun,
    // finding 3 of the plan's review; the maintainer's sunrise, 2026-12-20).
    private static readonly double LowestLight = Math.Sin(6 * Math.PI / 180);
    private static readonly double SetLight = Math.Sin(2 * Math.PI / 180);

    // A turn of the light past this cosine since the last fresh trace traces the map afresh: half a degree.
    private static readonly double LightTurn = Math.Cos(0.5 * Math.PI / 180);

    // A casting moon's uniform dimming as it sets: this share of the covered sky's light lost, times the coverage.
    private const double SetDimming = 0.7;
    private const int ShapeSize = 128;
    private const int DetailSize = 32;
    private const int WeatherSize = 256;

    private VkDescriptorSetLayout _cloudSetLayout;
    private VkDescriptorPool _cloudPool;
    private readonly VkDescriptorSet[] _cloudSets = new VkDescriptorSet[2];
    private VkShaderModule _cloudsModule;
    private VkShaderModule _cloudsNoiseModule;
    private VkPipeline _cloudShape;
    private VkPipeline _cloudDetail;
    private VkPipeline _cloudWeather;
    private VkPipeline _cloudTrace;
    private VkPipeline _cloudReproject;
    private VkPipeline _cloudEdge;
    private VkPipeline _cloudSun;
    private VkPipeline _cloudShadowTrace;
    private VkPipeline _cloudSky;
    private VkPipeline _cloudSkyTrace;
    private CloudRing _skySamples;
    private readonly double3[] _skyLight = new double3[MaxViews];
    private readonly bool[] _skyEvery = new bool[MaxViews];
    private VkSampler _repeat;
    private OwnedImage _shape;
    private OwnedImage _detail;
    private OwnedImage _weather;
    private OwnedImage _trace;
    private OwnedImage _traceDistance;
    private OwnedImage _cloudShadow;
    private CloudRing _shadowJobs;
    private ShadowWindow _shadowWindow;
    private readonly ShadowJob[] _jobs = new ShadowJob[MostShadowJobs];
    private int _jobCount;
    private readonly CloudShadowRows[] _shadowRows = new CloudShadowRows[MaxViews];
    private readonly ShadowBasis[] _shadowBasis = new ShadowBasis[MaxViews];
    private readonly OwnedImage[] _cloudColour = new OwnedImage[2];
    private readonly OwnedImage[] _cloudDistance = new OwnedImage[2];
    private readonly CloudRing[] _cloudRings = new CloudRing[Swapchain.FramesInFlight];
    private CloudRing _sunThrough;
    private int2 _cloudSize = new(1, 1);
    private int2 _cloudScene = new(1, 1);

    // Scene Target pixels per cloud buffer pixel along each axis, as the buffer is now.
    private int _cloudDivisor = CloudDivisor;
    private int _cloudTiles = 1;
    private bool _cloudsFresh = true;
    private ulong? _bakedSeed;
    private int _cloudParity;
    private long _cloudFrame;

    // Frames since a View last cut, which the cycles of what refreshes a part a Frame run on: from a cut on, the same
    // Frames refresh the same parts, whatever drew before it.
    private long _cloudCycle;
    private long _windStarted = -1;
    private double _lastSeconds = double.NaN;
    private double _lastExposure;
    private readonly CloudHistory[] _cloudHistory = new CloudHistory[MaxViews];
    private readonly CloudAnchor[] _anchors = new CloudAnchor[MaxBodies];
    private readonly CloudDrift[] _drift = new CloudDrift[MaxBodies];
    private readonly long[] _anchored = new long[MaxBodies];
    private readonly CloudRecord[] _cloudRecords = new CloudRecord[MaxViews];
    private readonly bool[] _cloudEvery = new bool[MaxViews];

    // The Frame each View's camera last moved, or its history restarted: the traced pixels' sub-pixel rays and their
    // blend count whole 16-Frame cycles from it (CycleOf).
    private readonly long[] _stillSince = new long[MaxViews];
    private int _cloudViews;

    public static void RecordClouds(in PassContext pass) => ((AtmospherePass)pass.State!).RecordCloudsInto(pass);

    // Writes the clouds pass's steps' timestamps while the Frame's parts are measured (GpuTimings.MarkCloud).
    internal GpuTimings? Marks { get; set; }

    // Where each View's clouds' transmittance towards the sun is: the glare's visible share multiplies by it, and a low
    // sun's light on the View's surfaces (CloudShadowRows.SunThrough).
    public ulong SunThroughAddress => _sunThrough.Address;

    // Traces every cloud pixel each Frame, as a restarted history does, with a fixed jitter: goldens hold it, so the
    // Frame they are taken on does not matter.
    internal bool CloudsEveryPixel { get; set; }

    // The cloud buffer the clouds pass wrote last, in GENERAL, and the size of one View's tile, View 0's first: for a
    // test's readback.
    internal VkImage CloudBuffer => _cloudColour[_cloudParity].Image;

    // The distances beside it, also for a test's readback.
    internal VkImage CloudDistances => _cloudDistance[_cloudParity].Image;

    internal int2 CloudBufferSize => _cloudSize;

    // The side of the shadow map's window in texels, at most CloudShadowSide, a multiple of 8: a test that is no golden
    // keeps lavapipe's fresh traces short with a small one.
    internal int CloudShadowTexels { get; set; } = CloudShadowSide;

    // The clouds' shadow map, in GENERAL, which the receivers' set names.
    public VkImageView CloudShadowView => _cloudShadow.View;

    // View v's rows into the shadow map this Frame (ViewConstants' cloud0 to cloudFade), set as the clouds pass records,
    // before the cull pass writes the View's constants: none where no cloud shadows fall.
    public CloudShadowRows CloudShadow(int view) => _shadowRows[view];

    private void CreateClouds(CompiledShader clouds, CompiledShader noise)
    {
        foreach (var compiled in (ReadOnlySpan<CompiledShader>)[clouds, noise])
        {
            if (!compiled.Succeeded)
            {
                throw new InvalidOperationException($"The engine's cloud shaders failed to compile:\n{compiled.Diagnostics}");
            }

            if (compiled.Layout.PushConstantBytes != sizeof(Push))
            {
                throw new InvalidOperationException(
                    $"The cloud shaders' push constants take {compiled.Layout.PushConstantBytes} bytes and AtmospherePass.Push {sizeof(Push)}: make the two layouts match.");
            }
        }

        RequireFormat(_gpu, CloudFormat, VkFormatFeatureFlags.StorageImageBit | VkFormatFeatureFlags.SampledImageFilterLinearBit, "its cloud buffer");
        RequireFormat(_gpu, CloudDistanceFormat, VkFormatFeatureFlags.StorageImageBit | VkFormatFeatureFlags.SampledImageFilterLinearBit, "its cloud distances");
        RequireFormat(_gpu, VkFormat.R8UNorm, VkFormatFeatureFlags.StorageImageBit | VkFormatFeatureFlags.SampledImageFilterLinearBit, "its cloud noise");
        RequireFormat(_gpu, VkFormat.R8G8UNorm, VkFormatFeatureFlags.StorageImageBit | VkFormatFeatureFlags.SampledImageFilterLinearBit, "its cloud weather");
        _cloudsModule = CreateModule(clouds);
        _cloudsNoiseModule = CreateModule(noise);
        _repeat = CreateSampler(VkFilter.Linear, VkSamplerAddressMode.Repeat);
        _shape = CreateImage(VkFormat.R8UNorm, ShapeSize, ShapeSize, ShapeSize);
        _detail = CreateImage(VkFormat.R8UNorm, DetailSize, DetailSize, DetailSize);
        _weather = CreateImage(VkFormat.R8G8UNorm, WeatherSize, WeatherSize);
        for (var slot = 0; slot < _cloudRings.Length; slot++)
        {
            _cloudRings[slot] = CreateCloudRing(MaxViews * sizeof(CloudRecord), mapped: true);
        }

        _sunThrough = CreateCloudRing(MaxViews * sizeof(float), mapped: false);
        _shadowJobs = CreateCloudRing(Swapchain.FramesInFlight * MostShadowJobs * sizeof(ShadowJob), mapped: true);
        _skySamples = CreateCloudRing(2 * MaxViews * SkyDirections * 16, mapped: false);
        _cloudShadow = CreateImage(CloudFormat, CloudShadowSide, CloudShadowSide);
        _flatSampler = CreateFlatSampler();
        CreateFlatField(1);
        CreateCloudBuffers(new int2(1, 1), 1);
    }

    // The set layout of set 1, made before the pipeline layout that holds it.
    private VkDescriptorSetLayout CreateCloudSetLayout()
    {
        var bindings = stackalloc VkDescriptorSetLayoutBinding[CloudBindingCount];
        for (var i = 0; i < CloudBindingCount; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i, DescriptorType = CloudDescriptor(i), DescriptorCount = 1, StageFlags = Stages,
            };
        }

        var info = new VkDescriptorSetLayoutCreateInfo { BindingCount = CloudBindingCount, Bindings = bindings };
        VkDescriptorSetLayout layout;
        GpuDevice.Check(_device.PInvoke.vkCreateDescriptorSetLayout.Invoke(_device.Handle, &info, null, &layout), "vkCreateDescriptorSetLayout");
        _cloudSetLayout = layout;

        var sizes = stackalloc VkDescriptorPoolSize[3];
        sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 2 * 8 };
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = 2 * 9 };
        sizes[2] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = 2 * 3 };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 2, PoolSizeCount = 3, PoolSizes = sizes };
        VkDescriptorPool pool;
        GpuDevice.Check(_device.PInvoke.vkCreateDescriptorPool.Invoke(_device.Handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _cloudPool = pool;
        for (var p = 0; p < 2; p++)
        {
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &layout };
            VkDescriptorSet set;
            GpuDevice.Check(_device.PInvoke.vkAllocateDescriptorSets.Invoke(_device.Handle, &allocate, &set), "vkAllocateDescriptorSets");
            _cloudSets[p] = set;
        }

        return layout;
    }

    private void CreateCloudPipelines(VkPipelineCache cache)
    {
        _cloudShape = CreateCompute(cache, _cloudsNoiseModule, "shapeMain\0"u8);
        _cloudDetail = CreateCompute(cache, _cloudsNoiseModule, "detailMain\0"u8);
        _cloudWeather = CreateCompute(cache, _cloudsNoiseModule, "weatherMain\0"u8);
        _cloudTrace = CreateCompute(cache, _cloudsModule, "traceMain\0"u8);
        _cloudReproject = CreateCompute(cache, _cloudsModule, "reprojectMain\0"u8);
        _cloudEdge = CreateCompute(cache, _cloudsModule, "edgeMain\0"u8);
        _cloudSun = CreateCompute(cache, _cloudsModule, "sunMain\0"u8);
        _cloudShadowTrace = CreateCompute(cache, _cloudsModule, "shadowMain\0"u8);
        _cloudSky = CreateCompute(cache, _cloudsModule, "skyCloudsMain\0"u8);
        _cloudSkyTrace = CreateCompute(cache, _cloudsModule, "skyCloudsTraceMain\0"u8);
        _cloudFlat = CreateCompute(cache, _cloudsModule, "flatMain\0"u8);
        _cloudFlatNear = CreateCompute(cache, _cloudsModule, "flatNearMain\0"u8);
        _cloudFlatTrace = CreateCompute(cache, _cloudsModule, "flatTraceMain\0"u8);
        _cloudFlatKeep = CreateCompute(cache, _cloudsModule, "flatKeepMain\0"u8);
    }

    // 0, 1: this Frame's buffer, sampled; 2 to 4: the volumes as storage; 5 to 7: sampled, repeating; 8, 9: the trace
    // image; 10, 11: the last Frame's buffer, sampled; 12, 13: this Frame's, as storage; 14: the sun's transmittances;
    // 15: the shadow map, as storage; 16: its jobs; 17: the sky light's kept directions; 18: the
    // flat layer's field, sampled, mipped, repeating; 19: its mip 0, as storage.
    private static VkDescriptorType CloudDescriptor(int binding) => binding switch
    {
        14 or 16 or 17 => VkDescriptorType.StorageBuffer,
        2 or 3 or 4 or 8 or 9 or 12 or 13 or 15 or 19 => VkDescriptorType.StorageImage,
        _ => VkDescriptorType.CombinedImageSampler,
    };

    // Sizes the cloud buffer to the bound Scene Target, a third of each axis rounded up, half for the flat layer: one such
    // tile per View, down the images, so Views that overlap (an inset) never share pixels or history. The GPU is idle.
    private void BindClouds(GraphImages images)
    {
        _cloudScene = images.Size(_scene);
        SizeClouds(_cloudDivisor, _cloudTiles);
    }

    // In Prepare: a tile for every View at the size the layer drawn takes, so the images change, with the GPU idle once,
    // only when a View joins past the most there have been, for which they never shrink, or the other layer is chosen.
    private void EnsureCloudTiles(int views)
    {
        var divisor = _content.Clouds == CloudQuality.Off ? _cloudDivisor : Divisor;
        if (views <= _cloudTiles && divisor == _cloudDivisor)
        {
            return;
        }

        _gpu.WaitIdle();
        SizeClouds(divisor, Math.Max(views, _cloudTiles));
    }

    // Throws, with the buffers as they were, when the tiles pass the device's largest image.
    private void SizeClouds(int divisor, int tiles)
    {
        var size = new int2(Math.Max(1, (_cloudScene.X + divisor - 1) / divisor), Math.Max(1, (_cloudScene.Y + divisor - 1) / divisor));
        var height = (long)size.Y * tiles;
        if (height > _gpu.MaxImageDimension2D)
        {
            throw new NotSupportedException(
                $"{tiles} Views' cloud tiles need an image {height} pixels tall, past this GPU's {_gpu.MaxImageDimension2D}. Use fewer Views or a smaller output, or turn RenderingSettings.Clouds off.");
        }

        if (size != _cloudSize || tiles != _cloudTiles)
        {
            DestroyCloudBuffers();
            CreateCloudBuffers(size, tiles);
        }

        _cloudDivisor = divisor;
    }

    private void CreateCloudBuffers(int2 size, int tiles)
    {
        _cloudSize = size;
        _cloudTiles = tiles;
        var height = size.Y * tiles;
        _trace = CreateImage(CloudFormat, size.X, height);
        _traceDistance = CreateImage(CloudDistanceFormat, size.X, height);
        for (var p = 0; p < 2; p++)
        {
            _cloudColour[p] = CreateImage(CloudFormat, size.X, height);
            _cloudDistance[p] = CreateImage(CloudDistanceFormat, size.X, height);
        }

        // New buffers hold no history: every View restarts, tracing every pixel.
        _cloudsFresh = true;
        Array.Clear(_cloudHistory);
        for (var p = 0; p < 2; p++)
        {
            WriteCloudSet(p);
        }
    }

    private void DestroyCloudBuffers()
    {
        Destroy(_trace);
        Destroy(_traceDistance);
        for (var p = 0; p < 2; p++)
        {
            Destroy(_cloudColour[p]);
            Destroy(_cloudDistance[p]);
        }
    }

    // Set p: the Frame of parity p writes buffer p and reads buffer p ^ 1.
    private void WriteCloudSet(int p)
    {
        var infos = stackalloc VkDescriptorImageInfo[CloudBindingCount];
        var general = VkImageLayout.General;
        infos[0] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = _cloudColour[p].View, ImageLayout = general };
        infos[1] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = _cloudDistance[p].View, ImageLayout = general };
        infos[2] = new VkDescriptorImageInfo { ImageView = _shape.View, ImageLayout = general };
        infos[3] = new VkDescriptorImageInfo { ImageView = _detail.View, ImageLayout = general };
        infos[4] = new VkDescriptorImageInfo { ImageView = _weather.View, ImageLayout = general };
        infos[5] = new VkDescriptorImageInfo { Sampler = _repeat, ImageView = _shape.View, ImageLayout = general };
        infos[6] = new VkDescriptorImageInfo { Sampler = _repeat, ImageView = _detail.View, ImageLayout = general };
        infos[7] = new VkDescriptorImageInfo { Sampler = _repeat, ImageView = _weather.View, ImageLayout = general };
        infos[8] = new VkDescriptorImageInfo { ImageView = _trace.View, ImageLayout = general };
        infos[9] = new VkDescriptorImageInfo { ImageView = _traceDistance.View, ImageLayout = general };
        infos[10] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = _cloudColour[p ^ 1].View, ImageLayout = general };
        infos[11] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = _cloudDistance[p ^ 1].View, ImageLayout = general };
        infos[12] = new VkDescriptorImageInfo { ImageView = _cloudColour[p].View, ImageLayout = general };
        infos[13] = new VkDescriptorImageInfo { ImageView = _cloudDistance[p].View, ImageLayout = general };
        infos[15] = new VkDescriptorImageInfo { ImageView = _cloudShadow.View, ImageLayout = general };
        infos[18] = new VkDescriptorImageInfo { Sampler = _flatSampler, ImageView = _flatSampled, ImageLayout = general };
        infos[19] = new VkDescriptorImageInfo { ImageView = _flatStorage, ImageLayout = general };
        var buffers = stackalloc VkDescriptorBufferInfo[3];
        buffers[0] = new VkDescriptorBufferInfo { Buffer = _sunThrough.Buffer, Range = (Brutal.ByteSize64)(MaxViews * sizeof(float)) };
        buffers[1] = new VkDescriptorBufferInfo { Buffer = _shadowJobs.Buffer, Range = (Brutal.ByteSize64)(Swapchain.FramesInFlight * MostShadowJobs * sizeof(ShadowJob)) };
        buffers[2] = new VkDescriptorBufferInfo { Buffer = _skySamples.Buffer, Range = (Brutal.ByteSize64)(2 * MaxViews * SkyDirections * 16) };
        var writes = stackalloc VkWriteDescriptorSet[CloudBindingCount];
        for (var i = 0; i < CloudBindingCount; i++)
        {
            var isBuffer = i is 14 or 16 or 17;
            writes[i] = new VkWriteDescriptorSet
            {
                DstSet = _cloudSets[p], DstBinding = i, DescriptorCount = 1, DescriptorType = CloudDescriptor(i),
                ImageInfo = isBuffer ? null : infos + i,
                BufferInfo = i == 14 ? buffers : (i == 16 ? buffers + 1 : (i == 17 ? buffers + 2 : null)),
            };
        }

        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, CloudBindingCount, writes, 0, null);
    }

    // This Frame's cloud set, for the composite and the sky objects: the buffer the clouds pass last wrote.
    private VkDescriptorSet CloudSet => _cloudSets[_cloudParity];

    // The address of View 0's cloud record in a frame slot.
    private ulong CloudAddress(int slot) => _cloudRings[slot].Address;

    // Forgets every body's noise anchor: bodies were added or removed, so their indices moved.
    private void ForgetAnchors()
    {
        Array.Clear(_anchors);
        Array.Clear(_drift);
    }

    [HotPath]
    private void RecordCloudsInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var views = _preparedViews;
        var scene = pass.Images.Size(_scene);
        _cloudFrame++;
        _cloudCycle++;
        for (var v = 0; v < views; v++)
        {
            if (_content.Views[v].TakeCloudCut())
            {
                // The shadow map too: it blends each texel's last 16 visits, a thousand Frames.
                _cloudHistory[v] = default;
                _shadowWindow = default;
                _cloudCycle = 0;
            }
        }

        var parity = _cloudParity ^ 1;
        var seconds = WindClock();
        var exposure = _content.Exposure.Scale;
        var ratio = _lastExposure > 0 ? exposure / _lastExposure : 1;
        var bayer = (int)(_cloudCycle & 15);

        ulong? seed = null;
        var first = 0;
        var flat = DrawsFlat;
        var records = (CloudRecord*)_cloudRings[pass.Slot].Mapped;
        for (var v = 0; v < views; v++)
        {
            records[v] = CloudRecordOf(v, scene, seconds, ratio, bayer);
            _cloudRecords[v] = records[v];
            if (seed is null && records[v].Medium.W > 0 && _content.Atmospheres[_bodyOf[v]].Clouds is { } recipe)
            {
                seed = recipe.Seed.Value;
                first = v;
            }
        }

        _cloudViews = views;
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(_cloudRings[pass.Slot].Memory, default, (Brutal.ByteSize)(views * sizeof(CloudRecord))), "vmaFlushAllocation");
        _lastSeconds = seconds;
        _lastExposure = exposure;

        // The last Frame's composite, sky objects and glare read what this Frame writes; the atmosphere pass just wrote
        // the sky light the trace reads.
        CloudBarrier(
            commands,
            VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.VertexShaderBit,
            VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit,
            VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderSampledReadBit);
        if (_cloudsFresh)
        {
            FreshClouds(commands);
            _cloudsFresh = false;
            _bakedSeed = null;
        }

        if (_flatFresh)
        {
            FreshFlatField(commands);
        }

        // After FreshClouds, which clears the shadow map and forgets its window: the jobs then trace it afresh.
        PrepareShadowMap(views, pass.Slot);

        var set = _cloudSets[parity];
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 1, 1, &set, 0, null);
        var stages = VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;
        if (seed is { } s && s != _bakedSeed)
        {
            var bake = _noPush with { Mip = (uint)s, Pad = (uint)(s >> 32) };
            _gpu.CheckAddresses(bake);
            table.vkCmdPushConstants.Invoke(commands, _layout, stages, 0, sizeof(Push), &bake);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudShape);
            table.vkCmdDispatch.Invoke(commands, ShapeSize / 4, ShapeSize / 4, ShapeSize / 4);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudDetail);
            table.vkCmdDispatch.Invoke(commands, DetailSize / 4, DetailSize / 4, DetailSize / 4);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudWeather);
            table.vkCmdDispatch.Invoke(commands, WeatherSize / 8, WeatherSize / 8, 1);
            Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderSampledReadBit);
            _bakedSeed = s;
            _flatBaked = default;
        }

        var ring = _rings[pass.Slot].Address;
        var cloudRing = _cloudRings[pass.Slot].Address;
        if (flat && seed is { } layerSeed)
        {
            BakeFlatField(commands, first, layerSeed, ring, cloudRing, stages);
        }

        // Phase 0: the shadow map's jobs, the sky light's directions this Frame refreshes and the trace of every View,
        // which need nothing of one another, so they overlap; then the reprojection, which reads the trace, the pixels it
        // found uncovered and the sun's transmittance; then the sky light's change summed into each View's AmbientLight,
        // which the phases before read clear. The flat layer has no buffer to trace or reproject.
        var marks = Marks;
        marks?.MarkCloud(commands, pass.Slot, CloudStep.Start);
        RecordShadowJobs(commands, pass.Slot, ring, cloudRing, stages);
        marks?.MarkCloud(commands, pass.Slot, CloudStep.ShadowMapped);
        // The flat layer's sky light takes a turn every fourth Frame; between turns no direction is this Frame's, so all are
        // rescaled by the exposure's change.
        var skyRests = flat && (_cloudCycle & 3) != 2;
        var skyLane = skyRests ? SkyCycle : (uint)((flat ? _cloudCycle >> 2 : _cloudCycle) % SkyCycle);
        for (var phase = 0; phase < 6; phase++)
        {
            if (phase == 5)
            {
                Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderStorageReadBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
            }

            var bound = -1;
            for (var v = flat && phase is 1 or 2 or 3 ? views : 0; v < views; v++)
            {
                ref readonly var record = ref _cloudRecords[v];
                var draws = record.Medium.W > 0;
                if (phase is 2 or 3 && (!draws || _cloudEvery[v]))
                {
                    continue;
                }

                if (phase is 0 or 1 or 5 && (!draws || (phase == 0 && skyRests && !_skyEvery[v])))
                {
                    continue;
                }

                if (_bodyOf[v] != bound)
                {
                    var bodySet = _content.Atmospheres[_bodyOf[v]].Tables!.Set;
                    table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &bodySet, 0, null);
                    bound = _bodyOf[v];
                }

                var push = _noPush with
                {
                    Atmosphere = ring + (ulong)(v * sizeof(Record)), Views = ring, View = (uint)v, ViewCount = (uint)views,
                    AmbientOut = _ambient[pass.Slot].Address, Clouds = cloudRing,
                    Mip = _skyEvery[v] ? 0 : skyLane, Pad = _skyEvery[v] ? 1u : SkyCycle,
                };
                _gpu.CheckAddresses(push);
                table.vkCmdPushConstants.Invoke(commands, _layout, stages, 0, sizeof(Push), &push);
                var area = record.Area;
                switch (phase)
                {
                    case 0:
                        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudSkyTrace);
                        table.vkCmdDispatch.Invoke(commands, (_skyEvery[v] ? SkyDirections : SkyDirections / SkyCycle) / 16, 1, 1);
                        break;
                    case 1:
                        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudTrace);
                        var cells = _cloudEvery[v] ? new int2(area.Z, area.W) : new int2((area.Z + 3) / 4, (area.W + 3) / 4);
                        table.vkCmdDispatch.Invoke(commands, (cells.X + 7) / 8, (cells.Y + 7) / 8, 1);
                        break;
                    case 2:
                        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudReproject);
                        table.vkCmdDispatch.Invoke(commands, (area.Z + 7) / 8, (area.W + 7) / 8, 1);
                        break;
                    case 3:
                        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudEdge);
                        table.vkCmdDispatch.Invoke(commands, (area.Z + 7) / 8, (area.W + 7) / 8, 1);
                        break;
                    case 4:
                        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudSun);
                        table.vkCmdDispatch.Invoke(commands, 1, 1, 1);
                        break;
                    default:
                        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudSky);
                        table.vkCmdDispatch.Invoke(commands, 1, 1, 1);
                        break;
                }
            }

            marks?.MarkCloud(commands, pass.Slot, phase switch
            {
                0 => CloudStep.SkyTraced,
                1 => CloudStep.Traced,
                2 => CloudStep.Reprojected,
                3 => CloudStep.Edged,
                4 => CloudStep.Sunned,
                _ => CloudStep.End,
            });

            if (!flat && phase is 1 or 2)
            {
                Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
            }
        }

        // The composite and sky objects sample the buffer, the glare reads the sun's transmittance from compute.
        var done = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &done };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        _cloudParity = parity;
    }

    // View v's cloud record this Frame, and whether its history restarts (_cloudEvery); keeps what the next Frame needs.
    [HotPath]
    private CloudRecord CloudRecordOf(int v, int2 scene, double seconds, double exposureRatio, int bayer)
    {
        var view = _content.Views[v];
        var (offset, size) = view.Area.Pixels(scene);
        var camera = new CameraView(view.Camera, size.X / (double)size.Y);
        var lights = _lights[v];
        var body = _bodyOf[v];
        var atmosphere = _content.Atmospheres[body];
        var start = new int2(offset.X / _cloudDivisor, offset.Y / _cloudDivisor);
        var end = new int2((offset.X + size.X + _cloudDivisor - 1) / _cloudDivisor, (offset.Y + size.Y + _cloudDivisor - 1) / _cloudDivisor);
        var tile = v * _cloudSize.Y;
        var area = new int4(start.X, start.Y + tile, Math.Min(end.X, _cloudSize.X) - start.X, Math.Min(end.Y, _cloudSize.Y) - start.Y);
        ref var last = ref _cloudHistory[v];
        var shown = _content.Clouds != CloudQuality.Off && atmosphere.Clouds is { } layer
            ? 1 - SmoothStep(HighFrom, HighTo, _views[v].Radii.Z - Math.Max(layer.Base + 1, layer.Top))
            : 0;
        var draws = shown > 0;
        var move = camera.Origin - last.Origin;
        var follows = last.Frame == _cloudFrame - 1 && last.CameraFrame == camera.Frame && Length(move) <= JumpMetres &&
            last.Area == area && last.Size == _cloudSize && last.Body == body && last.DescVersion == atmosphere.Version &&
            last.CloudsVersion == atmosphere.CloudsVersion && last.Drew && draws && last.Atmosphere == atmosphere && last.Quality == _content.Clouds;

        // The wind's advance over the Frame, horizontal, in the camera frame's axes.
        var up = lights.Up;
        var wind = _content.Wind;
        var velocity = default(double3);
        if (wind.Strength > 0)
        {
            var direction = wind.Frame == default ? wind.Direction : _content.ToCamera(wind.Frame, camera.Frame).ApplyDirection(wind.Direction);
            var flat = direction - (up * Dot(direction, up));
            var flatLength = Length(flat);
            velocity = flatLength > 1e-9 ? flat * (wind.Speed * WindAloft / flatLength) : default;
        }

        var step = double.IsNaN(_lastSeconds) ? 0 : seconds - _lastSeconds;
        var advance = velocity * step;
        var shift = move - advance;
        var anchor = AnchorOf(body, camera, up);
        var every = !follows || CloudsEveryPixel || _anchored[body] == _cloudFrame || Length(advance) > JumpMetres;
        _cloudEvery[v] = every;

        // The sky light traces every direction again when the history restarts, for goldens, or when the light has
        // turned a degree since it last did; else a Frame refreshes one direction in SkyCycle.
        var caster = _lights[v].Caster;
        var skyEvery = every || CloudsEveryPixel || Dot(caster, _skyLight[v]) < SkyLightTurn;
        _skyEvery[v] = skyEvery;
        if (skyEvery)
        {
            _skyLight[v] = caster;
        }

        // The wind's offset of the noise, accumulated once a Frame per body over the time since that body last drew, so a
        // change of wind never jumps the field.
        ref var drift = ref _drift[body];
        if (drift.Frame != _cloudFrame)
        {
            var since = drift.Frame == 0 ? 0 : seconds - drift.Seconds;
            var blown = velocity * since;
            drift = new CloudDrift(
                _cloudFrame, seconds, Wrap(drift.East + Dot(blown, anchor.East)), Wrap(drift.North + Dot(blown, anchor.North)),
                drift.EastTotal + Dot(blown, anchor.East), drift.NorthTotal + Dot(blown, anchor.North));
        }

        var fromAnchor = camera.Origin - anchor.Point;
        var u = Wrap(Dot(fromAnchor, anchor.East) - drift.East);
        var w = Wrap(Dot(fromAnchor, anchor.North) - drift.North);
        _shadowBasis[v] = new ShadowBasis(
            Dot(fromAnchor, anchor.East) - drift.EastTotal, Dot(fromAnchor, anchor.North) - drift.NorthTotal, anchor.East, anchor.North, up,
            _views[v].Radii.Z, atmosphere.Description.GroundRadius, view.Camera);
        var recipe = atmosphere.Clouds ?? CloudRecipe.FairWeather;
        var moonCasts = _moonCasts;
        var lightDirection = moonCasts ? Local(lights.Caster, lights) : new double3(Math.Sqrt(Math.Max(0, 1 - (_views[v].Sun.X * _views[v].Sun.X))), 0, _views[v].Sun.X);
        var record = new CloudRecord
        {
            Last0 = Row(last.AxisX, lights),
            Last1 = Row(last.AxisY, lights),
            Last2 = Row(last.AxisZ, lights),
            LastProjection = new float4(last.Projection.X, last.Projection.Y, every ? 0 : 1, every ? 1 : 0),
            Move = Narrow(Local(shift, lights), 1f / _cloudDivisor),
            NoiseX = Narrow(Local(anchor.East, lights), (float)u),
            NoiseY = Narrow(Local(anchor.North, lights), (float)w),
            Layer = new float4(
                (float)Math.Max(0, recipe.Base), (float)Math.Max(recipe.Base + 1, recipe.Top), (float)Math.Clamp(recipe.Coverage, 0, 1), (float)Math.Clamp(recipe.Type, 0, 1)),
            Medium = new float4((float)Math.Max(0, recipe.Extinction), bayer, (float)exposureRatio, (float)shown),
            Light = Narrow(lightDirection, moonCasts ? 1 : 0),
            LightColour = new float4(lights.CasterColor * MathF.PI, CycleOf(v, every, Moving(last, camera, move), advance, camera, size.Y)),
            Area = area,
            Scene = new int4(offset.X, offset.Y, size.X, size.Y),
            Tile = new int4(0, tile, SlowTurn(last.AxisZ, camera) ? 1 : 0, Moving(last, camera, move) ? 1 : 0),
        };
        if (DrawsFlat)
        {
            var tallest = record.Layer.X + ((record.Layer.Y - record.Layer.X) * FlatTallest(record.Layer.W));
            var pixel = _cloudDivisor * 2 * Math.Atan(1 / Math.Max(camera.Projection.Y, 1e-6)) / Math.Max(size.Y, 1);
            var turns = last.Drew && Dot(last.AxisZ, camera.AxisZ) < Math.Cos(FlatTurn * pixel);
            record.Flat = new float4((float)tallest, (float)pixel, _flatSide, every ? 1 : 1 + ((turns ? _cloudCycle >> 2 : _cloudCycle >> 4) & 1023));
            record.Tile.Z = turns ? 2 : 4;
        }

        if (DrawsFlat && last.Drew)
        {
            FlatHistoryRows(ref record, camera, last, shift, offset, size);
        }

        last = new CloudHistory(
            _cloudFrame, camera.Frame, camera.Origin, camera.AxisX, camera.AxisY, camera.AxisZ, new float2(camera.Projection.X, camera.Projection.Y),
            area, _cloudSize, body, atmosphere.Version, atmosphere.CloudsVersion, draws, atmosphere, _content.Clouds);
        return record;
    }

    // The whole 16-Frame cycles View v's camera has held still, which clouds.slang turns into each traced pixel's
    // sub-pixel ray and its weight in the history, 1 / min(k + 1, 9): a texel then holds the box average of its 3 x 3
    // Scene pixels after 144 Frames (#249, E2). -1 while it moves, its history restarts, or the wind carries the clouds
    // more than MostDrift buffer pixels a cycle at ReferenceDistance: rays through texel centres, written whole.
    [HotPath]
    private float CycleOf(int v, bool every, bool moving, double3 advance, in CameraView camera, int sceneHeight)
    {
        if (every || moving)
        {
            _stillSince[v] = _cloudFrame;
            return -1;
        }

        var bufferPixel = _cloudDivisor * 2 * Math.Atan(1 / Math.Max(camera.Projection.Y, 1e-6)) / Math.Max(sceneHeight, 1);
        var drift = Length(advance) * 16 / (ReferenceDistance * bufferPixel);
        if (drift > MostDrift)
        {
            // Too windy to blend: the count starts again from the first visit once the wind drops.
            _stillSince[v] = _cloudFrame;
            return -1;
        }

        // Wrapped past the ninth visit, by a multiple of 9, so the offsets keep their order and the march jitter's frame,
        // 16 k on the GPU, stays where a float holds it exactly.
        var k = (_cloudFrame - _stillSince[v]) / 16;
        return k < 9 ? k : 9 + ((k - 9) % 144);
    }

    // Body b's noise anchor in View camera's frame: set from the first View that draws it, kept while its frame holds.
    [HotPath]
    private CloudAnchor AnchorOf(int body, in CameraView camera, double3 up)
    {
        ref var anchor = ref _anchors[body];
        if (anchor.Frame == default && anchor.East == default)
        {
            // The frame's z axis along the ground there, or its x where z stands straight up.
            var axis = Math.Abs(up.Z) < 0.9 ? double3.UnitZ : double3.UnitX;
            var east = axis - (up * Dot(axis, up));
            east *= 1 / Length(east);
            anchor = new CloudAnchor(camera.Frame, camera.Origin, east, Cross(up, east));
            // A new anchor moves the body's clouds: their history restarts.
            _anchored[body] = _cloudFrame;
        }

        if (anchor.Frame == camera.Frame)
        {
            return anchor;
        }

        // Kept in its own frame, so a View in a moving frame does not carry it along; anew where that frame is gone,
        // which restarts the body's clouds' history.
        if (_content.Frames is { } frames && frames.Contains(anchor.Frame) && frames.Contains(camera.Frame))
        {
            var transform = _content.ToCamera(anchor.Frame, camera.Frame);
            return new CloudAnchor(camera.Frame, transform.Apply(anchor.Point), transform.ApplyDirection(anchor.East), transform.ApplyDirection(anchor.North));
        }

        anchor = default;
        return AnchorOf(body, camera, up);
    }

    // Whether the camera turned less than an eighth of its vertical field of view since the last Frame: few enough
    // pixels come into view that the reprojection traces them, which a faster turn would make most of the View.
    private static bool SlowTurn(double3 lastAxisZ, in CameraView camera)
    {
        var cos = Math.Clamp(Dot(lastAxisZ, camera.AxisZ), -1, 1);
        var fieldOfView = 2 * Math.Atan(1 / Math.Max(camera.Projection.Y, 1e-6));
        return Math.Acos(cos) < fieldOfView / 8;
    }

    // Whether the camera turned, moved or zoomed since the last Frame, by more than float noise: its history is then
    // clamped, and its traced pixels are written whole.
    private static bool Moving(in CloudHistory last, in CameraView camera, double3 move) =>
        Length(move) > 1e-3 || Dot(last.AxisZ, camera.AxisZ) < 1 - 1e-9 || Dot(last.AxisX, camera.AxisX) < 1 - 1e-9 ||
        Math.Abs(last.Projection.Y - camera.Projection.Y) > 1e-6 || Math.Abs(last.Projection.X - camera.Projection.X) > 1e-6;

    // The wind's clock in seconds: the held one, else the app's since the clouds first drew.
    private double WindClock()
    {
        if (_content.WindSeconds is { } held)
        {
            return held;
        }

        if (_windStarted < 0)
        {
            _windStarted = _content.Time.GetTimestamp();
        }

        return _content.Time.GetElapsedTime(_windStarted).TotalSeconds;
    }

    private static double Wrap(double value)
    {
        var wrapped = value % WeatherTile;
        return wrapped < 0 ? wrapped + WeatherTile : wrapped;
    }

    // A vector in the camera frame's axes, in the View's local axes (x towards the sun's azimuth, z up).
    private static double3 Local(double3 v, in DirectLights lights) => new(Dot(v, lights.LocalX), Dot(v, lights.LocalY), Dot(v, lights.Up));

    // A last-Frame camera axis as a row that takes local axes into it.
    private static float4 Row(double3 axis, in DirectLights lights) => Narrow(Local(axis, lights));

    private void FreshClouds(VkCommandBuffer commands)
    {
        var images = stackalloc VkImage[10];
        images[0] = _shape.Image;
        images[1] = _detail.Image;
        images[2] = _weather.Image;
        images[3] = _trace.Image;
        images[4] = _traceDistance.Image;
        images[5] = _cloudColour[0].Image;
        images[6] = _cloudColour[1].Image;
        images[7] = _cloudDistance[0].Image;
        images[8] = _cloudDistance[1].Image;
        images[9] = _cloudShadow.Image;
        var barriers = stackalloc VkImageMemoryBarrier2[10];
        for (var i = 0; i < 10; i++)
        {
            barriers[i] = new VkImageMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
                DstStageMask = VkPipelineStageFlags2.ClearBit,
                DstAccessMask = VkAccessFlags2.TransferWriteBit,
                OldLayout = VkImageLayout.Undefined,
                NewLayout = VkImageLayout.General,
                SrcQueueFamilyIndex = -1,
                DstQueueFamilyIndex = -1,
                Image = images[i],
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            };
        }

        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 10, ImageMemoryBarriers = barriers };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        // A restarted history traces every pixel of each View before the composite reads it, but filters reach a texel
        // past a View's edge: clear sky everywhere, so no undefined value, NaN included, is ever read.
        var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };
        var clear = default(VkClearColorValue);
        clear.Float32[3] = 1;
        var none = default(VkClearColorValue);
        // The shadow map: no optical depth anywhere, and its window traced afresh.
        _shadowWindow = default;
        for (var i = 3; i < 10; i++)
        {
            var value = i is 3 or 5 or 6 ? clear : none;
            _device.PInvoke.vkCmdClearColorImage.Invoke(commands, images[i], VkImageLayout.General, &value, 1, &range);
        }

        var cleared = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ClearBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.VertexShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderSampledReadBit,
        };
        var after = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &cleared };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &after);
    }

    [HotPath]
    private void CloudBarrier(VkCommandBuffer commands, VkPipelineStageFlags2 sourceStages, VkAccessFlags2 source, VkAccessFlags2 destination)
    {
        var barrier = new VkMemoryBarrier2
        {
            SrcStageMask = sourceStages, SrcAccessMask = source,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit, DstAccessMask = destination,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private CloudRing CreateCloudRing(int bytes, bool mapped)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = mapped
            ? new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto, Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit }
            : new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new CloudRing(buffer, memory, mapped ? (byte*)allocated.PMappedData : null, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address));
    }

    private void DisposeClouds()
    {
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        if (!_shape.Image.IsNull())
        {
            DestroyCloudBuffers();
            Destroy(_shape);
            Destroy(_detail);
            Destroy(_weather);
        }

        foreach (var ring in _cloudRings)
        {
            if (!ring.Buffer.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(ring.Buffer, ring.Memory);
            }
        }

        if (!_sunThrough.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(_sunThrough.Buffer, _sunThrough.Memory);
        }

        if (!_skySamples.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(_skySamples.Buffer, _skySamples.Memory);
        }

        if (!_shadowJobs.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(_shadowJobs.Buffer, _shadowJobs.Memory);
            Destroy(_cloudShadow);
        }

        DisposeFlatClouds();
        foreach (var pipeline in (ReadOnlySpan<VkPipeline>)[_cloudShape, _cloudDetail, _cloudWeather, _cloudTrace, _cloudReproject, _cloudEdge, _cloudSun, _cloudShadowTrace, _cloudSky, _cloudSkyTrace])
        {
            table.vkDestroyPipeline.Invoke(handle, pipeline, null);
        }

        table.vkDestroyDescriptorPool.Invoke(handle, _cloudPool, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _cloudSetLayout, null);
        table.vkDestroySampler.Invoke(handle, _repeat, null);
        table.vkDestroyShaderModule.Invoke(handle, _cloudsModule, null);
        table.vkDestroyShaderModule.Invoke(handle, _cloudsNoiseModule, null);
    }

    private readonly struct CloudRing(VkBuffer buffer, VmaAllocation memory, byte* mapped, ulong address)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public ulong Address { get; } = address;
    }

    // What View v's clouds had in the last Frame they were recorded.
    private readonly record struct CloudHistory(
        long Frame, Universe.FrameId CameraFrame, double3 Origin, double3 AxisX, double3 AxisY, double3 AxisZ, float2 Projection,
        int4 Area, int2 Size, int Body, int DescVersion, int CloudsVersion, bool Drew, AtmosphereInstance? Atmosphere, CloudQuality Quality);

    // A body's noise anchor: a point in a camera frame and the tangent axes there the noise's u and v run along.
    private readonly record struct CloudAnchor(Universe.FrameId Frame, double3 Point, double3 East, double3 North);

    // A body's noise offset by the wind along its anchor's axes, wrapped, and the Frame it was last advanced in.
    // EastTotal and NorthTotal: the same, never wrapped, for the shadow map's window, whose texel indices must not jump.
    private readonly record struct CloudDrift(long Frame, double Seconds, double East, double North, double EastTotal, double NorthTotal);

    // clouds.slang's CloudView, byte for byte.
    [StructLayout(LayoutKind.Sequential)]
    private struct CloudRecord
    {
        public float4 Last0;
        public float4 Last1;
        public float4 Last2;
        public float4 LastProjection;
        public float4 Move;
        public float4 NoiseX;
        public float4 NoiseY;
        public float4 Layer;
        public float4 Medium;
        public float4 Light;
        public float4 LightColour;
        public int4 Area;
        public int4 Scene;
        public int4 Tile;
        public float4 Flat;
    }
}
