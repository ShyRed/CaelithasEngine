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

    // A target's width, height and depth for an output of the given size, and the given render size for a Scaled one
    // (the output's when none is given).
    public static int3 ExtentOf(in GraphResourceInfo info, int2 output, int2 render = default) => info.Size switch
    {
        TargetSize.Scaled => render == default ? new int3(output.X, output.Y, 1) : new int3(render.X, render.Y, 1),
        TargetSize.Half => new int3((output.X + 1) / 2, (output.Y + 1) / 2, 1),
        TargetSize.Quarter => new int3((output.X + 3) / 4, (output.Y + 3) / 4, 1),
        TargetSize.Fixed => info.Extent,
        _ => new int3(output.X, output.Y, 1),
    };

    // Binds an image to every target the plan uses, at the output's size, its Scaled targets at the render size (the
    // output's when none is given), and the output target (format undefined) in the output's format.
    public void Resolve(RenderPlan plan, int2 output, GraphImages images, int2 render = default, VkFormat outputFormat = VkFormat.Undefined)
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

            var format = info.Format != VkFormat.Undefined ? info.Format
                : outputFormat != VkFormat.Undefined ? outputFormat
                : throw new InvalidOperationException($"Target '{info.Name}' takes the output's format, and none was given.");
            var key = (Format: format, Size: ExtentOf(info, output, render), Usage: usages[r], info.Is3D);
            var index = _targets.FindIndex(t => t.Format == key.Format && t.Size == key.Size && t.Usage == key.Usage && t.Is3D == key.Is3D);
            Target target;
            if (index >= 0)
            {
                target = _targets[index];
                _targets.RemoveAt(index);
            }
            else
            {
                target = Create(key.Format, key.Size, key.Usage, key.Is3D);
            }

            kept.Add(target);
            images.Bind(new GraphResource(r), target.Image, target.View, target.Size, AspectOf(target.Format), target.SampledView);
        }

        DestroyAll();
        _targets.AddRange(kept);
    }

    public void Dispose() => DestroyAll();

    // The aspect a target's barriers, copies and attachment view name: depth (and stencil) for the depth formats, colour for
    // the rest.
    public static VkImageAspectFlags AspectOf(VkFormat format) => format switch
    {
        VkFormat.D16UNorm or VkFormat.D32SFloat or VkFormat.X8D24UNormPack32 => VkImageAspectFlags.DepthBit,
        VkFormat.D16UNormS8UInt or VkFormat.D24UNormS8UInt or VkFormat.D32SFloatS8UInt => VkImageAspectFlags.DepthBit | VkImageAspectFlags.StencilBit,
        VkFormat.S8UInt => VkImageAspectFlags.StencilBit,
        _ => VkImageAspectFlags.ColorBit,
    };

    // An attachment can also be sampled: the Views pass builds its Hi-Z pyramid from depth between its own draws, and its
    // GTAO reads the thin G-buffer's normals between the pre-pass and the shading.
    private static VkImageUsageFlags Usage(ResourceAccess access) => access switch
    {
        ResourceAccess.ColorWrite or ResourceAccess.ColorBlend => VkImageUsageFlags.ColorAttachmentBit | VkImageUsageFlags.SampledBit,
        ResourceAccess.Sampled => VkImageUsageFlags.SampledBit,
        ResourceAccess.StorageRead or ResourceAccess.StorageWrite => VkImageUsageFlags.StorageBit,
        ResourceAccess.TransferSource => VkImageUsageFlags.TransferSrcBit,
        ResourceAccess.DepthWrite or ResourceAccess.DepthTest => VkImageUsageFlags.DepthStencilAttachmentBit | VkImageUsageFlags.SampledBit,
        _ => VkImageUsageFlags.TransferDstBit,
    };

    private Target Create(VkFormat format, int3 size, VkImageUsageFlags usage, bool is3D)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = is3D ? VkImageType._3D : VkImageType._2D,
            Format = format,
            Extent = new VkExtent3D(size.X, size.Y, size.Z),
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
        var aspect = AspectOf(format);
        var view = CreateView(image, format, is3D, aspect);

        // A descriptor names one aspect, so a shader samples a depth-stencil target through a view of its depth alone.
        var sampled = aspect == (VkImageAspectFlags.DepthBit | VkImageAspectFlags.StencilBit) && (usage & VkImageUsageFlags.SampledBit) != 0
            ? CreateView(image, format, is3D, VkImageAspectFlags.DepthBit)
            : default;
        return new Target(format, size, usage, is3D, image, view, sampled, memory);
    }

    private VkImageView CreateView(VkImage image, VkFormat format, bool is3D, VkImageAspectFlags aspect) =>
        gpu.Device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = is3D ? VkImageViewType._3D : VkImageViewType._2D,
                Format = format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = aspect, LevelCount = 1, LayerCount = 1 },
            },
            null);

    private void DestroyAll()
    {
        foreach (var target in _targets)
        {
            gpu.Device.DestroyImageView(target.View, null);
            if (!target.SampledView.IsNull())
            {
                gpu.Device.DestroyImageView(target.SampledView, null);
            }

            gpu.Allocator.DestroyImage(target.Image, target.Memory);
        }

        _targets.Clear();
    }

    private readonly record struct Target(
        VkFormat Format, int3 Size, VkImageUsageFlags Usage, bool Is3D, VkImage Image, VkImageView View, VkImageView SampledView, VmaAllocation Memory);
}
