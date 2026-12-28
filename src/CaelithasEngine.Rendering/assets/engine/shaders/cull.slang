// The instance cull (CaelithasEngine.Rendering.Views.ViewPass): per View, one thread per instance tests its bounding
// sphere against the frustum, picks its Detail Level by the sphere's height on screen, fading into the next level
// across a band above each switch height, and appends it to that level's draw command of each of its mesh's Submeshes
// (and to the next level's while it fades); compact.slang then copies each command's new instances into its pipeline
// bucket's run of the phase's compact list. Three phases share
// the commands, each appending after the last: early (what drew last Frame), late (the rest, against the Hi-Z pyramid
// the early draws built) and foliage (against the pyramid the late draws finished). InstanceCull and HiZ are the CPU
// mirror of pick and occluded, in the same float operations up to the GPU's rsqrt, sqrt, division and fused
// multiply-adds, so the two can differ only at a level, band, frustum or texel boundary.
// docs/design/rendering.md#gpu-driven-pipeline gives the reasons.

#include "instances.slang"
#include "hiz-test.slang"
#include "placement.slang"

// What the cull tests (CullMode). Early: frustum and Detail Level for solid instances that were visible last Frame,
// with no occlusion test, so nothing needs last Frame's transforms. Late: every solid instance against the pyramid of
// the early draws; it rewrites each one's visibility bit and draws those visible now that early did not. Foliage:
// alpha-tested and animated instances against the pyramid of every solid draw; they never feed it. Scatter: the GPU
// Scatter's instances alone, in the foliage phase after the foliage cull, against the same pyramid, thinned by their
// root's distance as mesh.slang shapes them (scatterDensity); they keep no visibility bit, as there are many and each
// is small. The Impostor needs no mode of its
// own: each mode picks it as the level past a mesh's, so a far tree culls in its usual phase. Shadow: the nearest sun
// cascade's casters (castShadow), every instance but the Scatter's, as grass casts no shadow. Cached: a cached
// cascade's casters (castCached), only those over one of its dirty rects, still: an Impostor where the cascade asks,
// else the mesh's Caster Level, else its last level.
static const uint ModeEarly = 0;
static const uint ModeLate = 1;
static const uint ModeFoliage = 2;
static const uint ModeScatter = 3;
static const uint ModeShadow = 4;
static const uint ModeCached = 5;
[[vk::constant_id(0)]] const uint Mode = ModeEarly;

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

// The View's Hi-Z pyramid (hiz.slang): every level, MIN of reversed-Z depth; level 0 is the View's area halved.
[[vk::binding(0, 0)]] Texture2D<float> pyramid;

// One View's cull.
[[vk::push_constant]] cbuffer Cull
{
    Instance* instances;
    MeshRow* meshes;
    GroupView* groups;     // this View's
    Slice* slices;
    DrawCommand* commands; // this View's, one per mesh, Detail Level and Submesh, level by level
    Visible* visible;      // this View's
    ViewConstants* view;
    uint* visibility;      // this View's: one bit per pool slot, set while the instance was visible after the late cull.
                           // Cached mode: the cascade's dirty rects, as float4 (x0, y0, x1, y1) in its light axes,
                           // metres from its centre, area.x of them
    uint* faded;           // this View's: per command, the fading instances appended from its run's end
    uint2 area;            // the View's size in pixels
    float4 planes;         // the side planes in view axes: right and left are (+-x, z) . (planes.x, planes.y), top and
                           // bottom (+-y, z) . (planes.z, planes.w); a sphere farther than its radius outside one is culled.
                           // Shadow and cached modes: the cascade's box in its light axes, x half its side, y how far
                           // it reaches away from the sun, z how far towards it. w not 0: a local
                           // light's face instead (ViewPass.LocalShadows), a pyramid 90 degrees wide from it
    uint sliceCount;       // the end of this dispatch's slices
    uint levels;           // the pyramid's levels for this View's area. Shadow mode: the casters' Detail Level in bits
                           // 0 to 7 (clamped to each mesh's last), and bit 8 set where a ready Impostor casts instead.
                           // Cached mode: bit 8 alone
    uint firstSlice;       // the first of this dispatch's slices: the Scatter groups' slices follow everyone else's
};

