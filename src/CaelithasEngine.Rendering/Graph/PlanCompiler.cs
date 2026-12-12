using System.Collections.Immutable;
using Brutal.VulkanApi;

namespace CaelithasEngine.Rendering.Graph;

// Compiles a RenderGraph's declarations into a RenderPlan. Pure: reads the declarations, allocates the plan.
// Barrier derivation follows Granite: per image, the last write (stages, access), the readers since, which accesses
// that write is visible to, and the layout. Layout changes get image barriers; everything else on one pass folds into
// one global memory barrier (Khronos synchronization examples: fewer, broader barriers are cheaper).
internal static class PlanCompiler
{
    public static RenderPlan Compile(RenderGraph graph)
    {
        var resources = graph.Resources.ToImmutableArray();
        var ordered = graph.Passes.ToArray();
        Array.Sort(ordered, static (a, b) => a.Phase != b.Phase ? a.Phase.CompareTo(b.Phase) : a.Order.CompareTo(b.Order));

        var live = Cull(ordered, resources);
        var culled = ImmutableArray.CreateBuilder<string>();
        var running = new List<GraphPass>();
        for (var i = 0; i < ordered.Length; i++)
        {
            if (live[i])
            {
                running.Add(ordered[i]);
            }
            else
            {
                culled.Add(ordered[i].Name);
            }
        }

        var uses = KeptUses(running, resources);
        var lifetimes = Lifetimes(uses, resources.Length);
        var barriers = ImmutableArray.CreateBuilder<GraphBarrier>();
        var passes = ImmutableArray.CreateBuilder<PlannedPass>(running.Count);

        // Targets and kept imports start each Frame after the previous Frame's last use: one dry run finds that state.
        var states = InitialStates(resources, previous: null);
        var dry = ImmutableArray.CreateBuilder<GraphBarrier>();
        for (var i = 0; i < running.Count; i++)
        {
            PassBarriers(uses[i], resources, states, lifetimes, i, dry);
        }

        Export(resources, states, uses, dry);
        states = InitialStates(resources, previous: states);
        for (var i = 0; i < running.Count; i++)
        {
            var start = barriers.Count;
            PassBarriers(uses[i], resources, states, lifetimes, i, barriers);
            passes.Add(new PlannedPass(running[i], start, barriers.Count - start, uses[i]));
        }

        var exportStart = barriers.Count;
        Export(resources, states, uses, barriers);
        return new RenderPlan(
            graph.Version, resources, passes.MoveToImmutable(), culled.ToImmutable(), barriers.ToImmutable(), exportStart, lifetimes);
    }

    // Walks back from the outputs: a pass runs if it is kept alive or writes content a later running pass or an
    // import's final state needs. A write that discards ends the need for what came before it.
    private static bool[] Cull(GraphPass[] ordered, ImmutableArray<GraphResourceInfo> resources)
    {
        var needed = new bool[resources.Length];
        for (var r = 0; r < resources.Length; r++)
        {
            needed[r] = !resources[r].IsTarget;
        }

        var live = new bool[ordered.Length];
        for (var i = ordered.Length - 1; i >= 0; i--)
        {
            var pass = ordered[i];
            var runs = pass.IsKeptAlive;
            foreach (var use in pass.Uses)
            {
                runs |= ResourceAccesses.Of(use.Access).IsWrite && needed[use.Resource.Index];
            }

            if (!runs)
            {
                continue;
            }

            live[i] = true;
            foreach (var use in pass.Uses)
            {
                var info = ResourceAccesses.Of(use.Access);
                if (info.Discards)
                {
                    needed[use.Resource.Index] = false;
                }
            }

            foreach (var use in pass.Uses)
            {
                var info = ResourceAccesses.Of(use.Access);
                if (info.ReadsContent || (info.IsWrite && !info.Discards))
                {
                    needed[use.Resource.Index] = true;
                }
            }
        }

        return live;
    }

