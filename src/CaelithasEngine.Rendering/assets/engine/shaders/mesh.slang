// The Views pass (CaelithasEngine.Rendering.Views.ViewPass): the instances the cull left, drawn camera-relative with
// reversed-Z, infinite-far depth, first into the depth pre-pass's thin G-buffer and motion, where cut-outs and fades
// discard, then shaded into the Scene Target with depth EQUAL and a Shading Preset's model, with the Anime preset's
// outlines, then the sky fill where nothing was drawn. CameraView, CameraRelative and InstanceCull are the CPU mirror of the placement,
// Brdf of Photoreal's shading; docs/design/views-and-depth.md, materials.md and shading-presets.md give the reasons.

#include "instances.slang"
#include "materials.slang"
#include "shadows.slang"
#include "parallax.slang"
#include "placement.slang"
import shading;
#include "ambient.slang"

// The Shading Preset: ViewPass compiles this module once per preset, linked with the preset's module (photoreal.slang,
// anime.slang), which exports it.
extern struct ShadingModel : IShadingModel;

// The pipeline's vertex kind (VertexKind): Static reads the last vertex word as a colour, Foliage as its wind word. Posed
// (Mesh.Posed) is Static, bent by the posing pass before any draw: only the pre-pass has pipelines of it, which find each
// vertex's place in the last Frame beside this one's.
static const uint KindStatic = 0;
static const uint KindFoliage = 1;
static const uint KindPosed = 2;
[[vk::constant_id(0)]] const uint Kind = KindStatic;

// A cut-out's pipeline under MSAA (RenderingSettings.Msaa): the Views' samples per pixel, 2 or 4, which its coverage
// covers a share of; 0 when it dithers instead.
[[vk::constant_id(1)]] const uint Coverage = 0;

// The Shading Preset's index (ShadingPreset.Index), which the pre-pass writes into its material byte.
[[vk::constant_id(2)]] const uint Preset = 0;

// One View's draws of one pipeline bucket: vkCmdDrawIndexedIndirectCount over the bucket's run of the cull's compact
// commands. Each instance comes from the visible list by gl_InstanceIndex, which starts at its command's
// firstInstance, and each command's material from drawMaterials by gl_DrawID; nothing else is pushed per draw. The
// early, late and foliage phases draw the same way from their own compact lists.
[[vk::push_constant]] cbuffer Draw
{
    ViewConstants* view;
    Instance* instances;
    GroupView* groups;     // this View's
    Visible* visible;      // this View's
    MaterialRecord* materials; // the material table by row; its first rows hold the DFG table
    float2* dfg;               // the material table's address too: the DFG table (brdf.slang)
    uint* drawMaterials;       // this bucket's run
    MeshRow* meshes;           // the mesh table: a Foliage mesh's wind
};

// A packed vertex, 32 bytes (PackedVertex).
struct MeshIn
{
    [[vk::location(0)]] float3 position : POSITION;
    [[vk::location(1)]] uint normal : NORMAL;     // octahedral, two snorm16
    [[vk::location(2)]] uint tangent : TANGENT;   // octahedral, two snorm16; bit 0 set: the bitangent is negated
    [[vk::location(3)]] float2 uv : TEXCOORD0;
    [[vk::location(4)]] float4 color : COLOR;     // unorm8 x 4: linear colour, or the wind word
};

// A placed vertex: everything any of the fragment shaders below reads. Each vertex entry point passes on only what its
// pipeline's fragment shader reads, since Slang drops a fragment input it does not read and the validation layer warns
// of a vertex output nothing reads. All of them place the vertex by the same placedVertex, so the pre-pass and the
// shading draws give each vertex the same bits, which depth EQUAL needs (Invariant: SpirvInvariance).
struct Placed
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 normal : NORMAL;
    float4 tangent : TANGENT;                     // xyz in view axes; w: the bitangent's sign
    float2 uv : TEXCOORD0;
    float4 color : COLOR;                         // vertex colour times the instance's tint
    nointerpolation uint material : MATERIAL;
    nointerpolation uint fade : FADE;
    float3 sway : SWAY;                           // a Foliage vertex's move in the wind, view axes; 0 for any other
};