// What the cull picks for one instance (InstanceCull.Pick).
struct Pick
{
    int level;           // the Detail Level it draws in, or -1 when it draws in none
    uint fade;           // 0, or the threshold of its fade into level + 1, which it then also draws in
    float3 centre;       // its bounding sphere in view axes
    float radius;
};

// The Detail Level an instance draws in, or -1 when it draws in none: outside the frustum, or smaller on screen than
// its mesh's last level's switch height with no Impostor to draw, which is the level past the mesh levels. Inside the
// band above a switch it also draws in the next level, if any, the Impostor too. The frustum tests the sphere grown by
// grow, for a Scatter instance widened and swayed past its mesh's bounds; the Detail Level uses the mesh's.
Pick pick(Instance instance, MeshRow mesh, GroupView group, float grow)
{
    float4 q = unpackRotation(instance.rotation);
    // The sphere's centre placed as mesh.slang places a vertex: the instance's origin first meets the group's offset,
    // which cancels most of it, so a sphere 1 m from the camera is not off by a rounding of the origin's metres.
    float3 placed = turn(group, instance.position);
    float3 turned = turn(group, rotate(q, mesh.sphere.xyz * instance.scale));
    precise float3 relative = ((group.high.xyz + placed) + turned) + group.low.xyz;
    Pick result;
    result.level = -1;
    result.fade = 0;
    // The frustum and the pyramid see the sphere grown by the most the wind moves a vertex; the Detail Level does not.
    float size = instance.scale * group.row0.w;
    result.radius = (mesh.sphere.w + mesh.wind.z) * size * grow;
    float radius = result.radius;
    float3 v = float3(dot(view->view0.xyz, relative), dot(view->view1.xyz, relative), dot(view->view2.xyz, relative));
    result.centre = v;

    // The camera looks down -z; anything nearer than the near plane is clipped, so a sphere wholly nearer is culled.
    if (v.z - radius >= -view->projection.z
        || (v.x * planes.x) + (v.z * planes.y) > radius
        || (-v.x * planes.x) + (v.z * planes.y) > radius
        || (v.y * planes.z) + (v.z * planes.w) > radius
        || (-v.y * planes.z) + (v.z * planes.w) > radius)
    {
        return result;
    }

    // Height on screen h = f r / d, as a fraction of the screen's; level i draws while h >= its switch height, tested
    // squared so there is no root or division outside a fade band.
    float focal = view->projection.y * view->scatter.w * (mesh.sphere.w * size);
    float near2 = focal * focal;
    float distance2 = dot(relative, relative);
    uint levels = mesh.info.y;
    for (uint level = 0; level < levels; level++)
    {
        float s = mesh.switchHeight[level];
        float s2d2 = (s * s) * distance2;
        if (near2 >= s2d2)
        {
            result.level = int(level);
            float top = s * (1.0 + FadeBand);
            if (near2 < (top * top) * distance2)
            {
                // t runs from 0 at the switch to 1 at the band's top; the finer level keeps that share of the pixels.
                float t = (sqrt(near2 / s2d2) - 1.0) / FadeBand;
                result.fade = 1 + min(uint(max(t * 127.0, 0.0)), 126u);
            }

            return result;
        }
    }

    // Smaller than the last mesh level's switch: a mesh with an Impostor draws it, at any size, as the level past them.
    if (mesh.info.w != 0)
    {
        result.level = int(levels);
    }

    return result;
}

// Whether the sphere lies behind every texel of the View's pyramid under its projected box (hiz-test.slang).
bool occluded(float3 centre, float radius)
{
    return occludedBy(pyramid, view->projection, area, levels, centre, radius);
}

// Appends an instance to a command's run of the visible list: from the front while it does not fade, from the back
// while it does, so the two draw with different fragment shaders. An instance reaches a command at most once a Frame,
// so the two ends never meet; the next command's first instance is this run's end (the last has an end marker).
void append(uint command, uint slot, uint group, uint fade)
{
    uint at;
    uint index;
    if (fade == 0)
    {
        InterlockedAdd(commands[command].instanceCount, 1u, at);
        index = commands[command].firstInstance + at;
    }
    else
    {
        InterlockedAdd(faded[command], 1u, at);
        index = commands[command + 1].firstInstance - 1 - at;
    }

    Visible entry;
    entry.instance = slot;
    entry.group = group | (fade << FadeShift);
    visible[index] = entry;
}

