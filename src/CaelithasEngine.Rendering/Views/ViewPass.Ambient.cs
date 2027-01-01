using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// The Views' sky ambient beyond the Atmosphere's harmonics (docs/design/sky-ambient.md): GTAO recorded between each
// View's depth pre-pass and its shading, which reads it in the same Frame, and the canopy map's rows; and the sun's
// contact shadows (docs/design/contact-shadows.md), recorded in the same window over the same depth.
internal sealed unsafe partial class ViewPass
{
    private readonly AmbientOcclusion _occlusion = null!;

    // This Frame's depth target's sampled view, the thin G-buffer's normal target and whether both are resolved from
    // MSAA, for each View's GTAO.
    private VkImageView _occlusionDepthView;
    private VkImage _occlusionNormals;
    private VkImageView _occlusionNormalsView;
    private VkImage _occlusionMotion;
    private VkImageView _occlusionMotionView;
    private VkImage _contactMaterials;
    private VkImageView _contactMaterialsView;
    private bool _occlusionResolved;
    private OcclusionView[] _occlusionViews = [];
    private bool _occlusionThisFrame;
    private readonly ContactShadows _contact = null!;
    private readonly Lights.LocalLights _lights = null!;

    // Whether a View took a local light in the last Frame drawn: then a night is exposed for what it lights.
    public bool HasLocalLight => _lights.Any;

    // Whether View v's ViewConstants.localLights names any this Frame.
    public bool HasLocalLightIn(int v) => _lights.In(v);

    // LocalLights.Veil, of the Frame drawn last.
    public double LightVeil => _lights.Veil;
    private ContactView[] _contactViews = [];
    private int _contactSteps;

    // The contact shadows' image and this Frame's steps, for tests.
    internal ContactShadows Contact => _contact;

    internal int ContactSteps => _contactSteps;

    // GTAO's passes, for tests.
    internal AmbientOcclusion Occlusion => _occlusion;

    // In Prepare: whether GTAO runs this Frame, and how many steps contact shadows take, 0 for none: none without sun
    // shadows or with the setting off.
    [HotPath]
    private void PrepareOcclusion()
    {
        _occlusionThisFrame = _content.Occlusion != OcclusionQuality.Off;
        _contactSteps = _content.ContactShadows ? ContactShadows.StepsFor(_content.Shadows, _gpu.Info.Kind == Devices.DeviceKind.Cpu) : 0;
        if (_occlusionViews.Length < _lighting.Length)
        {
            Array.Resize(ref _occlusionViews, _lighting.Length);
            Array.Resize(ref _contactViews, _lighting.Length);
        }
    }

    // In Prepare: the canopy map's centre from the first View's camera, and every View's rows into it.
    [HotPath]
    private void PrepareCanopy()
    {
        var canopy = _content.Canopy;
        var views = _content.Views;
        var layer = canopy?.Layer;
        if (canopy is null || layer is null || views.Count == 0)
        {
            for (var v = 0; v < views.Count; v++)
            {
                _lighting[v].CanopyInfo = default;
            }

            return;
        }

        var centre = layer.Centre;
        var first = new CameraView(views[0].Camera, 1);
        var point = _content.ToCamera(first.Frame, centre.Frame).Apply(first.Origin) - centre.Offset;
        canopy.Prepare(point);
        var (mapCentre, east, north, up) = canopy.Frame;
        var drawn = canopy.Drawn || canopy.NodeCount > 0;
        for (var v = 0; v < views.Count; v++)
        {
            ref var lighting = ref _lighting[v];
            if (!drawn)
            {
                lighting.CanopyInfo = default;
                continue;
            }

            // A point p in view axes is at origin + V^T p in the camera's frame; the map's coordinates are its axes'
            // dot products with that less the map's centre, in texels across and metres up.
            var camera = new CameraView(views[v].Camera, 1);
            var toCamera = _content.ToCamera(centre.Frame, camera.Frame);
            var centreInCamera = toCamera.Apply(centre.Offset + mapCentre);
            var from = camera.Origin - centreInCamera;
            lighting.Canopy0 = Row(camera, toCamera.ApplyDirection(east), from, 1 / Canopy.Texel, Canopy.Side * 0.5);
            lighting.Canopy1 = Row(camera, toCamera.ApplyDirection(north), from, 1 / Canopy.Texel, Canopy.Side * 0.5);
            lighting.Canopy2 = Row(camera, toCamera.ApplyDirection(up), from, 1, 0);
            lighting.CanopyInfo = new float4(1, Canopy.Side, Canopy.EdgeTexels, 0);
        }
    }

