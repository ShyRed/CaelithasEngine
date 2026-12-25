using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Timings;

namespace CaelithasEngine.Rendering.Views;

// Where a View's steps go: to the timings, for the first View while its parts are measured, and to the GPU's own marks, so
// that a Crash Report says where in the Views pass, the longest one, a lost GPU was.
internal sealed class ViewMarks(GpuTimings timings, GpuMarks? marks) : IViewPassMarks
{
    // What follows each step: a step is marked at its end, and the next one may be left out.
    private static readonly string[] s_after =
    [
        // The first is never used: the pass itself was entered as "views".
        "views", "views after the early solids", "views after the early draws", "views after the depth pyramid", "views after the late cull",
        "views after the late solids", "views after the late draws", "views after the foliage's pyramid", "views after the foliage's cull",
        "views after growing the grass", "views after the foliage's depth", "views after the grass's depth", "views after the ambient occlusion",
        "views after the contact shadows", "views after shading the solids", "views after shading the water", "views after shading the foliage",
        "views after shading the grass", "views after a whole View",
    ];

    [HotPath]
    public void Mark(VkCommandBuffer commands, int slot, ViewStep step)
    {
        ((IViewPassMarks)timings).Mark(commands, slot, step);
        if (marks is not null && step != ViewStep.Start)
        {
            marks.Leave(GpuMarkQueue.Frame, commands, slot);
            marks.Enter(GpuMarkQueue.Frame, commands, slot, s_after[(int)step]);
        }
    }
}
