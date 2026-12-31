using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Atmospheres;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Atmospheres;

// The Atmosphere's two passes (engine/shaders/atmosphere.slang), docs/design/atmosphere-and-sky.md:
// - "atmosphere" (compute, before the Views pass): rebuilds a body's transmittance and multi-scattering tables when its
//   description changed, then for each View the sky-view table and the aerial-perspective froxels of the body nearest
//   its camera, each View in its own tile of the two graph targets.
// - "sky" (after the Views pass): per View, two full-screen triangles. The first reads depth and blends the froxels'
//   haze over what was drawn, the second the sky behind it, each by the share of the pixel the Scene Target's alpha
//   says a surface covers: all or none without MSAA, a part at an edge with it.
// - "sky objects" (after "sky", AtmospherePass.SkyObjects.cs): the sun disc, the moon, the glow and the stars.
// The "atmosphere" pass also lights the Views (docs/design/sky-ambient.md): after the sky-view tables it projects each
// to the spherical harmonics of its View's AmbientLight, in a per-slot buffer the Views pass reads, and copies it into
// the SkyRadiance image with its mips. Prepare picks the light that casts the shadows, the sun or the moon.
// A body's two tables are its own images, outside the graph, kept in GENERAL: they live across Frames and change only
// with the description, which a plan fixed per Frame cannot express (as UI textures). Prepare runs before the Frame
// acquires its image and does everything that can throw; recording only reads what it prepared. Nothing allocates once
// the ring has grown. Owned by the main thread.
internal sealed unsafe partial class AtmospherePass : IDisposable
{
    public static readonly ShaderRequest Shader = new(
        "engine/shaders/atmosphere.slang", "transmittanceMain", "multiScatteringMain", "skyViewMain", "aerialMain", "compositeVertex", "compositeFragment",
        "compositeSkyFragment", "skyAmbientMain", "skyMipMain");

    // The per-View tables hold this many Views, tiled: the sky-view table downwards, the froxels across.
    public const int MaxViews = 8;

    // Bodies with an Atmosphere at once: one descriptor set each.
    public const int MaxBodies = 16;

    public const VkFormat TransmittanceFormat = VkFormat.R32G32B32A32SFloat;
    public const VkFormat TableFormat = VkFormat.R16G16B16A16SFloat;

    // The largest channel the passes write, after exposure: FP16 holds 65504, and blending needs room above it.
    public const float Largest = 32768f;

    private const VkShaderStageFlags Stages = VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;
    private const int Bindings = 12;

    // The night's isotropic floor of airglow and unresolved starlight on level ground, in lux (SkyBrightness.Airglow).
    public const double NightFloor = 0.002;

    // How much stronger the other of the sun and the moon must be to take over the shadows (PickCaster).
    private const double CasterMargin = 1.05;
    private const int SkyViewGroupsX = AtmosphereReference.SkyViewWidth / 8;
    private const int SkyViewGroupsY = (AtmosphereReference.SkyViewHeight + 7) / 8;
    private const int AerialGroups = AtmosphereReference.AerialPerspectiveSlices / 8;

    private readonly GpuDevice _gpu;

    // What none of its entry points reads stays at the device's zeros: an address is never 0.
    private readonly Push _noPush;
    private readonly Device _device;
    private readonly ViewContent _content;
    private readonly GraphResource _scene;
    private readonly GraphResource _depth;
    private readonly VkShaderModule _module;
    private readonly VkSampler _linear;
    private readonly VkSampler _nearest;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _transmittance;
    private readonly VkPipeline _multiScattering;
    private readonly VkPipeline _skyView;
    private readonly VkPipeline _aerial;
    private readonly VkPipeline _skyAmbient;
    private readonly VkPipeline _skyMip;
    private readonly AmbientBuffer[] _ambient = new AmbientBuffer[Swapchain.FramesInFlight];
    private readonly SkyRadiance _radiance;
    private readonly DirectLights[] _lights = new DirectLights[MaxViews];
    private readonly VkPipeline _composite;
    private readonly VkPipeline _compositeSky;
    private readonly Ring[] _rings = new Ring[Swapchain.FramesInFlight];
    private readonly int[] _bodyOf = new int[MaxViews];
    private bool _moonCasts;
    private readonly Record[] _views = new Record[MaxViews];
    private readonly float3[] _sunColor = new float3[MaxViews];
    private readonly SunAtCamera[] _sunAtCamera = new SunAtCamera[MaxViews];
    private GraphImages? _images;
    private int _preparedViews;
    private bool _disposed;

