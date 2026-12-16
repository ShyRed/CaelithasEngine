using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// The Views' sky ambient beyond the Atmosphere's harmonics (docs/design/sky-ambient.md): GTAO recorded after every View
// for the next Frame, each View's way back to where its points were in that Frame, and the canopy map's rows.
internal sealed unsafe partial class ViewPass
{
    private readonly AmbientOcclusion _occlusion = null!;

    // Per View, the camera its last GTAO was taken from: its frame, position and rows, projection and area.
    private LastView[] _lastViews = [];
    // The sampled view of this Frame's depth target and whether it is resolved from MSAA, for each View's GTAO.
    private VkImageView _occlusionDepthView;
    private bool _occlusionResolved;
    private bool _occlusionRan;
    private OcclusionView[] _occlusionViews = [];
    private bool _occlusionThisFrame;

    // In Prepare: whether GTAO runs this Frame.
    [HotPath]
    private void PrepareOcclusion()
    {
        _occlusionThisFrame = _content.Occlusion != OcclusionQuality.Off;
        if (_lastViews.Length < _lighting.Length)
        {
            Array.Resize(ref _lastViews, _lighting.Length);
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
        if (_occlusion.Match(target))
        {
            // Runs starts again from 0, so no View's last Frame may match one of the new images' runs.
            Array.Clear(_lastViews);
        }

        _occlusion.EnsureReady(commands);
        var sky = _content.SkyRadiance!;
        sky.EnsureReady(commands);
        var canopy = _content.Canopy!;
        canopy.Record(commands, slot);
        _shadowMaps.Use(new ReceiverImages(
            sky.Sampled, sky.Sampler, _occlusion.History, _occlusion.Depth, _occlusion.Sampler, canopy.Map, canopy.Sampler, _occlusion.Generation));
    }

    // In WriteRing, for View v drawn with this camera over this area: the turn and move from its view axes to those of
    // the camera its last GTAO saw, if there is one in the same frame. Then this camera becomes the last, if GTAO runs.
    [HotPath]
    private void WriteHistory(int v, in CameraView camera, int2 offset, int2 size)
    {
        ref var lighting = ref _lighting[v];
        ref var last = ref _lastViews[v];
        var usable = _occlusionThisFrame && _occlusion.Written && last.Valid && last.Run == _occlusion.Runs && last.Frame == camera.Frame;
        if (usable)
        {
            // last = R_last (R_now^T p + origin_now - origin_last).
            var move = camera.Origin - last.Origin;
            var r0 = camera.ViewRow0;
            var r1 = camera.ViewRow1;
            var r2 = camera.ViewRow2;
            lighting.History0 = HistoryRow(last.Row0, r0, r1, r2, move);
            lighting.History1 = HistoryRow(last.Row1, r0, r1, r2, move);
            lighting.History2 = HistoryRow(last.Row2, r0, r1, r2, move);
            lighting.HistoryProjection = new float4(last.Projection.X, last.Projection.Y, 1, v);
            lighting.HistoryArea = last.Area;
        }
        else
        {
            lighting.HistoryProjection = default;
        }

        if (!_occlusionThisFrame)
        {
            last.Valid = false;
            return;
        }

        var half = AmbientOcclusion.HalfOf(size);
        last = new LastView
        {
            Valid = true,
            Run = _occlusion.Runs + 1,
            Frame = camera.Frame,
            Origin = camera.Origin,
            Row0 = camera.ViewRow0,
            Row1 = camera.ViewRow1,
            Row2 = camera.ViewRow2,
            Projection = camera.Projection,
            // The area GTAO wrote, in whole half-resolution texels.
            Area = new float4(offset.X / 2, offset.Y / 2, half.X, half.Y),
        };
        _occlusionViews[v] = new OcclusionView(
            new float4(camera.Projection.X, camera.Projection.Y, camera.Projection.Z, v),
            new int4(offset.X / 2, offset.Y / 2, half.X, half.Y),
            new int4(offset.X, offset.Y, size.X, size.Y));
    }

    // Row i of R_last R_now^T, and its move: row_last · (origin_now - origin_last).
    private static float4 HistoryRow(float3 lastRow, float3 r0, float3 r1, float3 r2, double3 move) => new(
        (lastRow.X * r0.X) + (lastRow.Y * r0.Y) + (lastRow.Z * r0.Z),
        (lastRow.X * r1.X) + (lastRow.Y * r1.Y) + (lastRow.Z * r1.Z),
        (lastRow.X * r2.X) + (lastRow.Y * r2.Y) + (lastRow.Z * r2.Z),
        (float)((lastRow.X * move.X) + (lastRow.Y * move.Y) + (lastRow.Z * move.Z)));

    // In the Views pass, after View v drew and before the next one draws over its area: its GTAO for the next Frame,
    // from its own depth alone.
    [HotPath]
    private void RecordOcclusion(VkCommandBuffer commands, int slot, int v, VkImage depth)
    {
        if (!_occlusionThisFrame)
        {
            return;
        }

        _occlusion.Record(commands, slot, depth, _occlusionDepthView, _occlusionResolved, _occlusionViews[v], _content.Occlusion);
        _occlusionRan = true;
    }

    // After the Views pass: the next Frame reads what this one's Views wrote.
    private void FinishOcclusion()
    {
        if (_occlusionRan)
        {
            _occlusion.FinishRun();
            _occlusionRan = false;
        }
    }

    private struct LastView
    {
        public bool Valid;
        public long Run;
        public FrameId Frame;
        public double3 Origin;
        public float3 Row0;
        public float3 Row1;
        public float3 Row2;
        public float4 Projection;
        public float4 Area;
    }
}
