// The Impostor Detail Level in the Views pass (CaelithasEngine.Rendering.Views.ViewPass): a card through Level 0's
// bounding sphere, turned to the camera and grown to cover the sphere's outline, showing the three atlas frames
// nearest the view blended by their weights, each shifted by one parallax step from its stored depth, then lit from
// the stored normals by the View's Shading Preset. It writes no pixel depth, so the card's depth test stays early;
// its coverage and a Detail Level fade discard in the depth pre-pass, and the shading draw tests depth EQUAL. docs/design/impostors.md gives the reasons; spike 1a measured them.

#include "instances.slang"
#include "materials.slang"
#include "impostor-frames.slang"
#include "shadows.slang"
import shading;
#include "ambient.slang"

// The Shading Preset: ViewPass compiles this module once per preset, linked with the preset's module, as mesh.slang.
extern struct ShadingModel : IShadingModel;

// The Shading Preset's index (ShadingPreset.Index), which the pre-pass writes into its material byte.
[[vk::constant_id(0)]] const uint Preset = 0;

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

// A placed card: everything any of the fragment shaders below reads. Each vertex entry point passes on only what its
// fragment shader reads, as mesh.slang's do, and all of them place the card by placedCard.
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

CardOut placedCard(CardIn input, uint drawn, uint draw)
{
    Visible entry = visible[drawn];
    Instance instance = instances[entry.instance];
    GroupView g = groups[entry.group & IndexMask];
    MeshRow mesh = meshes[instance.mesh & IndexMask];
    float4 q = unpackRotation(instance.rotation);
    float r = mesh.impostorSphere.w;

    // The camera in the mesh's axes, from the sphere's centre: the centre's offset from the camera turned back
    // through the group (its rows are a rotation times its scale) and the instance. An orthographic View, a shadow
    // cascade, looks from far back along its +Z, the same way from every centre, so every card faces the light, sees the
    // sun's frames and draws the same wherever it sits in the cascade's box, as a cached cascade needs.
    float3 centre = placed(instance, g, q, mesh.impostorSphere.xyz);
    float groupScale = g.row0.w;
    float3 toCamera = view->depth.w != 0.0 ? view->view2.xyz * OrthographicEye : -centre;
    float3 inGroup = unturn(g, toCamera) / (groupScale * groupScale);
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
    output.position = jittered(view, clipFor(view, viewPosition));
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

// The three frames a card's pixel blends, as every fragment shader below but the plain ones reads them.
struct Frames
{
    float3 card;
    float2 cardUv;
    float3 eye;
    float3 weights;
    float4 cells01;
    float2 cell2;
    float3 frame0;
    float3 frame1;
    float3 frame2;
    float4 sphere;
};

// What the shading draw reads: all but the fade, which only the pre-pass tests.
struct ShadedCard
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 card : CARD;
    float2 cardUv : CARDUV;
    nointerpolation float3 eye : EYE;
    nointerpolation float3 weights : WEIGHTS;
    nointerpolation float4 cells01 : CELLS01;
    nointerpolation float2 cell2 : CELL2;
    nointerpolation float3 frame0 : FRAME0;
    nointerpolation float3 frame1 : FRAME1;
    nointerpolation float3 frame2 : FRAME2;
    nointerpolation float3 axisX : AXISX;
    nointerpolation float3 axisY : AXISY;
    nointerpolation float3 axisZ : AXISZ;
    nointerpolation float4 sphere : SPHERE;
    nointerpolation float3 tint : TINT;
    nointerpolation uint material : MATERIAL;
};

