using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Tests.Graph;

// The CPU twin of synchronization validation: replays a plan's barriers and uses on a model of Vulkan's rules and
// lists every hazard. Written apart from the plan compiler, from the spec's definitions:
// - an execution dependency orders an earlier operation before a barrier's destination stages when the barrier's
//   source stages include the operation's stage, or a stage an earlier barrier already ordered it before (a chain);
// - a write is made available by a barrier whose source access covers it, and visible to the destination stages and
//   accesses of a barrier chained after it;
// - a layout transition is a write that is ordered after the source scope and visible to the destination scope; one
//   from UNDEFINED discards the content.
// An image a semaphore hands over each Frame arrives afresh; every other image, kept imports included, carries its
// state into the next Frame on the same queue.
// It is stricter than Vulkan: stage masks are never widened to logically earlier or later stages, and an image
// barrier orders only its own image's operations.
internal sealed class HazardSimulator
{
    private readonly RenderPlan _plan;
    private readonly Image[] _images;

    public HazardSimulator(RenderPlan plan)
    {
        _plan = plan;
        _images = new Image[plan.Resources.Length];
        for (var r = 0; r < _images.Length; r++)
        {
            _images[r] = new Image { Layout = VkImageLayout.Undefined };
        }
    }

    public List<string> Hazards { get; } = [];

    // The pass that last wrote each image's content, by resource; null before any write.
    public string?[] ContentWriters => [.. _images.Select(image => image.ContentWriter)];

    // Each kept read of content, with the pass that wrote what it read.
    public List<(string Pass, int Resource, string? Writer)> Reads { get; } = [];

    // Replays the plan for consecutive Frames on one queue: handed-over images arrive afresh, the rest keep their state.
    public void RunFrames(int frames)
    {
        for (var frame = 0; frame < frames; frame++)
        {
            Reads.Clear();
            for (var r = 0; r < _images.Length; r++)
            {
                if (_plan.Resources[r].Import is { } import && (import.HandedOverEachFrame || frame == 0))
                {
                    _images[r] = new Image
                    {
                        Layout = import.InitialLayout,
                        LastWrite = new Operation { Stages = import.InitialStage, Available = true, NoData = true },
                    };
                }
            }

            foreach (var planned in _plan.Passes)
            {
                foreach (var barrier in _plan.BarriersBefore(planned))
                {
                    Apply(barrier, planned.Pass.Name);
                }

                foreach (var use in planned.Uses)
                {
                    Access(planned.Pass.Name, use);
                }
            }

            foreach (var barrier in _plan.ExportBarriers)
            {
                Apply(barrier, "export");
            }

            for (var r = 0; r < _images.Length; r++)
            {
                if (_plan.Resources[r].Import is { } import && _images[r].Layout != import.FinalLayout)
                {
                    Hazards.Add($"frame {frame}: '{_plan.Resources[r].Name}' ends in {_images[r].Layout}, not {import.FinalLayout}");
                }
            }
        }
    }

    private void Apply(GraphBarrier barrier, string pass)
    {
        if (barrier.IsGlobal)
        {
            foreach (var image in _images)
            {
                Order(image, barrier);
            }

            return;
        }

        var target = _images[barrier.Resource];
        var name = _plan.Resources[barrier.Resource].Name;
        if (barrier.OldLayout == barrier.NewLayout)
        {
            Order(target, barrier);
            return;
        }

        if (barrier.OldLayout != VkImageLayout.Undefined && barrier.OldLayout != target.Layout)
        {
            Hazards.Add($"{pass}: '{name}' transitions from {barrier.OldLayout} but is in {target.Layout}");
        }

        // The transition writes the image: it must follow the last write (made available) and every read since.
        if (target.LastWrite is { } write)
        {
            if (!Before(write, barrier.SrcStages))
            {
                Hazards.Add($"{pass}: '{name}' transition is not ordered after the write at {write.Stages}");
            }
            else if (!write.Available && (write.Access & barrier.SrcAccess) != write.Access)
            {
                Hazards.Add($"{pass}: '{name}' transition does not make the write {write.Access} available");
            }
        }

        foreach (var read in target.Readers)
        {
            if (!Before(read, barrier.SrcStages))
            {
                Hazards.Add($"{pass}: '{name}' transition is not ordered after the read at {read.Stages}");
            }
        }

        target.Layout = barrier.NewLayout;
        if (barrier.OldLayout == VkImageLayout.Undefined)
        {
            target.ContentWriter = null;
        }

        target.Readers.Clear();
        var transition = new Operation { Synced = barrier.DstStages, Available = true };
        transition.Visible.Add((barrier.DstStages, barrier.DstAccess));
        target.LastWrite = transition;
    }

