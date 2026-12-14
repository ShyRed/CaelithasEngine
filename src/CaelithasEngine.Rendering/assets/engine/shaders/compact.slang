// The cull's compaction (CaelithasEngine.Rendering.Views.ViewPass): after each cull phase, one thread per draw command
// copies the instances the phase appended, those past the command's base, into the phase's compact list, which
// vkCmdDrawIndexedIndirectCount draws, and moves the base past them. Commands with none are left out.

#include "instances.slang"

static const uint GroupSize = 64;

[[vk::push_constant]] cbuffer Compact
{
    DrawCommand* commands; // this View's, one per mesh and Detail Level, with every phase's instances so far
    uint* base;            // this View's: per command, the instances earlier phases drew
    DrawCommand* compact;  // this phase's commands with instances, in any order
    uint* drawCount;       // how many compact holds
    uint commandCount;
};

[shader("compute")]
[numthreads(GroupSize, 1, 1)]
void compactCommands(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= commandCount)
    {
        return;
    }

    DrawCommand command = commands[id.x];
    uint drawn = base[id.x];
    if (command.instanceCount == drawn)
    {
        return;
    }

    base[id.x] = command.instanceCount;
    command.firstInstance += drawn;
    command.instanceCount -= drawn;
    uint slot;
    InterlockedAdd(*drawCount, 1u, slot);
    compact[slot] = command;
}