// Places a Foliage instance for all the vertices of the mesh levels it draws in, and returns what names it in the
// visible list: its row in the View's placements, or its slot once those are full, when each vertex places it.
uint placedFor(Instance instance, MeshRow mesh, GroupView group, uint slot, uint groupRow)
{
    int left;
    InterlockedAdd(*view->placementsLeft, -1, left);
    if (left <= 0)
    {
        return slot;
    }

    GroupView last = view->previousGroups[groupRow];
    bool still = placedStill(view, mesh, group, last, true);
    PlacedInstance placed;
    placed.now = placementOf(view, instance, slot, mesh, group, poseNow(view, groups), true);
    placed.before = still ? placed.now : placementOf(view, instance, slot, mesh, last, poseBefore(view), true);
    placed.slot = slot;
    placed.albedo = instance.albedo | (still ? FlagStill : 0u);
    placed.radii = mesh.arrival.w;
    placed.scale = instance.scale * group.row0.w;
    uint row = uint(left - 1);
    view->placements[row] = placed;
    return row | FlagPlaced;
}

// Shadow mode's flag in levels: meshes with a ready Impostor cast it.
static const uint ShadowImpostors = 1u << 8;

// Shadow cascades never fade (InstanceCull.ArrivalShadowSwap): an arrival casts the mesh it replaced below this
// threshold and its own from it on, in every cascade at once.
static const uint ArrivalShadowSwap = 64;

// An instance of a CPU Scatter variant slot whose mesh arrived less than InstanceCull.ArrivalSeconds ago: it keeps the
// arrival's share of its pixels in the level it picked, with no Detail Level fade meanwhile, and the mesh it replaced,
// if any, keeps the rest in its own level. That side never draws its Impostor, whose frames would read the arriving
// mesh's row, and draws its last mesh level instead.
void arrive(Instance instance, MeshRow mesh, GroupView group, uint slot, uint groupRow, uint level, float grow)
{
    uint arrival = mesh.arrival.x;
    uint meshLevels = mesh.info.y;
    uint submeshes = mesh.info.z;
    if (level == meshLevels)
    {
        append(mesh.info.x + (meshLevels * submeshes), slot, groupRow, arrival);
    }
    else
    {
        for (uint submesh = 0; submesh < submeshes; submesh++)
        {
            append(mesh.info.x + (level * submeshes) + submesh, slot, groupRow, arrival);
        }
    }

    if (mesh.arrival.y == 0u)
    {
        return;
    }

    MeshRow previous = meshes[mesh.arrival.y - 1u];
    uint previousLevels = previous.info.y;
    Pick picked = pick(instance, previous, group, grow);
    if (previousLevels == 0u || picked.level < 0)
    {
        return;
    }

    uint command = previous.info.x + (min(uint(picked.level), previousLevels - 1u) * previous.info.z);
    for (uint submesh = 0; submesh < previous.info.z; submesh++)
    {
        append(command + submesh, slot, groupRow, arrival | FadeCoarser);
    }
}

// One instance as a cascade's caster: inside the cascade's box grown by its sphere, it draws in the cascade's Detail
// Level, or its mesh's last if it has fewer, or as its Impostor where the cascade asks for them. No Detail Level is
// picked by size and nothing fades, so a caster draws the same however the camera moves; nothing is occlusion-tested,
// as what hides a caster from the sun is not what the pyramid of any View holds.
// A sphere in a local light's face: its pyramid's sides lean 45 degrees from its axis.
bool inFace(float3 v, float radius)
{
    float margin = radius * 1.41421356;
    return abs(v.x) + v.z <= margin && abs(v.y) + v.z <= margin && dot(v, v) <= (planes.x + radius) * (planes.x + radius);
}

