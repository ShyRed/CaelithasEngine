// Where one instance stands in one Frame, for every vertex of it: its mesh's axes to a View's, the wind on it and its
// bounding sphere. Shared by cull.slang, which works it out once for each Foliage instance a View shows
// (PlacedInstance), and mesh.slang, whose vertices take that, or work it out themselves for an instance without one:
// a Static mesh's, a cascade's caster, a GPU Scatter's, an arrival's. A tree has thousands of vertices, each placed up
// to four times a Frame, and on an integrated GPU that was nearly all it cost (docs/design/gpu-culling.md).

#include "wind.slang"

// PlacedInstance.albedo's flag.
static const uint FlagStill = 1u << 31;

float3 originOf(Placement p)
{
    return float3(p.row0.w, p.row1.w, p.row2.w);
}

// A direction or a scaled offset in the mesh's axes, in the View's.
float3 turnedBy(Placement p, float3 v)
{
    return float3(dot(p.row0.xyz, v), dot(p.row1.xyz, v), dot(p.row2.xyz, v));
}

WindPose windOf(Placement p)
{
    WindPose w;
    w.direction = p.wind.xy;
    w.bend = p.wind.z;
    w.limb = p.wind.w;
    w.flutter = p.more.x;
    w.phase = p.more.y;
    return w;
}

// An instance's own wind phase in [0, 1): its position's hash, which a Scatter instance keeps wherever the camera is,
// and its slot's, which tells apart MeshInstances, all at their own origin.
float windPhase(Instance instance, uint slot)
{
    uint h = slot * 0x9E3779B1u;
    h ^= h >> 16;
    h *= 0x85EBCA6Bu;
    h ^= h >> 13;
    return frac(scatterRoll(instance) + (float(h >> 8) * (1.0 / 16777216.0)));
}

// The pose's Wind on an instance (wind.slang), in the mesh's axes: the wind turned from the frame's axes into the
// instance's, its phase a hash of the instance, and its strength calmed to none as the instance shrinks on the camera's
// screen towards its Impostor's switch, so the still Impostor takes over from a still mesh. origin and centre: the
// instance's origin, and from there its sphere's centre, in the frame's axes. The last Frame's pose gives where the wind
// had it then: its clock, its wind and its camera's distance.
WindPose windOn(ViewConstants* view, Instance instance, uint slot, MeshRow mesh, GroupView group, Pose pose, float4 q, float3 origin, float3 centre)
{
    float3 wind = pose.wind.xyz;
    if (dot(wind, wind) <= 0.0 || mesh.wind.x <= 0.0)
    {
        return (WindPose)0;
    }

    // Frame axes to the group's (the transpose of its turn; its scale drops out with the length) to the mesh's.
    float3 inGroup = (group.row0.xyz * wind.x) + (group.row1.xyz * wind.y) + (group.row2.xyz * wind.z);
    float3 inMesh = rotate(float4(-q.xyz, q.w), inGroup);
    float across = length(inMesh.xz);
    float calm = 1.0;
    uint levels = mesh.info.y;
    if (mesh.info.w != 0 && levels > 0)
    {
        // The cull's measure of the mesh on the first View's screen, its sphere's height from its centre (cull.slang's
        // pick): full wind from twice the Impostor's switch, none from the top of the fade band into it.
        float3 relative = (origin + centre) - view->origin.xyz;
        float onScreen = pose.windTime.y * mesh.sphere.w * instance.scale * group.row0.w / max(length(relative), 1e-3);
        calm = saturate(((onScreen / mesh.switchHeight[levels - 1]) - (1.0 + FadeBand)) / (1.0 - FadeBand));
    }

    WindDrive d;
    d.direction = across > 0.0 ? float3(inMesh.x, 0.0, inMesh.z) / across : float3(0.0);
    d.strength = length(wind) * (across / max(length(inMesh), 1e-12)) * calm;
    d.gusts = pose.wind.w;
    d.time = pose.windTime.x;
    d.phase = windPhase(instance, slot);
    d.response = mesh.wind.x;
    d.height = mesh.wind.y;
    return windPoseOf(d);
}

// An instance of a mesh as a pose has it. group: its Instance Group's transform in that pose. foliage: whether the wind
// may move it.
Placement placementOf(ViewConstants* view, Instance instance, uint slot, MeshRow mesh, GroupView group, Pose pose, bool foliage)
{
    // The instance's origin first meets the group's offset, which cancels most of it, so near the camera only small
    // numbers are left to round.
    float4 q = unpackRotation(instance.rotation);
    float3 placed = turn(group, instance.position);
    precise float3 origin = (group.high.xyz + placed) + group.low.xyz;
    float3 x = toViewOf(pose, turn(group, rotate(q, float3(instance.scale, 0.0, 0.0))));
    float3 y = toViewOf(pose, turn(group, rotate(q, float3(0.0, instance.scale, 0.0))));
    float3 z = toViewOf(pose, turn(group, rotate(q, float3(0.0, 0.0, instance.scale))));
    float3 at = toViewOf(pose, origin);
    float3 centre = turn(group, rotate(q, mesh.sphere.xyz * instance.scale));
    WindPose w = (WindPose)0;
    if (foliage)
    {
        w = windOn(view, instance, slot, mesh, group, pose, q, origin, centre);
    }

    Placement p;
    p.row0 = float4(x.x, y.x, z.x, at.x);
    p.row1 = float4(x.y, y.y, z.y, at.y);
    p.row2 = float4(x.z, y.z, z.z, at.z);
    p.wind = float4(w.direction, w.bend, w.limb);
    p.more = float4(w.flutter, w.phase, length(origin + centre), mesh.sphere.w * instance.scale * group.row0.w);
    return p;
}

// Whether nothing an instance's vertices are placed by moved since the last Frame (sameBits).
bool placedStill(ViewConstants* view, MeshRow mesh, GroupView now, GroupView before, bool foliage)
{
    return poseStill(view, foliage && mesh.wind.x > 0.0) && groupStill(now, before);
}
