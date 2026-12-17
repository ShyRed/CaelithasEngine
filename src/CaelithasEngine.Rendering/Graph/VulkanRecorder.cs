using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Timings;

namespace CaelithasEngine.Rendering.Graph;

// Records a plan into a Vulkan command buffer: each batch of barriers is one vkCmdPipelineBarrier2, timestamps go to
// the frame slot's query pool. A struct, so RenderPlan.Execute calls it without boxing or virtual calls.
internal readonly unsafe struct VulkanRecorder(Device device, VkCommandBuffer commands, GraphImages images, GpuTimings timings, int slot)
    : IGraphRecorder
{
    [HotPath]
    public void Timestamp(int boundary) => timings.Write(commands, slot, boundary);

    [HotPath]
    public void Barriers(ReadOnlySpan<GraphBarrier> barriers)
    {
        var imageBarriers = stackalloc VkImageMemoryBarrier2[barriers.Length];
        var memory = default(VkMemoryBarrier2);
        var count = 0;
        var hasMemory = false;
        foreach (ref readonly var barrier in barriers)
        {
            if (barrier.IsGlobal)
            {
                memory = new VkMemoryBarrier2
                {
                    SrcStageMask = barrier.SrcStages, SrcAccessMask = barrier.SrcAccess,
                    DstStageMask = barrier.DstStages, DstAccessMask = barrier.DstAccess,
                };
                hasMemory = true;
                continue;
            }

            imageBarriers[count++] = new VkImageMemoryBarrier2
            {
                SrcStageMask = barrier.SrcStages,
                SrcAccessMask = barrier.SrcAccess,
                DstStageMask = barrier.DstStages,
                DstAccessMask = barrier.DstAccess,
                OldLayout = barrier.OldLayout,
                NewLayout = barrier.NewLayout,
                SrcQueueFamilyIndex = -1,
                DstQueueFamilyIndex = -1,
                Image = images.Image(new GraphResource(barrier.Resource)),
                SubresourceRange = new VkImageSubresourceRange
                {
                    AspectMask = images.Aspect(new GraphResource(barrier.Resource)), LevelCount = 1, LayerCount = 1,
                },
            };
        }

        var dependency = new VkDependencyInfo
        {
            MemoryBarrierCount = hasMemory ? 1 : 0,
            MemoryBarriers = &memory,
            ImageMemoryBarrierCount = count,
            ImageMemoryBarriers = imageBarriers,
        };
        device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    [HotPath]
    public PassContext BeginPass(in PlannedPass pass)
    {
        Devices.DiagMarkers.Mark(commands, Devices.DiagMarkers.Current, transfer: false, end: false);
        return new(commands, device, images, pass, slot);
    }

    [HotPath]
    public void EndPass(in PlannedPass pass) => Devices.DiagMarkers.Mark(commands, Devices.DiagMarkers.Current, transfer: false, end: true);
}
