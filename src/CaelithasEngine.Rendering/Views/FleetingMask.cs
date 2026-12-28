using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Views;

// The Fleeting Mask (docs/design/temporal-aa.md, "Fleeting things"): how much of each pixel of the Scene Target is something that
// has no motion of its own in the motion target, 0 to 1, for TAA's resolve and a plug-in upscaler. A pass that draws such things
// writes their share beside their colour. In each Frame it draws any, it asks Begin how to load the mask and calls Show for each
// View they show in. A View nothing fleeting showed in for some Frames takes the resolve that knows nothing of it. Owned by the
// main thread.
internal sealed class FleetingMask(GraphResource target)
{
    public const VkFormat Format = VkFormat.R8UNorm;

    // How many Frames after it last showed something a View still takes the resolve that lets it go: after as many, less than a
    // thirtieth of a pixel's history is left of it.
    public const int Frames = 16;

    private long[] _shown = [];
    private long _begun = -1;

    public GraphResource Target { get; } = target;

    // How the next pass that writes the mask this Frame loads it: the first clears it.
    [HotPath]
    public VkAttachmentLoadOp Begin(long frame)
    {
        var first = _begun != frame;
        _begun = frame;
        return first ? VkAttachmentLoadOp.Clear : VkAttachmentLoadOp.Load;
    }

    // Something fleeting shows in a View this Frame.
    [HotPath]
    public void Show(long frame, int view)
    {
        if (view >= _shown.Length)
        {
            var had = _shown.Length;
            Array.Resize(ref _shown, Math.Max(view + 1, 4));
            _shown.AsSpan(had).Fill(-Frames);
        }

        _shown[view] = frame;
    }

    // Whether the mask holds something of a View this Frame.
    [HotPath]
    public bool Shows(long frame, int view) => view < _shown.Length && _shown[view] == frame;

    // Whether the View shows something fleeting or its history may still hold some.
    [HotPath]
    public bool Lingers(long frame, int view) => view < _shown.Length && frame - _shown[view] < Frames;
}
