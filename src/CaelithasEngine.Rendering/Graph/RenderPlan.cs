using System.Collections.Immutable;
using System.Text;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Graph;

/// <summary>One synchronization2 barrier: an image barrier when <see cref="Resource"/> is an image, else a global memory barrier.</summary>
/// <param name="Resource">The image's index, or -1 for a global memory barrier, which changes no layout.</param>
/// <param name="SrcStages">Stages that must finish first.</param>
/// <param name="SrcAccess">Writes to make available.</param>
/// <param name="DstStages">Stages that wait.</param>
/// <param name="DstAccess">Accesses the writes become visible to.</param>
/// <param name="OldLayout">The image's layout before; <see cref="VkImageLayout.Undefined"/> discards its content.</param>
/// <param name="NewLayout">The image's layout after.</param>
public readonly record struct GraphBarrier(
    int Resource,
    VkPipelineStageFlags2 SrcStages,
    VkAccessFlags2 SrcAccess,
    VkPipelineStageFlags2 DstStages,
    VkAccessFlags2 DstAccess,
    VkImageLayout OldLayout,
    VkImageLayout NewLayout)
{
    /// <summary>Whether this is a global memory barrier rather than an image barrier.</summary>
    public bool IsGlobal => Resource < 0;
}

/// <summary>A pass in a <see cref="RenderPlan"/>, in run order, with the barriers recorded before it.</summary>
/// <param name="Pass">The declared pass.</param>
/// <param name="BarrierStart">Where its barriers start in <see cref="RenderPlan.Barriers"/>.</param>
/// <param name="BarrierCount">How many barriers precede it: at most one global, plus one per image that changes layout.</param>
/// <param name="Uses">The uses that stayed: every use, minus reads dropped because nothing wrote the image first.</param>
public readonly record struct PlannedPass(GraphPass Pass, int BarrierStart, int BarrierCount, ImmutableArray<GraphUse> Uses);

/// <summary>When an image is in use, as positions in <see cref="RenderPlan.Passes"/>; -1 for both when no pass uses it.</summary>
/// <param name="First">The first pass that uses it.</param>
/// <param name="Last">The last pass that uses it.</param>
public readonly record struct ResourceLifetime(int First, int Last)
{
    /// <summary>Whether any pass that runs uses the image.</summary>
    public bool IsUsed => First >= 0;
}

/// <summary>A compiled <see cref="RenderGraph"/>: passes in run order with their barriers, culled passes and lifetimes.</summary>
/// <remarks>
/// Immutable, made by <see cref="RenderGraph.Compile"/>. The renderer walks it each Frame with <see cref="Execute"/>,
/// which allocates nothing. Transient targets start each Frame from undefined, after the previous Frame's last use of
/// them, so two Frames in flight on one queue never race. <see cref="ToString"/> is the plan dump.
/// </remarks>
public sealed class RenderPlan
{
    internal RenderPlan(
        int version,
        ImmutableArray<GraphResourceInfo> resources,
        ImmutableArray<PlannedPass> passes,
        ImmutableArray<string> culled,
        ImmutableArray<GraphBarrier> barriers,
        int exportStart,
        ImmutableArray<ResourceLifetime> lifetimes)
    {
        Version = version;
        Resources = resources;
        Passes = passes;
        Culled = culled;
        Barriers = barriers;
        ExportStart = exportStart;
        Lifetimes = lifetimes;
    }

    /// <summary>The <see cref="RenderGraph.Version"/> this plan was compiled from.</summary>
    public int Version { get; }

    /// <summary>The graph's images, by <see cref="GraphResource.Index"/>.</summary>
    public ImmutableArray<GraphResourceInfo> Resources { get; }

    /// <summary>The passes that run, in order.</summary>
    public ImmutableArray<PlannedPass> Passes { get; }

    /// <summary>The names of passes that were culled because nothing reads what they write.</summary>
    public ImmutableArray<string> Culled { get; }

