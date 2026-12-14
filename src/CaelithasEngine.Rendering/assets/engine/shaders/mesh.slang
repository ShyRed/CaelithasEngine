// The Views pass (CaelithasEngine.Rendering.Views.ViewPass): the instances the cull left, drawn camera-relative into the
// Scene Target with reversed-Z, infinite-far depth, then the sky fill where nothing was drawn. CameraView,
// CameraRelative and InstanceCull are the CPU mirror of this maths; docs/design/views-and-depth.md gives the reasons.

#include "instances.slang"

// One View's draws: vkCmdDrawIndexedIndirectCount over the cull's compact commands. Each instance comes from the visible
// list by gl_InstanceIndex, which starts at its command's firstInstance; nothing per draw is pushed. The early, late and
// foliage phases draw the same way from their own compact lists.
[[vk::push_constant]] cbuffer Draw
{
    ViewConstants* view;
    Instance* instances;
    GroupView* groups;   // this View's
    Visible* visible;    // this View's
};

struct MeshIn
{
    [[vk::location(0)]] float3 position : POSITION;
    [[vk::location(1)]] float3 normal : NORMAL;
};

struct MeshOut
{
    float4 position : SV_Position;
    float3 normal : NORMAL;
    nointerpolation float3 albedo : COLOR;
    nointerpolation uint fade : FADE;
};

float4 clipOf(float3 p)
{
    float4 projection = view->projection;
    return float4(p.x * projection.x, -p.y * projection.y, projection.z, -p.z);
}

float3 toView(float3 p)
{
    return float3(dot(view->view0.xyz, p), dot(view->view1.xyz, p), dot(view->view2.xyz, p));
}

[shader("vertex")]
MeshOut meshVertex(MeshIn input, uint drawn : SV_VulkanInstanceID)
{
    Visible entry = visible[drawn];
    Instance instance = instances[entry.instance];
    GroupView group = groups[entry.group & IndexMask];
    float4 q = unpackRotation(instance.rotation);
    float3 placed = turn(group, instance.position);
    float3 turned = turn(group, rotate(q, input.position * instance.scale));
    precise float3 relative = ((group.high.xyz + placed) + turned) + group.low.xyz;

    MeshOut output;
    output.position = clipOf(toView(relative));
    output.normal = toView(turn(group, rotate(q, input.normal)));
    output.albedo = unpackAlbedo(instance.albedo);
    output.fade = entry.group >> FadeShift;
    return output;
}

[shader("fragment")]
float4 meshFragment(MeshOut input) : SV_Target
{
    // Inside a Detail Level fade, this level shows only its side of the dither.
    if (!keeps(uint2(input.position.xy), input.fade))
    {
        discard;
    }

    float3 normal = normalize(input.normal);
    float lit = max(dot(normal, view->toLight.xyz), 0.0) + view->light.w;
    return float4(input.albedo * view->light.rgb * lit, 1.0);
}

// The sky fill: a full-screen triangle at clip z = 0, drawn last with GREATER_OR_EQUAL and depth writes off, so it
// covers exactly the pixels whose depth is still the clear value 0 (slice 1a). Clip w stays 1: w = 0 is clipped.
[shader("vertex")]
float4 skyVertex(uint vertex : SV_VertexID) : SV_Position
{
    float2 corner = float2(float((vertex << 1) & 2), float(vertex & 2));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

[shader("fragment")]
float4 skyFragment() : SV_Target
{
    return float4(view->sky.rgb, 1.0);
}