// What the pre-pass reads: the frames, the axes for the normal, the fade, and for its motion the card's point (at the
// centroid, as mesh.slang's) and how the mesh's placement in view axes moved since the last Frame. 20
// locations, past the 16 Vulkan guarantees (maxFragmentInputComponents 64) but within every desktop driver's 32, as
// ShadedCard already was.
struct PrepassCard
{
    float4 position : SV_Position;
    centroid float3 viewPosition : POSITION;
    nointerpolation float3 moveX : MOVEX;
    nointerpolation float3 moveY : MOVEY;
    nointerpolation float3 moveZ : MOVEZ;
    nointerpolation float3 move : MOVE;          // the centre's move
    float3 card : CARD;
    float2 cardUv : CARDUV;
    nointerpolation float3 eye : EYE;
    nointerpolation float3 weights : WEIGHTS;
    nointerpolation float4 cells01 : CELLS01;
    nointerpolation float2 cell2 : CELL2;
    nointerpolation float3 frame0 : FRAME0;
    nointerpolation float3 frame1 : FRAME1;
    nointerpolation float3 frame2 : FRAME2;
    nointerpolation float3 axisX : AXISX;
    nointerpolation float3 axisY : AXISY;
    nointerpolation float3 axisZ : AXISZ;
    nointerpolation float4 sphere : SPHERE;
    nointerpolation uint material : MATERIAL;
    nointerpolation uint fade : FADE;
};

// What a far tree's shadow reads: the frames and the fade.
struct CasterCard
{
    float4 position : SV_Position;
    float3 card : CARD;
    float2 cardUv : CARDUV;
    nointerpolation float3 eye : EYE;
    nointerpolation float3 weights : WEIGHTS;
    nointerpolation float4 cells01 : CELLS01;
    nointerpolation float2 cell2 : CELL2;
    nointerpolation float3 frame0 : FRAME0;
    nointerpolation float3 frame1 : FRAME1;
    nointerpolation float3 frame2 : FRAME2;
    nointerpolation float4 sphere : SPHERE;
    nointerpolation uint material : MATERIAL;
    nointerpolation uint fade : FADE;
};

// The shading draw's cards, and the far cascades' casters (ViewPass.Shadows) by impostorCasterVertex and
// impostorPlainCasterVertex.
[shader("vertex")]
ShadedCard impostorVertex(CardIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    CardOut c = placedCard(input, drawn, draw);
    ShadedCard o;
    o.position = c.position;
    o.viewPosition = c.viewPosition;
    o.card = c.card;
    o.cardUv = c.cardUv;
    o.eye = c.eye;
    o.weights = c.weights;
    o.cells01 = c.cells01;
    o.cell2 = c.cell2;
    o.frame0 = c.frame0;
    o.frame1 = c.frame1;
    o.frame2 = c.frame2;
    o.axisX = c.axisX;
    o.axisY = c.axisY;
    o.axisZ = c.axisZ;
    o.sphere = c.sphere;
    o.tint = c.tint;
    o.material = c.material;
    return o;
}

// The mesh's placement in a pose's view axes, around its Impostor sphere's centre: a point s from the centre, in the
// mesh's units and axes, is at x * s.x + y * s.y + z * s.z + centre.
struct CardFrame
{
    float3 x;
    float3 y;
    float3 z;
    float3 centre;
};

CardFrame cardFrameOf(Instance instance, GroupView g, float4 q, float3 centre, Pose pose)
{
    CardFrame f;
    f.x = toViewOf(pose, turn(g, rotate(q, float3(instance.scale, 0.0, 0.0))));
    f.y = toViewOf(pose, turn(g, rotate(q, float3(0.0, instance.scale, 0.0))));
    f.z = toViewOf(pose, turn(g, rotate(q, float3(0.0, 0.0, instance.scale))));
    f.centre = toViewOf(pose, placed(instance, g, q, centre));
    return f;
}

