// The Views pass (CaelithasEngine.Rendering.Views.ViewPass): the instances the cull left, drawn camera-relative into the
// Scene Target with reversed-Z, infinite-far depth and a Shading Preset's model, the Anime preset's outlines, then the
// sky fill where nothing was drawn. CameraView, CameraRelative and InstanceCull are the CPU mirror of the placement,
// Brdf of Photoreal's shading; docs/design/views-and-depth.md, materials.md and shading-presets.md give the reasons.

#include "instances.slang"
#include "materials.slang"
#include "shadows.slang"
#include "parallax.slang"
#include "wind.slang"
import shading;
#include "ambient.slang"

// The Shading Preset: ViewPass compiles this module once per preset, linked with the preset's module (photoreal.slang,
// anime.slang), which exports it.
extern struct ShadingModel : IShadingModel;

// The pipeline's vertex kind (VertexKind): Static reads the last vertex word as a colour, Foliage as its wind word.
static const uint KindStatic = 0;
static const uint KindFoliage = 1;
[[vk::constant_id(0)]] const uint Kind = KindStatic;

// A cut-out's pipeline under MSAA (RenderingSettings.Msaa): the Views' samples per pixel, 2 or 4, which its coverage
// covers a share of; 0 when it dithers instead.
[[vk::constant_id(1)]] const uint Coverage = 0;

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

struct MeshOut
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

float4 clipOf(float3 p)
{
    return clipFor(view, p);
}

float3 toView(float3 p)
{
    return float3(dot(view->view0.xyz, p), dot(view->view1.xyz, p), dot(view->view2.xyz, p));
}

// PackedVertex's octahedral pair back to a unit vector.
float3 octahedral(uint packed)
{
    float2 e = max(float2(float(int(packed << 16) >> 16), float(int(packed) >> 16)) * (1.0 / 32767.0), -1.0);
    float3 v = float3(e, 1.0 - abs(e.x) - abs(e.y));
    float t = saturate(-v.z);
    v.xy += select(v.xy >= 0.0, -t, t);
    return normalize(v);
}