// What the shading draws read: a placed vertex but its fade, which only the pre-pass tests.
struct MeshOut
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 normal : NORMAL;
    float4 tangent : TANGENT;
    float2 uv : TEXCOORD0;
    float4 color : COLOR;
    nointerpolation uint material : MATERIAL;
    float3 sway : SWAY;
};

// What a cut-out's pre-pass reads: its coverage, by parallax on a Static mesh, its fade, and as every pre-pass its
// clip position's x, y and w in this Frame and the last, for its motion: at the centroid, as at a multisampled edge
// the pixel's centre lies outside the triangle, where the two extrapolate towards w = 0.
struct CutoutOut
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 normal : NORMAL;
    float4 tangent : TANGENT;
    float2 uv : TEXCOORD0;
    float4 color : COLOR;
    nointerpolation uint material : MATERIAL;
    nointerpolation uint fade : FADE;
    centroid float3 now : NOW;
    centroid float3 before : BEFORE;
};

// What a solid surface's or a hull's pre-pass reads: its normal, material and motion, and inside a Detail Level fade
// its fade.
struct SolidOut
{
    float4 position : SV_Position;
    float3 normal : NORMAL;
    nointerpolation uint material : MATERIAL;
    centroid float3 now : NOW;
    centroid float3 before : BEFORE;
};

struct FadedOut
{
    float4 position : SV_Position;
    float3 normal : NORMAL;
    nointerpolation uint material : MATERIAL;
    nointerpolation uint fade : FADE;
    centroid float3 now : NOW;
    centroid float3 before : BEFORE;
};

// What a hull's shading and a cut-out shadow caster read: its base colour and coverage.
struct ColourOut
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    float4 color : COLOR;
    nointerpolation uint material : MATERIAL;
    float3 viewPosition : POSITION;
};

// PackedVertex's octahedral pair back to a unit vector.
float3 octahedral(uint packed)
{
    float2 e = max(float2(float(int(packed << 16) >> 16), float(int(packed) >> 16)) * (1.0 / 32767.0), -1.0);
    float3 v = float3(e, 1.0 - abs(e.x) - abs(e.y));
    float t = saturate(-v.z);
    v.xy += select(v.xy >= 0.0, -t, t);
    return normalize(v);
}

// What places every vertex of a drawn instance in one Frame: its Placement, how a GPU Scatter instance widens and
// shrinks, and its tint.
struct Subject
{
    Placement place;
    float2 shape;        // scatterShape's; 1 for any other instance
    uint albedo;         // Instance.albedo
};

// The instance's row in the View's placements, which has FlagPlaced: the cull placed it for all its vertices.
PlacedInstance* placedRow(Visible entry)
{
    return view->placements + (entry.instance & ~FlagPlaced);
}

// By the flag alone: the cull places by the instance's own foliage flag, which a Static mesh's instance may have too,
// and a placement read as a pool slot lies 64 GiB past the pool.
bool isPlaced(Visible entry)
{
    return (entry.instance & FlagPlaced) != 0;
}

// A drawn instance in this Frame, or with last in the last one, whose pose the depth pre-pass places every vertex by
// again for its motion.
Subject subjectOf(uint drawn, bool last)
{
    Visible entry = visible[drawn];
    Subject s;
    s.shape = float2(1.0, 1.0);
    if (isPlaced(entry))
    {
        PlacedInstance* placed = placedRow(entry);
        s.albedo = placed->albedo;
        if (last)
        {
            s.place = placed->before;
        }
        else
        {
            s.place = placed->now;
        }

        return s;
    }

    Instance instance = instances[entry.instance];
    MeshRow mesh = meshes[instance.mesh & IndexMask];
    Pose pose = last ? poseBefore(view) : poseNow(view, groups);
    s.place = placementOf(view, instance, entry.instance, mesh, pose.groups[entry.group & IndexMask], pose, Kind == KindFoliage);
    s.albedo = instance.albedo;
    if ((instance.mesh & FlagScatter) != 0)
    {
        // A GPU Scatter instance widens as its neighbours thin out and sinks into the ground before the cull drops it.
        s.shape = scatterShape(view->scatter, length(originOf(s.place)), scatterRoll(instance));
    }

    return s;
}

// A vertex placed by this Frame's pose (placedBy).
Placed placedVertex(MeshIn input, uint drawn, uint draw)
{
    return placedBy(input, subjectOf(drawn, false), drawn, draw, view->projection, view->windTime.x);
}

