using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Swapchains;

// Careful submits: a Frame's commands go into one command buffer a part, mostly a pass, and are sent one after another. Each is
// named in the log first and waited for before the next, so once something hangs nothing more is sent, and what hung has a name.
//
// The Frame is still recorded whole before anything is sent: a pass may write what an earlier one's commands read, as a single
// submit lets it.
public sealed unsafe partial class Swapchain
{
    // The parts of the Frame being recorded, in order; empty in a Frame of one submit.
    private readonly List<string> _parts = [];

    // Each slot's command buffers after its first, from its pool, made as they are needed.
    private readonly List<VkCommandBuffer>[] _more = [[], []];

    // Whether Frames that begin from now on are sent part by part.
    internal bool Careful { get; set; }

    private int PartCount => Math.Max(_parts.Count, 1);

    // Ends a part's commands and begins the next one's; the same commands again unless the Frame is careful. All state bound in
    // the old ones is gone, as at the start of a Frame.
    [HotPath]
    internal VkCommandBuffer NextPart(int slot) => _parts.Count == 0 ? _commands[slot] : BeginPart(slot);

    // Names the part being recorded. One that gets no name holds what comes after the last pass.
    [HotPath]
    internal void NamePart(string name)
    {
        if (_parts.Count > 0)
        {
            _parts[^1] = name;
        }
    }

    [HotPath]
    private VkCommandBuffer PartCommands(int slot, int part) => part == 0 ? _commands[slot] : _more[slot][part - 1];

    [HotPath]
    private void BeginParts()
    {
        _parts.Clear();
        if (Careful)
        {
            _parts.Add("uploads");
        }
    }

    private VkCommandBuffer BeginPart(int slot)
    {
        ref var table = ref _device.PInvoke;
        GpuDevice.Check(table.vkEndCommandBuffer.Invoke(PartCommands(slot, _parts.Count - 1)), "vkEndCommandBuffer");
        if (_more[slot].Count < _parts.Count)
        {
            _more[slot].Add(_device.AllocateCommandBuffer(
                new VkCommandBufferAllocateInfo { CommandPool = _pools[slot], Level = VkCommandBufferLevel.Primary }).Handle);
        }

        _parts.Add("the barriers after the last pass");
        var commands = PartCommands(slot, _parts.Count - 1);
        var begin = new VkCommandBufferBeginInfo { Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit };
        GpuDevice.Check(table.vkBeginCommandBuffer.Invoke(commands, &begin), "vkBeginCommandBuffer");
        return commands;
    }

    private void AnnouncePart(int part, long number)
    {
        if (_parts.Count > 0)
        {
            _gpu.Announce(_parts[part], number);
        }
    }

    // After the last part too, so only one Frame is ever on its way.
    private void WaitForPart(int slot, int part, long number)
    {
        if (_parts.Count > 0 && !_gpu.WaitForFences(_inFlight.AsSpan(slot, 1), $"vkWaitForFences for {_parts[part]} of Frame {number}"))
        {
            _gpu.ThrowIfLost();
        }
    }
}
