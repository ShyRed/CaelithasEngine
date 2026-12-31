using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Logging;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Timings;

namespace CaelithasEngine.Rendering.Graph;

// Records a plan into a Vulkan command buffer: each batch of barriers is one vkCmdPipelineBarrier2, timestamps go to
// the frame slot's query pool. A struct, so RenderPlan.Execute calls it without boxing or virtual calls. After each pass the
// swapchain may give it other commands, for a careful Frame.
internal unsafe struct VulkanRecorder(Device device, VkCommandBuffer commands, GraphImages images, GpuTimings timings, int slot, RunStep? step = null, GpuMarks? marks = null, Swapchain? swapchain = null)
    : IGraphRecorder
{
    [HotPath]
    public readonly void Timestamp(int boundary) => timings.Write(commands, slot, boundary);

    [HotPath]
    public readonly void Barriers(ReadOnlySpan<GraphBarrier> barriers)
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
    public readonly PassContext BeginPass(in PlannedPass pass)
    {
        step?.Detail(pass.Pass.StepName);
        swapchain?.NamePart(pass.Pass.StepName);

        // After the pass's barriers: the GPU gets here once it may start the pass.
        marks?.Enter(GpuMarkQueue.Frame, commands, slot, pass.Pass.Name);
        return new(commands, device, images, pass, slot);
    }

    [HotPath]
    public void EndPass(in PlannedPass pass)
    {
        marks?.Leave(GpuMarkQueue.Frame, commands, slot);
        commands = swapchain?.NextPart(slot) ?? commands;
    }
}