// A vertex of a subject, through the projection and at the wind's clock of the subject's Frame: the shading draws and the
// pre-pass place it in this Frame, the pre-pass again in the last for its motion.
Placed placedBy(MeshIn input, Subject s, uint drawn, uint draw, float4 projection, float time)
{
    float3 rest = input.position * float3(s.shape.x, s.shape.y, s.shape.x);
    float3 normal = octahedral(input.normal);
    float3 local = rest;
    if (Kind == KindFoliage)
    {
        local = windMoved(local, normal, input.color, windOf(s.place), time);
    }

    precise float3 viewPosition = turnedBy(s.place, local) + originOf(s.place);

    Placed output;
    output.fade = visible[drawn].group >> FadeShift;
    output.position = jittered(view, clipWith(projection, view->depth, viewPosition));
    if ((output.fade & FadeCoarser) != 0)
    {
        output.position.z *= CoarserDepth;
    }

    output.viewPosition = viewPosition;
    output.normal = turnedBy(s.place, normal);
    output.tangent = float4(turnedBy(s.place, octahedral(input.tangent)), (input.tangent & 1u) != 0 ? -1.0 : 1.0);
    output.uv = input.uv;
    float4 color = Kind != KindFoliage ? input.color : float4(1.0, 1.0, 1.0, 1.0);
    output.color = float4(color.rgb * unpackAlbedo(s.albedo), color.a);
    output.material = drawMaterials[draw];
    output.sway = Kind == KindFoliage ? turnedBy(s.place, local - rest) : float3(0.0);
    return output;
}

MeshOut shadedOf(Placed p)
{
    MeshOut o;
    o.position = p.position;
    o.viewPosition = p.viewPosition;
    o.normal = p.normal;
    o.tangent = p.tangent;
    o.uv = p.uv;
    o.color = p.color;
    o.material = p.material;
    o.sway = p.sway;
    return o;
}

CutoutOut cutoutOf(Placed p, float4 before)
{
    CutoutOut o;
    o.position = p.position;
    o.viewPosition = p.viewPosition;
    o.normal = p.normal;
    o.tangent = p.tangent;
    o.uv = p.uv;
    o.color = p.color;
    o.material = p.material;
    o.fade = p.fade;
    o.now = p.position.xyw;
    o.before = before.xyw;
    return o;
}

SolidOut solidOf(Placed p, float4 before)
{
    SolidOut o;
    o.position = p.position;
    o.normal = p.normal;
    o.material = p.material;
    o.now = p.position.xyw;
    o.before = before.xyw;
    return o;
}

FadedOut fadedOf(Placed p, float4 before)
{
    FadedOut o;
    o.position = p.position;
    o.normal = p.normal;
    o.material = p.material;
    o.fade = p.fade;
    o.now = p.position.xyw;
    o.before = before.xyw;
    return o;
}

ColourOut colourOf(Placed p)
{
    ColourOut o;
    o.position = p.position;
    o.uv = p.uv;
    o.color = p.color;
    o.material = p.material;
    o.viewPosition = p.viewPosition;
    return o;
}

// The shading draws, after the pre-pass: every surface, solid, cut-out or fading, shaded where its depth is EQUAL.
[shader("vertex")]
MeshOut meshVertex(MeshIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    return shadedOf(placedVertex(input, drawn, draw));
}

// The pre-pass's vertices, by its fragment shaders below: each placed by this Frame's pose, and again by the last
// Frame's for its motion, unless nothing it depends on moved (sameBits): then this Frame's position is the last.
bool stillAt(uint drawn)
{
    Visible entry = visible[drawn];
    if (isPlaced(entry))
    {
        return (placedRow(entry)->albedo & FlagStill) != 0;
    }

    uint row = entry.group & IndexMask;
    return placedStill(view, meshes[instances[entry.instance].mesh & IndexMask], groups[row], view->previousGroups[row], Kind == KindFoliage);
}

// How many vertices on from a posed vertex its place in the last Frame lies; 0 where its shape didn't change, and for any
// other kind.
int bentBack(uint drawn)
{
    return Kind == KindPosed ? int(meshes[instances[visible[drawn].instance].mesh & IndexMask].arrival.w) : 0;
}

