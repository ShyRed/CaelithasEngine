using System.Globalization;
using System.Text;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Devices;

/// <summary>A queue the GPU marks its way through.</summary>
internal enum GpuMarkQueue
{
    /// <summary>The graphics queue: a Frame's passes, in order.</summary>
    Frame,

    /// <summary>The transfer-only queue: a Frame's uploads.</summary>
    Uploads,
}

/// <summary>The CPU's half of <see cref="GpuMarks"/>: which steps each Frame in flight has, the marks that stand for them, and what marks read back mean.</summary>
/// <remarks>
/// Each queue's slot has two marks: the last step "reached" and the last one "finished", as a step's number in its Frame.
/// A mark also holds the Frame's low bits, so what an earlier Frame left in the slot, or anything else, counts as nothing.
/// </remarks>
internal sealed class GpuTrail
{
    /// <summary>How many marks there are: the "reached" and the "finished" of every queue's slots.</summary>
    public const int Marks = 2 * Queues * Slots;

    private const int Slots = Swapchain.FramesInFlight;
    private const int Queues = 2;
    private const int StepBits = 12;

    private const int StepMask = (1 << StepBits) - 1;

    // The steps with a name of their own, far more than a Frame's passes. Those after them count, but read as one.
    private const int MaxNames = 128;

    // The most steps one Frame names as unfinished: passes overlap by a few, so more says nothing.
    private const int MaxNamed = 6;

    private readonly Track[] _tracks = new Track[Queues * Slots];

    public GpuTrail()
    {
        for (var i = 0; i < _tracks.Length; i++)
        {
            _tracks[i].Names = new string[MaxNames];
        }
    }

    /// <summary>Where a slot's "reached" mark is; its "finished" is the next one.</summary>
    [HotPath]
    public static int Place(GpuMarkQueue queue, int slot) => (((int)queue * Slots) + slot) * 2;

    /// <summary>Starts a slot's steps for a Frame.</summary>
    [HotPath]
    public void Begin(GpuMarkQueue queue, int slot, long frame)
    {
        ref var track = ref _tracks[Place(queue, slot) / 2];
        track.Used = true;
        track.Frame = frame;
        track.Count = 0;
    }

    /// <summary>Adds a step to the slot's Frame.</summary>
    /// <returns>The mark that says the GPU reached it.</returns>
    [HotPath]
    public int Enter(GpuMarkQueue queue, int slot, string name)
    {
        ref var track = ref _tracks[Place(queue, slot) / 2];
        if (track.Count < MaxNames)
        {
            track.Names[track.Count] = name;
        }

        track.Count = Math.Min(track.Count + 1, StepMask);
        return Mark(track.Frame, track.Count);
    }

    /// <summary>The mark that says the GPU finished the slot's newest step.</summary>
    [HotPath]
    public int Leave(GpuMarkQueue queue, int slot)
    {
        ref var track = ref _tracks[Place(queue, slot) / 2];
        return Mark(track.Frame, track.Count);
    }

    /// <summary>How far the GPU got in each Frame in flight, oldest first; uploads only where they are not finished.</summary>
    /// <param name="marks">What the GPU wrote, at <see cref="Place"/>.</param>
    public string Describe(ReadOnlySpan<int> marks)
    {
        var text = new StringBuilder();
        Span<int> order = stackalloc int[Slots];
        for (var queue = 0; queue < Queues; queue++)
        {
            for (var slot = 0; slot < Slots; slot++)
            {
                order[slot] = (queue * Slots) + slot;
            }

            order.Sort((a, b) => _tracks[a].Frame.CompareTo(_tracks[b].Frame));
            foreach (var index in order)
            {
                ref readonly var track = ref _tracks[index];
                var finished = Step(track, marks[(index * 2) + 1]);
                var reached = Math.Max(finished, Step(track, marks[index * 2]));
                var uploads = queue == (int)GpuMarkQueue.Uploads;
                if (!track.Used || (uploads && finished == track.Count))
                {
                    continue;
                }

                text.Append(text.Length == 0 ? "" : ". ").Append(uploads ? "Uploads of Frame " : "Frame ")
                    .Append(track.Frame.ToString(CultureInfo.InvariantCulture)).Append(": ");
                Describe(text, track, reached, finished);
            }
        }

        return text.ToString();
    }

    private static void Describe(StringBuilder text, in Track track, int reached, int finished)
    {
        if (finished == track.Count)
        {
            text.Append("finished");
            return;
        }

        if (reached == 0)
        {
            text.Append("not begun");
            return;
        }

        if (finished > 0)
        {
            text.Append("finished ").Append(Name(track, finished - 1)).Append(", ");
        }

        if (reached == finished)
        {
            text.Append("had not begun ").Append(Name(track, finished));
            return;
        }

        // Every step in between had begun, and none is known to be done: passes overlap.
        text.Append("was in ").Append(Name(track, finished));
        for (var step = finished + 1; step < Math.Min(reached, finished + MaxNamed); step++)
        {
            text.Append(", ").Append(Name(track, step));
        }

        if (reached - finished > MaxNamed)
        {
            text.Append(CultureInfo.InvariantCulture, $" and {reached - finished - MaxNamed} more");
        }
    }

    private static string Name(in Track track, int step) => step < MaxNames ? track.Names[step] : "a later step";

    [HotPath]
    private static int Mark(long frame, int step) => (int)(frame << StepBits) | step;

    // The step a mark names, 0 for a mark this Frame did not write.
    private static int Step(in Track track, int mark)
    {
        var step = mark & StepMask;
        return step <= track.Count && mark == Mark(track.Frame, step) ? step : 0;
    }

    private struct Track
    {
        public string[] Names;
        public int Count;
        public long Frame;
        public bool Used;
    }
}
