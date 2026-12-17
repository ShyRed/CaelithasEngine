using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Views;

// The depth pre-pass's motion (docs/design/depth-prepass.md#motion): every vertex is placed again by the last Frame's
// pose, through the same function, so each View's constants carry its last Frame's camera, wind and clock, and a table
// of every group's and MeshInstance's last transform beside this Frame's. A View or group with no last Frame takes this
// one's, so it has no motion.
internal sealed unsafe partial class ViewPass
{
    // Per View and group, MeshInstances first, as _groupViews: the transform each had in the last Frame.
    private GroupView[] _previousGroupViews = [];

    // Per View, the camera, wind and clock its constants held in the last Frame.
    private SeenCamera[] _seenCameras = [];

    // In Prepare, after View v's groups are written from first on: each one's last transform, then this one kept.
    [HotPath]
    private void PreparePreviousGroups(int v, int first)
    {
        var meshes = _content.Meshes;
        var groups = _content.Groups;
        for (var i = 0; i < meshes.Count; i++)
        {
            _previousGroupViews[first + i] = Remember(ref meshes[i].Seen, v, _groupViews[first + i]);
        }

        for (var g = 0; g < groups.Count; g++)
        {
            var at = first + meshes.Count + g;
            _previousGroupViews[at] = Remember(ref groups[g].Seen, v, _groupViews[at]);
        }
    }

    // What a group had in View v's last Frame, or now when it was not drawn then; now becomes the last.
    [HotPath]
    private GroupView Remember(ref SeenGroup[] seen, int v, in GroupView now)
    {
        if (seen.Length <= v)
        {
            // Once per group and View count: a pooled group keeps its array.
            Array.Resize(ref seen, Math.Max(v + 1, _content.Views.Count));
        }

        ref var last = ref seen[v];
        var previous = Followed(last.Frame) ? last.View : now;
        last = new SeenGroup(_frame, now);
        return previous;
    }

    // In WriteRing, View v's constants once this Frame's are known: its last Frame's camera, wind and clock, or this
    // Frame's on its first; this Frame's then become the last.
    [HotPath]
    private void WritePrevious(int v, ref ViewConstants constants, ulong previousGroups, ulong terrainMotion)
    {
        if (_seenCameras.Length <= v)
        {
            Array.Resize(ref _seenCameras, Math.Max(v + 1, _content.Views.Count));
        }

        ref var seen = ref _seenCameras[v];
        var now = new SeenCamera(_frame, constants.View0, constants.View1, constants.View2, constants.Projection, constants.Wind, constants.WindTime);
        var last = Followed(seen.Frame) ? seen : now;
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

    // Whether a record kept in frame was kept in the Frame before this one; Frames count from 1, so 0 was never kept.
    private bool Followed(long frame) => frame > 0 && frame == _frame - 1;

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

    private readonly record struct SeenCamera(long Frame, float4 View0, float4 View1, float4 View2, float4 Projection, float4 Wind, float4 WindTime);
}

// One group's or MeshInstance's transform as a View placed it in a Frame (ViewPass.PreparePreviousGroups).
internal readonly record struct SeenGroup(long Frame, GroupView View);