// A vertex as the last Frame had it. index is its place in the mesh buffer.
MeshIn vertexBefore(MeshIn input, uint index, int back)
{
    MeshIn before = input;
    if (Kind == KindPosed && back != 0)
    {
        uint* words = view->meshData + ((index + uint(back)) * 8);
        before.position = float3(asfloat(words[0]), asfloat(words[1]), asfloat(words[2]));
        before.normal = words[3];
    }

    return before;
}

float4 placedBefore(MeshIn input, uint index, uint drawn, uint draw, Placed now)
{
    int back = bentBack(drawn);
    if (back == 0 && stillAt(drawn))
    {
        return now.position;
    }

    return placedBy(vertexBefore(input, index, back), subjectOf(drawn, true), drawn, draw, view->previousProjection, view->previousWindTime.x).position;
}

[shader("vertex")]
SolidOut prepassVertex(MeshIn input, uint index : SV_VulkanVertexID, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    Placed now = placedVertex(input, drawn, draw);
    return solidOf(now, placedBefore(input, index, drawn, draw, now));
}

[shader("vertex")]
FadedOut prepassVertexFaded(MeshIn input, uint index : SV_VulkanVertexID, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    Placed now = placedVertex(input, drawn, draw);
    return fadedOf(now, placedBefore(input, index, drawn, draw, now));
}

[shader("vertex")]
CutoutOut prepassVertexMasked(MeshIn input, uint index : SV_VulkanVertexID, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    Placed now = placedVertex(input, drawn, draw);
    return cutoutOf(now, placedBefore(input, index, drawn, draw, now));
}

// A cut-out shadow caster (ViewPass.Shadows): what its coverage reads.
[shader("vertex")]
ColourOut shadowVertexMasked(MeshIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    return colourOf(placedVertex(input, drawn, draw));
}

// The Anime outline's width in NDC units of the View's height (1.5 pixels at 1080p), held out to this distance in
// metres and thinning as one over distance beyond, down to a pixel. Then what is too small or too far to carry a line
// loses it, by width, so nothing switches off as the camera moves: a line takes at most this share of its mesh's
// radius on screen, or a rock a few pixels tall is all line, and thins to none between these distances in metres, or a
// far trunk, a pixel or two wide on a mesh many metres across, is a black stick. A tree's branches lose it sooner: past
// OutlineBranchStart a line comes down, by the fade's start, to at most this share of the branch's own radius.
static const float OutlineWidth = 1.0 / 360.0;
static const float OutlineFullDistance = 8.0;
static const float OutlineMinPixels = 1.0;
static const float OutlineRadiusShare = 0.05;
static const float OutlineBranchShare = 0.25;
static const float OutlineBranchStart = 20.0;
static const float OutlineFadeStart = 40.0;
static const float OutlineFadeEnd = 90.0;
// The outline's colour as a fraction of the lit base colour.
static const float OutlineShade = 0.15;

// How wide an instance's outline may be from a pose's camera, in NDC units of the View's height: its bounding sphere's
// radius on screen times OutlineRadiusShare. y: how far the sphere's nearest point is, in metres. z: the same width by
// the vertex's own radius and OutlineBranchShare, times its distance along the view.
float3 outlineLimit(uint drawn, uint vertex, Placement place, float4 projection)
{
    Visible entry = visible[drawn];
    float away = place.more.z;
    float radius = place.more.w;
    float scale;
    uint radii;
    if (isPlaced(entry))
    {
        PlacedInstance* placed = placedRow(entry);
        scale = placed->scale;
        radii = placed->radii;
    }
    else
    {
        Instance instance = instances[entry.instance];
        MeshRow mesh = meshes[instance.mesh & IndexMask];
        scale = instance.scale * groups[entry.group & IndexMask].row0.w;
        if (mesh.arrival.x != 0 && ((entry.group >> FadeShift) & FadeCoarser) != 0)
        {
            // The mesh an arrival replaces (cull.slang's arrive), whose own vertices these are: the row's sphere and
            // radii are the arriving mesh's.
            mesh = meshes[mesh.arrival.y - 1];
            away = length(turnedBy(place, mesh.sphere.xyz) + originOf(place));
            radius = mesh.sphere.w * scale;
        }

        radii = mesh.arrival.w;
    }

    away = max(away, 1e-3);
    float branch = Kind == KindFoliage ? vertexRadius(radii, vertex) * scale : NoRadius;
    return float3(projection.y * radius / away * OutlineRadiusShare, away - radius, projection.y * branch * OutlineBranchShare);
}