[shader("vertex")]
PrepassCard impostorPrepassVertex(CardIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    CardOut c = placedCard(input, drawn, draw);

    // The card turns to face each Frame's camera, which is no motion of the tree it shows: its motion is its surface's,
    // the mesh placed by the last Frame's pose less by this one's. Where nothing moved the difference is exactly 0.
    Visible entry = visible[drawn];
    Instance instance = instances[entry.instance];
    float4 q = unpackRotation(instance.rotation);
    float3 centre = meshes[instance.mesh & IndexMask].impostorSphere.xyz;
    // Where nothing moved (sameBits) it is 0 by its inputs, not by two placements' arithmetic agreeing.
    uint row = entry.group & IndexMask;
    CardFrame now = cardFrameOf(instance, groups[row], q, centre, poseNow(view, groups));
    CardFrame before = cardFrameOf(instance, view->previousGroups[row], q, centre, poseBefore(view));
    bool still = poseStill(view, false) && groupStill(groups[row], view->previousGroups[row]);

    PrepassCard o;
    o.position = c.position;
    o.viewPosition = c.viewPosition;
    o.moveX = still ? float3(0.0) : before.x - now.x;
    o.moveY = still ? float3(0.0) : before.y - now.y;
    o.moveZ = still ? float3(0.0) : before.z - now.z;
    o.move = still ? float3(0.0) : before.centre - now.centre;
    o.card = c.card;
    o.cardUv = c.cardUv;
    o.eye = c.eye;
    o.weights = c.weights;
    o.cells01 = c.cells01;
    o.cell2 = c.cell2;
    o.frame0 = c.frame0;
    o.frame1 = c.frame1;
    o.frame2 = c.frame2;
    o.axisX = c.axisX;
    o.axisY = c.axisY;
    o.axisZ = c.axisZ;
    o.sphere = c.sphere;
    o.material = c.material;
    o.fade = c.fade;
    return o;
}

[shader("vertex")]
CasterCard impostorCasterVertex(CardIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    CardOut c = placedCard(input, drawn, draw);
    CasterCard o;
    o.position = c.position;
    o.card = c.card;
    o.cardUv = c.cardUv;
    o.eye = c.eye;
    o.weights = c.weights;
    o.cells01 = c.cells01;
    o.cell2 = c.cell2;
    o.frame0 = c.frame0;
    o.frame1 = c.frame1;
    o.frame2 = c.frame2;
    o.sphere = c.sphere;
    o.material = c.material;
    o.fade = c.fade;
    return o;
}

Frames framesOf(float3 card, float2 cardUv, float3 eye, float3 weights, float4 cells01, float2 cell2, float3 frame0, float3 frame1, float3 frame2, float4 sphere)
{
    Frames f;
    f.card = card;
    f.cardUv = cardUv;
    f.eye = eye;
    f.weights = weights;
    f.cells01 = cells01;
    f.cell2 = cell2;
    f.frame0 = frame0;
    f.frame1 = frame1;
    f.frame2 = frame2;
    f.sphere = sphere;
    return f;
}

// A slot's texel by explicit gradients; an empty slot samples the white image, as sampleSlot does.
float4 sampleAtlas(uint slot, float2 uv, float2 dx, float2 dy)
{
    return textures[NonUniformResourceIndex(slot == NoTexture ? 0u : slot)].SampleGrad(uv, dx, dy);
}

// One frame's albedo with coverage and its normal with depth where the view ray meets it: the ray hits the frame's
// plane through the centre, steps once to the depth stored there, and reads the frame at that point. Outside the
// frame's square nothing is covered. along: how far down the ray the surface read there lies: its depth is stored along
// the frame's direction, not the ray's.
void sampleFrame(
    float2 cell, float3 d, float weight, float3 eye, float3 ray, float4 sphere, uint albedoSlot, uint normalSlot,
    float2 dx, float2 dy, inout float4 albedo, inout float4 normalDepth, inout float along)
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
    float4 n = sampleAtlas(normalSlot, at, dx, dy);
    albedo += a * weight;
    normalDepth += n * weight;
    along += ((((n.a * 2.0) - 1.0) * r) - dot(eye, d)) / denominator * weight;
}

