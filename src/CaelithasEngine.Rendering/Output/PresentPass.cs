using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Output;

// The present pass (RenderPhase.Present), under an output size only: scales the output target into the window's
// swapchain image with a linear blit, fitted inside it at the target's aspect, the bars around it cleared to black.
// The target and the swapchain image share a format, so the blit only filters. Owned by the main thread.
internal sealed unsafe class PresentPass(GraphResource source, GraphResource swapchain)
{
    public GraphResource Source { get; } = source;

    public GraphResource Swapchain { get; } = swapchain;

    // Whether a format can be blitted from and to, with a linear filter, in optimal tiling: the spec makes the
    // swapchain formats we pick blittable, but a surface may offer others.
    public static bool CanBlit(GpuDevice gpu, VkFormat format)
    {
        VkFormatProperties properties;
        gpu.Physical.PInvoke.vkGetPhysicalDeviceFormatProperties.Invoke(gpu.Physical.Handle, format, &properties);
        const VkFormatFeatureFlags needed = VkFormatFeatureFlags.BlitSrcBit | VkFormatFeatureFlags.BlitDstBit | VkFormatFeatureFlags.SampledImageFilterLinearBit;
        return (properties.OptimalTilingFeatures & needed) == needed;
    }

    // Where an image of the given size lies, fitted and centred inside a window of the given size.
    public static (int2 Offset, int2 Size) Fit(int2 image, int2 window)
    {
        if (image.X <= 0 || image.Y <= 0 || window.X <= 0 || window.Y <= 0)
        {
            return (default, window);
        }

        var scale = Math.Min((double)window.X / image.X, (double)window.Y / image.Y);
        var size = new int2(Math.Clamp((int)Math.Round(image.X * scale), 1, window.X), Math.Clamp((int)Math.Round(image.Y * scale), 1, window.Y));
        return (new int2((window.X - size.X) / 2, (window.Y - size.Y) / 2), size);
    }

    [HotPath]
    public static void Record(in PassContext pass)
    {
        var present = (PresentPass)pass.State!;
        ref var table = ref pass.Device!.PInvoke;
        var source = pass.Images.Size(present.Source);
        var window = pass.Images.Size(present.Swapchain);
        var destination = pass.Images.Image(present.Swapchain);
        var (offset, size) = Fit(source, window);
        var layers = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = 1 };
        if (size != window)
        {
            var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };
            var black = default(VkClearColorValue);
            table.vkCmdClearColorImage.Invoke(pass.Commands, destination, VkImageLayout.TransferDstOptimal, &black, 1, &range);

            // The clear and the blit both write the image: the blit waits for the clear.
            var barrier = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ClearBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.BlitBit, DstAccessMask = VkAccessFlags2.TransferWriteBit,
            };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
        }

        var region = new VkImageBlit { SrcSubresource = layers, DstSubresource = layers };
        region.SrcOffsets[1] = new VkOffset3D(source.X, source.Y, 1);
        region.DstOffsets[0] = new VkOffset3D(offset.X, offset.Y, 0);
        region.DstOffsets[1] = new VkOffset3D(offset.X + size.X, offset.Y + size.Y, 1);
        table.vkCmdBlitImage.Invoke(
            pass.Commands, pass.Images.Image(present.Source), VkImageLayout.TransferSrcOptimal, destination, VkImageLayout.TransferDstOptimal, 1, &region, VkFilter.Linear);
    }
}
