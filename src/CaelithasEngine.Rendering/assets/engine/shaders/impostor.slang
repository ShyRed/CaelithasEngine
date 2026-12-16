// The Impostor Detail Level in the Views pass (CaelithasEngine.Rendering.Views.ViewPass): a card through Level 0's
// bounding sphere, turned to the camera and grown to cover the sphere's outline, showing the three atlas frames
// nearest the view blended by their weights, each shifted by one parallax step from its stored depth, then lit from
// the stored normals by the View's Shading Preset. It writes no pixel depth, so the card's depth test stays early;
// its coverage and a Detail Level fade discard. docs/design/impostors.md gives the reasons; spike 1a measured them.

#include "instances.slang"
#include "materials.slang"
#include "impostor-frames.slang"
#include "shadows.slang"
import shading;
#include "ambient.slang"

// The Shading Preset: ViewPass compiles this module once per preset, linked with the preset's module, as mesh.slang.
extern struct ShadingModel : IShadingModel;

// mesh.slang's push constants and the mesh table, which holds each mesh's Impostor sphere and word.
[[vk::push_constant]] cbuffer Draw
{
    ViewConstants* view;
    Instance* instances;
    GroupView* groups;         // this View's
    Visible* visible;          // this View's
    MaterialRecord* materials; // the material table by row; an Impostor's row names its two atlases
    float2* dfg;               // the material table's address too: the DFG table (brdf.slang)
    uint* drawMaterials;       // this bucket's run
    MeshRow* meshes;           // the mesh table
};

// The card's corner, (+-1, +-1, 0), from ViewPass's card mesh.
struct CardIn
{
    [[vk::location(0)]] float3 corner : POSITION;
};

struct CardOut
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 card : CARD;                          // the card's point, from the sphere's centre in the mesh's axes
    float2 cardUv : CARDUV;                      // the card's point in a frame's texture coordinates, for gradients
    nointerpolation float3 eye : EYE;            // the camera, from the sphere's centre in the mesh's axes
    nointerpolation float3 weights : WEIGHTS;    // the three frames' blend weights
    nointerpolation float4 cells01 : CELLS01;    // the grid cells of frames 0 and 1
    nointerpolation float2 cell2 : CELL2;
    nointerpolation float3 frame0 : FRAME0;      // the frames' view directions
    nointerpolation float3 frame1 : FRAME1;
    nointerpolation float3 frame2 : FRAME2;
    nointerpolation float3 axisX : AXISX;        // the mesh's axes in view axes, for its normals
    nointerpolation float3 axisY : AXISY;
    nointerpolation float3 axisZ : AXISZ;
    nointerpolation float4 sphere : SPHERE;      // w: the radius; xyz: views per side, atlas side, cell side
    nointerpolation float3 tint : TINT;          // the instance's albedo
    nointerpolation float scale : SCALE;         // metres in the View per unit of the mesh
    nointerpolation uint material : MATERIAL;
    nointerpolation uint fade : FADE;
};

float3 toView(float3 p)
{
    return float3(dot(view->view0.xyz, p), dot(view->view1.xyz, p), dot(view->view2.xyz, p));
}

// The transpose of a group's turn: frame axes back to the group's, times the square of its scale.
float3 unturn(GroupView g, float3 v)
{
    return (g.row0.xyz * v.x) + (g.row1.xyz * v.y) + (g.row2.xyz * v.z);
}

float3 placed(Instance instance, GroupView g, float4 q, float3 local)
{
    precise float3 relative = (g.high.xyz + turn(g, instance.position + rotate(q, local * instance.scale))) + g.low.xyz;
    return relative;
}

// How far back an orthographic View's eye stands, metres: far enough that the card's growth and the frames' rays
// are those of a parallel view to within a few parts in ten thousand.
static const float OrthographicEye = 10000.0;