    // Drops IfWritten reads of images nothing wrote yet, and fails on any other read of undefined content.
    private static ImmutableArray<GraphUse>[] KeptUses(List<GraphPass> running, ImmutableArray<GraphResourceInfo> resources)
    {
        var written = new bool[resources.Length];
        for (var r = 0; r < resources.Length; r++)
        {
            written[r] = resources[r].Import is { } import && import.InitialLayout != VkImageLayout.Undefined;
        }

        var kept = new ImmutableArray<GraphUse>[running.Count];
        for (var i = 0; i < running.Count; i++)
        {
            var builder = ImmutableArray.CreateBuilder<GraphUse>();
            foreach (var use in running[i].Uses)
            {
                var info = ResourceAccesses.Of(use.Access);
                if (info.ReadsContent && !written[use.Resource.Index])
                {
                    if (use.IfWritten)
                    {
                        continue;
                    }

                    throw new InvalidOperationException(
                        $"Pass '{running[i].Name}' reads '{resources[use.Resource.Index].Name}' ({use.Access}), but no earlier pass writes it. " +
                        "Add a pass in an earlier phase that writes it with ColorWrite, or declare the read with UseIfWritten.");
                }

                builder.Add(use);
            }

            foreach (var use in builder)
            {
                written[use.Resource.Index] |= ResourceAccesses.Of(use.Access).IsWrite;
            }

            kept[i] = builder.ToImmutable();
        }

        for (var r = 0; r < resources.Length; r++)
        {
            if (resources[r].Import is { InitialLayout: VkImageLayout.Undefined } && !written[r])
            {
                throw new InvalidOperationException(
                    $"Nothing writes '{resources[r].Name}', which starts each Frame undefined. Add a pass that writes it, such as the final pass.");
            }
        }

        return kept;
    }

    private static ImmutableArray<ResourceLifetime> Lifetimes(ImmutableArray<GraphUse>[] uses, int count)
    {
        var lifetimes = new ResourceLifetime[count];
        Array.Fill(lifetimes, new ResourceLifetime(-1, -1));
        for (var i = 0; i < uses.Length; i++)
        {
            foreach (var use in uses[i])
            {
                ref var lifetime = ref lifetimes[use.Resource.Index];
                lifetime = new ResourceLifetime(lifetime.First < 0 ? i : lifetime.First, i);
            }
        }

        return [.. lifetimes];
    }

    private static State[] InitialStates(ImmutableArray<GraphResourceInfo> resources, State[]? previous)
    {
        var states = new State[resources.Length];
        for (var r = 0; r < resources.Length; r++)
        {
            if (resources[r].Import is { } import && (import.HandedOverEachFrame || previous is null))
            {
                // The image arrives from outside the Frame: chain onto the stage that handed it over, such as the
                // acquire semaphore's wait stage.
                states[r] = new State
                {
                    Layout = import.InitialLayout, HasWrite = true, WriteStages = import.InitialStage,
                };
            }
            else if (resources[r].Import is { } kept)
            {
                // A kept import: after the previous Frame's last use, and after its producer on the first Frame, which
                // runs the same plan. Nothing is assumed visible yet.
                states[r] = previous![r] with
                {
                    HasWrite = true, WriteStages = previous[r].WriteStages | kept.InitialStage, Visible = default,
                };
            }
            else if (previous is not null)
            {
                // A target's first use each Frame comes after the previous Frame's last use on the same queue.
                states[r] = previous[r];
            }
        }

        return states;
    }

