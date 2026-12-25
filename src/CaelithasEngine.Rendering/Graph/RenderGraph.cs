using Brutal.VulkanApi;

namespace CaelithasEngine.Rendering.Graph;

/// <summary>When a pass runs in the Frame. Passes run in phase order, and in the order they were added within a phase.</summary>
/// <remarks>The values leave gaps, so a game can cast a value in between, such as <c>(RenderPhase)3500</c>.</remarks>
public enum RenderPhase
{
    /// <summary>Drawing the scene into the scene target.</summary>
    Scene = 1000,

    /// <summary>Effects that read the post target and write it, such as bloom, after TAA has resolved the scene target into it.</summary>
    PostProcess = 2000,

    /// <summary>Drawing the UI into the UI target.</summary>
    Ui = 3000,

    /// <summary>The final pass: tonemaps the scene, composites the UI and encodes into the output image (<see cref="Renderer.OutputImage"/>).</summary>
    Output = 4000,

    /// <summary>Work on the encoded image before it is presented, such as a screenshot copy.</summary>
    Capture = 5000,

    /// <summary>Under an output size (<see cref="Renderer.OutputSize"/>): the output target scaled into the window's swapchain image.</summary>
    Present = 6000,
}

/// <summary>How a pass uses an image. It decides the stage, access and layout of the barriers the plan derives.</summary>
public enum ResourceAccess
{
    /// <summary>Draws over all of it as a colour attachment, ignoring what was there (load op clear or don't care).</summary>
    ColorWrite,

    /// <summary>Draws into it as a colour attachment, keeping and blending with what was there (load op load).</summary>
    ColorBlend,

    /// <summary>Samples it in a fragment or compute shader.</summary>
    Sampled,

    /// <summary>Reads it as a storage image.</summary>
    StorageRead,

    /// <summary>Writes it as a storage image; texels it does not write keep their content.</summary>
    StorageWrite,

    /// <summary>Copies from it.</summary>
    TransferSource,

    /// <summary>Copies into or clears all of it, ignoring what was there.</summary>
    TransferDestination,

    /// <summary>Tests and writes it as the depth attachment, clearing it first (load op clear or don't care).</summary>
    DepthWrite,

    /// <summary>Tests against the depth an earlier pass wrote and may write it (load op load).</summary>
    DepthTest,
}

/// <summary>A render target's size, relative to the output's size, so a resize recreates targets and keeps the plan.</summary>
public enum TargetSize
{
    /// <summary>The output's size.</summary>
    Full,

    /// <summary>Half the output's width and height, rounded up.</summary>
    Half,

    /// <summary>A quarter of the output's width and height, rounded up.</summary>
    Quarter,

    /// <summary>A fixed extent that does not follow the output, such as a lookup table; a depth above 1 makes a 3D image.</summary>
    /// <remarks>Declared with <see cref="RenderGraph.CreateTarget(string, VkFormat, Brutal.Numerics.int3)"/>.</remarks>
    Fixed,

    /// <summary>The output's size times the Render Scale, rounded: what the Views draw at before TAA upscales them to the output.</summary>
    /// <remarks>The same as <see cref="Full"/> at a Render Scale of 100% and whenever TAA is off (<see cref="RenderingSettings.RenderScale"/>).</remarks>
    Scaled,
}

/// <summary>An image the graph uses but does not own, such as the swapchain image: its state on entry and on exit.</summary>
/// <remarks>
/// <para>
/// An image a semaphore hands over each Frame (<paramref name="HandedOverEachFrame"/>, the swapchain image) starts every
/// Frame from <paramref name="InitialLayout"/> and <paramref name="InitialStage"/>: the semaphore orders it after
/// whatever used it before.
/// </para>
/// <para>
/// Any other import, such as a history buffer or an uploaded texture, is kept across Frames: each Frame's first use
/// waits on the previous Frame's last use, as for a render target, because two Frames are in flight on one queue. It
/// must enter and leave in the same defined layout, and from its first Frame only passes may touch it.
/// <paramref name="InitialStage"/> is where its producer (an upload, say) left it, with its writes made available.
/// </para>
/// </remarks>
/// <param name="InitialLayout">Its layout when the Frame starts; <see cref="VkImageLayout.Undefined"/> when its content is undefined.</param>
/// <param name="InitialStage">The stage that last touched it before the Frame, such as the stage the acquire semaphore is waited on.</param>
/// <param name="FinalLayout">The layout the Frame must leave it in.</param>
/// <param name="HandedOverEachFrame">Whether a semaphore hands it to each Frame, as acquire does the swapchain image.</param>
public readonly record struct ImportedImage(
    VkImageLayout InitialLayout, VkPipelineStageFlags2 InitialStage, VkImageLayout FinalLayout, bool HandedOverEachFrame = false)
{
    /// <summary>A swapchain image: undefined after acquire, waited on at colour attachment output, left ready to present.</summary>
    public static ImportedImage Swapchain => new(
        VkImageLayout.Undefined, VkPipelineStageFlags2.ColorAttachmentOutputBit, VkImageLayout.PresentSrcKHR, HandedOverEachFrame: true);
}