    private static void Order(Image image, GraphBarrier barrier)
    {
        if (image.LastWrite is { } write && Before(write, barrier.SrcStages))
        {
            write.Synced |= barrier.DstStages;
            if (write.Available || (write.Access & barrier.SrcAccess) == write.Access)
            {
                write.Available = true;
                write.Visible.Add((barrier.DstStages, barrier.DstAccess));
            }
        }

        foreach (var read in image.Readers)
        {
            if (Before(read, barrier.SrcStages))
            {
                read.Synced |= barrier.DstStages;
            }
        }
    }

    private void Access(string pass, GraphUse use)
    {
        var info = ResourceAccesses.Of(use.Access);
        var image = _images[use.Resource.Index];
        var name = _plan.Resources[use.Resource.Index].Name;
        if (image.Layout != info.Layout)
        {
            Hazards.Add($"{pass}: '{name}' used as {use.Access} in {image.Layout}, needs {info.Layout}");
        }

        if (image.LastWrite is { } write)
        {
            if (!Covers(write.Synced, info.Stages))
            {
                Hazards.Add($"{pass}: {use.Access} of '{name}' is not ordered after the write at {write.Stages}");
            }
            else if (info.IsWrite && !write.Available)
            {
                Hazards.Add($"{pass}: {use.Access} of '{name}' overwrites {write.Access} that was never made available");
            }
            else if (!info.IsWrite && !write.NoData && !write.Visible.Any(v => Covers(v.Stages, info.Stages) && (v.Access & info.Access) == info.Access))
            {
                Hazards.Add($"{pass}: {use.Access} of '{name}' does not see the write {write.Access}");
            }
        }

        if (info.ReadsContent)
        {
            Reads.Add((pass, use.Resource.Index, image.ContentWriter));
        }

        if (info.IsWrite)
        {
            foreach (var read in image.Readers)
            {
                if (!Covers(read.Synced, info.Stages))
                {
                    Hazards.Add($"{pass}: {use.Access} of '{name}' is not ordered after the read at {read.Stages}");
                }
            }

            image.Readers.Clear();
            image.LastWrite = new Operation { Stages = info.Stages, Access = info.Access };
            image.ContentWriter = pass;
        }
        else
        {
            image.Readers.Add(new Operation { Stages = info.Stages });
        }

    }

    // Whether a barrier with these source stages orders the operation: every stage it may run in is among them, or an
    // earlier barrier already ordered it before one of them.
    private static bool Before(Operation operation, VkPipelineStageFlags2 srcStages) =>
        (srcStages & VkPipelineStageFlags2.AllCommandsBit) != 0 ||
        (operation.Stages != 0 && (operation.Stages & srcStages) == operation.Stages) ||
        (operation.Synced & srcStages) != 0;

    private static bool Covers(VkPipelineStageFlags2 ordered, VkPipelineStageFlags2 stages) =>
        (ordered & VkPipelineStageFlags2.AllCommandsBit) != 0 || (ordered & stages) == stages;

    private sealed class Image
    {
        public VkImageLayout Layout;
        public Operation? LastWrite;
        public string? ContentWriter;
        public List<Operation> Readers { get; } = [];
    }

    private sealed class Operation
    {
        public VkPipelineStageFlags2 Stages;
        public VkAccessFlags2 Access;
        public VkPipelineStageFlags2 Synced;
        public bool Available;

        // The import's hand-over: nothing to make visible, only an order to keep.
        public bool NoData;

        public List<(VkPipelineStageFlags2 Stages, VkAccessFlags2 Access)> Visible { get; } = [];
    }
}
