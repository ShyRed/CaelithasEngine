using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Views;

// TAA's side of the Views (docs/design/temporal-aa.md): while it is on, each View's projection moves by its jitter
// phase's sub-pixel offset this Frame (ViewConstants.jitter), and TemporalAa reads what it needs of each View. A View's
// phases run 0 to ViewContent.JitterPhases - 1 (TemporalAa.PhasesAt: 8 at a Render Scale of 100%) and round again,
// from 0 whenever it has no last Frame, so a cut View converges from a known phase.
internal sealed partial class ViewPass
{
    // Per View: its jitter phase in the last Frame it was recorded, and what TAA reads of it this Frame.
    private int[] _jitterPhases = [];
    private TemporalView[] _temporalViews = [];

    // How far each View's camera moved since the last Frame, in the last camera's axes.
    private float3[] _moves = [];

    // Counts the Frames Prepare saw: TAA tells from it whether its history is from the Frame before.
    internal long Frame => _frame;

    // A jitter phase every View takes in place of its own, or null (the default): tests hold one to render the phases
    // one at a time, as WindSeconds holds the wind.
    internal int? HeldJitter { get; set; }

    // Per View this Frame, once the cull pass has recorded: its area, projections, turn and whether its history restarts.
    internal ReadOnlySpan<TemporalView> TemporalViews => _temporalViews.AsSpan(0, _preparedViews);

    // In WriteRing, once View v's constants hold this Frame's camera and the last one's: its jitter, and what TAA reads.
    [HotPath]
    private void WriteTemporal(int v, ref ViewConstants constants, in CameraView camera, ViewArea area, int2 offset, int2 size)
    {
        if (!_content.TemporalAa)
        {
            _jitterPhases[v] = 0;
            _temporalViews[v] = default;
            return;
        }

        var phase = HeldJitter ?? (_follows[v] ? (_jitterPhases[v] + 1) % Math.Max(_content.JitterPhases, 1) : 0);
        _jitterPhases[v] = phase;
        var jitter = TemporalAa.NdcJitterOf(phase, size);
        constants.Jitter = new float4(jitter.X, jitter.Y, TemporalAa.CutoutOffset(phase), TemporalAa.FadeOffset(phase));
        if (_occlusionThisFrame && _follows[v])
        {
            // After WriteOcclusionArea: GTAO's noise steps with the jitter, and TAA's history accumulates it. A View
            // whose history restarts has nothing to accumulate into, so it keeps GTAO's full preset this Frame.
            _occlusionViews[v] = _occlusionViews[v] with { Phase = phase };
        }

        _occlusionViews[v] = _occlusionViews[v] with { Keeps = true };

        if (_contactViews[v].Jitter.W > 0)
        {
            // After WriteContactArea: the march places its samples with the jitter the depth is drawn with, and its noise
            // steps with the phase while the history follows; a View whose history restarts keeps phase 0's still dither.
            _contactViews[v] = _contactViews[v] with { Jitter = new float4(jitter.X, jitter.Y, _follows[v] ? phase : 0, _contactSteps) };
        }

        // The turn from this Frame's view axes into the last Frame's, by which the resolve reprojects the sky: row i is
        // the last camera's axis i in this camera's axes.
        ref readonly var last = ref _lastCameras[v];
        var move = camera.Origin - last.Origin;
        var step = (float)Math.Sqrt((move.X * move.X) + (move.Y * move.Y) + (move.Z * move.Z));
        _moves[v] = new float3((float)Dot(last.AxisX, move), (float)Dot(last.AxisY, move), (float)Dot(last.AxisZ, move));
        _temporalViews[v] = new TemporalView(
            offset,
            size,
            area,
            TemporalAa.JitterOf(phase),
            new float4(camera.Projection.X, camera.Projection.Y, camera.Projection.Z, step),
            new float2(constants.PreviousProjection.X, constants.PreviousProjection.Y),
            TurnRow(last.AxisX, camera),
            TurnRow(last.AxisY, camera),
            TurnRow(last.AxisZ, camera),
            !_follows[v]);
        _occlusionViews[v] = _occlusionViews[v] with { Turn = TurnRow(last.AxisZ, camera) with { W = _moves[v].Z } };
    }

    // Rows from View v's axes this Frame, camera-relative, into the last Frame's, and the last projection's scales, once the
    // cull pass has recorded; false where its history restarts, and without TAA.
    internal bool TryLastPose(int v, out float4 row0, out float4 row1, out float4 row2, out float2 projection)
    {
        var temporal = _temporalViews[v];
        (row0, row1, row2, projection) = (temporal.Turn0, temporal.Turn1, temporal.Turn2, temporal.PreviousScales);
        (row0.W, row1.W, row2.W) = (_moves[v].X, _moves[v].Y, _moves[v].Z);
        return _content.TemporalAa && !temporal.Cut;
    }

    private static float4 TurnRow(double3 lastAxis, in CameraView now) => new(
        (float)((lastAxis.X * now.AxisX.X) + (lastAxis.Y * now.AxisX.Y) + (lastAxis.Z * now.AxisX.Z)),
        (float)((lastAxis.X * now.AxisY.X) + (lastAxis.Y * now.AxisY.Y) + (lastAxis.Z * now.AxisY.Z)),
        (float)((lastAxis.X * now.AxisZ.X) + (lastAxis.Y * now.AxisZ.Y) + (lastAxis.Z * now.AxisZ.Z)),
        0);

    // With the Views' tables (GrowMotion), keeping what each View had.
    private void GrowTemporal(int length)
    {
        Array.Resize(ref _jitterPhases, length);
        Array.Resize(ref _temporalViews, length);
        Array.Resize(ref _moves, length);
    }
}
