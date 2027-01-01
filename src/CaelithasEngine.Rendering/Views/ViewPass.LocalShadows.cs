using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Lights;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// The local lights' shadows (docs/design/local-lights.md): LocalShadows picks the lights that cast and the faces of their
// cubes that draw this Frame, LocalShadowMaps holds the cubes. A face is one more cull view after the sun's cascades,
// with constants, group transforms and slices of its own, culled in the cascades' shadow or cached mode, and drawn by the
// same DrawCasters: what casts under the sun casts here, and what will cast there later does too. The terrain doesn't: a
// fire stands so low over its ground that the ground would shade itself.
internal sealed unsafe partial class ViewPass
{
    // The cull views past the Views: the sun's cascades, a split one's Still Map and the map that is read each, then the faces.
    private const int CascadeViews = 2 * ShadowSettings.MaxCascades;
    private const int CasterViews = CascadeViews + LocalShadows.MostFaces;

    private readonly LocalShadows _localShadows = new();
    private readonly LocalShadowMaps _localMaps = null!;
    private LightPlace[] _lightPlaces = [];
    private int _localGeneration = -1;
    private FrameId _localFrame;
    private long _localTime;
    private int _preparedFaces;
    private int _culledFaces;

    private int PreparedCasters => _preparedCascades + _preparedFaces;

    // How many of them need room for their group transforms: the faces only once there is a light, the second of a cascade's
    // only while there are Still Maps.
    private int CasterRoom => (_stillMaps.Exists ? CascadeViews : ShadowSettings.MaxCascades) + (_content.Lights.Count == 0 ? 0 : LocalShadows.MostFaces);

    // For tests: what casts, and settings that replace the Local Shadow Quality's, so the software renderer can cast.
    internal LocalShadows LocalShadows => _localShadows;

    internal LocalShadowSettings? LocalShadowOverride { get; set; }

    // Before the casters are looked over: which lights cast, from where they are in the first camera's frame.
    [HotPath]
    private void ChooseLocalShadows(in CameraView camera)
    {
        var software = _gpu.Info.Kind == DeviceKind.Cpu;
        var settings = !_localMaps.Supported ? default : LocalShadowOverride ?? LocalShadowSettings.Of(_content.LocalShadows, _content.Shadows, software);
        var lights = _content.Lights;
        var now = _content.Time.GetTimestamp();
        var seconds = Math.Clamp(_content.Time.GetElapsedTime(_localTime, now).TotalSeconds, 0, 0.1);
        _localTime = now;
        if (_lightPlaces.Length < lights.Count)
        {
            Array.Resize(ref _lightPlaces, lights.Count * 2);
        }

        for (var i = 0; i < lights.Count; i++)
        {
            var light = lights[i];
            var centre = _content.ToCamera(light.Position.Frame, camera.Frame).Apply(light.Position.Offset);
            var d = centre - camera.Origin;
            var square = (d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z);
            _lightPlaces[i] = new LightPlace(centre, Math.Sqrt(square) < light.Reach + LightGrid.Far ? light.Candela / Math.Max(square, 1) : 0);
        }

        // No maps while there is no light to cast into them.
        _localMaps.Update(lights.Count == 0 ? 1 : settings.Size, lights.Count == 0 ? 1 : settings.Lights);
        if (_localMaps.Generation != _localGeneration || camera.Frame != _localFrame)
        {
            (_localGeneration, _localFrame) = (_localMaps.Generation, camera.Frame);
            _localShadows.Forget();
        }

        _localShadows.Choose(settings, lights, _lightPlaces.AsSpan(0, lights.Count), seconds);
    }

    // After the sun's cascades, whose cull views these follow: the faces to draw, and each one's group transforms.
    [HotPath]
    private void PrepareLocalFaces(int2 target, int groupCount)
    {
        if (!_localShadows.Any)
        {
            return;
        }

        SeeLocalFaces(target);
        _localShadows.Plan();
        var faces = _localShadows.Drawn;
        var meshes = _content.Meshes;
        var groups = _content.Groups;
        for (var f = 0; f < faces.Length; f++)
        {
            var k = _preparedCascades + f;
            var first = (_content.Views.Count + k) * groupCount;
            var may = _mayCast.AsSpan(k * groupCount, groupCount);
            var camera = FaceCamera(faces[f]);
            for (var i = 0; i < meshes.Count; i++)
            {
                may[i] = InFace(faces[f], _instanceSpheres[i]);
                if (may[i])
                {
                    _groupViews[first + i] = ViewOf(camera, meshes[i]);
                }
            }

            for (var g = 0; g < groups.Count; g++)
            {
                var group = groups[g];
                var index = meshes.Count + g;
                may[index] = !group.Scatter && InFace(faces[f], (group.ShadowCentre, group.ShadowRadius));
                if (may[index])
                {
                    _groupViews[first + index] = ViewOf(camera, group);
                }
            }
        }

        _preparedFaces = faces.Length;
    }

