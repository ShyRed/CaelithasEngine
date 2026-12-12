// The Views pass (CaelithasEngine.Rendering.Views.ViewPass): meshes drawn camera-relative into the Scene Target with
// reversed-Z, infinite-far depth, then the sky fill where nothing was drawn. CameraView and CameraRelative are the CPU
// mirror of this maths; docs/design/views-and-depth.md gives the reasons.

// One View's constants for one Frame, in a per-frame-slot buffer reached by its device address.
struct ViewConstants
{
    float4 view0;        // rows of the rotation-only view matrix: frame axes to view axes (xyz)
    float4 view1;
    float4 view2;
    float4 projection;   // x = f / aspect, y = f, z = near; clip = (x * px, -y * py, pz, -z)
    float4 toLight;      // xyz: unit direction towards the directional light, in view axes
    float4 light;        // rgb: what a white surface facing the light shows; w: the ambient fraction of it
    float4 sky;          // rgb: the sky fill's colour
};

// One draw: the model transform relative to the camera (CameraRelative), its colour and its View.
[[vk::push_constant]] cbuffer Draw
{
    float4 model0;       // rows of the turn-and-scale matrix into the camera frame's axes (xyz)
    float4 model1;
    float4 model2;
    float4 offsetHigh;   // camera-to-origin offset as a hi/lo float pair: (high + M * local) + low
    float4 offsetLow;
    float4 albedo;       // rgb
    ViewConstants* view;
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
MeshOut meshVertex(MeshIn input)
{
    float3 turned = float3(dot(model0.xyz, input.position), dot(model1.xyz, input.position), dot(model2.xyz, input.position));
    precise float3 relative = (offsetHigh.xyz + turned) + offsetLow.xyz;

    MeshOut output;
    output.position = clipOf(toView(relative));
    output.normal = toView(float3(dot(model0.xyz, input.normal), dot(model1.xyz, input.normal), dot(model2.xyz, input.normal)));
    return output;
}

[shader("fragment")]
float4 meshFragment(MeshOut input) : SV_Target
{
    float3 normal = normalize(input.normal);
    float lit = max(dot(normal, view->toLight.xyz), 0.0) + view->light.w;
    return float4(albedo.rgb * view->light.rgb * lit, 1.0);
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