// A Foliage vertex's radius in mesh units, from its byte in the mesh buffer (VertexRadii, the same scale): how thick
// the branch it lies on is. NoRadius for a flat surface or a mesh without radii.
static const float NoRadius = 1e6;

float vertexRadius(uint start, uint vertex)
{
    if (start == 0)
    {
        return NoRadius;
    }

    uint code = (view->meshData[(start * 8) + (vertex >> 2)] >> ((vertex & 3) * 8)) & 0xFF;
    return code == 0xFF ? NoRadius : 0.001 * exp2(float(code) / 16.0);
}

// The outline's width at a placed vertex. The fade goes by the vertex's own distance, so a long mesh keeps the line of
// its near end.
float outlineWidth(float3 limit, Placed at, float pixel)
{
    float width = max(OutlineWidth * min(1.0, OutlineFullDistance / max(at.position.w, 1e-6)), OutlineMinPixels * pixel);
    float away = length(at.viewPosition);
    float branch = min(width, limit.z / max(at.position.w, 1e-6));
    width = lerp(width, branch, smoothstep(OutlineBranchStart, OutlineFadeStart, away));
    return min(width, limit.x) * (1.0 - smoothstep(OutlineFadeStart, OutlineFadeEnd, away));
}

// The inverted hull (drawn with front faces culled): the vertex pushed out along its normal's direction on screen by
// the outline's width, in clip space so the width is the same in pixels everywhere it holds. Placed as placedBy.
Placed outlinedBy(MeshIn input, Subject s, uint drawn, uint draw, float4 projection, float time, float3 limit)
{
    Placed output = placedBy(input, s, drawn, draw, projection, time);
    float2 direction = float2(output.normal.x, -output.normal.y);
    direction *= rsqrt(max(dot(direction, direction), 1e-12));
    float w = output.position.w;
    float width = outlineWidth(limit, output, projection.w);
    output.position.xy += direction * float2(width * projection.x / projection.y, width) * w;
    return output;
}

// This Frame's hull. An instance wholly past the fade has none: every vertex goes to one point outside the View, unplaced.
Placed outlined(MeshIn input, uint vertex, uint drawn, uint draw)
{
    Subject s = subjectOf(drawn, false);
    float3 limit = outlineLimit(drawn, vertex, s.place, view->projection);
    if (limit.y >= OutlineFadeEnd)
    {
        Placed none = (Placed)0;
        none.position = float4(2.0, 2.0, 0.0, 1.0);
        return none;
    }

    return outlinedBy(input, s, drawn, draw, view->projection, view->windTime.x, limit);
}

[shader("vertex")]
ColourOut outlineVertex(MeshIn input, uint vertex : SV_VertexID, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    return colourOf(outlined(input, vertex, drawn, draw));
}

float4 outlinedBefore(MeshIn input, uint vertex, uint index, uint drawn, uint draw, Placed now)
{
    // No fragment reads where a hull past its fade was: outlined put it at a depth of 0, which no placed vertex has.
    int back = bentBack(drawn);
    if ((back == 0 && stillAt(drawn)) || now.position.z == 0.0)
    {
        return now.position;
    }

    Subject s = subjectOf(drawn, true);
    float3 limit = outlineLimit(drawn, vertex, s.place, view->previousProjection);
    return outlinedBy(vertexBefore(input, index, back), s, drawn, draw, view->previousProjection, view->previousWindTime.x, limit).position;
}

[shader("vertex")]
SolidOut outlinePrepassVertex(MeshIn input, uint vertex : SV_VertexID, uint index : SV_VulkanVertexID, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    Placed now = outlined(input, vertex, drawn, draw);
    return solidOf(now, outlinedBefore(input, vertex, index, drawn, draw, now));
}

[shader("vertex")]
FadedOut outlinePrepassVertexFaded(MeshIn input, uint vertex : SV_VertexID, uint index : SV_VulkanVertexID, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    Placed now = outlined(input, vertex, drawn, draw);
    return fadedOf(now, outlinedBefore(input, vertex, index, drawn, draw, now));
}

