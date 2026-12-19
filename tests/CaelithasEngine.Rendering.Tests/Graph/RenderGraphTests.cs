using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Tests.Graph;

public sealed class RenderGraphTests
{
    private const VkPipelineStageFlags2 Shaders =
        VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit;

    // Written from the Vulkan spec's tables of stages, accesses and layouts, apart from ResourceAccesses, which both the
    // compiler and the hazard simulator read: a wrong row there would pass every other test.
    [Theory]
    [InlineData(ResourceAccess.ColorWrite, VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentWriteBit, VkImageLayout.ColorAttachmentOptimal, true, true, false)]
    [InlineData(ResourceAccess.ColorBlend, VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentReadBit | VkAccessFlags2.ColorAttachmentWriteBit, VkImageLayout.ColorAttachmentOptimal, true, false, true)]
    [InlineData(ResourceAccess.Sampled, VkPipelineStageFlags2.VertexShaderBit, VkAccessFlags2.ShaderSampledReadBit, VkImageLayout.ShaderReadOnlyOptimal, false, false, true)]
    [InlineData(ResourceAccess.Sampled, VkPipelineStageFlags2.FragmentShaderBit, VkAccessFlags2.ShaderSampledReadBit, VkImageLayout.ShaderReadOnlyOptimal, false, false, true)]
    [InlineData(ResourceAccess.Sampled, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderSampledReadBit, VkImageLayout.ShaderReadOnlyOptimal, false, false, true)]
    [InlineData(ResourceAccess.StorageRead, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit, VkImageLayout.General, false, false, true)]
    [InlineData(ResourceAccess.StorageWrite, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit, VkImageLayout.General, true, false, false)]
    [InlineData(ResourceAccess.StorageWrite, VkPipelineStageFlags2.FragmentShaderBit, VkAccessFlags2.ShaderStorageWriteBit, VkImageLayout.General, true, false, false)]
    [InlineData(ResourceAccess.TransferSource, VkPipelineStageFlags2.CopyBit | VkPipelineStageFlags2.BlitBit, VkAccessFlags2.TransferReadBit, VkImageLayout.TransferSrcOptimal, false, false, true)]
    [InlineData(ResourceAccess.TransferDestination, VkPipelineStageFlags2.CopyBit | VkPipelineStageFlags2.BlitBit | VkPipelineStageFlags2.ClearBit, VkAccessFlags2.TransferWriteBit, VkImageLayout.TransferDstOptimal, true, true, false)]
    [InlineData(ResourceAccess.DepthWrite, VkPipelineStageFlags2.EarlyFragmentTestsBit, VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit, VkImageLayout.DepthStencilAttachmentOptimal, true, true, false)]
    [InlineData(ResourceAccess.DepthWrite, VkPipelineStageFlags2.LateFragmentTestsBit, VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit, VkImageLayout.DepthStencilAttachmentOptimal, true, true, false)]
    [InlineData(ResourceAccess.DepthTest, VkPipelineStageFlags2.EarlyFragmentTestsBit, VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit, VkImageLayout.DepthStencilAttachmentOptimal, true, false, true)]
    [InlineData(ResourceAccess.DepthTest, VkPipelineStageFlags2.LateFragmentTestsBit, VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit, VkImageLayout.DepthStencilAttachmentOptimal, true, false, true)]
    public void ResourceAccesses_EachUse_CoversTheStageItRunsInWithTheSpecsAccessAndLayout(
        ResourceAccess access, VkPipelineStageFlags2 stage, VkAccessFlags2 flags, VkImageLayout layout, bool isWrite, bool discards, bool readsContent)
    {
        var info = ResourceAccesses.Of(access);

        Assert.Equal(stage, info.Stages & stage);
        Assert.Equal(flags, info.Access);
        Assert.Equal(layout, info.Layout);
        Assert.Equal((isWrite, discards, readsContent), (info.IsWrite, info.Discards, info.ReadsContent));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Compile_SceneUiAndOutput_OrdersByPhaseCullsUnreadPassesAndLeavesTheSwapchainReadyToPresent(bool withUi)
    {
        var graph = new RenderGraph();
        var scene = graph.CreateTarget("scene", VkFormat.R16G16B16A16SFloat);
        var ui = graph.CreateTarget("ui", VkFormat.R8G8B8A8UNorm);
        var bloom = graph.CreateTarget("bloom", VkFormat.R16G16B16A16SFloat, TargetSize.Half);
        var swapchain = graph.Import("swapchain", ImportedImage.Swapchain);

        // Added out of order: the output first, as the renderer does at start, then a game's passes.
        graph.AddPass("output", RenderPhase.Output, Nothing)
            .Use(scene, ResourceAccess.Sampled).UseIfWritten(ui, ResourceAccess.Sampled).Use(swapchain, ResourceAccess.ColorWrite);
        graph.AddPass("scene", RenderPhase.Scene, Nothing).Use(scene, ResourceAccess.ColorWrite);
        graph.AddPass("bloom", RenderPhase.PostProcess, Nothing).Use(scene, ResourceAccess.Sampled).Use(bloom, ResourceAccess.ColorWrite);
        if (withUi)
        {
            graph.AddPass("ui", RenderPhase.Ui, Nothing).Use(ui, ResourceAccess.ColorWrite);
        }

        var plan = graph.Compile();

        Assert.Equal(withUi ? ["scene", "ui", "output"] : ["scene", "output"], plan.Passes.Select(p => p.Pass.Name));
        Assert.Equal(["bloom"], plan.Culled);
        Assert.Equal(withUi, plan.Passes[^1].Uses.Any(u => u.Resource == ui));
        Assert.False(plan.Lifetimes[bloom.Index].IsUsed);
        Assert.Equal(new ResourceLifetime(0, withUi ? 2 : 1), plan.Lifetimes[scene.Index]);

        // The scene starts undefined after the previous Frame's read, and is sampled after its write.
        var first = Assert.Single(plan.BarriersBefore(plan.Passes[0]).ToArray());
        Assert.Equal(new GraphBarrier(
            scene.Index, Shaders, VkAccessFlags2.None,
            VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentWriteBit,
            VkImageLayout.Undefined, VkImageLayout.ColorAttachmentOptimal), first);
        var output = plan.BarriersBefore(plan.Passes[^1]).ToArray();
        Assert.Contains(new GraphBarrier(
            scene.Index, VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentWriteBit,
            Shaders, VkAccessFlags2.ShaderSampledReadBit,
            VkImageLayout.ColorAttachmentOptimal, VkImageLayout.ShaderReadOnlyOptimal), output);

        // The swapchain image chains onto the acquire semaphore's wait stage, then leaves for present.
        Assert.Contains(new GraphBarrier(
            swapchain.Index, VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.None,
            VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentWriteBit,
            VkImageLayout.Undefined, VkImageLayout.ColorAttachmentOptimal), output);
        Assert.Equal(
            [new GraphBarrier(swapchain.Index, VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentWriteBit,
                VkPipelineStageFlags2.None, VkAccessFlags2.None, VkImageLayout.ColorAttachmentOptimal, VkImageLayout.PresentSrcKHR)],
            plan.ExportBarriers.ToArray());
    }

    // The pool keys targets on this extent and dimension: a 3D target never shares a 2D one's image. A Scaled target
    // follows the render size, the Render Scale's share of the output, and every other one the output.
    [Theory]
    [InlineData(TargetSize.Full, 0, 0, 0, 1920, 1080, 1, false)]
    [InlineData(TargetSize.Half, 0, 0, 0, 960, 540, 1, false)]
    [InlineData(TargetSize.Quarter, 0, 0, 0, 480, 270, 1, false)]
    [InlineData(TargetSize.Scaled, 0, 0, 0, 1286, 724, 1, false)]
    [InlineData(TargetSize.Fixed, 192, 864, 1, 192, 864, 1, false)]
    [InlineData(TargetSize.Fixed, 256, 32, 32, 256, 32, 32, true)]
    public void CreateTarget_EachSize_ResolvesToItsExtentAndDimensionAtAnyOutput(TargetSize size, int x, int y, int z, int width, int height, int depth, bool is3D)
    {
        var graph = new RenderGraph();
        var target = size == TargetSize.Fixed
            ? graph.CreateTarget("table", VkFormat.R16G16B16A16SFloat, new int3(x, y, z))
            : graph.CreateTarget("target", VkFormat.R16G16B16A16SFloat, size);
        var info = graph.Resources[target.Index];

        Assert.Equal(new int3(width, height, depth), RenderTargets.ExtentOf(info, new int2(1920, 1080), new int2(1286, 724)));
        Assert.Equal(is3D, info.Is3D);
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.CreateTarget("empty", VkFormat.R16G16B16A16SFloat, new int3(8, 8, 0)));
    }