/// <summary>An image in a <see cref="RenderGraph"/>: a render target it owns or an image it imports.</summary>
/// <param name="Index">Its position in <see cref="RenderGraph.Resources"/>.</param>
public readonly record struct GraphResource(int Index);

/// <summary>Records a pass's commands. Must be a static lambda or method: state comes in <see cref="PassContext.State"/>.</summary>
/// <param name="pass">The command buffer, the images and the pass's state.</param>
public delegate void PassRecorder(in PassContext pass);

/// <summary>One image the graph knows: its name, and either a target's format and size or an import's states.</summary>
/// <param name="Name">The name in plan dumps, logs and timing JSON.</param>
/// <param name="Format">A target's format; <see cref="VkFormat.Undefined"/> for an import, whose image has its own.</param>
/// <param name="Size">A target's size class.</param>
/// <param name="Import">An import's states; <see langword="null"/> for a target the graph owns.</param>
/// <param name="Extent">A <see cref="TargetSize.Fixed"/> target's width, height and depth in texels; zero otherwise.</param>
public readonly record struct GraphResourceInfo(string Name, VkFormat Format, TargetSize Size, ImportedImage? Import, Brutal.Numerics.int3 Extent = default)
{
    /// <summary>Whether the graph owns the image (a pooled render target) rather than importing it.</summary>
    public bool IsTarget => Import is null;

    /// <summary>Whether it is a 3D image: a fixed target deeper than one texel.</summary>
    public bool Is3D => Size == TargetSize.Fixed && Extent.Z > 1;
}

/// <summary>A pass's use of one image.</summary>
/// <param name="Resource">The image.</param>
/// <param name="Access">How the pass uses it.</param>
/// <param name="IfWritten">A read that is dropped, instead of failing, when no earlier pass writes the image.</param>
public readonly record struct GraphUse(GraphResource Resource, ResourceAccess Access, bool IfWritten = false);

/// <summary>A pass in a <see cref="RenderGraph"/>: its name, phase, the images it uses and how to record it.</summary>
/// <remarks>Declare uses with <see cref="Use"/> right after <see cref="RenderGraph.AddPass"/>. Each change rebuilds the plan.</remarks>
public sealed class GraphPass
{
    private readonly RenderGraph _graph;
    private readonly List<GraphUse> _uses = [];

    internal GraphPass(RenderGraph graph, string name, RenderPhase phase, PassRecorder record, object? state, int order)
    {
        _graph = graph;
        Name = name;
        StepName = "pass " + name;
        Phase = phase;
        Record = record;
        State = state;
        Order = order;
    }

    /// <summary>The pass's name, unique in its graph, as plan dumps and timings show it.</summary>
    public string Name { get; }

    // What the Run Log calls the pass while the CPU records it.
    internal string StepName { get; }

    /// <summary>When the pass runs.</summary>
    public RenderPhase Phase { get; }

    /// <summary>Records the pass's commands each Frame.</summary>
    public PassRecorder Record { get; }

    /// <summary>What <see cref="Record"/> gets as <see cref="PassContext.State"/>.</summary>
    public object? State { get; }

    /// <summary>Whether the pass runs even when nothing reads what it writes, such as a pass with effects outside the graph.</summary>
    public bool IsKeptAlive { get; private set; }

    /// <summary>The images the pass uses.</summary>
    public IReadOnlyList<GraphUse> Uses => _uses;

    // Ties within a phase go to the pass added first.
    internal int Order { get; }

    /// <summary>Declares that the pass uses <paramref name="resource"/> as <paramref name="access"/>.</summary>
    /// <returns>This pass, to chain further uses.</returns>
    /// <exception cref="ArgumentException">The image belongs to another graph, or the pass already uses it.</exception>
    public GraphPass Use(GraphResource resource, ResourceAccess access) => Add(new GraphUse(resource, access));

    /// <summary>Declares a read of <paramref name="resource"/> that the plan drops when no earlier pass writes it.</summary>
    /// <remarks>The pass asks <see cref="PassContext.Uses"/> whether the read stayed, such as the final pass for the UI target.</remarks>
    /// <returns>This pass, to chain further uses.</returns>
    /// <exception cref="ArgumentException"><paramref name="access"/> writes, or the pass already uses the image.</exception>
    public GraphPass UseIfWritten(GraphResource resource, ResourceAccess access)
    {
        if (ResourceAccesses.Of(access).IsWrite)
        {
            throw new ArgumentException($"Only reads can depend on an earlier writer; {access} writes. Use Use() instead.", nameof(access));
        }

        return Add(new GraphUse(resource, access, IfWritten: true));
    }