[shader("vertex")]
CardOut impostorVertex(CardIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    Visible entry = visible[drawn];
    Instance instance = instances[entry.instance];
    GroupView g = groups[entry.group & IndexMask];
    MeshRow mesh = meshes[instance.mesh & IndexMask];
    // Exact, as the frames' vectors are (impostor-frames.slang, unitExact): the camera in the mesh's axes picks them.
    float4 q = unpackRotationParts(instance.rotation);
    q = q / sqrt(dot(q, q));
    float r = mesh.impostorSphere.w;

    // The camera in the mesh's axes, from the sphere's centre: the centre's offset from the camera turned back
    // through the group (its rows are a rotation times its scale) and the instance. An orthographic View, a shadow
    // cascade, looks from far back along its +Z, so every card faces the light and sees the sun's frames.
    float3 centre = placed(instance, g, q, mesh.impostorSphere.xyz);
    float groupScale = g.row0.w;
    float3 camera = view->depth.w != 0.0 ? view->view2.xyz * OrthographicEye : float3(0.0);
    float3 inGroup = unturn(g, camera - centre) / (groupScale * groupScale);
    float3 eye = rotate(float4(-q.xyz, q.w), inGroup) / instance.scale;
    float distance = max(length(eye), 1e-6);
    float3 toEye = eye / distance;
    float3 right;
    float3 up;
    frameBasis(toEye, right, up);

    // Grown so the card covers the sphere's outline in perspective; a camera inside the sphere sees a large card.
    float grow = distance > r * 1.01 ? distance / sqrt((distance * distance) - (r * r)) : 8.0;
    float3 card = ((right * input.corner.x) + (up * input.corner.y)) * (r * grow);
    float3 viewPosition = toView(placed(instance, g, q, mesh.impostorSphere.xyz + card));

    // The three grid points around the view's direction, weighted by its position in their triangle (Brucks).
    uint info = mesh.info.w;
    bool full = (info & ImpostorFullBit) != 0;
    float views = float(info & ImpostorViewsMask);
    float side = float(1u << (info >> ImpostorSizeShift));
    float last = views - 1.0;
    float2 grid = frameEncode(toEye, full) * last;
    // Clamped both ways: a direction on the square's edge rounds a hair outside it.
    float2 base = clamp(floor(grid), float2(0.0), float2(last - 1.0));
    float2 f = grid - base;
    float2 c0;
    float3 w;
    if (f.x + f.y <= 1.0)
    {
        c0 = base;
        w = float3(1.0 - f.x - f.y, f.x, f.y);
    }
    else
    {
        c0 = base + 1.0;
        w = float3(f.x + f.y - 1.0, 1.0 - f.y, 1.0 - f.x);
    }

    float2 c1 = base + float2(1.0, 0.0);
    float2 c2 = base + float2(0.0, 1.0);

    CardOut output;
    output.position = clipFor(view, viewPosition);
    output.viewPosition = viewPosition;
    output.card = card;
    output.cardUv = input.corner.xy * (grow * 0.5);
    output.eye = eye;
    output.weights = w;
    output.cells01 = float4(c0, c1);
    output.cell2 = c2;
    output.frame0 = frameDecode(c0 / last, full);
    output.frame1 = frameDecode(c1 / last, full);
    output.frame2 = frameDecode(c2 / last, full);
    output.axisX = normalize(toView(turn(g, rotate(q, float3(1.0, 0.0, 0.0)))));
    output.axisY = normalize(toView(turn(g, rotate(q, float3(0.0, 1.0, 0.0)))));
    output.axisZ = normalize(toView(turn(g, rotate(q, float3(0.0, 0.0, 1.0)))));
    output.sphere = float4(views, side, floor(side / views), r);
    output.tint = unpackAlbedo(instance.albedo);
    output.scale = instance.scale * groupScale;
    output.material = drawMaterials[draw];
    output.fade = entry.group >> FadeShift;
    return output;
}

// A slot's texel by explicit gradients; an empty slot samples the white image, as sampleSlot does.
float4 sampleAtlas(uint slot, float2 uv, float2 dx, float2 dy)
{
    return textures[NonUniformResourceIndex(slot == NoTexture ? 0u : slot)].SampleGrad(uv, dx, dy);
}

// One frame's albedo with coverage and its normal with depth where the view ray meets it: the ray hits the frame's
// plane through the centre, steps once to the depth stored there, and reads the frame at that point. Outside the
// frame's square nothing is covered.
void sampleFrame(
    float2 cell, float3 d, float weight, float3 eye, float3 ray, float4 sphere, uint albedoSlot, uint normalSlot,
    float2 dx, float2 dy, inout float4 albedo, inout float4 normalDepth)
{
    float3 right;
    float3 up;
    frameBasis(d, right, up);
    float r = sphere.w;
    float denominator = dot(ray, d);
    denominator = abs(denominator) < 1e-6 ? -1e-6 : denominator;
    float3 p = eye + (ray * (-dot(eye, d) / denominator));
    float2 uv = (float2(dot(p, right), -dot(p, up)) / (2.0 * r)) + 0.5;
    float cellScale = sphere.z / sphere.y;
    float2 origin = cell * cellScale;
    float height = ((sampleAtlas(normalSlot, origin + (saturate(uv) * cellScale), dx, dy).a * 2.0) - 1.0) * r;
    p += ray * (height / denominator);
    uv = (float2(dot(p, right), -dot(p, up)) / (2.0 * r)) + 0.5;
    float inside = all(uv >= 0.0) && all(uv <= 1.0) ? 1.0 : 0.0;
    float2 at = origin + (saturate(uv) * cellScale);
    float4 a = sampleAtlas(albedoSlot, at, dx, dy);
    a.a *= inside;
    albedo += a * weight;
    normalDepth += sampleAtlas(normalSlot, at, dx, dy) * weight;
}