void castShadow(Instance instance, MeshRow mesh, GroupView group, uint slot, uint row, bool impostors)
{
    uint meshLevels = mesh.info.y;
    if (meshLevels == 0)
    {
        return;
    }

    float4 q = unpackRotation(instance.rotation);
    float3 placed = turn(group, instance.position);
    float3 turned = turn(group, rotate(q, mesh.sphere.xyz * instance.scale));
    precise float3 relative = ((group.high.xyz + placed) + turned) + group.low.xyz;
    float radius = (mesh.sphere.w + mesh.wind.z) * instance.scale * group.row0.w;
    float3 v = float3(dot(view->view0.xyz, relative), dot(view->view1.xyz, relative), dot(view->view2.xyz, relative));
    if (planes.w != 0.0 ? !inFace(v, radius)
        : abs(v.x) - radius > planes.x || abs(v.y) - radius > planes.x || v.z + radius < -planes.y || v.z - radius > planes.z)
    {
        return;
    }

    uint submeshes = mesh.info.z;
    if (impostors && (levels & ShadowImpostors) != 0 && mesh.info.w != 0)
    {
        append(mesh.info.x + (meshLevels * submeshes), slot, row, 0u);
        return;
    }

    uint command = mesh.info.x + (min(levels & 0xFFu, meshLevels - 1) * submeshes);
    for (uint submesh = 0; submesh < submeshes; submesh++)
    {
        append(command + submesh, slot, row, 0u);
    }
}

// One instance as a cached cascade's caster (InstanceCull.CastCached): over one of the cascade's dirty rects, inside
// its depth, at rest (no wind margin, as a cached cascade keeps the rest pose). It casts its ready Impostor where the
// cascade asks for them, else its mesh's Caster Level (one command, info.x + arrival.z - 1), else its last level. No
// Detail Level is picked by size and nothing fades, so a caster draws the same however the camera moves, and a cell
// redrawn later matches its neighbours.
void castCached(Instance instance, MeshRow mesh, GroupView group, uint slot, uint row, bool impostors)
{
    uint meshLevels = mesh.info.y;
    if (meshLevels == 0)
    {
        return;
    }

    float4 q = unpackRotation(instance.rotation);
    float3 placed = turn(group, instance.position);
    float3 turned = turn(group, rotate(q, mesh.sphere.xyz * instance.scale));
    precise float3 relative = ((group.high.xyz + placed) + turned) + group.low.xyz;
    float radius = mesh.sphere.w * instance.scale * group.row0.w;
    float3 v = float3(dot(view->view0.xyz, relative), dot(view->view1.xyz, relative), dot(view->view2.xyz, relative));
    if (planes.w != 0.0 ? !inFace(v, radius) : v.z + radius < -planes.y || v.z - radius > planes.z)
    {
        return;
    }

    bool over = false;
    for (uint r = 0; r < area.x; r++)
    {
        float4 rect = ((float4*)visibility)[r];
        over = over || (v.x + radius > rect.x && v.x - radius < rect.z && v.y + radius > rect.y && v.y - radius < rect.w);
    }

    if (!over)
    {
        return;
    }

    uint submeshes = mesh.info.z;
    if (impostors && (levels & ShadowImpostors) != 0 && mesh.info.w != 0)
    {
        append(mesh.info.x + (meshLevels * submeshes), slot, row, 0u);
        return;
    }

    if (mesh.arrival.z != 0u)
    {
        append(mesh.info.x + mesh.arrival.z - 1u, slot, row, 0u);
        return;
    }

    uint command = mesh.info.x + ((meshLevels - 1) * submeshes);
    for (uint submesh = 0; submesh < submeshes; submesh++)
    {
        append(command + submesh, slot, row, 0u);
    }
}

