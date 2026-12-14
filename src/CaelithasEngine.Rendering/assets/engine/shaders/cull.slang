// The instance cull (CaelithasEngine.Rendering.Views.ViewPass, its "cull" pass): per View, one thread per instance
// tests its bounding sphere against the frustum, picks its Detail Level by the sphere's height on screen, and appends
// it to that level's draw command; then one thread per command copies the non-empty ones into a compact list that
// vkCmdDrawIndexedIndirectCount draws. InstanceCull is the CPU mirror of cullOne, in the same float operations.
// docs/design/rendering.md#gpu-driven-pipeline gives the reasons.

#include "instances.slang"

// What the cull tests (CullMode). Frustum culls by the View's frustum and picks Detail Levels. Later modes add tests:
// early and late passes against the Hi-Z pyramid, foliage, and a shadow cascade's box in place of the frustum.
static const uint ModeFrustum = 0;
[[vk::constant_id(0)]] const uint Mode = ModeFrustum;

// 64 threads, each taking up to four instances of one slice of a group. Slices past the 65,535 workgroups one row of
// a dispatch may hold continue in the next row.
static const uint GroupSize = 64;
static const uint SliceInstances = 256;
static const uint SliceRow = 65535;

// A run of up to SliceInstances instances of one group (CullSlice): one workgroup each.
struct Slice
{
    uint group;          // the group's row in groups
    uint first;          // its first instance's slot in the pool
    uint count;
    uint pad;
};

// One View's cull, and its compaction.
[[vk::push_constant]] cbuffer Cull
{
    Instance* instances;
    MeshRow* meshes;
    GroupView* groups;     // this View's
    Slice* slices;
    DrawCommand* commands; // this View's, one per mesh and Detail Level
    Visible* visible;      // this View's
    ViewConstants* view;
    DrawCommand* compact;  // this View's commands with instances, in any order
    uint* drawCount;       // how many compact holds
    uint commandCount;
    uint sliceCount;
    float4 planes;         // the side planes in view axes: right and left are (+-x, z) . (planes.x, planes.y), top and
                           // bottom (+-y, z) . (planes.z, planes.w); a sphere farther than its radius outside one is culled
};

// The Detail Level an instance draws in, or -1 when it draws in none: outside the frustum, or smaller on screen than
// its mesh's last level's switch height.
int cullOne(Instance instance, MeshRow mesh, GroupView group)
{
    float4 q = unpackRotation(instance.rotation);
    float3 centre = instance.position + rotate(q, mesh.sphere.xyz * instance.scale);
    float3 relative = (group.high.xyz + turn(group, centre)) + group.low.xyz;
    float radius = mesh.sphere.w * instance.scale * group.row0.w;
    float3 v = float3(dot(view->view0.xyz, relative), dot(view->view1.xyz, relative), dot(view->view2.xyz, relative));

    // The camera looks down -z; anything nearer than the near plane is clipped, so a sphere wholly nearer is culled.
    if (v.z - radius >= -view->projection.z
        || (v.x * planes.x) + (v.z * planes.y) > radius
        || (-v.x * planes.x) + (v.z * planes.y) > radius
        || (v.y * planes.z) + (v.z * planes.w) > radius
        || (-v.y * planes.z) + (v.z * planes.w) > radius)
    {
        return -1;
    }

    // Height on screen h = f r / d, as a fraction of the screen's; level i draws while h >= its switch height, tested
    // squared so there is no root or division.
    float focal = view->projection.y * radius;
    float near2 = focal * focal;
    float distance2 = dot(relative, relative);
    uint levels = mesh.info.y;
    for (uint level = 0; level < levels; level++)
    {
        float s = mesh.switchHeight[level];
        if (near2 >= (s * s) * distance2)
        {
            return int(level);
        }
    }

    return -1;
}

[shader("compute")]
[numthreads(GroupSize, 1, 1)]
void cull(uint3 workgroup : SV_GroupID, uint3 thread : SV_GroupThreadID)
{
    uint index = (workgroup.y * SliceRow) + workgroup.x;
    if (index >= sliceCount)
    {
        return;
    }

    Slice slice = slices[index];
    GroupView group = groups[slice.group];
    for (uint k = 0; k < SliceInstances / GroupSize; k++)
    {
        uint local = (k * GroupSize) + thread.x;
        if (local >= slice.count)
        {
            return;
        }

        uint slot = slice.first + local;
        Instance instance = instances[slot];
        MeshRow mesh = meshes[instance.mesh & IndexMask];
        int level = cullOne(instance, mesh, group);
        if (level >= 0)
        {
            uint command = mesh.info.x + uint(level);
            uint at;
            InterlockedAdd(commands[command].instanceCount, 1u, at);
            Visible entry;
            entry.instance = slot;
            entry.group = slice.group;
            visible[commands[command].firstInstance + at] = entry;
        }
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
    if (command.instanceCount == 0)
    {
        return;
    }

    uint slot;
    InterlockedAdd(*drawCount, 1u, slot);
    compact[slot] = command;
}