// The coordinates a fragment samples its material's textures at, and their derivatives before any parallax shift,
// which every sample uses: the shift jumps between steps.
struct Coords
{
    float2 uv;
    float2 dx;
    float2 dy;
};

Coords coordsOf(MaterialRecord m, float2 uv)
{
    Coords c;
    c.uv = uv * unpackHalf2(m.textureScale);
    // Scaled by the Render Scale's mip bias (windTime.w): a View drawn at a lower Render Scale picks the mips the output
    // would, as TAA upscales it.
    c.dx = ddx(c.uv) * view->windTime.w;
    c.dy = ddy(c.uv) * view->windTime.w;
    return c;
}

// The tangent frame in view axes, flipped on a back face; t and b orthonormalised against n.
struct TangentFrame
{
    float3 t;
    float3 b;
    float3 n;
};

TangentFrame frameOf(float3 normal, float4 tangent, bool front)
{
    float side = front ? 1.0 : -1.0;
    TangentFrame f;
    f.n = normalize(normal) * side;
    float3 t = tangent.xyz - (f.n * dot(f.n, tangent.xyz));
    f.t = t * rsqrt(max(dot(t, t), 1e-12));
    f.b = cross(f.n, f.t) * (tangent.w * side);
    return f;
}

// Parallax occlusion mapping by the material's height map, on Static meshes only: foliage never gets it. The map's
// +Y (the bitangent) runs against v, as glTF's normal maps do, so the shift's v turns with it. The steps and the
// fades by the map's level and the distance are parallax.slang's.
Coords parallaxOf(MaterialRecord m, float3 viewPosition, Coords c, TangentFrame f)
{
    uint slot = highSlot(m.emissiveHeight);
    float scale = heightScale(m);
    bool off = Kind == KindFoliage || slot == NoTexture || scale <= 0.0;
    uint safe = off ? 0u : slot;
    uint width;
    uint height;
    textures[NonUniformResourceIndex(safe)].GetDimensions(width, height);
    float3 toEye = normalize(-viewPosition);
    float3 e = float3(dot(toEye, f.t), dot(toEye, f.b), dot(toEye, f.n));
    float fade = off ? 0.0 : parallaxFade(float2(float(width), float(height)), c.dx, c.dy, length(viewPosition));
    float2 shift = (float2(-e.x, e.y) / max(e.z, ParallaxMinNoV)) * (scale * fade);
    c.uv = parallaxShifted(safe, c.uv, c.dx, c.dy, shift, fade > 0.0 ? parallaxSteps(e.z, view->windTime.z) : 0.0);
    return c;
}

// Base colour and alpha: the factor, the texture, the vertex colour and the instance's tint.
float4 baseColorOf(MaterialRecord m, float4 color, Coords c)
{
    return m.baseColor * sampleSlotGrad(lowSlot(m.baseColorNormal), c.uv, c.dx, c.dy, 1.0) * color;
}

// Everything but the light: the normal map in the tangent frame, metalness, roughness after specular anti-aliasing,
// occlusion and emission.
SurfaceData surfaceOf(MaterialRecord m, MeshOut input, Coords c, TangentFrame f, float3 baseColor)
{
    float3 n = f.n;
    float3 shading = n;
    uint normalSlot = highSlot(m.baseColorNormal);
    if (normalSlot != NoTexture)
    {
        // glTF's normal scale multiplies x and y of the unit normal, then the result is normalised.
        float2 xy = (sampleSlotGrad(normalSlot, c.uv, c.dx, c.dy, float4(0.5, 0.5, 0.0, 0.0)).xy * 2.0) - 1.0;
        float z = sqrt(saturate(1.0 - dot(xy, xy)));
        xy *= m.emissive.w;
        shading = normalize((f.t * xy.x) + (f.b * xy.y) + (n * z));
    }

    uint mrSlot = lowSlot(m.metallicRoughnessOcclusion);
    uint occlusionSlot = highSlot(m.metallicRoughnessOcclusion);
    float4 mr = sampleSlotGrad(mrSlot, c.uv, c.dx, c.dy, 1.0);
    float occlusionTexel = occlusionSlot == mrSlot ? mr.r : sampleSlotGrad(occlusionSlot, c.uv, c.dx, c.dy, 1.0).r;
    float metallic = m.metallic * mr.b;

    SurfaceData s;
    s.normal = shading;
    s.toEye = normalize(-input.viewPosition);
    s.baseColor = baseColor;
    s.diffuseColor = baseColor * (1.0 - metallic);
    s.f0 = lerp(float3(0.04, 0.04, 0.04), baseColor, metallic);
    s.metallic = metallic;
    s.perceptualRoughness = filteredPerceptualRoughness(m.roughness * mr.g, n);
    s.occlusion = 1.0 + (m.occlusion * (occlusionTexel - 1.0));
    s.threshold = Kind != KindFoliage ? input.color.a : 1.0;
    s.rim = 1.0;
    s.highlight = 1.0;
    s.transmission = (m.flags & FoliageBit) != 0 ? foliageColor(s.diffuseColor) : float3(0.0);
    s.emitted = float3(0.0);
    float glows = dot(m.emissive.rgb, float3(0.2126, 0.7152, 0.0722)) * view->sky.w;
    [branch]
    if (glows > 0.0)
    {
        s.emitted = m.emissive.rgb * sampleSlotGrad(lowSlot(m.emissiveHeight), c.uv, c.dx, c.dy, 1.0).rgb
            * (view->sky.w * holdGlow(glows, view->localLook.x) / glows);
    }

    return s;
}

