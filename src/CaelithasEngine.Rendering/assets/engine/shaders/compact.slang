// The cull's compaction (CaelithasEngine.Rendering.Views.ViewPass): after each cull phase, one thread per draw command
// copies the instances the phase appended, those past the command's bases, into the phase's compact list: the front of
// the command's run (not fading) into its pipeline bucket's run, the back (fading) into its faded bucket's, each with
// the command's material row beside it, and moves the bases past them. Each bucket's run is drawn by one
// vkCmdDrawIndexedIndirectCount. Commands with none are left out.

#include "instances.slang"

static const uint GroupSize = 64;

// What the compaction needs of a command beside it (CommandInfo): its material's row and its pipeline bucket.
struct CommandInfo
{
    uint material;
    uint bucket;
};

// The mesh buckets go vertex kind, then fragment shader (solid, faded, masked), then sidedness (ViewPass.Buckets), and
// the Impostor bucket follows them; a solid command's fading instances draw in the faded bucket beside it, a masked
// one's and an Impostor's in their own, as their shaders always discard.
static const uint MeshBuckets = 12;

uint fadedBucket(uint bucket)
{
    return bucket < MeshBuckets && (bucket % 6) < 2 ? bucket + 2 : bucket;
}

[[vk::push_constant]] cbuffer Compact
{
    DrawCommand* commands; // this View's, one per mesh, Detail Level and Submesh, with every phase's instances so far,
                           // then an end marker whose firstInstance ends the last run
    uint2* base;           // this View's: per command, the instances earlier phases drew from its run's front and back
    uint* faded;           // this View's: per command, the fading instances at its run's back so far
    DrawCommand* compact;  // this phase's commands with instances, each bucket's in its own run, in any order within it
    uint* drawCount;       // this phase's: per bucket, how many of its run compact holds
    CommandInfo* infos;    // per command
    uint* bucketStarts;    // per bucket, its run's first entry in compact and drawMaterials
    uint* drawMaterials;   // this phase's: the material row of each entry of compact
    uint* stats;           // this View's or cascade's draw counts this Frame (ViewPass.DrawStats): indirect commands,
                           // instances and triangles, then the Anime hulls' commands and triangles, summed over its
                           // phases and read back once the Frame is done
    uint commandCount;
    uint outlines;         // 1 when the View's Shading Preset draws each solid and faded command again as its hull
};

void emit(DrawCommand command, uint bucket, uint material)
{
    uint slot;
    InterlockedAdd(drawCount[bucket], 1u, slot);
    uint at = bucketStarts[bucket] + slot;
    compact[at] = command;
    drawMaterials[at] = material;
    InterlockedAdd(stats[0], 1u);
    InterlockedAdd(stats[1], command.instanceCount);
    InterlockedAdd(stats[2], (command.indexCount / 3u) * command.instanceCount);
    if (outlines != 0 && bucket < MeshBuckets && (bucket % 6) < 4)
    {
        InterlockedAdd(stats[3], 1u);
        InterlockedAdd(stats[4], (command.indexCount / 3u) * command.instanceCount);
    }
}

[shader("compute")]
[numthreads(GroupSize, 1, 1)]
void compactCommands(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= commandCount)
    {
        return;
    }

    DrawCommand command = commands[id.x];
    uint2 drawn = base[id.x];
    uint back = faded[id.x];
    if (command.instanceCount == drawn.x && back == drawn.y)
    {
        return;
    }

    base[id.x] = uint2(command.instanceCount, back);
    CommandInfo info = infos[id.x];
    if (command.instanceCount != drawn.x)
    {
        DrawCommand run = command;
        run.firstInstance += drawn.x;
        run.instanceCount -= drawn.x;
        emit(run, info.bucket, info.material);
    }

    if (back != drawn.y)
    {
        // The back fills downwards from the run's end, so this phase's fading instances sit just below earlier ones.
        DrawCommand run = command;
        run.firstInstance = commands[id.x + 1].firstInstance - back;
        run.instanceCount = back - drawn.y;
        emit(run, fadedBucket(info.bucket), info.material);
    }
}
