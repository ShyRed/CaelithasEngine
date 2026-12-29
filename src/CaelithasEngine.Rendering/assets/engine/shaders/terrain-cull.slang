// The terrain Node cull (CaelithasEngine.Rendering.Terrain.TerrainDraw): one thread per Node the CPU kept in a View
// (resident, in the frustum, above the horizon) copies its NodeRecord into its batch's run of the phase's visible
// records and counts it in the phase's draw command, which the Views pass draws with vkCmdDrawIndexedIndirectCount. Two
// phases, as cull.slang's: early draws the Nodes whose visibility bit last Frame's late phase set, with no occlusion
// test; late tests every Node against the Hi-Z pyramid of the early draws, rewrites its bit, and draws those visible
// now that early did not. So terrain occludes terrain, and the Nodes drawn early occlude every late instance.
// docs/design/terrain-rendering.md#culling gives the reasons.

#include "hiz-test.slang"

static const uint ModeEarly = 0;
static const uint ModeLate = 1;
[[vk::constant_id(0)]] const uint Mode = ModeEarly;

// A NodeRecord's uint4s, as TerrainDraw's pipelines say: one that is off draws from anywhere, and the device is lost.
[[vk::constant_id(1)]] const uint RecordWords = 6;

// What the cull knows of one Node: TerrainDraw.NodeCull.
struct NodeCull
{
    float4 sphere;       // xyz: the centre in the View's axes, metres from the eye; w: the radius, skirt included
    uint command;        // its batch's early draw command; the late one follows it
    uint bit;            // its visibility bit: View, terrain and Tile Pool slot
    uint run;            // its batch's first record, where the batch's run starts in each phase's visible records
    uint pad;
};

// The View's Hi-Z pyramid (hiz.slang), as cull.slang binds it.
[[vk::binding(0, 0)]] Texture2D<float> pyramid;

[[vk::push_constant]] cbuffer NodeCulls
{
    float4 projection;   // the View's: x = f / aspect, y = f, z = near
    uint4* records;      // every NodeRecord of the Frame, RecordWords uint4 each (terrain.slang reads them)
    NodeCull* culls;     // beside them
    uint* commands;      // VkDrawIndexedIndirectCommand, five uints each, two per batch
    uint4* visible;      // the visible records: the early phase's, then from lateBase the late phase's
    uint* visibility;    // one bit per View, terrain and Tile Pool slot, kept across Frames
    uint2 area;          // the View's size in pixels
    uint first;          // the dispatch's first record
    uint count;          // and how many
    uint levels;         // the pyramid's levels for the View's area
    uint lateBase;       // the Frame's record count: where the late phase's visible records start
};

[shader("compute")]
[numthreads(64, 1, 1)]
void cullNodes(uint3 thread : SV_DispatchThreadID)
{
    if (thread.x >= count)
    {
        return;
    }

    uint index = first + thread.x;
    NodeCull node = culls[index];
    uint word = node.bit >> 5;
    uint bit = 1u << (node.bit & 31u);
    bool wasVisible = (visibility[word] & bit) != 0;
    bool draws = wasVisible;
    uint command = node.command;
    uint at = node.run;
    if (Mode == ModeLate)
    {
        // Every Node is tested again, the early ones too, so one hidden since last Frame loses its bit. Only this
        // thread changes its bit; others may change the word's other bits at the same time.
        bool visibleNow = !occludedBy(pyramid, projection, area, levels, node.sphere.xyz, node.sphere.w);
        if (visibleNow != wasVisible)
        {
            if (visibleNow)
            {
                InterlockedOr(visibility[word], bit);
            }
            else
            {
                InterlockedAnd(visibility[word], ~bit);
            }
        }

        draws = visibleNow && !wasVisible;
        command += 1;
        at += lateBase;
    }

    if (draws)
    {
        uint n;
        InterlockedAdd(commands[(command * 5) + 1], 1u, n);
        uint to = (at + n) * RecordWords;
        uint from = index * RecordWords;
        visible[to] = records[from];
        visible[to + 1] = records[from + 1];
        visible[to + 2] = records[from + 2];
        visible[to + 3] = records[from + 3];
        visible[to + 4] = records[from + 4];
    }
}