float3 shade(MaterialRecord m, MeshOut input, Coords c, TangentFrame f, float3 baseColor)
{
    SurfaceData s = surfaceOf(m, input, c, f, baseColor);
    LightSample first;
    LightSample second;
    lightsAt(view, sunLight(view, input.viewPosition, input.sway, f.n) * contactAt(view, input.position), input.viewPosition, first, second);
    return lightSurface<ShadingModel>(s, first, second, ambientAt(view, s, input.viewPosition, f.n), dfg) + localLight<ShadingModel>(view, s, input.viewPosition) + s.emitted;
}

// Every surface's shading, solid, cut-out or fading alike: the pre-pass has decided which pixels it shows, so it
// neither discards nor writes depth, and the GPU tests depth EQUAL early.
[shader("fragment")]
float4 meshFragment(MeshOut input, bool front : SV_IsFrontFace) : SV_Target
{
    MaterialRecord m = materials[input.material];
    TangentFrame f = frameOf(input.normal, input.tangent, front);
    Coords c = parallaxOf(m, input.viewPosition, coordsOf(m, input.uv), f);
    float4 baseColor = baseColorOf(m, input.color, c);
    return stored(shade(m, input, c, f, baseColor.rgb));
}

// The Anime outline: the hull's back faces, in a dark shade of the lit base colour.
[shader("fragment")]
float4 outlineFragment(ColourOut input) : SV_Target
{
    MaterialRecord m = materials[input.material];
    return stored(baseColorOf(m, input.color, coordsOf(m, input.uv)).rgb * view->light.rgb * cloudShadowAt(view, input.viewPosition) * OutlineShade);
}

// Under MSAA, a cut-out's coverage as a mask of the pixel's Coverage samples: their dithered share, a run of them
// turned by the fragment's depth, so two cards over one pixel tend to cover different samples. Alpha-to-coverage, done
// by hand: the hardware's would store the coverage as alpha, which the sky reads as a surface's share of the pixel.
uint coverageMask(float coverage, float4 position)
{
    uint k = min(uint((coverage * float(Coverage)) + cutoutThreshold(view, position.xy)), Coverage);
    uint run = (1u << k) - 1u;
    uint shift = ((asuint(position.z) * 0x9E3779B1u) >> 16) & (Coverage - 1u);
    return ((run << shift) | (run >> (Coverage - shift))) & ((1u << Coverage) - 1u);
}

// The pre-pass's material byte for a mesh surface: its preset, what it is, whether it sways, fades and is thin.
uint materialByte(MaterialRecord m, uint surface, bool fading)
{
    return Preset | (surface << 2) | (Kind == KindFoliage ? SwaysBit : 0u) | (fading ? FadingBit : 0u) | ((m.flags & ThinBit) != 0 ? ThinSurfaceBit : 0u);
}