    [Fact]
    public void Compile_PassReadsAnImageNoEarlierPassWrites_FailsNamingThePassAndTheImage()
    {
        var graph = new RenderGraph();
        var scene = graph.CreateTarget("scene", VkFormat.R16G16B16A16SFloat);
        var swapchain = graph.Import("swapchain", ImportedImage.Swapchain);
        graph.AddPass("output", RenderPhase.Output, Nothing).Use(scene, ResourceAccess.Sampled).Use(swapchain, ResourceAccess.ColorWrite);
        graph.AddPass("late scene", RenderPhase.Capture, Nothing).Use(scene, ResourceAccess.ColorWrite).KeepAlive();

        var error = Assert.Throws<InvalidOperationException>(graph.Compile);

        Assert.Contains("'output' reads 'scene'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_Plan_RecordsTimestampsBarriersAndPassesInOrderWithoutAllocating()
    {
        var graph = new RenderGraph();
        var scene = graph.CreateTarget("scene", VkFormat.R16G16B16A16SFloat);
        var swapchain = graph.Import("swapchain", ImportedImage.Swapchain);
        var recorded = new int[1];
        graph.AddPass("scene", RenderPhase.Scene, static (in PassContext p) => ((int[])p.State!)[0]++, recorded)
            .Use(scene, ResourceAccess.ColorWrite);
        graph.AddPass("output", RenderPhase.Output, static (in PassContext p) => ((int[])p.State!)[0]++, recorded)
            .Use(scene, ResourceAccess.Sampled).Use(swapchain, ResourceAccess.ColorWrite);
        var plan = graph.Compile();
        var recorder = new FakeRecorder(capacity: 64);

        plan.Execute(ref recorder);

        Assert.Equal(
            ["timestamp 0", "barriers 1", "begin scene", "end scene", "timestamp 1", "barriers 2", "begin output", "end output", "timestamp 2", "barriers 1"],
            recorder.Events());
        Assert.Equal(2, recorded[0]);
        Allocations.AssertNone(() =>
        {
            recorder.Clear();
            plan.Execute(ref recorder);
        });
    }

    private static void Nothing(in PassContext pass)
    {
    }

    // Stores what the plan asked for in a preallocated array: no Vulkan, no allocation per Frame.
    private struct FakeRecorder(int capacity) : IGraphRecorder
    {
        private readonly (string Kind, int Value, string? Pass)[] _events = new (string, int, string?)[capacity];
        private readonly GraphImages _images = new();
        private int _count;

        public void Timestamp(int boundary) => _events[_count++] = ("timestamp", boundary, null);

        public void Barriers(ReadOnlySpan<GraphBarrier> barriers) => _events[_count++] = ("barriers", barriers.Length, null);

        public PassContext BeginPass(in PlannedPass pass)
        {
            _events[_count++] = ("begin", 0, pass.Pass.Name);
            return new PassContext(default, null, _images, pass, 0);
        }

        public void EndPass(in PlannedPass pass) => _events[_count++] = ("end", 0, pass.Pass.Name);

        public void Clear() => _count = 0;

        public readonly string[] Events() =>
            [.. _events.Take(_count).Select(e => e.Pass is null ? $"{e.Kind} {e.Value}" : $"{e.Kind} {e.Pass}")];
    }
}