// The three frames' albedo with coverage and normal with depth at a card's pixel, blended by their weights, and the
// surface they show there on the pixel's ray, from the sphere's centre in the mesh's axes.
void sampleFrames(Frames input, MaterialRecord m, out float4 albedo, out float4 normalDepth, out float3 surface)
{
    uint albedoSlot = lowSlot(m.baseColorNormal);
    uint normalSlot = highSlot(m.baseColorNormal);
    float3 ray = normalize(input.card - input.eye);

    // One mip for all three frames, from the card's own footprint in a cell.
    float cellScale = input.sphere.z / input.sphere.y;
    float2 dx = ddx(input.cardUv) * (cellScale * view->windTime.w);
    float2 dy = ddy(input.cardUv) * (cellScale * view->windTime.w);
    albedo = float4(0.0);
    normalDepth = float4(0.0);
    float along = 0.0;
    sampleFrame(input.cells01.xy, input.frame0, input.weights.x, input.eye, ray, input.sphere, albedoSlot, normalSlot, dx, dy, albedo, normalDepth, along);
    sampleFrame(input.cells01.zw, input.frame1, input.weights.y, input.eye, ray, input.sphere, albedoSlot, normalSlot, dx, dy, albedo, normalDepth, along);
    sampleFrame(input.cell2, input.frame2, input.weights.z, input.eye, ray, input.sphere, albedoSlot, normalSlot, dx, dy, albedo, normalDepth, along);

    // Inside the sphere, as the mesh is: a frame seen nearly edge on, from steeply below, says far more.
    float middle = -dot(input.eye, ray);
    surface = input.eye + (ray * clamp(along, middle - input.sphere.w, middle + input.sphere.w));
}

// Whether a card's pixel shows: coverage against one half, sharpened to a pixel and dithered as a masked material's,
// and on its side of a Detail Level fade.
bool covers(float4 position, uint fade, float4 albedo)
{
    float coverage = saturate(((albedo.a - 0.5) / max(fwidth(albedo.a), 1e-4)) + 0.5);
    return coverage > cutoutThreshold(view, position.xy) && keeps(view, uint2(position.xy), fade);
}

// The stored normal of the blended frames in view axes.
float3 normalOf(float4 normalDepth, float3 axisX, float3 axisY, float3 axisZ)
{
    float3 local = (normalDepth.xyz * 2.0) - 1.0;
    return normalize((axisX * local.x) + (axisY * local.y) + (axisZ * local.z) + float3(0.0, 0.0, 1e-6));
}

// A far tree's shadow in a cascade (ViewPass.Shadows): the card turned to the sun, cut out by the frames nearest the
// sun's direction, at the card's depth through the sphere's centre.
[shader("fragment")]
void impostorShadowFragment(CasterCard input)
{
    MaterialRecord m = materials[input.material];
    float4 albedo;
    float4 normalDepth;
    float3 surface;
    sampleFrames(
        framesOf(input.card, input.cardUv, input.eye, input.weights, input.cells01, input.cell2, input.frame0, input.frame1, input.frame2, input.sphere),
        m, albedo, normalDepth, surface);
    if (!covers(input.position, input.fade, albedo))
    {
        discard;
    }
}

// The nearest to the eye of a card's three frames: its view direction and its grid cell. By angle: the frame with the most
// weight is another one in a sixth of the directions.
void nearestFrame(CardOut c, out float3 d, out float2 cell)
{
    float3 near = float3(dot(c.frame0, c.eye), dot(c.frame1, c.eye), dot(c.frame2, c.eye));
    bool first = near.x >= max(near.y, near.z);
    bool second = near.y >= near.z;
    d = first ? c.frame0 : (second ? c.frame1 : c.frame2);
    cell = first ? c.cells01.xy : (second ? c.cells01.zw : c.cell2);
}

// What a far tree's plain shadow reads: where the card's point lies in the nearest to the sun of its three frames.
struct PlainCasterCard
{
    float4 position : SV_Position;
    float2 frameUv : FRAMEUV;                    // the point in the frame, 0 to 1 inside it
    nointerpolation float3 cell : CELL;          // xy: the frame's corner in the atlas; z: its side there
    nointerpolation uint material : MATERIAL;
};

// The card of impostorCasterVertex, with its point put on the nearest frame's plane here: an orthographic View's rays are
// parallel, so that is linear across the card and a pixel needs no ray of its own.
[shader("vertex")]
PlainCasterCard impostorPlainCasterVertex(CardIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    CardOut c = placedCard(input, drawn, draw);
    float3 d;
    float2 cell;
    nearestFrame(c, d, cell);
    float3 right;
    float3 up;
    frameBasis(d, right, up);
    float3 ray = normalize(c.card - c.eye);
    float3 p = c.eye - (ray * (dot(c.eye, d) / dot(ray, d)));
    float cellScale = c.sphere.z / c.sphere.y;
    PlainCasterCard o;
    o.position = c.position;
    o.frameUv = (float2(dot(p, right), -dot(p, up)) / (2.0 * c.sphere.w)) + 0.5;
    o.cell = float3(cell * cellScale, cellScale);
    o.material = c.material;
    return o;
}