    // In Prepare: the Ground Cover map's centre from the first View's camera and the grass's drawn Nodes, and every
    // View's rows into it, and into the last anchor's while a new one fades in.
    [HotPath]
    private void PrepareGroundCover()
    {
        var cover = _content.GroundCover;
        var grass = _content.Grass;
        var views = _content.Views;
        var drawn = grass is { HasNodes: true } ? grass.Drawn : null;
        // The blades' far distance, where the ground takes over from them; 0 while none draw.
        var far = grass is { HasNodes: true } ? grass.Distances.Far : 0;
        var leafFar = grass is { HasNodes: true } ? grass.Cards.LeafFar : 0;
        var none = new float4(1, 0, far, leafFar);
        if (cover is null || drawn is null || views.Count == 0)
        {
            cover?.Forget();
            for (var v = 0; v < views.Count; v++)
            {
                _lighting[v].GroundCoverInfo = default;
                _lighting[v].GroundCoverFade = none;
            }

            return;
        }

        var centre = drawn[0].Layer!.Centre;
        var first = new CameraView(views[0].Camera, 1);
        var point = _content.ToCamera(first.Frame, centre.Frame).Apply(first.Origin) - centre.Offset;
        cover.Prepare(point, drawn, drawn[0].Layer!, _content.Time, grass?.Cards.FlowerRho ?? CardDistances.Of(ScatterQuality.High).FlowerRho);
        var current = cover.Current;
        var previous = cover.Previous;
        var fade = cover.Fade;
        for (var v = 0; v < views.Count; v++)
        {
            ref var lighting = ref _lighting[v];
            if (!cover.Drawn && !cover.Pending)
            {
                lighting.GroundCoverInfo = default;
                lighting.GroundCoverFade = none;
                continue;
            }

            var camera = new CameraView(views[v].Camera, 1);
            var toCamera = _content.ToCamera(centre.Frame, camera.Frame);
            var from = camera.Origin - toCamera.Apply(centre.Offset + current.Centre);
            lighting.GroundCover0 = Row(camera, toCamera.ApplyDirection(current.East), from, 1 / GroundCover.Texel, GroundCover.Side * 0.5);
            lighting.GroundCover1 = Row(camera, toCamera.ApplyDirection(current.North), from, 1 / GroundCover.Texel, GroundCover.Side * 0.5);
            var before = camera.Origin - toCamera.Apply(centre.Offset + previous.Centre);
            lighting.GroundCover2 = fade < 1 ? Row(camera, toCamera.ApplyDirection(previous.East), before, 1 / GroundCover.Texel, GroundCover.Side * 0.5) : default;
            lighting.GroundCover3 = fade < 1 ? Row(camera, toCamera.ApplyDirection(previous.North), before, 1 / GroundCover.Texel, GroundCover.Side * 0.5) : default;
            lighting.GroundCoverInfo = new float4(1, GroundCover.Side, GroundCover.EdgeTexels, current.Layer);
            lighting.GroundCoverFade = new float4(fade, previous.Layer, far, leafFar);
            lighting.GroundCoverShift = new float4(current.Shift.X, current.Shift.Y, previous.Shift.X, previous.Shift.Y);
        }
    }

    // One of the canopy map's rows: axis turned into view axes and scaled, its offset at the camera.
    private static float4 Row(in CameraView camera, double3 axis, double3 from, double scale, double add)
    {
        var inView = camera.Direction(FrameTransform.Identity, axis);
        var w = (((axis.X * from.X) + (axis.Y * from.Y) + (axis.Z * from.Z)) * scale) + add;
        return new float4(inView * (float)scale, (float)w);
    }

    // In the cull pass, before any receiver reads set 1: GTAO's images for this target, every image the set names out of
    // UNDEFINED, the canopy map redrawn if it moved, and the set's images for this Frame. The Ground Cover map draws in
    // its own pass before this one, so its cost is timed apart.
    [HotPath]
    private void RecordAmbientParts(VkCommandBuffer commands, int slot, int2 target)
    {
        _occlusion.Match(target, _occlusionThisFrame && _content.TemporalAa);
        _occlusion.EnsureReady(commands);
        _contact.Match(target);
        _contact.EnsureReady(commands);
        var sky = _content.SkyRadiance!;
        sky.EnsureReady(commands);
        var canopy = _content.Canopy!;
        canopy.Record(commands, slot);
        var cover = _content.GroundCover!;
        _shadowMaps.Use(new ReceiverImages(
            sky.Sampled, sky.Sampler, _occlusion.Result, _occlusion.Depth, _occlusion.Sampler, canopy.Map, canopy.Sampler, _occlusion.Generation,
            _contact.Result, _contact.Generation, _content.Atmosphere?.CloudShadowView ?? canopy.Map, cover.Sward, cover.Ground, cover.Sampler, _lights.Cells, _lights.List(slot),
            _localMaps.Cubes, _localMaps.Sampler, _localMaps.Generation));
    }

    // In WriteRing, for View v over this area: the half-resolution texels its GTAO writes this Frame, which its shading
    // reads, or none while GTAO is off.
    [HotPath]
    private void WriteOcclusionArea(int v, in CameraView camera, int2 offset, int2 size)
    {
        ref var lighting = ref _lighting[v];
        if (!_occlusionThisFrame)
        {
            lighting.OcclusionArea = default;
            return;
        }

        var half = AmbientOcclusion.HalfOf(size);
        var area = new int4(offset.X / 2, offset.Y / 2, half.X, half.Y);
        lighting.OcclusionArea = new float4(area.X, area.Y, area.Z, area.W);
        var projection = camera.Projection;
        _occlusionViews[v] = new OcclusionView(area, new int4(offset.X, offset.Y, size.X, size.Y), new float4(projection.X, projection.Y, projection.Z, 0), -1, v, _frame, false, default);
    }

