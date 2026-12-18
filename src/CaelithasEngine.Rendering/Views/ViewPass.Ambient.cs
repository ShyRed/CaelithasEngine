using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// The Views' sky ambient beyond the Atmosphere's harmonics (docs/design/sky-ambient.md): GTAO recorded between each
// View's depth pre-pass and its shading, which reads it in the same Frame, and the canopy map's rows.
internal sealed unsafe partial class ViewPass
{
    private readonly AmbientOcclusion _occlusion = null!;

    // This Frame's depth target's sampled view, the thin G-buffer's normal target and whether both are resolved from
    // MSAA, for each View's GTAO.
    private VkImageView _occlusionDepthView;
    private VkImage _occlusionNormals;
    private VkImageView _occlusionNormalsView;
    private bool _occlusionResolved;
    private OcclusionView[] _occlusionViews = [];
    private bool _occlusionThisFrame;

    // In Prepare: whether GTAO runs this Frame.
    [HotPath]
    private void PrepareOcclusion()
    {
        _occlusionThisFrame = _content.Occlusion != OcclusionQuality.Off;
        if (_occlusionViews.Length < _lighting.Length)
        {
            Array.Resize(ref _occlusionViews, _lighting.Length);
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

    // One of the canopy map's rows: axis turned into view axes and scaled, its offset at the camera.
    private static float4 Row(in CameraView camera, double3 axis, double3 from, double scale, double add)
    {
        var inView = camera.Direction(FrameTransform.Identity, axis);
        var w = (((axis.X * from.X) + (axis.Y * from.Y) + (axis.Z * from.Z)) * scale) + add;
        return new float4(inView * (float)scale, (float)w);
    }

    // In the cull pass, before any receiver reads set 1: GTAO's images for this target, every image the set names out of
    // UNDEFINED, the canopy map redrawn if it moved, and the set's images for this Frame.
    [HotPath]
    private void RecordAmbientParts(VkCommandBuffer commands, int slot, int2 target)
    {
        _occlusion.Match(target);
        _occlusion.EnsureReady(commands);
        var sky = _content.SkyRadiance!;
        sky.EnsureReady(commands);
        var canopy = _content.Canopy!;
        canopy.Record(commands, slot);
        _shadowMaps.Use(new ReceiverImages(
            sky.Sampled, sky.Sampler, _occlusion.Result, _occlusion.Depth, _occlusion.Sampler, canopy.Map, canopy.Sampler, _occlusion.Generation));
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
        _occlusionViews[v] = new OcclusionView(area, new int4(offset.X, offset.Y, size.X, size.Y), new float4(projection.X, projection.Y, projection.Z, 0), -1);
    }

    // In the Views pass, between View v's depth pre-pass and its shading, before a later View draws over its area: its
    // GTAO from this Frame's depth and normals, which its shading then reads.
    [HotPath]
    private void RecordOcclusion(VkCommandBuffer commands, int slot, int v, VkImage depth)
    {
        if (!_occlusionThisFrame)
        {
            return;
        }

        _occlusion.Record(commands, slot, depth, _occlusionDepthView, _occlusionNormals, _occlusionNormalsView, _occlusionResolved, _occlusionViews[v], _content.Occlusion);
    }
}
