// The cull's compaction (CaelithasEngine.Rendering.Views.ViewPass): after each cull phase, one thread per draw command
// copies the instances the phase appended, those past the command's base, into its pipeline bucket's run of the
// phase's compact list, with the command's material row beside it, and moves the base past them. Each bucket's run is
// drawn by one vkCmdDrawIndexedIndirectCount. Commands with none are left out.

#include "instances.slang"

static const uint GroupSize = 64;

// What the compaction needs of a command beside it (CommandInfo): its material's row and its pipeline bucket.
struct CommandInfo
{
    uint material;
    uint bucket;
};

[[vk::push_constant]] cbuffer Compact
{
    DrawCommand* commands; // this View's, one per mesh, Detail Level and Submesh, with every phase's instances so far
    uint* base;            // this View's: per command, the instances earlier phases drew
    DrawCommand* compact;  // this phase's commands with instances, each bucket's in its own run, in any order within it
    uint* drawCount;       // this phase's: per bucket, how many of its run compact holds
    CommandInfo* infos;    // per command
    uint* bucketStarts;    // per bucket, its run's first entry in compact and drawMaterials
    uint* drawMaterials;   // this phase's: the material row of each entry of compact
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
    CommandInfo info = infos[id.x];
    uint slot;
    InterlockedAdd(drawCount[info.bucket], 1u, slot);
    uint at = bucketStarts[info.bucket] + slot;
    compact[at] = command;
    drawMaterials[at] = info.material;
}