    public AtmospherePass(
        GpuDevice gpu, CompiledShader shader, CompiledShader skyObjectsShader, CompiledShader cloudsShader, CompiledShader cloudsNoiseShader, VkPipelineCache cache, ViewContent content,
        GraphResource scene, VkFormat sceneFormat, GraphResource depth, GraphResource skyView, GraphResource aerial, SkyRadiance radiance)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's atmosphere shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"atmosphere.slang's push constants take {shader.Layout.PushConstantBytes} bytes and AtmospherePass.Push {sizeof(Push)}: make the two layouts match.");
        }

        RequireFormat(gpu, TransmittanceFormat, VkFormatFeatureFlags.StorageImageBit | VkFormatFeatureFlags.SampledImageBit, "its transmittance table");
        RequireFormat(gpu, TableFormat, VkFormatFeatureFlags.StorageImageBit | VkFormatFeatureFlags.SampledImageBit | VkFormatFeatureFlags.SampledImageFilterLinearBit, "its other tables");
        RequireFormat(gpu, ViewPass.DepthFormat, VkFormatFeatureFlags.SampledImageBit, "reading depth");

        _gpu = gpu;
        _noPush = new Push { Atmosphere = gpu.Zeros, Views = gpu.Zeros, Sky = gpu.Zeros, AmbientOut = gpu.Zeros, Clouds = gpu.Zeros };
        _device = gpu.Device;
        _content = content;
        _scene = scene;
        _depth = depth;
        _radiance = radiance;
        SkyView = skyView;
        Aerial = aerial;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        _module = CreateModule(shader);
        _linear = CreateSampler(VkFilter.Linear);
        _nearest = CreateSampler(VkFilter.Nearest);

        // 0, 1: a body's tables as storage; 2, 3: the same, sampled; 4, 5: the per-View tables as storage; 6, 7: the
        // same, sampled; 8: depth; 9: the glow cube map; 10: the sky radiance image's mips as storage, one each; 11: the
        // same, sampled.
        var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
        for (var i = 0; i < Bindings; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i,
                DescriptorType = IsStorage(i) ? VkDescriptorType.StorageImage : VkDescriptorType.CombinedImageSampler,
                DescriptorCount = i == 10 ? SkyRadiance.Mips : 1,
                StageFlags = Stages,
            };
        }

        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = Bindings, Bindings = bindings };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;

        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, Size = (Brutal.ByteSize32)sizeof(Push) };
        // Set 0: a body's tables and the per-View tables; set 1: the clouds (AtmospherePass.Clouds.cs).
        var setLayouts = stackalloc VkDescriptorSetLayout[2];
        setLayouts[0] = setLayout;
        setLayouts[1] = CreateCloudSetLayout();
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 2, SetLayouts = setLayouts, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;

        var sizes = stackalloc VkDescriptorPoolSize[2];
        sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = (4 + SkyRadiance.Mips) * MaxBodies };
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 7 * MaxBodies };
        var poolInfo = new VkDescriptorPoolCreateInfo
        {
            Flags = VkDescriptorPoolCreateFlags.FreeDescriptorSetBit, MaxSets = MaxBodies, PoolSizeCount = 2, PoolSizes = sizes,
        };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;

        _transmittance = CreateCompute(cache, "transmittanceMain\0"u8);
        _multiScattering = CreateCompute(cache, "multiScatteringMain\0"u8);
        _skyView = CreateCompute(cache, "skyViewMain\0"u8);
        _aerial = CreateCompute(cache, "aerialMain\0"u8);
        _skyAmbient = CreateCompute(cache, "skyAmbientMain\0"u8);
        _skyMip = CreateCompute(cache, "skyMipMain\0"u8);
        for (var slot = 0; slot < _ambient.Length; slot++)
        {
            _ambient[slot] = CreateAmbient();
        }
        _composite = CreateGraphics(cache, sceneFormat, _module, "compositeVertex\0"u8, "compositeFragment\0"u8, SkyBlend.Haze);
        _compositeSky = CreateGraphics(cache, sceneFormat, _module, "compositeVertex\0"u8, "compositeSkyFragment\0"u8, SkyBlend.Behind);
        CreateSkyObjects(skyObjectsShader, cache, sceneFormat);
        CreateClouds(cloudsShader, cloudsNoiseShader);
        CreateCloudPipelines(cache);
    }

    // The per-View sky-view tables, 192 × (108 × MaxViews), RGBA16F.
    public GraphResource SkyView { get; }

    // The per-View froxels, (32 × MaxViews) × 32 × 32, RGBA16F.
    public GraphResource Aerial { get; }

    public static void RecordTables(in PassContext pass) => ((AtmospherePass)pass.State!).RecordTablesInto(pass);

    public static void RecordComposite(in PassContext pass) => ((AtmospherePass)pass.State!).RecordCompositeInto(pass);

    // What a white surface facing the sun shows in View v's meshes, in Scene Target units: the sun after the
    // Atmosphere's transmittance at the camera, over pi (Lambert), pre-exposed.
    public float3 SunColor(int view) => _sunColor[view];

    // The sun as View v's camera sees it, for the glare: its unit direction in the camera frame's axes and its
    // illuminance after the Atmosphere's transmittance, pre-exposed and not capped.
    public SunAtCamera Sun(int view) => _sunAtCamera[view];

    // The sun's altitude over View v's horizontal at its camera, in radians, from Prepare: what the shaders light level ground by.
    public double SunAltitude(int view) => Math.Asin(_views[view].Sun.X);

    // The two lights on View v's surfaces and its sky's local axes, from Prepare.
    public DirectLights Lights(int view) => _lights[view];

    // Where View v's AmbientLight is in the frame slot's buffer: the sky-ambient pass writes it before the Views pass.
    public ulong AmbientAddress(int slot, int view) => _ambient[slot].Address + (ulong)(view * sizeof(ViewPass.AmbientLight));

    // The frame slot's buffer of AmbientLights, for a test's readback.
    internal VkBuffer AmbientLights(int slot) => _ambient[slot].Buffer;

    // Creates the body's tables. They are built by the first Frame that draws them.
    public void Add(AtmosphereInstance instance)
    {
        if (_content.Atmospheres.Count >= MaxBodies)
        {
            throw new InvalidOperationException($"The renderer draws at most {MaxBodies} Atmospheres at once. Remove one that no View is near.");
        }

        var tables = new BodyTables(this);
        instance.Tables = tables;
        ForgetAnchors();
        if (_images is not null)
        {
            WriteViewTables(tables.Set, _images);
        }
    }

    // Destroys the body's tables. Rare: the GPU goes idle first, since Frames in flight may read them.
    public void Remove(AtmosphereInstance instance)
    {
        if (instance.Tables is { } tables)
        {
            _gpu.WaitIdle();
            tables.Dispose();
            instance.Tables = null;
            ForgetAnchors();
        }
    }

    // Points every body's descriptors at the graph's per-View tables and depth, once they are bound. The GPU is idle.
    public void Bind(GraphImages images)
    {
        _images = images;
        BindClouds(images);
        foreach (var atmosphere in _content.Atmospheres)
        {
            WriteViewTables(atmosphere.Tables!.Set, images);
        }
    }

    // The passes left the graph: its targets are no longer bound, so new bodies wait for the next Bind.
    public void Unbind() => _images = null;

    private const double LitFrom = 5_000;
    private const double LitTo = 40_000;

    // Before the Frame acquires its image: each View's Atmosphere (the nearest), its local axes, the sun and the light
    // its meshes get. A View that cannot be placed throws here.
    [HotPath]
    public void Prepare()
    {
        _preparedViews = 0;
        var views = _content.Views;
        if (views.Count > MaxViews)
        {
            throw new InvalidOperationException($"With an Atmosphere the renderer draws at most {MaxViews} Views; there are {views.Count}. Remove a View.");
        }

        var light = _content.Light;
        var exposure = _content.Exposure.Scale;
        for (var v = 0; v < views.Count; v++)
        {
            var camera = new CameraView(views[v].Camera, 1);
            var best = -1;
            var bestDistance = double.PositiveInfinity;
            var toCentre = default(double3);
            for (var b = 0; b < _content.Atmospheres.Count; b++)
            {
                var centre = _content.Atmospheres[b].Centre;
                var offset = _content.ToCamera(centre.Frame, camera.Frame).Apply(centre.Offset) - camera.Origin;
                var distance = Length(offset);
                if (distance < bestDistance)
                {
                    best = b;
                    bestDistance = distance;
                    toCentre = offset;
                }
            }

            if (best < 0)
            {
                throw new ArgumentException(
                    $"View {v}'s camera is at no finite distance from any Atmosphere's centre. Check the camera's and the Atmospheres' Universe Positions.",
                    nameof(views));
            }

            var atmosphere = _content.Atmospheres[best];
            var description = atmosphere.Description;
            var up = bestDistance > 0 ? toCentre * (-1 / bestDistance) : double3.UnitY;
            var sun = light.Frame == default ? light.Direction : _content.ToCamera(light.Frame, camera.Frame).ApplyDirection(light.Direction);
            var sunLength = Length(sun);
            sun = sunLength > 0 ? sun * (1 / sunLength) : up;
            var sunCosZenith = Math.Clamp(Dot(sun, up), -1, 1);

            // Local axes: z up, x towards the sun's azimuth (any horizontal axis when the sun stands at the zenith).
            var flat = sun - (up * sunCosZenith);
            var flatLength = Length(flat);
            var x = flatLength > 1e-9 ? flat * (1 / flatLength) : Perpendicular(up);
            var y = Cross(up, x);

            var altitude = Math.Max(0, bestDistance - description.GroundRadius);
            var illuminance = atmosphere.SunIlluminance * exposure;
            _bodyOf[v] = best;
            _views[v] = new Record
            {
                Radii = new float4((float)description.GroundRadius, (float)description.TopRadius, (float)altitude, 0),
                Sun = new float4((float)sunCosZenith, (float)illuminance, Largest, (float)exposure),
                LocalX = Narrow(x),
                LocalY = Narrow(y),
                LocalZ = Narrow(up),
            };
            Medium(description, ref _views[v]);

            PrepareSky(v, camera, x, y, up, sun, atmosphere.SunIlluminance, exposure);
            var radius = description.GroundRadius + altitude;
            var transmittance = SunTransmittance(description, radius, sunCosZenith);
            // What lights the surfaces: from high up it is the ground that shows, so its light has come through the air.
            var litRadius = description.GroundRadius + LitAltitude(altitude);
            var onSurfaces = litRadius == radius ? transmittance : SunTransmittance(description, litRadius, sunCosZenith);
            _sunColor[v] = Capped(onSurfaces * (illuminance / Math.PI));
            _sunAtCamera[v] = new SunAtCamera(sun, transmittance * illuminance);

            // The moon as a second light: its illuminance after transmittance, as its disc's, with its multiplier.
            var toMoon = default(double3);
            var moonColor = default(float3);
            var moonCosZenith = 0.0;
            if (_content.SkyObjects.Moon is { } moon && _content.SkyObjects.Brightness.Moonlight > 0)
            {
                toMoon = moon.Frame == default ? moon.Direction : _content.ToCamera(moon.Frame, camera.Frame).ApplyDirection(moon.Direction);
                toMoon *= 1 / Length(toMoon);
                moonCosZenith = Math.Clamp(Dot(toMoon, up), -1, 1);
                var moonIlluminance = MoonIlluminance(atmosphere.SunIlluminance, moon, Math.Acos(Math.Clamp(-Dot(sun, toMoon), -1, 1)));
                moonColor = Capped(SunTransmittance(description, litRadius, moonCosZenith) * (moonIlluminance * _content.SkyObjects.Brightness.Moonlight * exposure / Math.PI));
            }

            _lights[v] = new DirectLights(sun, _sunColor[v], 1, toMoon, moonColor, x, y, up);
            var level = (Widen(_sunColor[v]) * Math.Max(0, sunCosZenith)) + (Widen(moonColor) * Math.Max(0, moonCosZenith));
            var floor = NightFloor * _content.SkyObjects.Brightness.Airglow * exposure / Math.PI;
            _views[v].Ambient = Narrow(level, floor);
        }

        _preparedViews = views.Count;
        PickCaster(views.Count);
        EnsureCloudTiles(views.Count);
        EnsureFlatField();
    }

    // View v's body, and its camera's altitude above that body's ground radius in metres, after Prepare.
    internal (AtmosphereInstance Body, float Altitude) BodyAt(int view) => (_content.Atmospheres[_bodyOf[view]], _views[view].Radii.Z);

    // The altitude whose sun and moon light the surfaces of a View: the camera's while it is near them, sinking to the ground
    // as it rises past them.
    private static double LitAltitude(double altitude) =>
        altitude <= LitFrom ? altitude : altitude * (1 - SmoothStep(LitFrom, LitTo, altitude));

    // The light that casts the shadows: the stronger of the sun and the moon in the first View, after transmittance.
    // Its shadow fades out as the other nears it, from twice the other's light to as much, where the two cross in
    // twilight, so the swap shows no step. The other takes over only once it is CasterMargin times as strong, so a
    // ratio near 1 does not swap the caster, and redraw every cascade, each Frame; its shadow is still faded out then.
    [HotPath]
    private void PickCaster(int views)
    {
        if (views == 0)
        {
            return;
        }

        var sun = Luminance(_lights[0].CasterColor);
        var moon = Luminance(_lights[0].SecondColor);
        var moonCasts = _moonCasts ? moon * CasterMargin >= sun : moon > sun * CasterMargin;
        _moonCasts = moonCasts;
        var ratio = moonCasts ? moon / Math.Max(sun, 1e-30) : sun / Math.Max(moon, 1e-30);
        var t = Math.Clamp(ratio - 1, 0, 1);
        var strength = (float)(t * t * (3 - (2 * t)));
        for (var v = 0; v < views; v++)
        {
            var l = _lights[v];
            _lights[v] = moonCasts
                ? new DirectLights(l.Second, l.SecondColor, strength, l.Caster, l.CasterColor, l.LocalX, l.LocalY, l.Up)
                : l with { Strength = strength };
        }
    }

    // The moon's whole illuminance on the observer before the Atmosphere, as its disc's splat sums it: the sunlit part
    // and the earthshine on its night side.
    private static double MoonIlluminance(double sunIlluminance, in SkyMoon moon, double phase)
    {
        var size = Math.Sin(moon.AngularRadius);
        var earthshine = SkyObjectLight.EarthshineIlluminance(sunIlluminance, moon.HomeAlbedo, moon.HomeAngularRadius, phase) * 2 * moon.Albedo / Math.PI;
        return SkyObjectLight.MoonIlluminance(sunIlluminance, moon.Albedo, moon.AngularRadius, phase) + (earthshine * Math.PI * size * size / 2);
    }

    // A light's colour in Scene Target units, scaled by one factor below the cap, so a light past it keeps its colour.
    private static float3 Capped(double3 lit)
    {
        var brightest = Math.Max(lit.X, Math.Max(lit.Y, lit.Z));
        var scale = brightest > Largest ? Largest / brightest : 1;
        return new float3((float)(lit.X * scale), (float)(lit.Y * scale), (float)(lit.Z * scale));
    }

    private static double3 Widen(float3 v) => new(v.X, v.Y, v.Z);

    private static double Luminance(float3 v) => (0.2126 * v.X) + (0.7152 * v.Y) + (0.0722 * v.Z);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var ring in _rings)
        {
            if (!ring.Buffer.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(ring.Buffer, ring.Memory);
            }
        }

        foreach (var atmosphere in _content.Atmospheres)
        {
            atmosphere.Tables?.Dispose();
            atmosphere.Tables = null;
        }

        DisposeSkyObjects();
        DisposeClouds();

        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyPipeline.Invoke(handle, _composite, null);
        table.vkDestroyPipeline.Invoke(handle, _compositeSky, null);
        table.vkDestroyPipeline.Invoke(handle, _aerial, null);
        table.vkDestroyPipeline.Invoke(handle, _skyAmbient, null);
        table.vkDestroyPipeline.Invoke(handle, _skyMip, null);
        foreach (var buffer in _ambient)
        {
            _gpu.Allocator.DestroyBuffer(buffer.Buffer, buffer.Memory);
        }
        table.vkDestroyPipeline.Invoke(handle, _skyView, null);
        table.vkDestroyPipeline.Invoke(handle, _multiScattering, null);
        table.vkDestroyPipeline.Invoke(handle, _transmittance, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _nearest, null);
        table.vkDestroySampler.Invoke(handle, _linear, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    // The sun's transmittance from a point at radius to the top, per channel; zero when the ground hides the sun.
    [HotPath]
    internal static double3 SunTransmittance(Universe.Atmospheres.AtmosphereDesc description, double radius, double sunCosZenith)
    {
        var sinZenith = Math.Sqrt(Math.Max(0, 1 - (sunCosZenith * sunCosZenith)));
        if (sunCosZenith < 0 && radius * sinZenith <= description.GroundRadius)
        {
            return default;
        }

        var depth = AtmosphereReference.OpticalDepthToTop(description, Math.Min(radius, description.TopRadius), sunCosZenith, AtmosphereReference.TransmittanceSteps);
        return new double3(Math.Exp(-depth.X), Math.Exp(-depth.Y), Math.Exp(-depth.Z));
    }

    [HotPath]
    private void RecordTablesInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var bodies = _content.Atmospheres.Count;
        var views = _preparedViews;
        ref var ring = ref _rings[pass.Slot];
        if (ring.Records < views + bodies)
        {
            // The slot's previous Frame has finished (its fence was waited on before acquire), so its ring is free.
            if (!ring.Buffer.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(ring.Buffer, ring.Memory);
            }

            ring = CreateRing(Math.Max(MaxViews + 4, (views + bodies) * 2));
        }

        // Views first, then bodies; the composite reads the Views' records too.
        var size = pass.Images.Size(_scene);
        var records = (Record*)ring.Mapped;
        for (var v = 0; v < views; v++)
        {
            var view = _content.Views[v];
            var (offset, area) = view.Area.Pixels(size);
            var camera = new CameraView(view.Camera, area.X / (double)area.Y);
            var record = _views[v];
            record.View0 = new float4(camera.ViewRow0, 0);
            record.View1 = new float4(camera.ViewRow1, 0);
            record.View2 = new float4(camera.ViewRow2, 0);
            record.Projection = camera.Projection;
            record.Area = new float4(offset.X, offset.Y, area.X, area.Y);
            records[v] = record;
        }

        for (var b = 0; b < bodies; b++)
        {
            var description = _content.Atmospheres[b].Description;
            var record = new Record { Radii = new float4((float)description.GroundRadius, (float)description.TopRadius, 0, 0) };
            Medium(description, ref record);
            records[views + b] = record;
        }

        GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)((views + bodies) * sizeof(Record))), "vmaFlushAllocation");

        for (var b = 0; b < bodies; b++)
        {
            var atmosphere = _content.Atmospheres[b];
            var tables = atmosphere.Tables!;
            if (tables.BuiltVersion != atmosphere.Version)
            {
                BuildTables(commands, tables, ring.Address + (ulong)((views + b) * sizeof(Record)));
                tables.BuiltVersion = atmosphere.Version;
            }
        }

        var bound = -1;
        for (var v = 0; v < views; v++)
        {
            if (v > 0)
            {
                // Each View writes its own tile, but the two images are shared: order the writes.
                Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderStorageWriteBit);
            }

            if (_bodyOf[v] != bound)
            {
                var set = _content.Atmospheres[_bodyOf[v]].Tables!.Set;
                table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
                bound = _bodyOf[v];
            }

            var push = _noPush with { Atmosphere = ring.Address + (ulong)(v * sizeof(Record)), Views = ring.Address, View = (uint)v, ViewCount = (uint)views };
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _skyView);
            table.vkCmdDispatch.Invoke(commands, SkyViewGroupsX, SkyViewGroupsY, 1);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _aerial);
            table.vkCmdDispatch.Invoke(commands, AerialGroups, AerialGroups, 1);
        }

        RecordSkyLight(commands, ring.Address, views, pass.Slot);
    }

    // Each View's sky light from its finished sky-view table, then the radiance image's mips from the tables. Any body's
    // set names the per-View tables and the image, so the one bound last serves. The image may still be sampled by the
    // last Frame's Views pass: the first barrier waits for that too.
    [HotPath]
    private void RecordSkyLight(VkCommandBuffer commands, ulong records, int views, int slot)
    {
        ref var table = ref _device.PInvoke;
        _radiance.EnsureReady(commands);
        var start = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &start };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var push = _noPush with { Views = records, ViewCount = (uint)views, AmbientOut = _ambient[slot].Address };
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _skyAmbient);
        for (var v = 0; v < views; v++)
        {
            push.Atmosphere = records + (ulong)(v * sizeof(Record));
            push.View = (uint)v;
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);
            table.vkCmdDispatch.Invoke(commands, 1, 1, 1);
        }

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _skyMip);
        for (var mip = 0; mip < SkyRadiance.Mips; mip++)
        {
            if (mip > 0)
            {
                Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderSampledReadBit);
            }

            push.Mip = (uint)mip;
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);
            var width = Math.Max(1, SkyRadiance.Width >> mip);
            var height = Math.Max(1, SkyRadiance.Height >> mip);
            table.vkCmdDispatch.Invoke(commands, (width + 7) / 8, (height + 7) / 8, views);
        }

        // The Views pass reads both from its vertex and fragment shaders, terrain's culls from compute.
        var done = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderSampledReadBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &done };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    // A body's tables: transmittance, then multi-scattering from it. Both stay in GENERAL.
    [HotPath]
    private void BuildTables(VkCommandBuffer commands, BodyTables tables, ulong record)
    {
        ref var table = ref _device.PInvoke;

        // Earlier Frames' sky-view and froxel passes may still read the old tables: wait for them, then write.
        var barriers = stackalloc VkImageMemoryBarrier2[2];
        var oldLayout = tables.BuiltVersion == BodyTables.NeverBuilt ? VkImageLayout.Undefined : VkImageLayout.General;
        for (var i = 0; i < 2; i++)
        {
            barriers[i] = new VkImageMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
                DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
                DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit,
                OldLayout = oldLayout,
                NewLayout = VkImageLayout.General,
                SrcQueueFamilyIndex = -1,
                DstQueueFamilyIndex = -1,
                Image = i == 0 ? tables.Transmittance.Image : tables.MultiScattering.Image,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            };
        }

        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 2, ImageMemoryBarriers = barriers };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var set = tables.Set;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        var push = _noPush with { Atmosphere = record, Views = record };
        _gpu.CheckAddresses(push);
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _transmittance);
        table.vkCmdDispatch.Invoke(commands, AtmosphereReference.TransmittanceWidth / 8, AtmosphereReference.TransmittanceHeight / 8, 1);
        Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _multiScattering);
        table.vkCmdDispatch.Invoke(commands, AtmosphereReference.MultiScatteringSize / 8, AtmosphereReference.MultiScatteringSize / 8, 1);
        Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageWriteBit);
    }

    [HotPath]
    private void Barrier(VkCommandBuffer commands, VkAccessFlags2 source, VkAccessFlags2 destination)
    {
        var barrier = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = source,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit, DstAccessMask = destination,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    [HotPath]
    private void RecordCompositeInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var size = pass.Images.Size(_scene);
        var ring = _rings[pass.Slot];
        RecordFlatClouds(commands, pass.Slot, ring.Address);
        var color = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_scene),
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(size.X, size.Y) },
            LayerCount = 1,
            ColorAttachmentCount = 1,
            ColorAttachments = &color,
        };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        var clouds = CloudSet;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 1, 1, &clouds, 0, null);
        var bound = -1;
        for (var v = 0; v < _preparedViews; v++)
        {
            var (offset, area) = _content.Views[v].Area.Pixels(size);
            var viewport = new VkViewport { X = offset.X, Y = offset.Y, Width = area.X, Height = area.Y, MinDepth = 0, MaxDepth = 1 };
            var scissor = new VkRect2D { Offset = new VkOffset2D { X = offset.X, Y = offset.Y }, Extent = new VkExtent2D(area.X, area.Y) };
            table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
            table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
            if (_bodyOf[v] != bound)
            {
                var set = _content.Atmospheres[_bodyOf[v]].Tables!.Set;
                table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);
                bound = _bodyOf[v];
            }

            var push = _noPush with
            {
                Atmosphere = ring.Address + (ulong)(v * sizeof(Record)), Views = ring.Address, View = (uint)v, ViewCount = (uint)_preparedViews,
                Clouds = CloudAddress(pass.Slot),
            };
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);

            // The haze over the surfaces first, then the sky behind them, which the haze must not dim.
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _composite);
            table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _compositeSky);
            table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
        }

        table.vkCmdEndRendering.Invoke(commands);
    }

    private void WriteViewTables(VkDescriptorSet set, GraphImages images)
    {
        var infos = stackalloc VkDescriptorImageInfo[5];
        infos[0] = new VkDescriptorImageInfo { ImageView = images.View(SkyView), ImageLayout = VkImageLayout.General };
        infos[1] = new VkDescriptorImageInfo { ImageView = images.View(Aerial), ImageLayout = VkImageLayout.General };
        infos[2] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = images.View(SkyView), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[3] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = images.View(Aerial), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[4] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = images.SampledView(_depth), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        Write(set, 4, infos, 5);
    }

    private static bool IsStorage(int binding) => binding is 0 or 1 or 4 or 5 or 10;

    // Points a body's set at the sky radiance image: each mip to write, and all of them to read.
    private void WriteRadiance(VkDescriptorSet set)
    {
        var infos = stackalloc VkDescriptorImageInfo[SkyRadiance.Mips + 1];
        for (var mip = 0; mip < SkyRadiance.Mips; mip++)
        {
            infos[mip] = new VkDescriptorImageInfo { ImageView = _radiance.Mip(mip), ImageLayout = VkImageLayout.General };
        }

        infos[SkyRadiance.Mips] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = _radiance.Sampled, ImageLayout = VkImageLayout.General };
        var writes = stackalloc VkWriteDescriptorSet[2];
        writes[0] = new VkWriteDescriptorSet
        {
            DstSet = set, DstBinding = 10, DescriptorCount = SkyRadiance.Mips, DescriptorType = VkDescriptorType.StorageImage, ImageInfo = infos,
        };
        writes[1] = new VkWriteDescriptorSet
        {
            DstSet = set, DstBinding = 11, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = infos + SkyRadiance.Mips,
        };
        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 2, writes, 0, null);
    }

    // Writes count descriptors from binding first on: storage images at 0, 1, 4 and 5, sampled ones elsewhere (to 9).
    private void Write(VkDescriptorSet set, int first, VkDescriptorImageInfo* infos, int count)
    {
        var writes = stackalloc VkWriteDescriptorSet[count];
        for (var i = 0; i < count; i++)
        {
            var binding = first + i;
            writes[i] = new VkWriteDescriptorSet
            {
                DstSet = set,
                DstBinding = binding,
                DescriptorCount = 1,
                DescriptorType = IsStorage(binding) ? VkDescriptorType.StorageImage : VkDescriptorType.CombinedImageSampler,
                ImageInfo = infos + i,
            };
        }

        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, count, writes, 0, null);
    }

    private static void Medium(Universe.Atmospheres.AtmosphereDesc d, ref Record record)
    {
        record.Rayleigh = Narrow(d.RayleighScattering, d.RayleighScaleHeight);
        record.Mie = Narrow(d.MieScattering, d.MieScaleHeight);
        record.MieAbsorption = Narrow(d.MieAbsorption, d.MiePhaseG);
        record.Absorber = Narrow(d.AbsorberAbsorption);
        record.AbsorberLayer = new float4((float)d.AbsorberLayer.PeakAltitude, (float)d.AbsorberLayer.HalfWidth, 0, 0);
        record.GroundAlbedo = Narrow(d.GroundAlbedo);
    }

    private static void RequireFormat(GpuDevice gpu, VkFormat format, VkFormatFeatureFlags needed, string use)
    {
        var properties = default(VkFormatProperties);
        gpu.Physical.PInvoke.vkGetPhysicalDeviceFormatProperties.Invoke(gpu.Physical.Handle, format, &properties);
        if ((properties.OptimalTilingFeatures & needed) != needed)
        {
            throw new NotSupportedException($"{gpu.Info.Name} lacks {needed} for {format}, which the Atmosphere needs for {use}.");
        }
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 a) => Math.Sqrt(Dot(a, a));

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Perpendicular(double3 up)
    {
        var other = Math.Abs(up.X) < 0.9 ? double3.UnitX : double3.UnitY;
        var x = Cross(other, up);
        return x * (1 / Length(x));
    }

    private static float4 Narrow(double3 value, double w = 0) => new((float)value.X, (float)value.Y, (float)value.Z, (float)w);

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

    private VkSampler CreateSampler(VkFilter filter, VkSamplerAddressMode address = VkSamplerAddressMode.ClampToEdge)
    {
        var info = new VkSamplerCreateInfo
        {
            MagFilter = filter,
            MinFilter = filter,
            MipmapMode = VkSamplerMipmapMode.Nearest,
            AddressModeU = address,
            AddressModeV = address,
            AddressModeW = address,
        };
        VkSampler sampler;
        GpuDevice.Check(_device.PInvoke.vkCreateSampler.Invoke(_device.Handle, &info, null, &sampler), "vkCreateSampler");
        return sampler;
    }

    private VkPipeline CreateCompute(VkPipelineCache cache, ReadOnlySpan<byte> entryPoint) => CreateCompute(cache, _module, entryPoint);

    private VkPipeline CreateCompute(VkPipelineCache cache, VkShaderModule module, ReadOnlySpan<byte> entryPoint)
    {
        fixed (byte* name = entryPoint)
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

    // A full-screen or instanced draw into the Scene Target, whose alpha is the share of each pixel a surface covers
    // (Renderer.ClearColor): 1 on a surface, 0 on the sky, between at an edge under MSAA. Every draw keeps it.
    private VkPipeline CreateGraphics(VkPipelineCache cache, VkFormat sceneFormat, VkShaderModule module, ReadOnlySpan<byte> vertexName, ReadOnlySpan<byte> fragmentName, SkyBlend mode)
    {
        fixed (byte* vertex = vertexName)
        fixed (byte* fragment = fragmentName)
        {
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = module, Name = vertex };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = module, Name = fragment };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo();
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = VkPolygonMode.Fill, CullMode = VkCullModeFlags.None, FrontFace = VkFrontFace.CounterClockwise, LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };

            // Haze: colour = src * dst.alpha + dst * src.alpha, the surfaces' share of the haze's light and T of their own.
            // Behind: colour = src * (1 - dst.alpha) + dst, the sky's share of the sky's light.
            var blendAttachment = new VkPipelineColorBlendAttachmentState
            {
                BlendEnable = true,
                SrcColorBlendFactor = mode == SkyBlend.Haze ? VkBlendFactor.DstAlpha : VkBlendFactor.OneMinusDstAlpha,
                DstColorBlendFactor = mode == SkyBlend.Haze ? VkBlendFactor.SrcAlpha : VkBlendFactor.One,
                ColorBlendOp = VkBlendOp.Add,
                SrcAlphaBlendFactor = VkBlendFactor.Zero,
                DstAlphaBlendFactor = VkBlendFactor.One,
                AlphaBlendOp = VkBlendOp.Add,
                ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 1, Attachments = &blendAttachment };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };
            var rendering = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 1, ColorAttachmentFormats = &sceneFormat };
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
                ColorBlendState = &blend,
                DynamicState = &dynamic,
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateGraphicsPipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
            return pipeline;
        }
    }

    private Ring CreateRing(int records)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)(records * sizeof(Record)),
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new Ring(buffer, memory, (byte*)allocated.PMappedData, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), records);
    }

    // atmosphere.slang's Atmosphere record.
    [StructLayout(LayoutKind.Sequential)]
    private struct Record
    {
        public float4 Rayleigh;
        public float4 Mie;
        public float4 MieAbsorption;
        public float4 Absorber;
        public float4 AbsorberLayer;
        public float4 GroundAlbedo;
        public float4 Radii;
        public float4 Sun;
        public float4 LocalX;
        public float4 LocalY;
        public float4 LocalZ;
        public float4 View0;
        public float4 View1;
        public float4 View2;
        public float4 Projection;
        public float4 Area;
        public float4 Ambient;
    }

    // atmosphere.slang's push constants.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push : IAddressRecord
    {
        public ulong Atmosphere;
        public ulong Views;
        public uint View;
        public uint ViewCount;
        public ulong Sky;
        public ulong AmbientOut;
        public uint Mip;
        public uint Pad;
        public ulong Clouds;

        public readonly string? NullAddress =>
            Atmosphere == 0 ? nameof(Atmosphere) :
            Views == 0 ? nameof(Views) :
            Sky == 0 ? nameof(Sky) :
            AmbientOut == 0 ? nameof(AmbientOut) :
            Clouds == 0 ? nameof(Clouds) : null;
    }

    // One frame slot's AmbientLights, a View each, written and read on the GPU only.
    private readonly record struct AmbientBuffer(VkBuffer Buffer, VmaAllocation Memory, ulong Address);

    private AmbientBuffer CreateAmbient()
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)(MaxViews * sizeof(ViewPass.AmbientLight)),
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit | VkBufferUsageFlags.TransferSrcBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out _), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new AmbientBuffer(buffer, memory, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address));
    }

    private readonly struct Ring(VkBuffer buffer, VmaAllocation memory, byte* mapped, ulong address, int records)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public ulong Address { get; } = address;

        public int Records { get; } = records;
    }

    // One body's transmittance and multi-scattering tables and its descriptor set.
    internal sealed class BodyTables : IDisposable
    {
        public const int NeverBuilt = int.MinValue;

        private readonly AtmospherePass _pass;

        public BodyTables(AtmospherePass pass)
        {
            _pass = pass;
            Transmittance = pass.CreateImage(TransmittanceFormat, AtmosphereReference.TransmittanceWidth, AtmosphereReference.TransmittanceHeight);
            MultiScattering = pass.CreateImage(TableFormat, AtmosphereReference.MultiScatteringSize, AtmosphereReference.MultiScatteringSize);
            var layout = pass._setLayout;
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pass._pool, DescriptorSetCount = 1, SetLayouts = &layout };
            VkDescriptorSet set;
            GpuDevice.Check(pass._device.PInvoke.vkAllocateDescriptorSets.Invoke(pass._device.Handle, &allocate, &set), "vkAllocateDescriptorSets");
            Set = set;

            // Both tables stay in GENERAL, written and read; the nearest sampler, since RGBA32F need not filter.
            var infos = stackalloc VkDescriptorImageInfo[4];
            infos[0] = new VkDescriptorImageInfo { ImageView = Transmittance.View, ImageLayout = VkImageLayout.General };
            infos[1] = new VkDescriptorImageInfo { ImageView = MultiScattering.View, ImageLayout = VkImageLayout.General };
            infos[2] = new VkDescriptorImageInfo { Sampler = pass._nearest, ImageView = Transmittance.View, ImageLayout = VkImageLayout.General };
            infos[3] = new VkDescriptorImageInfo { Sampler = pass._linear, ImageView = MultiScattering.View, ImageLayout = VkImageLayout.General };
            pass.Write(set, 0, infos, 4);
            pass.WriteGlow(set);
            pass.WriteRadiance(set);
        }

        public OwnedImage Transmittance { get; }

        public OwnedImage MultiScattering { get; }

        public VkDescriptorSet Set { get; }

        // The AtmosphereInstance.Version the tables hold.
        public int BuiltVersion { get; set; } = NeverBuilt;

        public void Dispose()
        {
            var set = Set;
            _pass._device.PInvoke.vkFreeDescriptorSets.Invoke(_pass._device.Handle, _pass._pool, 1, &set);
            _pass.Destroy(Transmittance);
            _pass.Destroy(MultiScattering);
        }
    }

    internal readonly record struct SunAtCamera(double3 Direction, double3 Illuminance);

    // The two directional lights on a View's surfaces, in the camera frame's axes: the one that casts the shadows, its
    // colour (a white Lambertian's response, pre-exposed) and how much of its shadow shows; the other, unshadowed, zero
    // colour for none; and the sky's local axes, x towards the sun's azimuth and up.
    internal readonly record struct DirectLights(
        double3 Caster, float3 CasterColor, float Strength, double3 Second, float3 SecondColor, double3 LocalX, double3 LocalY, double3 Up);

    internal readonly record struct OwnedImage(VkImage Image, VkImageView View, VmaAllocation Memory);

    private OwnedImage CreateImage(VkFormat format, int width, int height, int depth = 1)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = depth > 1 ? VkImageType._3D : VkImageType._2D,
            Format = format,
            Extent = new VkExtent3D(width, height, depth),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferSrcBit | VkImageUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        var view = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = depth > 1 ? VkImageViewType._3D : VkImageViewType._2D,
                Format = format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        return new OwnedImage(image, view, memory);
    }

    private void Destroy(in OwnedImage image)
    {
        _device.DestroyImageView(image.View, null);
        _gpu.Allocator.DestroyImage(image.Image, image.Memory);
    }
}

// How an Atmosphere's draw blends into the Scene Target (AtmospherePass.CreateGraphics).
internal enum SkyBlend
{
    // The haze over the surfaces: in-scattered light by their share of the pixel, their own light by the transmittance.
    Haze,

    // The sky and the bodies in it, by the share of the pixel no surface covers.
    Behind,
}
