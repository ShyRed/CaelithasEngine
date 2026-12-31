using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// The depth pre-pass's motion (docs/design/depth-prepass.md#motion): every vertex is placed again by the last Frame's
// pose, through the same function, so each View's constants carry its last Frame's camera, wind and clock, and a table
// of every group's and MeshInstance's last transform beside this Frame's.
//
// A View has a last Frame only when the Frame before this one was recorded and the same View stood at its index then:
// a View removed, added or moved in the list, its camera moved to another Reference Frame, a Frame that never acquired
// its image, or Views gone for a while all leave it without one, and its motion is then 0. A group new to a View that has one is placed as if it stood still in
// the world while the camera moved.
internal sealed unsafe partial class ViewPass
{
    // Per View and group, MeshInstances first, as _groupViews: the transform each had in the last Frame.
    private GroupView[] _previousGroupViews = [];

    // Per View, the camera, wind and clock its constants held in the last Frame.
    private SeenCamera[] _seenCameras = [];

    // A camera that turns past 60 degrees in one Frame, or whose step changes by more than 64 m from the last Frame's,
    // cut: no mouse turn does the first at a Frame rate worth playing at, and no walk, vehicle or orbit the second, however
    // fast it travels. A teleport does both, and its motion would point off its screen anyway.
    private const double CutTurn = 0.5;
    private const double CutDistance = 64;

    // Per View, how far its camera moved in the last Frame it followed, in its frame's axes; 0 after a cut.
    private double3[] _lastSteps = [];

    // Per View, whether it has a last Frame, and the camera Prepare saw for it then and now.
    private bool[] _follows = [];
    private CameraView[] _lastCameras = [];
    private CameraView[] _preparedCameras = [];

    // The last Frame whose ring was written, and the Views it drew, by index.
    private long _recordedFrame;
    private View?[] _recordedViews = [];

    // Per View, whether it has a last Frame, for the terrain's records (TerrainDraw.Prepare).
    internal ReadOnlySpan<bool> Follows => _follows.AsSpan(0, _content.Views.Count);

    // Per View, the camera of its last Frame, or this Frame's when it has none.
    internal ReadOnlySpan<CameraView> LastCameras => _lastCameras.AsSpan(0, _content.Views.Count);

    // In Prepare, for View v's camera this Frame: whether it has a last Frame, and the camera it had then.
    [HotPath]
    private void PrepareFollows(int v, View view, in CameraView camera)
    {
        // A camera that changed Reference Frame has no last Frame either, nor one cut (View.Cut) or one that jumped:
        // TAA's history restarts there.
        var cut = view.TakeCut();
        ref readonly var last = ref _preparedCameras[v];
        var continues = _recordedFrame > 0 && _recordedFrame == _frame - 1 && _recordedViews[v] == view && last.Frame == camera.Frame;
        var step = continues ? camera.Origin - last.Origin : default;
        var change = step - _lastSteps[v];
        var teleported = (change.X * change.X) + (change.Y * change.Y) + (change.Z * change.Z) > CutDistance * CutDistance;
        var turned = (last.AxisZ.X * camera.AxisZ.X) + (last.AxisZ.Y * camera.AxisZ.Y) + (last.AxisZ.Z * camera.AxisZ.Z) < CutTurn;
        _follows[v] = continues && !cut && !teleported && !turned;

        // A teleport's step is no travel: the next Frame's is measured against standing still.
        _lastSteps[v] = teleported ? default : step;
        _lastCameras[v] = _follows[v] ? last : camera;
        _preparedCameras[v] = camera;
    }

    // In Prepare, after View v's groups are written from first on: each one's last transform, then this one kept.
    [HotPath]
    private void PreparePreviousGroups(int v, int first)
    {
        var meshes = _content.Meshes;
        var groups = _content.Groups;
        for (var i = 0; i < meshes.Count; i++)
        {
            var instance = meshes[i];
            ref var seen = ref Seen(ref instance.Seen, v);
            var now = _groupViews[first + i];
            _previousGroupViews[first + i] = _follows[v] && seen.Frame == _frame - 1 && !instance.IsCut
                ? seen.View
                : StillFrom(v, instance.Position, instance.Rotation, instance.Scale, (float)Math.Abs(instance.Scale), now);
            seen = new SeenGroup(_frame, now);
        }

        for (var g = 0; g < groups.Count; g++)
        {
            var at = first + meshes.Count + g;
            var group = groups[g];
            ref var seen = ref Seen(ref group.Seen, v);
            var now = _groupViews[at];
            _previousGroupViews[at] = _follows[v] && seen.Frame == _frame - 1 ? seen.View : StillFrom(v, group.Origin, doubleQuat.Identity, 1, 1, now);
            seen = new SeenGroup(_frame, now);
        }
    }