// A Foliage vertex moved by the View's Wind (wind.slang), in the mesh's axes: the wind turned from the frame's axes into
// the instance's, its phase a hash of the instance, and its strength calmed to none as the instance shrinks on the
// camera's screen towards its Impostor's switch, so the still Impostor takes over from a still mesh.
float3 swayed(float3 local, float3 normal, float4 word, Instance instance, GroupView group, float4 q, float3 placed, uint slot)
{
    float3 wind = view->wind.xyz;
    if (dot(wind, wind) <= 0.0)
    {
        return local;
    }

    MeshRow mesh = meshes[instance.mesh & IndexMask];
    if (mesh.wind.x <= 0.0)
    {
        return local;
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
        float3 centre = turn(group, rotate(q, mesh.sphere.xyz * instance.scale));
        precise float3 relative = (((group.high.xyz + placed) + centre) + group.low.xyz) - view->origin.xyz;
        float onScreen = view->windTime.y * mesh.sphere.w * instance.scale * group.row0.w / max(length(relative), 1e-3);
        calm = saturate(((onScreen / mesh.switchHeight[levels - 1]) - (1.0 + FadeBand)) / (1.0 - FadeBand));
    }

    WindDrive d;
    d.direction = across > 0.0 ? float3(inMesh.x, 0.0, inMesh.z) / across : float3(0.0);
    d.strength = length(wind) * (across / max(length(inMesh), 1e-12)) * calm;
    d.gusts = view->wind.w;
    d.time = view->windTime.x;
    d.phase = windPhase(instance, slot);
    d.response = mesh.wind.x;
    d.height = mesh.wind.y;
    return windDisplaced(local, normal, word, d);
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

MeshOut placedVertex(MeshIn input, uint drawn, uint draw)
{
    Visible entry = visible[drawn];
    Instance instance = instances[entry.instance];
    GroupView group = groups[entry.group & IndexMask];
    float4 q = unpackRotation(instance.rotation);
    float3 placed = turn(group, instance.position);
    float3 local = input.position;
    float3 rest = local;
    if ((instance.mesh & FlagScatter) != 0)
    {
        // A GPU Scatter instance widens as its neighbours thin out and sinks into the ground before the cull drops it.
        precise float3 root = (group.high.xyz + placed) + group.low.xyz;
        float2 shape = scatterShape(view->scatter, length(root), scatterRoll(instance));
        local *= float3(shape.x, shape.y, shape.x);
        rest = local;
    }

    if (Kind == KindFoliage)
    {
        local = swayed(local, octahedral(input.normal), input.color, instance, group, q, placed, entry.instance);
    }

    float3 turned = turn(group, rotate(q, local * instance.scale));
    precise float3 relative = ((group.high.xyz + placed) + turned) + group.low.xyz;
    float3 viewPosition = toView(relative);

    MeshOut output;
    output.position = clipOf(viewPosition);
    output.viewPosition = viewPosition;
    output.normal = toView(turn(group, rotate(q, octahedral(input.normal))));
    output.tangent = float4(toView(turn(group, rotate(q, octahedral(input.tangent)))), (input.tangent & 1u) != 0 ? -1.0 : 1.0);
    output.uv = input.uv;
    float4 color = Kind == KindStatic ? input.color : float4(1.0, 1.0, 1.0, 1.0);
    output.color = float4(color.rgb * unpackAlbedo(instance.albedo), color.a);
    output.material = drawMaterials[draw];
    output.fade = entry.group >> FadeShift;
    output.sway = Kind == KindFoliage ? toView(turn(group, rotate(q, (local - rest) * instance.scale))) : float3(0.0);
    return output;
}

[shader("vertex")]
MeshOut meshVertex(MeshIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    return placedVertex(input, drawn, draw);
}

// The Anime outline's width in NDC units of the View's height (1.5 pixels at 1080p), held out to this distance in
// metres and thinning as one over distance beyond, so a far mesh is not drowned in its line; never under a pixel.
static const float OutlineWidth = 1.0 / 360.0;
static const float OutlineFullDistance = 8.0;
static const float OutlineMinPixels = 1.0;
// The outline's colour as a fraction of the lit base colour.
static const float OutlineShade = 0.15;

// The inverted hull (drawn with front faces culled): the vertex pushed out along its normal's direction on screen by
// the outline's width, in clip space so the width is the same in pixels everywhere it holds.
[shader("vertex")]
MeshOut outlineVertex(MeshIn input, uint drawn : SV_VulkanInstanceID, uint draw : SV_DrawIndex)
{
    MeshOut output = placedVertex(input, drawn, draw);
    float4 projection = view->projection;
    float2 direction = float2(output.normal.x, -output.normal.y);
    direction *= rsqrt(max(dot(direction, direction), 1e-12));
    float w = output.position.w;
    float width = max(OutlineWidth * min(1.0, OutlineFullDistance / max(w, 1e-6)), OutlineMinPixels * projection.w);
    output.position.xy += direction * float2(width * projection.x / projection.y, width) * w;
    return output;
}

// The coordinates a fragment samples its material's textures at, and their derivatives before any parallax shift,
// which every sample uses: the shift jumps between steps.
struct Coords
{
    float2 uv;
    float2 dx;
    float2 dy;
};

Coords coordsOf(MaterialRecord m, MeshOut input)
{
    Coords c;
    c.uv = input.uv * unpackHalf2(m.textureScale);
    c.dx = ddx(c.uv);
    c.dy = ddy(c.uv);
    return c;
}

// The tangent frame in view axes, flipped on a back face; t and b orthonormalised against n.
struct TangentFrame
{
    float3 t;
    float3 b;
    float3 n;
};

TangentFrame frameOf(MeshOut input, bool front)
{
    float side = front ? 1.0 : -1.0;
    TangentFrame f;
    f.n = normalize(input.normal) * side;
    float3 t = input.tangent.xyz - (f.n * dot(f.n, input.tangent.xyz));
    f.t = t * rsqrt(max(dot(t, t), 1e-12));
    f.b = cross(f.n, f.t) * (input.tangent.w * side);
    return f;
}

// Parallax occlusion mapping by the material's height map, on Static meshes only: foliage never gets it. The map's
// +Y (the bitangent) runs against v, as glTF's normal maps do, so the shift's v turns with it. The steps and the
// fades by the map's level and the distance are parallax.slang's.
Coords parallaxOf(MaterialRecord m, MeshOut input, Coords c, TangentFrame f)
{
    uint slot = highSlot(m.emissiveHeight);
    float scale = heightScale(m);
    bool off = Kind != KindStatic || slot == NoTexture || scale <= 0.0;
    uint safe = off ? 0u : slot;
    uint width;
    uint height;
    textures[NonUniformResourceIndex(safe)].GetDimensions(width, height);
    float3 toEye = normalize(-input.viewPosition);
    float3 e = float3(dot(toEye, f.t), dot(toEye, f.b), dot(toEye, f.n));
    float fade = off ? 0.0 : parallaxFade(float2(float(width), float(height)), c.dx, c.dy, length(input.viewPosition));
    float2 shift = (float2(-e.x, e.y) / max(e.z, ParallaxMinNoV)) * (scale * fade);
    c.uv = parallaxShifted(safe, c.uv, c.dx, c.dy, shift, fade > 0.0 ? parallaxSteps(e.z, view->windTime.z) : 0.0);
    return c;
}

// Base colour and alpha: the factor, the texture, the vertex colour and the instance's tint.
float4 baseColorOf(MaterialRecord m, MeshOut input, Coords c)
{
    return m.baseColor * sampleSlotGrad(lowSlot(m.baseColorNormal), c.uv, c.dx, c.dy, 1.0) * input.color;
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
    s.threshold = Kind == KindStatic ? input.color.a : 1.0;
    s.rim = 1.0;
    s.transmission = (m.flags & FoliageBit) != 0 ? foliageColor(s.diffuseColor) : float3(0.0);
    s.emitted = m.emissive.rgb * sampleSlotGrad(lowSlot(m.emissiveHeight), c.uv, c.dx, c.dy, 1.0).rgb * view->sky.w;
    return s;
}

float3 shade(MaterialRecord m, MeshOut input, Coords c, TangentFrame f, float3 baseColor)
{
    SurfaceData s = surfaceOf(m, input, c, f, baseColor);
    LightSample first;
    LightSample second;
    lightsAt(view, sunLight(view->shadow, input.viewPosition, input.sway, f.n), first, second);
    return lightSurface<ShadingModel>(s, first, second, ambientAt(view, s, input.viewPosition, f.n), dfg) + s.emitted;
}

// A solid surface outside any fade: no discard and no depth written, parallax or not, so the GPU keeps its early depth
// test.
[shader("fragment")]
float4 meshFragment(MeshOut input, bool front : SV_IsFrontFace) : SV_Target
{
    MaterialRecord m = materials[input.material];
    TangentFrame f = frameOf(input, front);
    Coords c = parallaxOf(m, input, coordsOf(m, input), f);
    float4 baseColor = baseColorOf(m, input, c);
    return stored(shade(m, input, c, f, baseColor.rgb));
}

// A solid surface inside a Detail Level fade: this level shows only its side of the dither.
[shader("fragment")]
float4 meshFragmentFaded(MeshOut input, bool front : SV_IsFrontFace) : SV_Target
{
    if (!keeps(uint2(input.position.xy), input.fade))
    {
        discard;
    }

    return meshFragment(input, front);
}

// The Anime outline: the hull's back faces, in a dark shade of the lit base colour.
[shader("fragment")]
float4 outlineFragment(MeshOut input) : SV_Target
{
    MaterialRecord m = materials[input.material];
    return stored(baseColorOf(m, input, coordsOf(m, input)).rgb * view->light.rgb * OutlineShade);
}

// The outline of a solid surface inside a Detail Level fade, on the same side of the dither as its surface.
[shader("fragment")]
float4 outlineFragmentFaded(MeshOut input) : SV_Target
{
    if (!keeps(uint2(input.position.xy), input.fade))
    {
        discard;
    }

    return outlineFragment(input);
}

// Interleaved gradient noise (Jimenez 2014): a threshold per pixel that varies quickly, so a dithered edge reads as
// partial coverage.
float ditherAt(float2 pixel)
{
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

// Under MSAA, a cut-out's coverage as a mask of the pixel's Coverage samples: their dithered share, a run of them
// turned by the fragment's depth, so two cards over one pixel tend to cover different samples. Alpha-to-coverage, done
// by hand: the hardware's would store the coverage as alpha, which the sky reads as a surface's share of the pixel.
uint coverageMask(float coverage, float4 position)
{
    uint k = min(uint((coverage * float(Coverage)) + ditherAt(position.xy)), Coverage);
    uint run = (1u << k) - 1u;
    uint shift = ((asuint(position.z) * 0x9E3779B1u) >> 16) & (Coverage - 1u);
    return ((run << shift) | (run >> (Coverage - shift))) & ((1u << Coverage) - 1u);
}

struct MaskedOut
{
    float4 color : SV_Target;
    uint mask : SV_Coverage;
};

// A cut-out: coverage from alpha against the cutoff, sharpened to one pixel's width (Castaño 2010), then dithered, or
// under MSAA that share of the pixel's samples (Golus 2017). A Detail Level fade still dithers the whole pixel, so the
// two levels' pixels stay complementary.
[shader("fragment")]
MaskedOut meshFragmentMasked(MeshOut input, bool front : SV_IsFrontFace)
{
    MaterialRecord m = materials[input.material];
    TangentFrame f = frameOf(input, front);
    Coords c = parallaxOf(m, input, coordsOf(m, input), f);
    float4 baseColor = baseColorOf(m, input, c);
    float coverage = saturate(((baseColor.a - alphaCutoff(m)) / max(fwidth(baseColor.a), 1e-4)) + 0.5);
    uint mask = Coverage > 1 ? coverageMask(coverage, input.position) : 0xFFFFFFFFu;
    bool dithered = Coverage <= 1 && coverage <= ditherAt(input.position.xy);
    if (dithered || mask == 0 || !keeps(uint2(input.position.xy), input.fade))
    {
        discard;
    }

    MaskedOut o;
    o.color = stored(shade(m, input, c, f, baseColor.rgb));
    o.mask = mask;
    return o;
}

// A cut-out shadow caster (ViewPass.Shadows): only its coverage, as the cut-out's own fragment shader tests it, so its
// shadow has the holes its surface has. Solid casters draw with no fragment shader at all.
[shader("fragment")]
void shadowFragmentMasked(MeshOut input)
{
    MaterialRecord m = materials[input.material];
    float4 baseColor = baseColorOf(m, input, coordsOf(m, input));
    float coverage = saturate(((baseColor.a - alphaCutoff(m)) / max(fwidth(baseColor.a), 1e-4)) + 0.5);
    if (coverage <= ditherAt(input.position.xy))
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