// Interleaved gradient noise (Jimenez 2014), as mesh.slang's ditherAt: a cut-out's edge reads as partial coverage.
float ditherAt(float2 pixel)
{
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

// The three frames' albedo with coverage and normal with depth at a card's pixel, blended by their weights.
void sampleFrames(CardOut input, MaterialRecord m, out float4 albedo, out float4 normalDepth)
{
    uint albedoSlot = lowSlot(m.baseColorNormal);
    uint normalSlot = highSlot(m.baseColorNormal);
    float3 ray = unitExact(input.card - input.eye);

    // One mip for all three frames, from the card's own footprint in a cell.
    float cellScale = input.sphere.z / input.sphere.y;
    float2 dx = ddx(input.cardUv) * cellScale;
    float2 dy = ddy(input.cardUv) * cellScale;
    albedo = float4(0.0);
    normalDepth = float4(0.0);
    sampleFrame(input.cells01.xy, input.frame0, input.weights.x, input.eye, ray, input.sphere, albedoSlot, normalSlot, dx, dy, albedo, normalDepth);
    sampleFrame(input.cells01.zw, input.frame1, input.weights.y, input.eye, ray, input.sphere, albedoSlot, normalSlot, dx, dy, albedo, normalDepth);
    sampleFrame(input.cell2, input.frame2, input.weights.z, input.eye, ray, input.sphere, albedoSlot, normalSlot, dx, dy, albedo, normalDepth);
}

// Whether a card's pixel shows: coverage against one half, sharpened to a pixel and dithered as a masked material's,
// and on its side of a Detail Level fade.
bool covers(CardOut input, float4 albedo)
{
    float coverage = saturate(((albedo.a - 0.5) / max(fwidth(albedo.a), 1e-4)) + 0.5);
    return coverage > ditherAt(input.position.xy) && keeps(uint2(input.position.xy), input.fade);
}

// A far tree's shadow in a cascade (ViewPass.Shadows): the card turned to the sun, cut out by the frames nearest the
// sun's direction, at the card's depth through the sphere's centre.
[shader("fragment")]
void impostorShadowFragment(CardOut input)
{
    MaterialRecord m = materials[input.material];
    float4 albedo;
    float4 normalDepth;
    sampleFrames(input, m, albedo, normalDepth);
    if (!covers(input, albedo))
    {
        discard;
    }
}

[shader("fragment")]
float4 impostorFragment(CardOut input) : SV_Target
{
    MaterialRecord m = materials[input.material];
    float4 albedo;
    float4 normalDepth;
    sampleFrames(input, m, albedo, normalDepth);
    if (!covers(input, albedo))
    {
        discard;
    }

    float3 local = (normalDepth.xyz * 2.0) - 1.0;
    float3 n = normalize((input.axisX * local.x) + (input.axisY * local.y) + (input.axisZ * local.z) + float3(0.0, 0.0, 1e-6));
    float3 baseColor = albedo.rgb * input.tint;
    SurfaceData s;
    s.normal = n;
    s.toEye = normalize(-input.viewPosition);
    s.baseColor = baseColor;
    s.diffuseColor = baseColor * (1.0 - m.metallic);
    s.f0 = lerp(float3(0.04, 0.04, 0.04), baseColor, m.metallic);
    s.metallic = m.metallic;
    s.perceptualRoughness = filteredPerceptualRoughness(m.roughness, n);
    s.occlusion = 1.0;
    s.threshold = 1.0;
    s.rim = 1.0;
    s.transmission = (m.flags & FoliageBit) != 0 ? foliageColor(s.diffuseColor) : float3(0.0);
    s.emitted = float3(0.0);
    // The shadow at the stored surface, not the card through the centre: its own caster card leaves its sunlit half lit.
    float3 surface = input.viewPosition + (s.toEye * (((normalDepth.a * 2.0) - 1.0) * input.sphere.w * input.scale));
    LightSample first;
    LightSample second;
    lightsAt(view, sunLight(view->shadow, surface, n), first, second);
    return stored(lightSurface<ShadingModel>(s, first, second, ambientAt(view, s, surface, n), dfg));
}