// impostorShadowFragment for a cheap shadow (ShadowSettings.PlainImpostors): one sample of one frame's coverage, cut at
// one half, where that one blends three frames, each moved to its stored depth. On an AMD integrated GPU those reads
// were most of what a far cascade's whole redraw cost.
[shader("fragment")]
void impostorPlainShadowFragment(PlainCasterCard input)
{
    uint slot = lowSlot(materials[input.material].baseColorNormal);
    float2 at = input.cell.xy + (saturate(input.frameUv) * input.cell.z);
    float2 dx = ddx(input.frameUv) * input.cell.z;
    float2 dy = ddy(input.frameUv) * input.cell.z;
    float coverage = sampleAtlas(slot, at, dx, dy).a;
    if (coverage < 0.5 || any(input.frameUv != saturate(input.frameUv)))
    {
        discard;
    }
}

// A point on a pixel's ray, given in the mesh's axes, in the View's: the ray runs from the eye through the card's point.
float3 onRay(float3 viewPosition, float3 card, float3 eye, float3 surface)
{
    return viewPosition * (length(surface - eye) / length(card - eye));
}

// The motion of a card's pixel: of the surface its frames show there (sampleFrames), placed by this Frame's pose and by the
// last one's.
float2 cardMotion(PrepassCard input, float3 surface)
{
    float3 now = onRay(input.viewPosition, input.card, input.eye, surface);
    float3 before = now + ((input.moveX * surface.x) + (input.moveY * surface.y) + (input.moveZ * surface.z) + input.move);
    return motionOf(clipWith(view->projection, view->depth, now).xyw, clipWith(view->previousProjection, view->depth, before).xyw);
}

// The card's pre-pass: its coverage and fade discard here, and it writes the frames' blended normal, the material's
// roughness and its motion (cardMotion).
[shader("fragment")]
PrepassOut impostorPrepass(PrepassCard input)
{
    MaterialRecord m = materials[input.material];
    float4 albedo;
    float4 normalDepth;
    float3 surface;
    sampleFrames(
        framesOf(input.card, input.cardUv, input.eye, input.weights, input.cells01, input.cell2, input.frame0, input.frame1, input.frame2, input.sphere),
        m, albedo, normalDepth, surface);
    if (!covers(input.position, input.fade, albedo))
    {
        discard;
    }

    uint material = Preset | (SurfaceImpostor << 2) | (input.fade != 0 ? FadingBit : 0u);
    return prepassOf(normalOf(normalDepth, input.axisX, input.axisY, input.axisZ), m.roughness, material, cardMotion(input, surface));
}

// A card's pixel lit by the Shading Preset. surface: the stored surface in the View, where the shadows are read: not the
// card through the centre, as a tree's own caster card leaves its sunlit half lit, and in its true place, as a trunk
// put a metre off falls into its own tree's shadow (#417).
float4 litCard(MaterialRecord m, float3 baseColor, float3 n, float3 surface, float3 viewPosition, float4 position)
{
    SurfaceData s;
    s.normal = n;
    s.toEye = normalize(-viewPosition);
    s.baseColor = baseColor;
    s.diffuseColor = baseColor * (1.0 - m.metallic);
    s.f0 = lerp(float3(0.04, 0.04, 0.04), baseColor, m.metallic);
    s.metallic = m.metallic;
    s.perceptualRoughness = filteredPerceptualRoughness(m.roughness, n);
    s.occlusion = 1.0;
    s.threshold = 1.0;
    s.rim = 1.0;
    s.highlight = 1.0;
    s.transmission = (m.flags & FoliageBit) != 0 ? foliageColor(s.diffuseColor) : float3(0.0);
    s.emitted = float3(0.0);
    LightSample first;
    LightSample second;
    lightsAt(view, sunLight(view, surface, n) * contactAt(view, position), surface, first, second);
    // The ambient occlusion is the screen's, so its point stays on the pixel's ray, which a plain card's surface may leave.
    return stored(lightSurface<ShadingModel>(s, first, second, ambientAt(view, s, viewPosition * (length(surface) / length(viewPosition)), n), dfg) + localLight<ShadingModel>(view, s, surface));
}