    private static void PassBarriers(
        ImmutableArray<GraphUse> uses, ImmutableArray<GraphResourceInfo> resources, State[] states,
        ImmutableArray<ResourceLifetime> lifetimes, int position, ImmutableArray<GraphBarrier>.Builder barriers)
    {
        var images = new List<GraphBarrier>(uses.Length);
        var global = default(GraphBarrier);
        var hasGlobal = false;
        foreach (var use in uses)
        {
            var r = use.Resource.Index;
            ref var state = ref states[r];
            var info = ResourceAccesses.Of(use.Access);

            // A target's first use in a Frame always starts from undefined: no content crosses Frames, and the image
            // may be new.
            var fresh = resources[r].IsTarget && lifetimes[r].First == position;
            var transition = fresh || state.Layout != info.Layout;
            var srcStages = (state.HasWrite ? state.WriteStages : VkPipelineStageFlags2.None) | state.ReadStages;
            var srcAccess = state.HasWrite ? state.WriteAccess : VkAccessFlags2.None;

            if (transition)
            {
                var oldLayout = fresh || info.Discards ? VkImageLayout.Undefined : state.Layout;
                images.Add(new GraphBarrier(r, Or(srcStages), srcAccess, info.Stages, info.Access, oldLayout, info.Layout));
            }
            else if (info.IsWrite ? state.HasWrite || state.ReadStages != 0 : state.HasWrite && !state.IsVisibleTo(info))
            {
                // Same layout: write after write or read (stages, plus writes made available), or read after write.
                var stages = info.IsWrite ? srcStages : state.WriteStages;
                global = hasGlobal
                    ? global with
                    {
                        SrcStages = global.SrcStages | stages,
                        SrcAccess = global.SrcAccess | srcAccess,
                        DstStages = global.DstStages | info.Stages,
                        DstAccess = global.DstAccess | info.Access,
                    }
                    : new GraphBarrier(-1, Or(stages), srcAccess, info.Stages, info.Access, VkImageLayout.Undefined, VkImageLayout.Undefined);
                hasGlobal = true;
            }

            if (info.IsWrite)
            {
                state = new State { Layout = info.Layout, HasWrite = true, WriteStages = info.Stages, WriteAccess = info.Access };
            }
            else if (transition)
            {
                // The transition wrote the image: later uses chain onto this barrier's destination stages, and its
                // writes are already available.
                state = new State
                {
                    Layout = info.Layout, HasWrite = true, WriteStages = info.Stages, ReadStages = info.Stages,
                    Visible = [(info.Stages, info.Access)],
                };
            }
            else
            {
                // The write is visible to this read now: it already was, or this pass's barrier made it so.
                state.ReadStages |= info.Stages;
                if (state.HasWrite)
                {
                    state.Visible = state.Visible.IsDefault ? [(info.Stages, info.Access)] : state.Visible.Add((info.Stages, info.Access));
                }
            }
        }

        // The global barrier goes first, then one image barrier per layout change: all recorded as one dependency.
        if (hasGlobal)
        {
            barriers.Add(global);
        }

        foreach (var barrier in images)
        {
            barriers.Add(barrier);
        }
    }

    // Leaves each import in its final layout, after everything the Frame did to it. A semaphore orders a handed-over
    // image after the transition; a kept import's next Frame chains on through the stages of its first use.
    private static void Export(
        ImmutableArray<GraphResourceInfo> resources, State[] states, ImmutableArray<GraphUse>[] uses, ImmutableArray<GraphBarrier>.Builder barriers)
    {
        for (var r = 0; r < resources.Length; r++)
        {
            if (resources[r].Import is not { } import || states[r].Layout == import.FinalLayout)
            {
                continue;
            }

            ref var state = ref states[r];
            var dstStages = import.HandedOverEachFrame ? VkPipelineStageFlags2.None : FirstUseStages(uses, r);
            barriers.Add(new GraphBarrier(
                r, Or(state.WriteStages | state.ReadStages), state.WriteAccess, dstStages, VkAccessFlags2.None,
                state.Layout, import.FinalLayout));
            state = new State { Layout = import.FinalLayout, HasWrite = true, WriteStages = dstStages };
        }
    }

    private static VkPipelineStageFlags2 FirstUseStages(ImmutableArray<GraphUse>[] uses, int resource)
    {
        foreach (var pass in uses)
        {
            foreach (var use in pass)
            {
                if (use.Resource.Index == resource)
                {
                    return ResourceAccesses.Of(use.Access).Stages;
                }
            }
        }

        return VkPipelineStageFlags2.None;
    }

    private static VkPipelineStageFlags2 Or(VkPipelineStageFlags2 stages) => stages == 0 ? VkPipelineStageFlags2.None : stages;

    // What the plan knows about one image at a point in the Frame.
    private struct State
    {
        public VkImageLayout Layout;
        public bool HasWrite;
        public VkPipelineStageFlags2 WriteStages;
        public VkAccessFlags2 WriteAccess;
        public VkPipelineStageFlags2 ReadStages;

        // The (stages, access) pairs the last write is visible to: a pair, never a union, since visibility to a
        // sampled read in the fragment stage says nothing about a storage read in the compute stage.
        public ImmutableArray<(VkPipelineStageFlags2 Stages, VkAccessFlags2 Access)> Visible;

        public readonly bool IsVisibleTo(in AccessInfo info)
        {
            if (Visible.IsDefault)
            {
                return false;
            }

            foreach (var (stages, access) in Visible)
            {
                if ((stages & info.Stages) == info.Stages && (access & info.Access) == info.Access)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
