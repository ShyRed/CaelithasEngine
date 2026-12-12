using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Graph;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Graph;

public sealed class RenderPlanProperties
{
    private static readonly VkFormat[] Formats = [VkFormat.R16G16B16A16SFloat, VkFormat.R8G8B8A8UNorm, VkFormat.R32SFloat];

    // A use: which resource (0 is the swapchain, 1 an imported texture kept across Frames), how, and whether it is an
    // IfWritten read.
    private static readonly Gen<(int Resource, ResourceAccess Access, bool IfWritten)> Uses = Gen.Select(
        Gen.Int[0, 5], Gen.Enum<ResourceAccess>(), Gen.Int[0, 9], (resource, access, roll) => (resource, access, roll == 0));

    private static readonly Gen<(RenderPhase Phase, bool KeepAlive, (int Resource, ResourceAccess Access, bool IfWritten)[] Uses)> Passes =
        Gen.Select(Gen.Enum<RenderPhase>(), Gen.Int[0, 9], Uses.Array[1, 3], (phase, roll, uses) => (phase, roll == 0, uses));

    private static readonly Gen<(int Targets, (RenderPhase Phase, bool KeepAlive, (int Resource, ResourceAccess Access, bool IfWritten)[] Uses)[] Passes)> Graphs =
        Gen.Select(Gen.Int[1, 4], Passes.Array[1, 8]);

    [Fact]
    public void Compile_AnyGraph_PlanIsHazardFreeOverTwoFramesAndReadsWhatTheDeclaredOrderWrote()
    {
        Graphs.Sample(
            sample =>
            {
                var graph = Build(sample.Targets, sample.Passes);
                var order = graph.Passes.OrderBy(p => p.Phase).ToArray(); // OrderBy is stable: ties keep the order added

                RenderPlan plan;
                try
                {
                    plan = graph.Compile();
                }
                catch (InvalidOperationException)
                {
                    Assert.True(ReadsUndefined(order) || !order.Any(p => p.Uses.Any(u => u.Resource.Index == 0 && ResourceAccesses.Of(u.Access).IsWrite)),
                        "Compile failed although every read has an earlier writer and the swapchain is written.");
                    return;
                }

                var simulator = new HazardSimulator(plan);
                simulator.RunFrames(2);
                Assert.True(simulator.Hazards.Count == 0, string.Join('\n', simulator.Hazards) + "\n\n" + plan);

                // Culling never changes what a running pass reads, nor what the swapchain ends with. The second
                // Frame's texture still holds what the first Frame last wrote.
                foreach (var (pass, resource, writer) in simulator.Reads)
                {
                    var expected = LastWriterBefore(order, pass, resource) ?? (resource == 1 ? LastWriterBefore(order, null, 1) : null);
                    Assert.Equal(expected, writer);
                }

                Assert.Equal(LastWriterBefore(order, null, 0), simulator.ContentWriters[0]);
                Assert.All(plan.Culled, name => Assert.False(graph.Passes.Single(p => p.Name == name).IsKeptAlive));
                Assert.Equal(plan.Passes.Select(p => p.Pass), order.Where(p => !plan.Culled.Contains(p.Name)));
            },
            iter: 2000);
    }

    private static RenderGraph Build(int targets, (RenderPhase Phase, bool KeepAlive, (int Resource, ResourceAccess Access, bool IfWritten)[] Uses)[] passes)
    {
        var graph = new RenderGraph();
        graph.Import("swapchain", ImportedImage.Swapchain);
        graph.Import("texture", new ImportedImage(
            VkImageLayout.ShaderReadOnlyOptimal, VkPipelineStageFlags2.ComputeShaderBit, VkImageLayout.ShaderReadOnlyOptimal));
        for (var t = 0; t < targets; t++)
        {
            graph.CreateTarget($"target{t}", Formats[t % Formats.Length]);
        }

        for (var p = 0; p < passes.Length; p++)
        {
            var pass = graph.AddPass($"pass{p}", passes[p].Phase, static (in PassContext _) => { });
            if (passes[p].KeepAlive)
            {
                pass.KeepAlive();
            }

            foreach (var (resource, access, ifWritten) in passes[p].Uses.DistinctBy(u => u.Resource % (targets + 2)))
            {
                var r = new GraphResource(resource % (targets + 2));
                if (ifWritten && !ResourceAccesses.Of(access).IsWrite)
                {
                    pass.UseIfWritten(r, access);
                }
                else
                {
                    pass.Use(r, access);
                }
            }
        }

        return graph;
    }

    // Whether some pass reads content (not as IfWritten) with no writer before it in the declared order.
    private static bool ReadsUndefined(GraphPass[] order)
    {
        var written = new HashSet<int> { 1 }; // the imported texture arrives with content
        foreach (var pass in order)
        {
            if (pass.Uses.Any(u => ResourceAccesses.Of(u.Access).ReadsContent && !u.IfWritten && !written.Contains(u.Resource.Index)))
            {
                return true;
            }

            written.UnionWith(pass.Uses.Where(u => ResourceAccesses.Of(u.Access).IsWrite).Select(u => u.Resource.Index));
        }

        return false;
    }

    // The last pass before `pass` (or before the end, when null) in the declared order that writes the resource.
    private static string? LastWriterBefore(GraphPass[] order, string? pass, int resource)
    {
        string? writer = null;
        foreach (var candidate in order)
        {
            if (candidate.Name == pass)
            {
                break;
            }

            if (candidate.Uses.Any(u => u.Resource.Index == resource && ResourceAccesses.Of(u.Access).IsWrite))
            {
                writer = candidate.Name;
            }
        }

        return writer;
    }
}