// The pre-pass of a solid surface outside any fade: no discard and no depth written, so its depth test stays early.
// Its normal is the interpolated one, flipped on a back face; its roughness the material's factor.
[shader("fragment")]
PrepassOut prepassFragment(SolidOut input, bool front : SV_IsFrontFace)
{
    MaterialRecord m = materials[input.material];
    return prepassOf(normalize(input.normal) * (front ? 1.0 : -1.0), m.roughness, materialByte(m, SurfaceSolid, false), motionOf(input.now, input.before));
}

// A solid surface inside a Detail Level fade: this level keeps only its side of the dither.
[shader("fragment")]
PrepassOut prepassFragmentFaded(FadedOut input, bool front : SV_IsFrontFace)
{
    if (!keeps(view, uint2(input.position.xy), input.fade))
    {
        discard;
    }

    MaterialRecord m = materials[input.material];
    return prepassOf(
        normalize(input.normal) * (front ? 1.0 : -1.0), m.roughness, materialByte(m, SurfaceSolid, input.fade != 0), motionOf(input.now, input.before));
}

struct CutoutPrepass
{
    uint2 normal : SV_Target0;
    uint2 material : SV_Target1;
    float2 motion : SV_Target2;
    uint mask : SV_Coverage;
};

// A cut-out's pre-pass: coverage from alpha against the cutoff, sharpened to one pixel's width (Castaño 2010), then
// dithered, or under MSAA that share of the pixel's samples (Golus 2017). A Detail Level fade still dithers the whole
// pixel, so the two levels' pixels stay complementary. Only the alpha is fetched; the shading draw that follows covers
// exactly the samples this one kept, by their depth.
[shader("fragment")]
CutoutPrepass prepassFragmentMasked(CutoutOut input, bool front : SV_IsFrontFace)
{
    MaterialRecord m = materials[input.material];
    TangentFrame f = frameOf(input.normal, input.tangent, front);
    Coords c = parallaxOf(m, input.viewPosition, coordsOf(m, input.uv), f);
    float alpha = baseColorOf(m, input.color, c).a;
    float coverage = saturate(((alpha - alphaCutoff(m)) / max(fwidth(alpha), 1e-4)) + 0.5);
    uint mask = Coverage > 1 ? coverageMask(coverage, input.position) : 0xFFFFFFFFu;
    bool dithered = Coverage <= 1 && coverage <= cutoutThreshold(view, input.position.xy);
    if (dithered || mask == 0 || !keeps(view, uint2(input.position.xy), input.fade))
    {
        discard;
    }

    PrepassOut g = prepassOf(f.n, m.roughness, materialByte(m, SurfaceCutout, input.fade != 0), motionOf(input.now, input.before));
    CutoutPrepass o;
    o.normal = g.normal;
    o.material = g.material;
    o.motion = g.motion;
    o.mask = mask;
    return o;
}

// The Anime hull's pre-pass: its depth, so the shading draws test against it, and the line's material byte.
[shader("fragment")]
PrepassOut outlinePrepass(SolidOut input, bool front : SV_IsFrontFace)
{
    MaterialRecord m = materials[input.material];
    return prepassOf(normalize(input.normal) * (front ? 1.0 : -1.0), m.roughness, materialByte(m, SurfaceOutline, false), motionOf(input.now, input.before));
}

// The outline of a solid surface inside a Detail Level fade, on the same side of the dither as its surface.
[shader("fragment")]
PrepassOut outlinePrepassFaded(FadedOut input, bool front : SV_IsFrontFace)
{
    if (!keeps(view, uint2(input.position.xy), input.fade))
    {
        discard;
    }

    MaterialRecord m = materials[input.material];
    return prepassOf(
        normalize(input.normal) * (front ? 1.0 : -1.0), m.roughness, materialByte(m, SurfaceOutline, input.fade != 0), motionOf(input.now, input.before));
}

// A cut-out shadow caster (ViewPass.Shadows): only its coverage, as the cut-out's pre-pass tests it, so its shadow has
// the holes its surface has. Solid casters draw with no fragment shader at all.
[shader("fragment")]
void shadowFragmentMasked(ColourOut input)
{
    MaterialRecord m = materials[input.material];
    float alpha = baseColorOf(m, input.color, coordsOf(m, input.uv)).a;
    float coverage = saturate(((alpha - alphaCutoff(m)) / max(fwidth(alpha), 1e-4)) + 0.5);
    if (coverage <= cutoutThreshold(view, input.position.xy))
    {
        discard;
    }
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