    // In WriteRing, for View v over this area: the pixels its contact shadows write this Frame, which its shading
    // reads, or none while they are off or its casting light shows no shadow (night's cross-fade); its march without
    // TAA, whose jitter and phase WriteTemporal adds.
    [HotPath]
    private float4 WriteContactArea(int v, in CameraView camera, int2 offset, int2 size)
    {
        if (_contactSteps == 0 || _lighting[v].ToLight.W <= 0)
        {
            _contactViews[v] = default;
            return default;
        }

        var projection = camera.Projection;
        var toLight = _lighting[v].ToLight;
        _contactViews[v] = new ContactView(
            new float4(projection.X, projection.Y, projection.Z, 0), new int4(offset.X, offset.Y, size.X, size.Y), toLight with { W = 0 }, new float4(0, 0, 0, _contactSteps));
        return new float4(offset.X, offset.Y, size.X, size.Y);
    }

    // In the Views pass, between View v's depth pre-pass and its shading, before a later View draws over its area: its
    // GTAO and its contact shadows from this Frame's depth and normals, which its shading then reads. One window for
    // both: the depth target from attachment to read-only, the normal target from attachment to sampled and, for contact
    // shadows, the material target too, and back.
    // Under MSAA all are the resolved targets, which the pre-pass's last scope wrote in the colour output stage.
    [HotPath]
    private void RecordDepthReads(VkCommandBuffer commands, int slot, int v, VkImage depth, IViewPassMarks? marks)
    {
        var contact = _contactSteps > 0 && _contactViews[v].Jitter.W > 0;
        if (!_occlusionThisFrame && !contact)
        {
            marks?.Mark(commands, slot, ViewStep.Occluded);
            return;
        }

        ref var table = ref _device.PInvoke;
        var resolved = _occlusionResolved;
        // Under TAA, which turns MSAA off, GTAO follows the motion too.
        var follows = _occlusionThisFrame && _occlusionViews[v].Keeps;
        var images = stackalloc VkImageMemoryBarrier2[4];
        images[0] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | (resolved ? VkPipelineStageFlags2.ColorAttachmentOutputBit : 0),
            SrcAccessMask = VkAccessFlags2.DepthStencilAttachmentWriteBit | (resolved ? VkAccessFlags2.ColorAttachmentWriteBit : 0),
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            NewLayout = VkImageLayout.DepthStencilReadOnlyOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = depth,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = DepthAspects, LevelCount = 1, LayerCount = 1 },
        };
        images[1] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            SrcAccessMask = VkAccessFlags2.ColorAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.ColorAttachmentOptimal,
            NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _occlusionNormals,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
        };
        var count = 2;
        if (contact || follows)
        {
            images[count++] = images[1] with { Image = _contactMaterials };
        }

        if (follows)
        {
            images[count++] = images[1] with { Image = _occlusionMotion };
        }

        // The images these passes write: an earlier View's shading read them, and an earlier run wrote them.
        var readers = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &readers, ImageMemoryBarrierCount = count, ImageMemoryBarriers = images };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        if (_occlusionThisFrame)
        {
            _occlusion.Record(commands, slot, _occlusionDepthView, _occlusionNormalsView, _occlusionMotionView, _contactMaterialsView, _occlusionViews[v], _content.Occlusion);
        }

        // With contact shadows the barrier back counts as theirs; without, as GTAO's.
        if (contact)
        {
            marks?.Mark(commands, slot, ViewStep.Occluded);
            _contact.Record(commands, slot, _occlusionDepthView, _occlusionNormalsView, _contactMaterialsView, _contactViews[v]);
        }

        // Back for the shading's depth test, the next View's pre-pass and, under MSAA, its resolves into both targets.
        images[0] = images[0] with
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | (resolved ? VkPipelineStageFlags2.ColorAttachmentOutputBit : 0),
            DstAccessMask = VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit | (resolved ? VkAccessFlags2.ColorAttachmentWriteBit : 0),
            OldLayout = VkImageLayout.DepthStencilReadOnlyOptimal,
            NewLayout = VkImageLayout.DepthStencilAttachmentOptimal,
        };
        images[1] = images[1] with
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            DstAccessMask = VkAccessFlags2.ColorAttachmentReadBit | VkAccessFlags2.ColorAttachmentWriteBit,
            OldLayout = VkImageLayout.ShaderReadOnlyOptimal,
            NewLayout = VkImageLayout.ColorAttachmentOptimal,
        };
        for (var i = 2; i < count; i++)
        {
            images[i] = images[1] with { Image = images[i].Image };
        }

        var done = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &done, ImageMemoryBarrierCount = count, ImageMemoryBarriers = images };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        if (!contact)
        {
            marks?.Mark(commands, slot, ViewStep.Occluded);
        }
    }
}