    /// <summary>Every barrier: each pass's in run order, then the export barriers.</summary>
    public ImmutableArray<GraphBarrier> Barriers { get; }

    /// <summary>Where the export barriers start in <see cref="Barriers"/>: they leave imported images in their final layout.</summary>
    public int ExportStart { get; }

    /// <summary>The barriers after the last pass, which leave imported images in their final layout.</summary>
    public ReadOnlySpan<GraphBarrier> ExportBarriers => Barriers.AsSpan()[ExportStart..];

    /// <summary>Each image's first and last use, by <see cref="GraphResource.Index"/>.</summary>
    public ImmutableArray<ResourceLifetime> Lifetimes { get; }

    /// <summary>The barriers recorded before <paramref name="pass"/>.</summary>
    public ReadOnlySpan<GraphBarrier> BarriersBefore(in PlannedPass pass) => Barriers.AsSpan().Slice(pass.BarrierStart, pass.BarrierCount);

    /// <summary>Walks the plan into <paramref name="recorder"/>: timestamps, barriers and each pass's commands.</summary>
    /// <remarks>
    /// For each pass in order: a timestamp, its barriers, then its <see cref="GraphPass.Record"/> between
    /// <see cref="IGraphRecorder.BeginPass"/> and <see cref="IGraphRecorder.EndPass"/>. Then a last timestamp and the
    /// export barriers. So a plan of n passes writes n + 1 timestamps, and pass i spans timestamps i and i + 1.
    /// Allocates nothing; <typeparamref name="TRecorder"/> is a struct so the calls are not virtual.
    /// </remarks>
    [HotPath]
    public void Execute<TRecorder>(ref TRecorder recorder)
        where TRecorder : struct, IGraphRecorder
    {
        var passes = Passes.AsSpan();
        for (var i = 0; i < passes.Length; i++)
        {
            ref readonly var planned = ref passes[i];
            recorder.Timestamp(i);
            var barriers = BarriersBefore(planned);
            if (!barriers.IsEmpty)
            {
                recorder.Barriers(barriers);
            }

            Devices.DiagMarkers.Current = i + 1;
            Devices.DiagMarkers.Name(i + 1, planned.Pass.Name);
            var context = recorder.BeginPass(planned);
            planned.Pass.Record(context);
            recorder.EndPass(planned);
        }

        recorder.Timestamp(passes.Length);
        var export = ExportBarriers;
        if (!export.IsEmpty)
        {
            recorder.Barriers(export);
        }
    }

    /// <summary>The plan dump: each pass with its barriers, the export barriers and the culled passes.</summary>
    public override string ToString()
    {
        var text = new StringBuilder();
        foreach (var planned in Passes)
        {
            text.Append(planned.Pass.Name).Append(" (").Append(planned.Pass.Phase).Append(")\n");
            foreach (var barrier in BarriersBefore(planned))
            {
                AppendBarrier(text, barrier);
            }
        }

        if (!ExportBarriers.IsEmpty)
        {
            text.Append("export\n");
            foreach (var barrier in ExportBarriers)
            {
                AppendBarrier(text, barrier);
            }
        }

        if (!Culled.IsEmpty)
        {
            text.Append("culled: ").AppendJoin(", ", Culled).Append('\n');
        }

        return text.ToString();
    }

    private void AppendBarrier(StringBuilder text, in GraphBarrier barrier)
    {
        text.Append("  ").Append(barrier.IsGlobal ? "memory" : Resources[barrier.Resource].Name).Append(": ")
            .Append(barrier.SrcStages).Append('/').Append(barrier.SrcAccess).Append(" -> ")
            .Append(barrier.DstStages).Append('/').Append(barrier.DstAccess);
        if (!barrier.IsGlobal)
        {
            text.Append(", ").Append(barrier.OldLayout).Append(" -> ").Append(barrier.NewLayout);
        }

        text.Append('\n');
    }
}