    /// <summary>Keeps the pass in the plan even when nothing reads what it writes.</summary>
    /// <returns>This pass.</returns>
    public GraphPass KeepAlive()
    {
        IsKeptAlive = true;
        _graph.Changed();
        return this;
    }

    private GraphPass Add(GraphUse use)
    {
        _graph.CheckResource(use.Resource);
        foreach (var existing in _uses)
        {
            if (existing.Resource == use.Resource)
            {
                throw new ArgumentException(
                    $"Pass '{Name}' already uses '{_graph.Resources[use.Resource.Index].Name}' as {existing.Access}. A pass uses an image once; split reading and writing one image into two passes.",
                    nameof(use));
            }
        }

        _uses.Add(use);
        _graph.Changed();
        return this;
    }
}

/// <summary>The Frame's GPU work as passes that declare the images they read and write; compiles into a <see cref="RenderPlan"/>.</summary>
/// <remarks>
/// <para>
/// Owned by the main thread. Declaring is rare: a Feature adds its passes when it starts or when it changes, which
/// bumps <see cref="Version"/>. The renderer compiles a new plan only when the version changed, so per Frame it walks
/// a finished plan. <see cref="Compile"/> is pure: it needs no GPU.
/// </para>
/// <para>
/// Passes run in <see cref="RenderPhase"/> order, then in the order they were added. A pass whose writes nobody reads
/// is culled, unless it is kept alive. Imported images are outputs: what is written to them last counts.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var graph = new RenderGraph();
/// var scene = graph.CreateTarget("scene", VkFormat.R16G16B16A16SFloat);
/// var output = graph.Import("swapchain", ImportedImage.Swapchain);
/// graph.AddPass("clear", RenderPhase.Scene, static (in PassContext p) => { /* vkCmdBeginRendering with a clear */ })
///     .Use(scene, ResourceAccess.ColorWrite);
/// graph.AddPass("output", RenderPhase.Output, static (in PassContext p) => { /* full-screen triangle */ })
///     .Use(scene, ResourceAccess.Sampled)
///     .Use(output, ResourceAccess.ColorWrite);
/// var plan = graph.Compile();
/// </code>
/// </example>
public sealed class RenderGraph
{
    private readonly List<GraphResourceInfo> _resources = [];
    private readonly List<GraphPass> _passes = [];
    private int _added;

    /// <summary>Counts changes; a plan compiled at an older version is stale.</summary>
    public int Version { get; private set; }

    /// <summary>Every image declared, by <see cref="GraphResource.Index"/>.</summary>
    public IReadOnlyList<GraphResourceInfo> Resources => _resources;

    /// <summary>Every pass declared, in the order they were added.</summary>
    public IReadOnlyList<GraphPass> Passes => _passes;

    /// <summary>Declares a render target the graph owns, pooled across Frames.</summary>
    /// <param name="name">Its name in plan dumps and logs; unique in the graph.</param>
    /// <param name="format">Its format, such as <see cref="VkFormat.R16G16B16A16SFloat"/> for the scene.</param>
    /// <param name="size">Its size relative to the output.</param>
    /// <exception cref="ArgumentException">The name is empty or taken, or the format is undefined.</exception>
    public GraphResource CreateTarget(string name, VkFormat format, TargetSize size = TargetSize.Full)
    {
        if (size == TargetSize.Fixed)
        {
            throw new ArgumentException($"Target '{name}' has a fixed size: declare it with CreateTarget(name, format, extent).", nameof(size));
        }

        CheckFormat(name, format);
        return AddResource(new GraphResourceInfo(name, format, size, null));
    }

    // The output target under an output size: a Full target in the swapchain's format, which RenderTargets.Resolve fills
    // in, so an HDR toggle that changes the format changes images, not the plan.
    internal GraphResource CreateOutputTarget(string name)
    {
        return AddResource(new GraphResourceInfo(name, VkFormat.Undefined, TargetSize.Full, null));
    }

    /// <summary>Declares a render target of a fixed extent, pooled across Frames: a 2D image, or a 3D one when <paramref name="extent"/>'s depth is above 1.</summary>
    /// <remarks>
    /// For images whose size does not follow the window, such as an Atmosphere's per-View lookup tables. A 3D target
    /// has one layer and one mip, so its barriers and views cover all of it. Like every target, it starts each Frame
    /// after the previous Frame's last use, and its first use in a Frame must write it.
    /// </remarks>
    /// <param name="name">Its name in plan dumps and logs; unique in the graph.</param>
    /// <param name="format">Its format, such as <see cref="VkFormat.R16G16B16A16SFloat"/>.</param>
    /// <param name="extent">Its width, height and depth in texels, each at least 1.</param>
    /// <exception cref="ArgumentException">The name is empty or taken, or the format is undefined.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A dimension of <paramref name="extent"/> is below 1.</exception>
    /// <example>
    /// <code>
    /// var froxels = graph.CreateTarget("aerial perspective", VkFormat.R16G16B16A16SFloat, new int3(32, 32, 32));
    /// </code>
    /// </example>
    public GraphResource CreateTarget(string name, VkFormat format, Brutal.Numerics.int3 extent)
    {
        if (extent.X < 1 || extent.Y < 1 || extent.Z < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(extent), extent, $"Target '{name}' needs a width, height and depth of at least 1 texel.");
        }

