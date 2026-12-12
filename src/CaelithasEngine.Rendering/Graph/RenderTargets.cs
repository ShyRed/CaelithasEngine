using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Graph;

// The pool of render targets a plan needs, keyed by format, size and usage. Resolving a new plan or a new output size
// keeps images whose key still fits and creates or destroys the rest. No aliasing in M1 (render-graph research section 3).
// The caller waits for the GPU to go idle first. Owned by the main thread.
internal sealed unsafe class RenderTargets(GpuDevice gpu) : IDisposable
{
    private readonly List<Target> _targets = [];

    public static int2 SizeOf(TargetSize size, int2 output) => size switch
    {
        TargetSize.Half => new int2((output.X + 1) / 2, (output.Y + 1) / 2),
        TargetSize.Quarter => new int2((output.X + 3) / 4, (output.Y + 3) / 4),
        _ => output,
    };

    // Binds an image to every target the plan uses, at the output's size.
    public void Resolve(RenderPlan plan, int2 output, GraphImages images)
    {
        images.Resize(plan.Resources.Length);
        var usages = new VkImageUsageFlags[plan.Resources.Length];
        foreach (var planned in plan.Passes)
        {
            foreach (var use in planned.Uses)
            {
                usages[use.Resource.Index] |= Usage(use.Access);
            }
        }

        var kept = new List<Target>();
        for (var r = 0; r < plan.Resources.Length; r++)
        {
            var info = plan.Resources[r];
            if (!info.IsTarget || !plan.Lifetimes[r].IsUsed)
            {
                continue;
            }

            var key = (info.Format, Size: SizeOf(info.Size, output), Usage: usages[r]);
            var index = _targets.FindIndex(t => t.Format == key.Format && t.Size == key.Size && t.Usage == key.Usage);
            Target target;
            if (index >= 0)
            {
                target = _targets[index];
                _targets.RemoveAt(index);
            }
            else
            {
                target = Create(key.Format, key.Size, key.Usage);
            }

            kept.Add(target);
            images.Bind(new GraphResource(r), target.Image, target.View, target.Size, AspectOf(target.Format));
        }

        DestroyAll();
        _targets.AddRange(kept);
    }

    public void Dispose() => DestroyAll();

    // The aspect a target's views, barriers and copies name: depth for the depth formats, colour for the rest.
    public static VkImageAspectFlags AspectOf(VkFormat format) => format switch
    {
        VkFormat.D16UNorm or VkFormat.D32SFloat or VkFormat.X8D24UNormPack32 => VkImageAspectFlags.DepthBit,
        VkFormat.D16UNormS8UInt or VkFormat.D24UNormS8UInt or VkFormat.D32SFloatS8UInt => VkImageAspectFlags.DepthBit | VkImageAspectFlags.StencilBit,
        VkFormat.S8UInt => VkImageAspectFlags.StencilBit,
        _ => VkImageAspectFlags.ColorBit,
    };

    private static VkImageUsageFlags Usage(ResourceAccess access) => access switch
    {
        ResourceAccess.ColorWrite or ResourceAccess.ColorBlend => VkImageUsageFlags.ColorAttachmentBit,
        ResourceAccess.Sampled => VkImageUsageFlags.SampledBit,
        ResourceAccess.StorageRead or ResourceAccess.StorageWrite => VkImageUsageFlags.StorageBit,
        ResourceAccess.TransferSource => VkImageUsageFlags.TransferSrcBit,
        ResourceAccess.DepthWrite or ResourceAccess.DepthTest => VkImageUsageFlags.DepthStencilAttachmentBit,
        _ => VkImageUsageFlags.TransferDstBit,
    };

    private Target Create(VkFormat format, int2 size, VkImageUsageFlags usage)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = format,
            Extent = new VkExtent3D(size.X, size.Y, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = usage,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.DedicatedMemoryBit,
        };
        GpuDevice.Check(gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        var view = gpu.Device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = AspectOf(format), LevelCount = 1, LayerCount = 1 },
            },
            null);
        return new Target(format, size, usage, image, view, memory);
    }

    private void DestroyAll()
    {
        foreach (var target in _targets)
        {
            gpu.Device.DestroyImageView(target.View, null);
            gpu.Allocator.DestroyImage(target.Image, target.Memory);
        }

        _targets.Clear();
    }

    private readonly record struct Target(
        VkFormat Format, int2 Size, VkImageUsageFlags Usage, VkImage Image, VkImageView View, VmaAllocation Memory);
}