[shader("compute")]
[numthreads(GroupSize, 1, 1)]
void cull(uint3 workgroup : SV_GroupID, uint3 thread : SV_GroupThreadID)
{
    uint index = firstSlice + (workgroup.y * SliceRow) + workgroup.x;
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
        bool foliage = (instance.mesh & FlagFoliage) != 0;
        bool scatter = (instance.mesh & FlagScatter) != 0;
        if (Mode == ModeShadow || Mode == ModeCached)
        {
            // A Node fading in casts from its arrival's second half on, as cascades never fade.
            uint groupFade = uint(group.row1.w);
            if (!scatter && (groupFade == 0u || groupFade >= ArrivalShadowSwap))
            {
                // An arrival's first half casts the mesh it replaced, if any, never as its Impostor (arrive).
                MeshRow caster = meshes[instance.mesh & IndexMask];
                uint arrival = caster.arrival.x;
                bool own = arrival == 0u || arrival >= ArrivalShadowSwap;
                if (!own && caster.arrival.y == 0u)
                {
                    continue;
                }

                // Not a select: both sides of one would read, and a row with no previous mesh names none.
                MeshRow casting = caster;
                if (!own)
                {
                    casting = meshes[caster.arrival.y - 1u];
                }

                if (Mode == ModeShadow)
                {
                    castShadow(instance, casting, group, slot, slice.group, own);
                }
                else
                {
                    castCached(instance, casting, group, slot, slice.group, own);
                }
            }

            continue;
        }

        if (scatter != (Mode == ModeScatter) || (!scatter && foliage != (Mode == ModeFoliage)))
        {
            continue;
        }

        MeshRow mesh = meshes[instance.mesh & IndexMask];
        float grow = 1.0;
        float roll = 0.0;
        if (Mode == ModeScatter)
        {
            // Widened as it thins (scatterShape).
            roll = scatterRoll(instance);
            grow = view->scatter.z;
        }

        Pick picked = pick(instance, mesh, group, grow);
        bool draws = picked.level >= 0;
        if (Mode == ModeScatter)
        {
            precise float3 root = (group.high.xyz + turn(group, instance.position)) + group.low.xyz;
            draws = draws && roll < scatterDensity(view->scatter, length(root)) && !occluded(picked.centre, picked.radius);
        }
        else if (Mode == ModeEarly)
        {
            uint word = visibility[slot >> 5];
            draws = draws && (word & (1u << (slot & 31))) != 0;
        }
        else if (Mode == ModeLate)
        {
            // Every instance is tested again, the early ones too, so one hidden since last Frame loses its bit. Only this
            // thread changes its bit; others may change the word's other bits at the same time.
            uint bit = 1u << (slot & 31);
            bool wasVisible = (visibility[slot >> 5] & bit) != 0;
            bool drewEarly = draws && wasVisible;
            bool visibleNow = draws && !occluded(picked.centre, picked.radius);
            if (visibleNow != wasVisible)
            {
                if (visibleNow)
                {
                    InterlockedOr(visibility[slot >> 5], bit);
                }
                else
                {
                    InterlockedAnd(visibility[slot >> 5], ~bit);
                }
            }

            draws = visibleNow && !drewEarly;
        }
        else
        {
            draws = draws && !occluded(picked.centre, picked.radius);
        }

        if (draws)
        {
            // A mesh level has a command per Submesh; the Impostor, past them, has one.
            uint submeshes = mesh.info.z;
            uint meshLevels = mesh.info.y;
            uint level = uint(picked.level);
            uint impostor = mesh.info.x + (meshLevels * submeshes);

            // An arrival draws two meshes, so its vertices place themselves.
            uint name = slot;
            if (Mode == ModeFoliage && level < meshLevels && mesh.arrival.x == 0u)
            {
                name = placedFor(instance, mesh, group, slot, slice.group);
            }

            // A Node placed less than InstanceCull.ArrivalSeconds ago dissolves in: the level it picks, on the finer side
            // of its threshold, with nothing on the other side.
            uint groupFade = uint(group.row1.w);
            if (groupFade != 0u)
            {
                if (level == meshLevels)
                {
                    append(impostor, slot, slice.group, groupFade);
                }
                else
                {
                    for (uint submesh = 0; submesh < submeshes; submesh++)
                    {
                        append(mesh.info.x + (level * submeshes) + submesh, name, slice.group, groupFade);
                    }
                }

                continue;
            }

            if (mesh.arrival.x != 0u)
            {
                arrive(instance, mesh, group, slot, slice.group, level, grow);
                continue;
            }

            if (level == meshLevels)
            {
                append(impostor, slot, slice.group, 0u);
                continue;
            }

            uint command = mesh.info.x + (level * submeshes);
            bool fades = picked.fade != 0 && level + 1 < meshLevels + (mesh.info.w != 0 ? 1u : 0u);
            for (uint submesh = 0; submesh < submeshes; submesh++)
            {
                append(command + submesh, name, slice.group, picked.fade);
                if (fades && level + 1 < meshLevels)
                {
                    append(command + submeshes + submesh, name, slice.group, picked.fade | FadeCoarser);
                }
            }

            if (fades && level + 1 == meshLevels)
            {
                append(impostor, slot, slice.group, picked.fade | FadeCoarser);
            }
        }
    }
}