        CheckFormat(name, format);
        return AddResource(new GraphResourceInfo(name, format, TargetSize.Fixed, null, extent));
    }

    /// <summary>Declares an image the graph does not own, such as the swapchain image, bound each Frame.</summary>
    /// <param name="name">Its name in plan dumps and logs; unique in the graph.</param>
    /// <param name="import">Its layout and stage on entry, and the layout to leave it in.</param>
    /// <exception cref="ArgumentException">
    /// The name is empty or taken, or an image kept across Frames enters undefined or leaves in another layout.
    /// </exception>
    public GraphResource Import(string name, ImportedImage import)
    {
        if (!import.HandedOverEachFrame && (import.InitialLayout == VkImageLayout.Undefined || import.InitialLayout != import.FinalLayout))
        {
            throw new ArgumentException(
                $"Import '{name}' is kept across Frames, so it must leave each Frame in the defined layout it enters the next one, " +
                $"not {import.InitialLayout} to {import.FinalLayout}. Set HandedOverEachFrame if a semaphore hands it over each Frame.",
                nameof(import));
        }

        return AddResource(new GraphResourceInfo(name, VkFormat.Undefined, TargetSize.Full, import));
    }

    /// <summary>Adds a pass. Declare the images it uses on the returned pass.</summary>
    /// <param name="name">Its name in plan dumps and timings; unique in the graph.</param>
    /// <param name="phase">When it runs.</param>
    /// <param name="record">Records its commands; a static lambda or method.</param>
    /// <param name="state">What <paramref name="record"/> gets as <see cref="PassContext.State"/>, such as the pass's pipeline.</param>
    /// <exception cref="ArgumentException">The name is empty or taken.</exception>
    public GraphPass AddPass(string name, RenderPhase phase, PassRecorder record, object? state = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        CheckName(name, "pass");
        foreach (var pass in _passes)
        {
            if (pass.Name == name)
            {
                throw new ArgumentException($"The graph already has a pass named '{name}'. Pass names are unique.", nameof(name));
            }
        }

        var added = new GraphPass(this, name, phase, record, state, _added++);
        _passes.Add(added);
        Changed();
        return added;
    }

    /// <summary>Removes a pass, such as when its Feature is switched off.</summary>
    /// <returns>Whether the pass was in this graph.</returns>
    public bool Remove(GraphPass pass)
    {
        ArgumentNullException.ThrowIfNull(pass);
        if (!_passes.Remove(pass))
        {
            return false;
        }

        Changed();
        return true;
    }

    /// <summary>Compiles the passes into a plan: order, culled passes, barriers and lifetimes.</summary>
    /// <remarks>Pure: the same declarations give the same plan. It allocates, so call it only when <see cref="Version"/> changed.</remarks>
    /// <exception cref="InvalidOperationException">A pass reads an image that no earlier pass writes, or nothing writes an import that starts undefined. The message names both.</exception>
    public RenderPlan Compile() => PlanCompiler.Compile(this);

    internal void Changed() => Version++;

    internal void CheckResource(GraphResource resource)
    {
        if ((uint)resource.Index >= (uint)_resources.Count)
        {
            throw new ArgumentException($"Resource {resource.Index} is not in this graph; declare it with CreateTarget or Import first.", nameof(resource));
        }
    }

    private GraphResource AddResource(GraphResourceInfo info)
    {
        CheckName(info.Name, "image");
        foreach (var resource in _resources)
        {
            if (resource.Name == info.Name)
            {
                throw new ArgumentException($"The graph already has an image named '{info.Name}'. Image names are unique.", nameof(info));
            }
        }

        _resources.Add(info);
        Changed();
        return new GraphResource(_resources.Count - 1);
    }

    private static void CheckFormat(string name, VkFormat format)
    {
        if (format == VkFormat.Undefined)
        {
            throw new ArgumentException($"Target '{name}' needs a format, such as VkFormat.R16G16B16A16SFloat.", nameof(format));
        }
    }

    private static void CheckName(string name, string what)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException($"A graph {what} needs a name: plan dumps, logs and timings show it.", nameof(name));
        }
    }
}
