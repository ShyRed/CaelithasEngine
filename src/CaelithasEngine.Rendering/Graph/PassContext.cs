using Brutal.Numerics;
using Brutal.VulkanApi;

namespace CaelithasEngine.Rendering.Graph;

/// <summary>Takes a <see cref="RenderPlan"/>'s commands as <see cref="RenderPlan.Execute"/> walks it.</summary>
/// <remarks>Two implementations: the renderer's, which records into a Vulkan command buffer, and tests' fakes.</remarks>
public interface IGraphRecorder
{
    /// <summary>Writes timestamp <paramref name="boundary"/>: 0 before the first pass, n after the last of n passes.</summary>
    void Timestamp(int boundary);

    /// <summary>Records one batch of barriers, all in one dependency.</summary>
    void Barriers(ReadOnlySpan<GraphBarrier> barriers);

    /// <summary>Starts <paramref name="pass"/> and gives what its recorder needs.</summary>
    PassContext BeginPass(in PlannedPass pass);

    /// <summary>Ends <paramref name="pass"/>.</summary>
    void EndPass(in PlannedPass pass);
}

/// <summary>The images a Frame binds to a graph's resources, by <see cref="GraphResource.Index"/>.</summary>
/// <remarks>Owned by the main thread. The renderer fills it when targets are created and binds the swapchain image each Frame.</remarks>
public sealed class GraphImages
{
    private VkImage[] _images = [];
    private VkImageView[] _views = [];
    private VkImageView[] _sampledViews = [];
    private int3[] _sizes = [];
    private VkImageAspectFlags[] _aspects = [];

    /// <summary>How many resources it holds.</summary>
    public int Count => _images.Length;

    /// <summary>Makes room for <paramref name="count"/> resources, keeping the ones already bound.</summary>
    public void Resize(int count)
    {
        Array.Resize(ref _images, count);
        Array.Resize(ref _views, count);
        Array.Resize(ref _sampledViews, count);
        Array.Resize(ref _sizes, count);
        Array.Resize(ref _aspects, count);
    }

    /// <summary>Binds an image, its view, its size and the aspect its barriers name to <paramref name="resource"/>.</summary>
    /// <param name="resource">The graph's resource.</param>
    /// <param name="image">The image.</param>
    /// <param name="view">Its 2D view.</param>
    /// <param name="size">Its size in pixels.</param>
    /// <param name="aspect">Its aspect: <see cref="VkImageAspectFlags.ColorBit"/> unless it is a depth target.</param>
    public void Bind(GraphResource resource, VkImage image, VkImageView view, int2 size, VkImageAspectFlags aspect = VkImageAspectFlags.ColorBit) =>
        Bind(resource, image, view, new int3(size.X, size.Y, 1), aspect);

    /// <summary>Binds an image of any depth, its view, its extent and its aspect to <paramref name="resource"/>.</summary>
    /// <param name="resource">The graph's resource.</param>
    /// <param name="image">The image.</param>
    /// <param name="view">Its view, every aspect: 2D, or 3D when the extent's depth is above 1.</param>
    /// <param name="extent">Its width, height and depth in texels.</param>
    /// <param name="aspect">Its aspect: <see cref="VkImageAspectFlags.ColorBit"/> unless it is a depth target.</param>
    /// <param name="sampledView">The view a shader samples, when it differs from <paramref name="view"/>: the depth aspect alone of a depth-stencil target.</param>
    public void Bind(GraphResource resource, VkImage image, VkImageView view, int3 extent, VkImageAspectFlags aspect, VkImageView sampledView = default)
    {
        _images[resource.Index] = image;
        _views[resource.Index] = view;
        _sampledViews[resource.Index] = sampledView.IsNull() ? view : sampledView;
        _sizes[resource.Index] = extent;
        _aspects[resource.Index] = aspect;
    }

    /// <summary>The image bound to <paramref name="resource"/>.</summary>
    public VkImage Image(GraphResource resource) => _images[resource.Index];

    /// <summary>The view bound to <paramref name="resource"/>: 2D, or 3D for a 3D target.</summary>
    public VkImageView View(GraphResource resource) => _views[resource.Index];

    /// <summary>The view a shader samples <paramref name="resource"/> through: its depth aspect alone for a depth-stencil target, else <see cref="View"/>.</summary>
    public VkImageView SampledView(GraphResource resource) => _sampledViews[resource.Index];

    /// <summary>The aspects of the image bound to <paramref name="resource"/>, as its barriers name them; a copy names one aspect.</summary>
    public VkImageAspectFlags Aspect(GraphResource resource) => _aspects[resource.Index];

    /// <summary>The width and height of the image bound to <paramref name="resource"/>, in pixels.</summary>
    public int2 Size(GraphResource resource) => new(_sizes[resource.Index].X, _sizes[resource.Index].Y);

    /// <summary>The width, height and depth of the image bound to <paramref name="resource"/>, in texels.</summary>
    public int3 Extent(GraphResource resource) => _sizes[resource.Index];
}

/// <summary>What a pass's recorder gets: the command buffer, the device, the bound images and its state.</summary>
/// <param name="Commands">The Frame's command buffer, inside no rendering scope.</param>
/// <param name="Device">The device, for its command function table.</param>
/// <param name="Images">The images bound to the graph's resources.</param>
/// <param name="Pass">The pass being recorded, with the uses that stayed in the plan.</param>
/// <param name="Slot">The frame slot, 0 or 1, for per-slot buffers.</param>
public readonly record struct PassContext(VkCommandBuffer Commands, Device? Device, GraphImages Images, PlannedPass Pass, int Slot)
{
    /// <summary>The pass's state, given to <see cref="RenderGraph.AddPass"/>.</summary>
    public object? State => Pass.Pass.State;

    /// <summary>Whether the plan kept the pass's use of <paramref name="resource"/>; false for a dropped <see cref="GraphPass.UseIfWritten"/>.</summary>
    public bool Uses(GraphResource resource)
    {
        foreach (var use in Pass.Uses)
        {
            if (use.Resource == resource)
            {
                return true;
            }
        }

        return false;
    }
}