    private bool InFace(LightFace face, (double3 Centre, double Radius) sphere)
    {
        var d = sphere.Centre - _localShadows.CentreOf(face.Slot);
        var reach = _localShadows.ReachOf(face.Slot) + sphere.Radius;
        return sphere.Radius > 0 && (d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z) < reach * reach && LocalShadows.Reaches(face.Face, d, sphere.Radius);
    }

    // Which faces a View sees anything of: its pyramid as far as the light reaches, unless its five corners all lie outside
    // one of the View's planes.
    [HotPath]
    private void SeeLocalFaces(int2 target)
    {
        Span<double3> corners = stackalloc double3[5];
        var views = _content.Views;
        for (var s = 0; s < LocalShadows.MostLights; s++)
        {
            if (!_localShadows.Holds(s))
            {
                continue;
            }

            var reach = _localShadows.LightReachOf(s);
            corners[4] = _localShadows.CentreOf(s);
            for (var face = 0; face < LocalShadows.Faces; face++)
            {
                var (x, y, z) = LocalShadows.Axes(face);
                for (var c = 0; c < 4; c++)
                {
                    corners[c] = corners[4] + (((x * ((c & 1) == 0 ? -1 : 1)) + (y * ((c & 2) == 0 ? -1 : 1)) - z) * reach);
                }

                for (var v = 0; v < views.Count; v++)
                {
                    if (Sees(views[v], target, corners))
                    {
                        _localShadows.See(s, face);
                        break;
                    }
                }
            }
        }
    }

    private bool Sees(View view, int2 target, ReadOnlySpan<double3> corners)
    {
        var (_, size) = view.Area.Pixels(target);
        var camera = new CameraView(view.Camera, size.X > 0 && size.Y > 0 ? size.X / (double)size.Y : 1);
        var toCamera = _content.ToCamera(_localFrame, camera.Frame);
        Span<int> outside = stackalloc int[5];
        outside.Clear();
        foreach (var corner in corners)
        {
            var d = toCamera.Apply(corner) - camera.Origin;
            var (x, y, z) = (Along(camera.AxisX, d) * camera.Projection.X, Along(camera.AxisY, d) * camera.Projection.Y, Along(camera.AxisZ, d));
            outside[0] += x > -z ? 1 : 0;
            outside[1] += -x > -z ? 1 : 0;
            outside[2] += y > -z ? 1 : 0;
            outside[3] += -y > -z ? 1 : 0;
            outside[4] += z > 0 ? 1 : 0;
        }

        foreach (var count in outside)
        {
            if (count == corners.Length)
            {
                return false;
            }
        }

        return true;

        static double Along(double3 axis, double3 d) => (axis.X * d.X) + (axis.Y * d.Y) + (axis.Z * d.Z);
    }

    // A face's camera: at the light, 90 degrees each way.
    private CameraView FaceCamera(LightFace face)
    {
        var (x, y, z) = LocalShadows.Axes(face.Face);
        return new CameraView(_localFrame, _localShadows.CentreOf(face.Slot), x, y, z, new float4(1, 1, (float)LocalShadows.Near, 2f / Math.Max(_localMaps.Size, 1)));
    }

    // Its constants in the ring: a camera's, at rest, as a standing light's faces must not depend on the wind's moment.
    [HotPath]
    private ViewConstants FaceConstants(int f)
    {
        var camera = FaceCamera(_localShadows.Drawn[f]);
        return new ViewConstants
        {
            View0 = new float4(camera.ViewRow0, 0),
            View1 = new float4(camera.ViewRow1, 0),
            View2 = new float4(camera.ViewRow2, 0),
            Projection = camera.Projection,
            Depth = new float4((float)LocalShadows.Near, 0, -1, 0),
            WindTime = _windTime,
        };
    }