    // A group with no last Frame in View v, or a MeshInstance that was cut (MeshInstance.Cut): in a View that has one, it stood still in the world while the camera moved,
    // so it is placed from the last camera; otherwise it keeps this Frame's bits.
    private GroupView StillFrom(int v, UniversePosition at, doubleQuat rotation, double scale, float largest, in GroupView now)
    {
        if (!_follows[v])
        {
            return now;
        }

        ref readonly var last = ref _lastCameras[v];
        return new GroupView(last.Relative(_content.ToCamera(at.Frame, last.Frame), at.Offset, rotation, scale), largest);
    }

    // A group's record for View v. Its array is made for four Views and grows only past them.
    private ref SeenGroup Seen(ref SeenGroup[] seen, int v)
    {
        if (seen.Length <= v)
        {
            Array.Resize(ref seen, Math.Max(v + 1, _content.Views.Count));
        }

        return ref seen[v];
    }

    // In WriteRing, View v's constants once this Frame's are known: its last Frame's camera, wind and clock, or this
    // Frame's when it has none; this Frame's then become the last.
    [HotPath]
    private void WritePrevious(int v, ref ViewConstants constants, ulong previousGroups, ulong terrainMotion)
    {
        ref var seen = ref _seenCameras[v];
        var now = new SeenCamera(_frame, constants.View0, constants.View1, constants.View2, constants.Projection, constants.Wind, constants.WindTime);
        var last = _follows[v] && seen.Frame == _frame - 1 ? seen : now;
        constants.Previous0 = last.View0;
        constants.Previous1 = last.View1;
        constants.Previous2 = last.View2;
        constants.PreviousProjection = last.Projection;
        constants.PreviousWind = last.Wind;
        constants.PreviousWindTime = last.WindTime;
        constants.PreviousGroups = previousGroups;
        constants.TerrainMotion = terrainMotion;
        seen = now;
    }

    // At the end of WriteRing: this Frame is recorded, with these Views.
    [HotPath]
    private void RecordedViews()
    {
        var views = _content.Views;
        _recordedFrame = _frame;
        for (var v = 0; v < _recordedViews.Length; v++)
        {
            _recordedViews[v] = v < _preparedViews ? views[v] : null;
        }
    }

    // A cascade's constants have no last Frame: its draws never write motion, so it names its own.
    private static void WriteNoPrevious(ref ViewConstants constants, ulong groups)
    {
        constants.Previous0 = constants.View0;
        constants.Previous1 = constants.View1;
        constants.Previous2 = constants.View2;
        constants.PreviousProjection = constants.Projection;
        constants.PreviousWind = constants.Wind;
        constants.PreviousWindTime = constants.WindTime;
        constants.PreviousGroups = groups;
    }

    // A caster's shaders, a cascade's or a lamp face's, have no use for the tables that a camera's View has. They get the first View's, as a read
    // that the driver moves before its branch may come with any index of theirs. What the cull counts down is a scratch word: only a camera's foliage cull has that line, a caster's never comes to it.
    [HotPath]
    private void WriteUnusedAddresses(ref ViewConstants constants, in ViewConstants first)
    {
        constants.Materials = first.Materials;
        constants.Ambient = first.Ambient;
        constants.TerrainMotion = first.TerrainMotion;
        constants.TerrainLooks = first.TerrainLooks;
        constants.MeshData = first.MeshData;
        constants.Placements = first.Placements;
        constants.PlacementsLeft = _gpu.Scratch;
        constants.Clouds.SunThrough = first.Clouds.SunThrough;
        constants.Clouds.TerrainWater = first.Clouds.TerrainWater;
    }

    // With the Views' tables (Grow), keeping what each View had.
    private void GrowMotion(int length)
    {
        Array.Resize(ref _seenCameras, length);
        Array.Resize(ref _follows, length);
        Array.Resize(ref _lastCameras, length);
        Array.Resize(ref _preparedCameras, length);
        Array.Resize(ref _recordedViews, length);
        Array.Resize(ref _lastSteps, length);
        GrowTemporal(length);
    }

    private readonly record struct SeenCamera(long Frame, float4 View0, float4 View1, float4 View2, float4 Projection, float4 Wind, float4 WindTime);
}

// One group's or MeshInstance's transform as a View placed it in a Frame (ViewPass.PreparePreviousGroups).
internal readonly record struct SeenGroup(long Frame, GroupView View);