// The card's shading where the pre-pass kept it, depth EQUAL: no discard.
[shader("fragment")]
float4 impostorFragment(ShadedCard input) : SV_Target
{
    MaterialRecord m = materials[input.material];
    float4 albedo;
    float4 normalDepth;
    float3 surface;
    sampleFrames(
        framesOf(input.card, input.cardUv, input.eye, input.weights, input.cells01, input.cell2, input.frame0, input.frame1, input.frame2, input.sphere),
        m, albedo, normalDepth, surface);
    float3 n = normalOf(normalDepth, input.axisX, input.axisY, input.axisZ);
    return litCard(m, albedo.rgb * input.tint, n, onRay(input.viewPosition, input.card, input.eye, surface), input.viewPosition, input.position);
}

// What the plain cards' two draws share (RenderingSettings.PlainImpostors): the card's point in the nearest frame, and the
// mesh's axes, of which z is x cross y.
struct PlainCard
{
    float4 position;
    float3 viewPosition;
    float3 frameUv;
    float3 cell;
    float3 axisX;
    float3 axisY;
    float4 frame;                                // xyz: the frame's direction in view axes; w: the camera's distance from its plane, metres
};

PlainCard plainCardOf(CardOut c)
{
    float3 d;
    float2 cell;
    nearestFrame(c, d, cell);
    float3 right;
    float3 up;
    frameBasis(d, right, up);

    // Where the ray through the card's point meets the frame's plane is a ratio of two sums linear across the card, so the
    // pixel divides what is interpolated and needs no ray. z is the divisor, about 1.
    float3 ray = c.card - c.eye;
    float z = -dot(ray, d) / dot(c.eye, d);
    float2 at = float2((dot(c.eye, right) * z) + dot(ray, right), -((dot(c.eye, up) * z) + dot(ray, up)));
    float cellScale = c.sphere.z / c.sphere.y;
    PlainCard o;
    o.position = c.position;
    o.viewPosition = c.viewPosition;
    o.frameUv = float3((at / (2.0 * c.sphere.w)) + (0.5 * z), z);
    o.cell = float3(cell * cellScale, cellScale);
    o.axisX = c.axisX;
    o.axisY = c.axisY;
    o.frame = float4((c.axisX * d.x) + (c.axisY * d.y) + (c.axisZ * d.z), dot(c.eye, d) * c.scale);
    return o;
}

// Where a plain card's pixel reads the atlas, with its gradients.
struct PlainTexel
{
    float2 at;
    float2 dx;
    float2 dy;
    bool inside;
};

PlainTexel plainTexel(float3 frameUv, float3 cell)
{
    float2 uv = frameUv.xy / frameUv.z;
    PlainTexel t;
    t.at = cell.xy + (saturate(uv) * cell.z);
    t.dx = ddx(uv) * (cell.z * view->windTime.w);
    t.dy = ddy(uv) * (cell.z * view->windTime.w);
    t.inside = all(uv == saturate(uv));
    return t;
}

struct PlainPrepassCard
{
    float4 position : SV_Position;
    float3 frameUv : FRAMEUV;
    centroid float3 now : NOW;                   // clip x, y and w in this Frame and the last, as mesh.slang's
    centroid float3 before : BEFORE;
    nointerpolation float3 cell : CELL;
    nointerpolation float3 axisX : AXISX;
    nointerpolation float3 axisY : AXISY;
    nointerpolation uint material : MATERIAL;
    nointerpolation uint fade : FADE;
};