    // The cached mode's rect for a face: everything, as its pyramid is what bounds it.
    [HotPath]
    private void WriteFaceRects(byte* rects)
    {
        for (var f = 0; f < _preparedFaces; f++)
        {
            *(float4*)(rects + ((_preparedCascades + f) * CascadeRects * sizeof(float4))) = new float4(-1e9f, -1e9f, 1e9f, 1e9f);
        }
    }

    // In the cull pass, after the cascades'.
    [HotPath]
    private void DispatchLocalFaces(VkCommandBuffer commands, int slot)
    {
        if (_culledFaces == 0 || _scatterSlice == 0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var cached = _localShadows.Settings.CasterLevels;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cullPipelines[(int)(cached ? CullMode.Cached : CullMode.Shadow)]);
        for (var f = 0; f < _culledFaces; f++)
        {
            var k = _culledCascades + f;
            var (first, end) = (_cascadeSlices[k].X, _cascadeSlices[k].Y);
            if (end == first)
            {
                continue;
            }

            var ring = _rings[slot].Address;
            var cullView = _culledViews + k;
            var start = _works[slot].Address + (ulong)(cullView * _workLayout.Stride);
            var reach = (float)_localShadows.ReachOf(_localShadows.Drawn[f].Slot);
            var push = new CullPush
            {
                Instances = _pool.Address,
                Meshes = ring + (ulong)_ringLayout.Rows,
                Groups = ring + (ulong)_ringLayout.Groups + (ulong)(cullView * _preparedGroups * sizeof(GroupView)),
                Slices = ring + (ulong)_ringLayout.Slices,
                Commands = start,
                Visible = start + (ulong)_workLayout.Visible,
                Faded = start + (ulong)_workLayout.Faded,
                View = ring + (ulong)(cullView * sizeof(ViewConstants)),
                Visibility = cached ? ring + (ulong)_ringLayout.CasterRects + (ulong)(k * CascadeRects * sizeof(float4)) : _visibility.Address,
                Area = cached ? new int2(1, 0) : default,
                SliceCount = (uint)end,
                FirstSlice = (uint)first,
                Levels = (uint)_sun.Settings.NearLevel,

                // w: a pyramid from the light, not a box.
                Planes = new float4(reach, reach, 0, 1),
            };
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _cullLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(CullPush), &push);
            var slices = end - first;
            table.vkCmdDispatch.Invoke(commands, Math.Min(slices, SliceRow), (slices + SliceRow - 1) / SliceRow, 1);
        }
    }

    // In the shadows pass, before the cascades.
    [HotPath]
    private void RecordLocalFaces(in PassContext pass)
    {
        var commands = pass.Commands;
        if (_culledFaces == 0)
        {
            if (_localMaps.Fresh)
            {
                _localMaps.ToDrawing(commands);
                _localMaps.ToReading(commands);
            }

            return;
        }

        ref var table = ref _device.PInvoke;
        _localMaps.ToDrawing(commands);
        var size = _localMaps.Size;
        var faces = _localShadows.Drawn;
        for (var f = 0; f < _culledFaces; f++)
        {
            var depth = new VkRenderingAttachmentInfo
            {
                ImageView = _localMaps.Layer(faces[f]),
                ImageLayout = VkImageLayout.DepthAttachmentOptimal,
                LoadOp = VkAttachmentLoadOp.Clear,
                StoreOp = VkAttachmentStoreOp.Store,
            };
            depth.ClearValue.DepthStencil.Depth = 0f;
            var area = new VkRect2D { Extent = new VkExtent2D(size, size) };
            var rendering = new VkRenderingInfo { RenderArea = area, LayerCount = 1, DepthAttachment = &depth };
            table.vkCmdBeginRendering.Invoke(commands, &rendering);
            table.vkCmdSetDepthBias.Invoke(commands, 0, 0, CasterSlopeBias);
            var viewport = new VkViewport { Width = size, Height = size, MaxDepth = 1 };
            table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
            table.vkCmdSetScissor.Invoke(commands, 0, 1, &area);
            if (_commandCount > 0)
            {
                DrawCasters(commands, pass.Slot, _culledViews + _culledCascades + f);
            }

            table.vkCmdEndRendering.Invoke(commands);
            _slotPasses[(pass.Slot * CasterViews) + _culledCascades + f] = 1;
        }

        _localMaps.ToReading(commands);
        _localShadows.Recorded();
        _culledFaces = 0;
    }
}