struct PlainShadedCard
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 frameUv : FRAMEUV;
    nointerpolation float3 cell : CELL;
    nointerpolation float3 axisX : AXISX;
    nointerpolation float3 axisY : AXISY;
    nointerpolation float4 tint : TINT;          // w: the sphere's radius in the View, metres
    nointerpolation float4 frame : FRAME;        // PlainCard's
    nointerpolation uint material : MATERIAL;
};

[shader("vertex")]
PlainPrepassCard impostorPlainPrepassVertex(CardIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    CardOut c = placedCard(input, drawn, draw);
    PlainCard p = plainCardOf(c);

    // impostorPrepassVertex's motion, but of the card's own point: a far tree's relief moves alike to well under a pixel.
    Visible entry = visible[drawn];
    Instance instance = instances[entry.instance];
    float4 q = unpackRotation(instance.rotation);
    float3 centre = meshes[instance.mesh & IndexMask].impostorSphere.xyz;
    uint row = entry.group & IndexMask;
    float3 before = c.viewPosition;
    float4 projection = view->projection;
    if (!(poseStill(view, false) && groupStill(groups[row], view->previousGroups[row])))
    {
        before = toViewOf(poseBefore(view), placed(instance, view->previousGroups[row], q, centre + c.card));
        projection = view->previousProjection;
    }

    PlainPrepassCard o;
    o.position = p.position;
    o.frameUv = p.frameUv;
    o.now = clipWith(view->projection, view->depth, c.viewPosition).xyw;
    o.before = clipWith(projection, view->depth, before).xyw;
    o.cell = p.cell;
    o.axisX = p.axisX;
    o.axisY = p.axisY;
    o.material = c.material;
    o.fade = c.fade;
    return o;
}

[shader("vertex")]
PlainShadedCard impostorPlainVertex(CardIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    CardOut c = placedCard(input, drawn, draw);
    PlainCard p = plainCardOf(c);
    PlainShadedCard o;
    o.position = p.position;
    o.viewPosition = p.viewPosition;
    o.frameUv = p.frameUv;
    o.cell = p.cell;
    o.axisX = p.axisX;
    o.axisY = p.axisY;
    o.tint = float4(c.tint, c.sphere.w * c.scale);
    o.frame = p.frame;
    o.material = c.material;
    return o;
}

// impostorPrepass for a plain card: one read of coverage, and the normal only where it shows.
[shader("fragment")]
PrepassOut impostorPlainPrepass(PlainPrepassCard input)
{
    MaterialRecord m = materials[input.material];
    PlainTexel t = plainTexel(input.frameUv, input.cell);
    float4 albedo = sampleAtlas(lowSlot(m.baseColorNormal), t.at, t.dx, t.dy);
    albedo.a *= t.inside ? 1.0 : 0.0;
    if (!covers(input.position, input.fade, albedo))
    {
        discard;
    }

    float4 normalDepth = sampleAtlas(highSlot(m.baseColorNormal), t.at, t.dx, t.dy);
    uint material = Preset | (SurfaceImpostor << 2) | (input.fade != 0 ? FadingBit : 0u);
    float3 n = normalOf(normalDepth, input.axisX, input.axisY, cross(input.axisX, input.axisY));
    return prepassOf(n, m.roughness, material, motionOf(input.now, input.before));
}

[shader("fragment")]
float4 impostorPlainFragment(PlainShadedCard input) : SV_Target
{
    MaterialRecord m = materials[input.material];
    PlainTexel t = plainTexel(input.frameUv, input.cell);
    float3 albedo = sampleAtlas(lowSlot(m.baseColorNormal), t.at, t.dx, t.dy).rgb;
    float4 normalDepth = sampleAtlas(highSlot(m.baseColorNormal), t.at, t.dx, t.dy);
    float3 n = normalOf(normalDepth, input.axisX, input.axisY, cross(input.axisX, input.axisY));

    // The surface the texel was baked from: where the pixel's ray meets the frame's plane, and the stored depth from there.
    float3 surface = (input.viewPosition * (input.frame.w / -dot(input.viewPosition, input.frame.xyz)))
        + (input.frame.xyz * (((normalDepth.a * 2.0) - 1.0) * input.tint.w));
    return litCard(m, albedo * input.tint.rgb, n, surface, input.viewPosition, input.position);
}
