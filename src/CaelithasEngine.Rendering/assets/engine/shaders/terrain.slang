// Terrain (CaelithasEngine.Rendering.Terrain.TerrainDraw): one shared 65 x 65 grid mesh with skirts, instanced once
// per drawn Node, its vertices read from the Tile Pool by the Node's slot, drawn into the depth pre-pass and then
// shaded with depth EQUAL, as mesh.slang's surfaces are. TerrainMorph is the CPU mirror of the morph,
// TerrainPosition of the camera-relative position and of the texture coordinates; docs/design/terrain-rendering.md
// gives the reasons. Lit by a Shading Preset's model, as mesh.slang is: TerrainDraw compiles this module once per preset,
// linked with the preset's module.

// One View's constants: the same block as mesh.slang's, in the Views pass's per-frame-slot ring; a shadow cascade's
// when a terrain casts (TerrainDraw.DrawShadow).
#include "instances.slang"
#include "shadows.slang"
#include "materials.slang"
#include "parallax.slang"
#include "noise.slang"
import shading;
#include "ambient.slang"

extern struct ShadingModel : IShadingModel;

// The Shading Preset's index (ShadingPreset.Index), which the pre-pass writes into its material byte.
[[vk::constant_id(0)]] const uint Preset = 0;

// 1 for the shading of a textured ground with a far field (TerrainMaterial.FarField); 0 leaves its code out.
[[vk::constant_id(1)]] const uint HasFarField = 0;

// One drawn Node, in a per-frame-slot ring: TerrainDraw.NodeRecord. Nothing here places a vertex: that comes from the
// sample and the View alone, so Nodes sharing a vertex draw it with the same bits.
struct NodeRecord
{
    float4 morph;        // x: where the morph starts, metres; y: where it ends; z: skirt depth; w: its terrain's index
                         // among the View's, a whole number, which names its TerrainMotion
    uint4 info;          // x: Tile Pool slot; y: edges facing a coarser Node; z: edges facing finer Nodes; w: level
    uint4 layers;        // the TerrainMaterial's layers' material rows: Shore, Flat, Slope, Steep
    float4 sward;        // rgb: TerrainMaterial.Sward, linear; w: 1 with one, all 0 without
};

// One Tile Pool sample, TerrainPosition.Sample: a ground point in the body-fixed frame as whole units (floats) plus
// 16-bit fractions of a unit, and its packed normal. The pool holds it as a uint4 and a uint2 (TilePool).
struct TileSample
{
    float3 high;
    uint normal;
    uint lowXY;          // x in the low half, y in the high half
    uint lowZ;           // z in the low half
};

// One terrain in one View. The textures' origin is the eye's position in body axes in repeats, less whole multiples of
// MacroRepeats (TerrainDraw.TextureOrigin): a point's coordinates are the origin plus its camera-relative position in
// repeats, so every Node drawing a vertex gives it the same coordinates, across cube-face edges too.
[[vk::push_constant]] cbuffer Draw
{
    float4 model0;       // rows of the turn from body axes into the camera frame's axes (xyz); model0.w: body radius
    float4 model1;       // w: one fraction step in metres
    float4 model2;       // w: the textures' origin, x
    float4 eyeHigh;      // xyz: the eye in body axes, encoded as the samples are (TerrainPosition.Eye); w: origin, y
    float4 eyeLow;       // xyz: its fractions, whole numbers; w: origin, z
    float4 eyeRest;      // xyz: what the encoding leaves out, metres; w: texture repeats per metre
    uint4* pool;         // the Tile Pool's whole units and normals: per slot 67 x 67
    uint2* poolLow;      // its fractions, by the same index
    NodeRecord* nodes;   // this View's drawn Nodes, by instance
    ViewConstants* view;
};

// One terrain's last Frame in one View (TerrainDraw.MotionOf), which the pre-pass places every vertex with again for
// its motion: xyz of each row, the last Frame's turn from body axes into its camera frame's axes, as model0 to model2;
// w of the three, how far the eye moved since then, this Frame's eye less the last's, in body axes, metres.
struct TerrainMotion
{
    float4 row0;
    float4 row1;
    float4 row2;
};

// One terrain's far field in one View (TerrainLook), all 0 for none: past the Ground Cover map the sward
// varies in patches by gradient noise in the body's axes, and past the drawn trees their crowns' colour lies on the
// ground they grow on. TerrainLook's static members are the CPU mirror.
struct TerrainLook
{
    float4 origin;       // xyz: the eye in cells of the noise, less whole periods; w: cells per metre
    float4 tint;         // rgb: ln(dry / wet) / 2; w: ln(1 + brightness)
    float4 patches;      // x: where the patches start, metres from the eye; y: where they are full; w: 1 with a far field
    float4 forest;       // rgb: its crowns' colour; w: 1 with a forest
    float4 forestRange;  // x, y: the heights it grows between; z: its steepest slope's cosine; w: the trees' reach
    uint4 kindKey;       // the noise fields: the kind, the brightness, the forest's stands and crowns
    uint4 lightKey;
    uint4 forestKey;
};

static const uint Samples = 65;      // SurfaceChunk.Samples
static const uint Stride = 67;       // SurfaceChunk.Stride: the tile's row length, border included
static const uint Quads = 64;
static const uint GridVertices = Samples * Samples;

struct TerrainOut
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;   // view axes, from the eye
    float3 relative : TEXCOORD0;      // the point from the eye in body axes, metres: the textures' position and ray
    float3 bodyNormal : TEXCOORD1;    // body axes: the triplanar weights; turned, the view-space normal
    float height : HEIGHT;            // metres above the body's radius
    float slope : SLOPE;              // cosine between the ground normal and the way up
    nointerpolation uint4 layers : LAYERS;
    nointerpolation float4 sward : SWARD;
    float2 farGround : FARGROUND;     // height and slope, morphed as the point is, so each is one value on a Node's edge;
                                      // 0 without HasFarField
    nointerpolation uint terrain : TERRAIN; // its terrain's index among the View's, which names its TerrainLook
};

float4 clipOf(float3 p)
{
    return clipFor(view, p);
}

float3 toView(float3 p)
{
    return float3(dot(view->view0.xyz, p), dot(view->view1.xyz, p), dot(view->view2.xyz, p));
}

float3 turned(float3 p)
{
    return float3(dot(model0.xyz, p), dot(model1.xyz, p), dot(model2.xyz, p));
}

// SurfaceChunk.DecodeNormal: octahedral, two snorm16 with x in the low half.
float3 decodeNormal(uint packed)
{
    float x = max(float(int(packed << 16) >> 16) / 32767.0, -1.0);
    float y = max(float(int(packed) >> 16) / 32767.0, -1.0);
    float z = 1.0 - abs(x) - abs(y);
    if (z < 0.0)
    {
        float fx = (1.0 - abs(y)) * (x >= 0.0 ? 1.0 : -1.0);
        float fy = (1.0 - abs(x)) * (y >= 0.0 ? 1.0 : -1.0);
        x = fx;
        y = fy;
    }

    return normalize(float3(x, y, z));
}

// i and j are never -1 here (every caller's sample lies in the tile's 65 x 65 grid, the border unread): the +1 border
// would fold into the load's immediate offset and leave a negative 32-bit register offset, which AMD's Windows shader
// compiler zero-extends, so the read lands 4 GiB away (#144). A read of the border must build its index from
// non-negative terms instead, as scatter.slang's third() does.
TileSample sampleAt(uint tile, int i, int j)
{
    uint index = tile + uint((j + 1) * int(Stride) + i + 1);
    uint4 high = pool[index];
    uint2 low = poolLow[index];
    TileSample s;
    s.high = asfloat(high.xyz);
    s.normal = high.w;
    s.lowXY = low.x;
    s.lowZ = low.y;
    return s;
}

float3 lowOf(TileSample s)
{
    return float3(float(s.lowXY & 0xFFFFu), float(s.lowXY >> 16), float(s.lowZ & 0xFFFFu));
}

// A sample's point relative to the eye, in body axes (TerrainPosition.Relative). Near the eye both differences are
// exact and the sum rounds once; the result depends only on the sample and the View.
// That holds only as written: TerrainDraw.Shaders ask for NoContraction on every float operation, since a driver that
// reassociates adds the fraction to the whole units first, where floats step by half a metre.
float3 relativeOf(TileSample s)
{
    return ((s.high - eyeHigh.xyz) + (lowOf(s) - eyeLow.xyz) * model1.w) - eyeRest.xyz;
}

// Whether x orders before y by their bits, x first: the same answer from every Node holding both.
bool before(float3 x, float3 y)
{
    uint3 u = asuint(x);
    uint3 w = asuint(y);
    return u.x != w.x ? u.x < w.x : u.y != w.y ? u.y < w.y : u.z < w.z;
}

// Vertex ids below GridVertices are the grid, row by row; the next 4 x 65 are skirts, one per edge vertex, by edge
// MinY, MaxX, MaxY, MinX. Every vertex entry point below places its vertex here, so the pre-pass and the shading draws
// give it the same bits, which depth EQUAL needs; each passes on only what its fragment shader reads.
TerrainOut placedTerrain(uint vertex, uint instance)
{
    return placedTerrainWith(vertex, instance, false);
}

// last: placed as the last Frame placed it, for the pre-pass's motion. The samples are where the last Frame's eye saw
// them, the eye's move added to each, so the morph takes the distance the last Frame's took; then the last Frame's turn
// into the camera frame's axes and its camera's view. Where nothing moved, the same bits as this Frame's.
TerrainOut placedTerrainWith(uint vertex, uint instance, bool last)
{
    NodeRecord node = nodes[instance];
    TerrainMotion motion = {};
    if (last)
    {
        uint at = uint(node.morph.w) * 3u;
        motion.row0 = view->terrainMotion[at];
        motion.row1 = view->terrainMotion[at + 1u];
        motion.row2 = view->terrainMotion[at + 2u];
    }

    float3 shift = float3(motion.row0.w, motion.row1.w, motion.row2.w);
    uint tile = node.info.x * Stride * Stride;

    bool skirt = vertex >= GridVertices;
    int i;
    int j;
    if (skirt)
    {
        uint s = vertex - GridVertices;
        uint edge = s / Samples;
        int t = int(s % Samples);
        i = edge == 1 ? int(Quads) : edge == 3 ? 0 : t;
        j = edge == 0 ? 0 : edge == 2 ? int(Quads) : t;
    }
    else
    {
        i = int(vertex % Samples);
        j = int(vertex / Samples);
    }

    TileSample own = sampleAt(tile, i, j);
    float3 v = relativeOf(own);
    if (last)
    {
        v += shift;
    }

    // The morph factor by the unmorphed vertex's distance, then the edge rules: odd vertices facing a coarser Node
    // snap fully, those facing finer Nodes stay (TerrainMorph.EdgeFactor).
    float k = saturate((length(v) - node.morph.x) / (node.morph.y - node.morph.x));
    uint edge = i == 0 ? 1u : i == int(Quads) ? 2u : j == 0 ? 4u : j == int(Quads) ? 8u : 0u;
    k = (node.info.y & edge) != 0 ? 1.0 : (node.info.z & edge) != 0 ? 0.0 : k;

    // Towards the midpoint of the two even vertices the coarser grid joins (TerrainMorph.Position). A vertex that
    // does not move takes v itself, and the two targets are summed in an order fixed by their bits, not by the Node's
    // orientation: a driver may reassociate without NoContraction, so shared vertices must take identical paths.
    int di = i & 1;
    int dj = j & 1;
    TileSample a = sampleAt(tile, i - di, j - dj);
    TileSample b = sampleAt(tile, i + di, j + dj);
    float3 ra = relativeOf(a);
    float3 rb = relativeOf(b);
    if (last)
    {
        ra += shift;
        rb += shift;
    }

    float3 first = before(rb, ra) ? rb : ra;
    float3 second = before(rb, ra) ? ra : rb;
    float3 middle = (first + second) * 0.5;
    float3 p = (di | dj) == 0 || k == 0.0 ? v : v + ((middle - v) * k);

    float3 normal = decodeNormal(own.normal);
    float3 coarseNormal = normalize(decodeNormal(a.normal) + decodeNormal(b.normal));
    normal = normalize(normal + ((coarseNormal - normal) * k));

    // The point from the body's centre, to about half a metre: enough for the way up and the height's colours.
    float3 body = own.high + lowOf(own) * model1.w;
    float3 up = normalize(body);
    if (skirt)
    {
        p -= up * node.morph.z;
    }

    // A cascade's origin moves the point from the camera to the cascade's centre after the morph, which the camera's
    // distance set.
    float3 relative;
    float3 viewPosition;
    TerrainOut output;
    if (last)
    {
        relative = float3(dot(motion.row0.xyz, p), dot(motion.row1.xyz, p), dot(motion.row2.xyz, p)) + view->origin.xyz;
        viewPosition = toViewOf(poseBefore(view), relative);
        output.position = jittered(view, clipWith(view->previousProjection, view->depth, viewPosition));
    }
    else
    {
        relative = turned(p) + view->origin.xyz;
        viewPosition = toView(relative);
        output.position = jittered(view, clipOf(viewPosition));
    }

    output.viewPosition = viewPosition;
    output.relative = p;
    output.bodyNormal = normal;
    output.height = length(body) - model0.w;
    output.slope = dot(normal, up);
    output.layers = node.layers;
    output.sward = node.sward;
    // The heights and slopes of the two even vertices the point morphs between: the point's own would step where a finer
    // Node meets a coarser one, and pop where a Node merges.
    output.farGround = float2(0.0, 0.0);
    if (HasFarField != 0u)
    {
        float middleHeight = ((length(a.high + lowOf(a) * model1.w) + length(b.high + lowOf(b) * model1.w)) * 0.5) - model0.w;
        float middleSlope = dot(decodeNormal(a.normal) + decodeNormal(b.normal), up) * 0.5;
        float2 ground = float2(output.height, dot(decodeNormal(own.normal), up));
        output.farGround = (di | dj) == 0 ? ground : lerp(ground, float2(middleHeight, middleSlope), k);
    }

    output.terrain = uint(node.morph.w);
    return output;
}

// The textured ground's shading draw, and the shadow caster's vertices.
[shader("vertex")]
TerrainOut terrainVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    return placedTerrain(vertex, instance);
}

// What the stand-in colours' shading reads.
struct StandInOut
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 normal : NORMAL;
    float height : HEIGHT;
    float slope : SLOPE;
};

[shader("vertex")]
StandInOut standInVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    TerrainOut p = placedTerrain(vertex, instance);
    StandInOut o;
    o.position = p.position;
    o.viewPosition = p.viewPosition;
    o.normal = toView(turned(p.bodyNormal));
    o.height = p.height;
    o.slope = p.slope;
    return o;
}

// What the pre-pass reads: the normal, its clip position's x, y and w in this Frame and the last for its motion (at the
// centroid, as mesh.slang's), and for the textured ground its layers' rules.
struct GroundOut
{
    float4 position : SV_Position;
    float3 normal : NORMAL;
    float height : HEIGHT;
    float slope : SLOPE;
    nointerpolation uint4 layers : LAYERS;
    centroid float3 now : NOW;
    centroid float3 before : BEFORE;
};

// A Node's vertex in the last Frame: this Frame's where the camera, the eye and the body's turn are the same bits as
// then (sameBits), so a still pixel's motion is exactly 0; otherwise placed again as the last Frame placed it.
float3 terrainBefore(uint vertex, uint instance, float4 now)
{
    uint at = uint(nodes[instance].morph.w) * 3u;
    float4 row0 = view->terrainMotion[at];
    float4 row1 = view->terrainMotion[at + 1u];
    float4 row2 = view->terrainMotion[at + 2u];
    bool still = poseStill(view, false) && sameBits(float4(row0.xyz, 0.0), float4(model0.xyz, 0.0))
        && sameBits(float4(row1.xyz, 0.0), float4(model1.xyz, 0.0)) && sameBits(float4(row2.xyz, 0.0), float4(model2.xyz, 0.0))
        && all(asuint(float3(row0.w, row1.w, row2.w)) == 0u);
    return still ? now.xyw : placedTerrainWith(vertex, instance, true).position.xyw;
}

[shader("vertex")]
GroundOut prepassVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    TerrainOut p = placedTerrain(vertex, instance);
    GroundOut o;
    o.position = p.position;
    o.normal = toView(turned(p.bodyNormal));
    o.height = p.height;
    o.slope = p.slope;
    o.layers = p.layers;
    o.now = p.position.xyw;
    o.before = terrainBefore(vertex, instance, p.position);
    return o;
}

struct PlainOut
{
    float4 position : SV_Position;
    float3 normal : NORMAL;
    centroid float3 now : NOW;
    centroid float3 before : BEFORE;
};

[shader("vertex")]
PlainOut standInPrepassVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    TerrainOut p = placedTerrain(vertex, instance);
    PlainOut o;
    o.position = p.position;
    o.normal = toView(turned(p.bodyNormal));
    o.now = p.position.xyw;
    o.before = terrainBefore(vertex, instance, p.position);
    return o;
}

// The wireframe Debug View's lines read nothing but where they are.
[shader("vertex")]
float4 wireVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID) : SV_Position
{
    return placedTerrain(vertex, instance).position;
}

// A stand-in for M3's materials: sand by the sea, grass, rock on steep ground, snow up high, a dark sea floor.
float3 groundAlbedo(float height, float slope)
{
    float3 seabed = float3(0.10, 0.11, 0.10);
    float3 sand = float3(0.40, 0.36, 0.26);
    float3 grass = float3(0.10, 0.17, 0.05);
    float3 rock = float3(0.24, 0.22, 0.20);
    float3 snow = float3(0.80, 0.82, 0.86);
    float3 colour = lerp(sand, grass, smoothstep(4.0, 40.0, height));
    colour = lerp(colour, rock, smoothstep(0.93, 0.80, slope));
    colour = lerp(colour, snow, smoothstep(2200.0, 2600.0, height) * smoothstep(0.70, 0.85, slope));
    return lerp(seabed, colour, smoothstep(-30.0, 0.0, height));
}

// The ground's surface for the View's Shading Preset: a dielectric, as no layer is metal.
SurfaceData groundSurface(float3 viewPosition, float3 normal, float3 shading, float3 baseColor, float roughness, float occlusion)
{
    SurfaceData s;
    s.normal = shading;
    s.toEye = normalize(-viewPosition);
    s.baseColor = baseColor;
    s.diffuseColor = baseColor;
    s.f0 = float3(0.04, 0.04, 0.04);
    s.metallic = 0.0;
    s.perceptualRoughness = filteredPerceptualRoughness(roughness, normalize(normal));
    s.occlusion = occlusion;
    s.threshold = 1.0;
    s.rim = 0.0;
    s.highlight = 1.0;
    s.transmission = float3(0.0, 0.0, 0.0);
    s.emitted = float3(0.0, 0.0, 0.0);
    return s;
}

// Lit as mesh.slang lights a mesh: the preset's direct and ambient terms, stored with the Scene Target's cap. The
// geometric normal gives the ambient's bent normal and horizon.
float4 lit(float3 viewPosition, float3 normal, SurfaceData s, float visibility)
{
    LightSample first;
    LightSample second;
    lightsAt(view, visibility, viewPosition, first, second);
    return stored(lightSurface<ShadingModel>(s, first, second, ambientAt(view, s, viewPosition, normalize(normal)), view->materials));
}

[shader("fragment")]
float4 terrainFragment(StandInOut input) : SV_Target
{
    float3 normal = normalize(input.normal);
    SurfaceData s = groundSurface(input.viewPosition, input.normal, normal, groundAlbedo(input.height, input.slope), 1.0, 1.0);
    return lit(input.viewPosition, input.normal, s, sunLight(view->shadow, input.viewPosition, normal) * contactAt(view, input.position));
}

// The pre-pass's material byte for terrain.
uint groundByte()
{
    return Preset | (SurfaceTerrain << 2);
}

// The stand-in colours' pre-pass: the ground's normal, fully rough.
[shader("fragment")]
PrepassOut standInPrepass(PlainOut input)
{
    return prepassOf(normalize(input.normal), 1.0, groundByte(), motionOf(input.now, input.before));
}

// A layer's colour is tinted to break up the repeat: the same texture turned a quarter and MacroRepeats times larger,
// read at mip MacroLevel or coarser, where its shapes (a blade of grass, a stone) have blurred into colour, over the
// texture's mean, its last mip, mixed in by MacroStrength. A full-detail macro sample would draw those shapes seven
// times too large. The textures' origin keeps whole multiples of MacroRepeats, and a quarter turn keeps whole numbers
// whole, so both samples are continuous wherever the origin moves.
static const float MacroRepeats = 7.0;
static const float MacroLevel = 5.0;
static const float MacroStrength = 0.6;
// Triplanar weights: each axis's share of the body-fixed normal less PlaneTighten, squared, normalised; then PlaneSkip
// comes off each and the rest is renormalised, so most ground samples one or two planes and a plane fades out to 0.
static const float PlaneTighten = 0.3;
static const float PlaneSkip = 0.05;
// The sward under and past the blades (texturedFragment): a meadow's leaf area at full cover, for the gap fraction
// exp(-0.5 LAI / cos), and the colours of its base and tips against the kinds' colour, as grass.slang's blades shade
// them; how much of the layers' macro tint it takes; fallen leaves' colour, dry beech leaves in shade; the range of the
// layers' fine detail it keeps (docs/research/nature-meadow-ground.md).
static const float SwardLeafArea = 4.0;
static const float3 SwardBase = float3(0.30, 0.33, 0.27);
static const float3 SwardTip = float3(1.10, 1.15, 0.75);
static const float SwardTintPower = 0.7;
static const float3 LitterColour = float3(0.19, 0.12, 0.055);

// The share of the litter's cover the grass's fallen leaves draw near (High's 40 leaves per m² of about 35 cm²).
static const float DebrisCover = 0.14;

// A forest floor's low herbs over its litter (the maintainer's call, N6c-2: "A sparse green herb layer in this slice"):
// at most HerbCover of the litter, in the light gaps where the field's shade blades thicken from HerbFrom to HerbFull
// cover, so they come in clumps with litter between and leave the deepest shade bare; seen from above, the sward's
// tips in shade.
static const float HerbCover = 0.6;
static const float HerbFrom = 0.08;
static const float HerbFull = 0.25;
static const float3 HerbTip = float3(0.85, 0.95, 0.55);
static const float SwardDetailLow = 0.3;
static const float SwardDetailHigh = 2.5;

// The two layers with the largest rule weights blend by height (Mishkinis 2013). Both weights less the third largest,
// renormalised, so the second and third swap at weight 0. Each scores its weight plus its height times
// HeightBlendInfluence and shows where its score is within HeightBlendDepth of the best. With the two weights summing
// to 1, a layer at weight 0 never shows, so a layer fades in without popping; one under LayerSkip is not sampled.
static const float HeightBlendInfluence = 0.5;
static const float HeightBlendDepth = 0.2;
static const float LayerSkip = 1.0 / 32.0;
// Parallax runs on the dominant plane only, for the dominant layer, fading out as that plane's weight falls from
// PlaneParallaxFull to PlaneParallaxNone and as the two layers' weights close to within LayerParallaxGap, so neither
// the dominant plane nor the dominant layer changes under a shift.
static const float PlaneParallaxNone = 0.6;
static const float PlaneParallaxFull = 0.9;
static const float LayerParallaxGap = 0.2;

// A plane's coordinates for the axis a (0: x, 1: y, 2: z), with (a, b, c) cyclic and s the normal's sign along a:
// u = s·T[b], v = −T[c]. The image is not mirrored on the far side, and its +Y, up the image, runs along +c.
float2 planeOf(float3 t, uint a, float s)
{
    return a == 0 ? float2(s * t.y, -t.z) : a == 1 ? float2(s * t.z, -t.x) : float2(s * t.x, -t.y);
}

// A body-axes vector in a plane's tangent frame: x along u (s·e_b), y up the image (e_c), z out (s·e_a).
float3 planeVector(float3 v, uint a, float s)
{
    return a == 0 ? float3(s * v.y, v.z, s * v.x) : a == 1 ? float3(s * v.z, v.x, s * v.y) : float3(s * v.x, v.y, s * v.z);
}

// The inverse: a plane's tangent-frame vector back in body axes.
float3 bodyOf(float3 v, uint a, float s)
{
    return a == 0 ? float3(s * v.z, s * v.x, v.y) : a == 1 ? float3(v.y, s * v.z, s * v.x) : float3(s * v.x, v.y, s * v.z);
}

// One layer's samples summed over the planes, each times its plane's weight.
struct LayerSum
{
    float3 colour;
    float3 normal;       // body axes, unnormalised
    float roughness;
    float occlusion;
    float height;
    float3 tint;         // the macro tint alone, which the sward's colour takes too
    float3 mean;         // the colour without its fine detail: the texture's mean, tinted, which the sward's detail is over
};

// One layer on one plane: colour (with its macro tint), the normal map whiteout-blended with the ground's normal in
// the plane's frame (Golus), roughness, occlusion and height. uv, dx, dy: the plane's coordinates and their unshifted
// derivatives, in repeats of the TileSize.
void accumulate(inout LayerSum sum, MaterialRecord m, float2 uv, float2 dx, float2 dy, uint a, float s, float3 n, float weight)
{
    float2 scale = unpackHalf2(m.textureScale);
    uv *= scale;
    dx *= scale;
    dy *= scale;
    float2 macro = (float2(-uv.y, uv.x) / MacroRepeats) + 0.37;
    float2 macroDx = float2(-dx.y, dx.x) / MacroRepeats;
    float2 macroDy = float2(-dy.y, dy.x) / MacroRepeats;
    uint colourSlot = lowSlot(m.baseColorNormal);
    uint texWidth;
    uint texHeight;
    textures[NonUniformResourceIndex(colourSlot == NoTexture ? 0u : colourSlot)].GetDimensions(texWidth, texHeight);
    float2 size = float2(float(texWidth), float(texHeight));
    float footprint = max(length(macroDx * size), length(macroDy * size));
    float3 coarse = sampleSlotLevel(colourSlot, macro, max(MacroLevel, log2(max(footprint, 1e-6))), 1.0).rgb;
    float3 mean = sampleSlotLevel(colourSlot, macro, 16.0, 1.0).rgb;
    float3 tint = lerp(float3(1.0, 1.0, 1.0), coarse / max(mean, float3(1e-3, 1e-3, 1e-3)), MacroStrength);
    float3 colour = sampleSlotGrad(colourSlot, uv, dx, dy, 1.0).rgb * tint;

    float2 xy = (sampleSlotGrad(highSlot(m.baseColorNormal), uv, dx, dy, float4(0.5, 0.5, 0.0, 0.0)).xy * 2.0) - 1.0;
    float z = sqrt(saturate(1.0 - dot(xy, xy)));
    xy *= m.emissive.w;
    float3 ground = planeVector(n, a, s);
    float3 whiteout = float3(xy + ground.xy, z * ground.z);

    uint mrSlot = lowSlot(m.metallicRoughnessOcclusion);
    uint occlusionSlot = highSlot(m.metallicRoughnessOcclusion);
    float4 mr = sampleSlotGrad(mrSlot, uv, dx, dy, 1.0);
    float occlusionTexel = occlusionSlot == mrSlot ? mr.r : sampleSlotGrad(occlusionSlot, uv, dx, dy, 1.0).r;
    float height = sampleSlotGrad(highSlot(m.emissiveHeight), uv, dx, dy, 0.5).r;

    sum.colour += m.baseColor.rgb * colour * weight;
    sum.normal += bodyOf(normalize(whiteout), a, s) * weight;
    sum.roughness += m.roughness * mr.g * weight;
    sum.occlusion += (1.0 + (m.occlusion * (occlusionTexel - 1.0))) * weight;
    sum.height += height * weight;
    sum.tint += tint * weight;
    sum.mean += m.baseColor.rgb * mean * tint * weight;
}

// A layer's occlusion averaged over its texture, its last mip.
float meanOcclusion(MaterialRecord m)
{
    return 1.0 + (m.occlusion * (sampleSlotLevel(highSlot(m.metallicRoughnessOcclusion), float2(0.5, 0.5), 16.0, 1.0).r - 1.0));
}

// A layer's colour, faded to its mean as a pixel's length along the view nears its texture's repeat. The filter averages
// along the view only, so what is left there is the mean of each of the texture's columns, and the same columns come
// back every repeat: rays towards the horizon. The macro tint stays. along: that length, in repeats of the TileSize.
float3 fadedColour(LayerSum sum, MaterialRecord m, float along)
{
    float2 scale = unpackHalf2(m.textureScale);
    return lerp(sum.mean, sum.colour, farShown(along * max(scale.x, scale.y)));
}

void add(inout LayerSum sum, LayerSum part, float weight)
{
    sum.colour += part.colour * weight;
    sum.normal += part.normal * weight;
    sum.roughness += part.roughness * weight;
    sum.occlusion += part.occlusion * weight;
    sum.height += part.height * weight;
    sum.tint += part.tint * weight;
    sum.mean += part.mean * weight;
}

LayerSum emptySum()
{
    LayerSum sum;
    sum.colour = float3(0.0, 0.0, 0.0);
    sum.normal = float3(0.0, 0.0, 0.0);
    sum.roughness = 0.0;
    sum.occlusion = 0.0;
    sum.height = 0.0;
    sum.tint = float3(0.0, 0.0, 0.0);
    sum.mean = float3(0.0, 0.0, 0.0);
    return sum;
}

// A layer's record: the View's constants carry the material table's address.
MaterialRecord materialAt(uint row)
{
    return ((MaterialRecord*)view->materials)[row];
}

uint rowOf(uint4 layers, uint i)
{
    return i == 0 ? layers.x : i == 1 ? layers.y : i == 2 ? layers.z : layers.w;
}

float weightOf(float4 weights, uint i)
{
    return i == 0 ? weights.x : i == 1 ? weights.y : i == 2 ? weights.z : weights.w;
}

// The rule weights of the layers Shore, Flat, Slope and Steep, summing to 1.
float4 rulesOf(float height, float slope)
{
    float steep = smoothstep(0.93, 0.80, slope);
    float shore = (1.0 - smoothstep(4.0, 40.0, height)) * (1.0 - steep);
    float rest = 1.0 - steep - shore;
    float gentle = smoothstep(0.985, 0.95, slope);
    return float4(shore, rest * (1.0 - gentle), rest * gentle, steep);
}

// The far field's noise repeats after FarPeriod cells (TerrainLook.Period), a power of two so the wrap is a mask; an
// octave of m cells a cell repeats after m times as many, and only a whole m keeps it continuous where the origin wraps.
static const uint FarPeriod = 1024u;
static const float FarContrast = 3.2;
// The forest's fields: stands a quarter of a patch across, and crowns in groups a tenth of one, standing CrownHeight
// metres: how much each changes ln(colour), and the crowns' mean level, which they fade to. The mean holds from the
// ground up to about 20 degrees above it; from straight overhead it is 0.34, so the far forest is a tenth darker there.
static const uint StandCells = 4u;
static const uint CrownCells = 10u;
static const float StandStrength = 0.12;
static const float CrownStrength = 1.0;
static const float CrownHeight = 22.0;
static const float CrownMean = 0.44;
static const uint CrownLayers = 4u;
// How far the far forest's normal leans from the ground's to the eye: the crowns seen stand, so they face the eye.
static const float CrownLean = 0.65;
// The tree line's and the slope limit's soft edges: metres of height and of cosine.
static const float TreeLineBand = 3.0;
static const float TreeSlopeBand = 0.03;

TerrainLook* lookOf(uint terrain)
{
    return (TerrainLook*)view->terrainLooks + terrain;
}

// How much of a noise shows whose cells a pixel covers this share of: all to a quarter, none past 0.6. The pixel is a
// rendered one, not the output's: noise finer than the rendered grid would shimmer under TAA.
float farShown(float footprint)
{
    return 1.0 - smoothstep(0.25, 0.6, footprint);
}

// One octave at p, in the coarsest octave's cells: cells of them a cell, faded out by the pixel's footprint there.
float farOctave(uint3 key, float3 p, uint cells, float footprint)
{
    float shown = farShown(footprint * float(cells));
    float value = 0.0;
    if (shown > 0.0)
    {
        float3 gradient;
        uint period = FarPeriod * cells;
        value = gradientNoisePeriodic(key, p * float(cells), uint3(period, period, period), gradient) * shown;
    }

    return value;
}

// Two octaves of a field, from -1 to 1 (TerrainLook.FieldAt).
float farField(uint3 key, float3 p, float footprint)
{
    float sum = (farOctave(key, p, 1u, footprint) + (0.5 * farOctave(key.yzx, p, 2u, footprint))) * FarContrast;
    return sum / sqrt(1.0 + (sum * sum));
}

// How high up its crowns the far forest is met by the eye's ray through the ground at p, 0 the floor and 1 the tops: the
// highest of a few layers whose crowns the ray passes through. A layer's crowns are where one noise, fixed to the ground,
// passes a threshold that rises with height, so they thin out towards their tops; climb moves p along the ray by a metre
// of height above the ground. Noise on the ground alone would lie flat, and a grazing eye would see it squashed into
// ripples.
float crownsAt(uint3 key, float3 p, float3 climb)
{
    float level = 0.0;
    uint period = FarPeriod * CrownCells;
    // From the tops down, until no lower layer can stand higher.
    for (uint i = CrownLayers; i >= 1u && level * float(CrownLayers) < float(i); i--)
    {
        float height = float(i) / float(CrownLayers);
        float3 gradient;
        float n = gradientNoisePeriodic(key, (p + (climb * (height * CrownHeight))) * float(CrownCells), uint3(period, period, period), gradient);
        float edge = (0.6 * height) - 0.25;
        level = max(level, height * smoothstep(edge - 0.2, edge + 0.2, n));
    }

    return level;
}

// The ground with a TerrainMaterial, triplanar in body-fixed axes. Rule weights: Steep where the ground leans more than
// about 22 to 37 degrees, Shore up to about 40 m above the radius, Slope (Flat's own textures when the material has
// none) on gentle slopes of about 10 to 18 degrees, Flat elsewhere; snow and the sea floor keep their stand-in colours.
[shader("fragment")]
float4 texturedFragment(TerrainOut input) : SV_Target
{
    float3 n = normalize(input.bodyNormal);
    // Turned here, not interpolated too: each vertex output costs every pixel of ground, near ones as well.
    float3 viewNormal = toView(turned(input.bodyNormal));
    float3 t = float3(model2.w, eyeHigh.w, eyeLow.w) + (input.relative * eyeRest.w);
    // Scaled by the Render Scale's mip bias, as mesh.slang's coordsOf.
    float3 tdx = ddx(t) * view->windTime.w;
    float3 tdy = ddy(t) * view->windTime.w;
    float3 side = select(n >= 0.0, float3(1.0, 1.0, 1.0), float3(-1.0, -1.0, -1.0));

    float3 planes = max(abs(n) - PlaneTighten, 0.0);
    planes *= planes;
    planes /= max(planes.x + planes.y + planes.z, 1e-12);
    planes = max(planes - PlaneSkip, 0.0);
    planes /= max(planes.x + planes.y + planes.z, 1e-12);
    uint dominant = planes.x >= planes.y && planes.x >= planes.z ? 0u : planes.y >= planes.z ? 1u : 2u;

    float4 rules = rulesOf(input.height, input.slope);

    // The two largest, less the third largest, normalised.
    uint first = 0;
    for (uint i = 1; i < 4; i++)
    {
        first = weightOf(rules, i) > weightOf(rules, first) ? i : first;
    }

    uint second = first == 0 ? 1u : 0u;
    for (uint i = 0; i < 4; i++)
    {
        second = i != first && weightOf(rules, i) > weightOf(rules, second) ? i : second;
    }

    float third = 0.0;
    for (uint i = 0; i < 4; i++)
    {
        third = i != first && i != second ? max(third, weightOf(rules, i)) : third;
    }

    float firstRule = weightOf(rules, first) - third;
    float secondRule = weightOf(rules, second) - third;
    float total = firstRule + secondRule;
    float firstWeight = total > 1e-6 ? firstRule / total : 0.5;
    float secondWeight = 1.0 - firstWeight;
    MaterialRecord firstLayer = materialAt(rowOf(input.layers, first));
    MaterialRecord secondLayer = materialAt(rowOf(input.layers, second));

    // The far field (TerrainMaterial.FarField). A pixel's footprint comes from the distance and the ground's lean to the
    // eye, not from screen derivatives, which are constant over a triangle and would show the far grid's facets.
    // Its row is read where each value is used, not held through the layers' sampling.
    TerrainLook* look = lookOf(input.terrain);
    bool far = HasFarField != 0u;
    float eyeDistance = length(input.viewPosition);
    float facing = saturate(dot(normalize(viewNormal), -input.viewPosition / max(eyeDistance, 1e-3)));
    float swardRule = (weightOf(rules, 1u) + weightOf(rules, 2u)) * input.sward.w;
    float patches = !far ? 0.0 : smoothstep(look->patches.x, max(look->patches.y, look->patches.x + 1.0), eyeDistance) * look->patches.w * (swardRule > 0.0 ? 1.0 : 0.0);
    // The forest past the drawn trees, under the last of them: over every layer, as trees grow on ground the Steep layer
    // already holds most of, but not over the sea floor.
    float forest = !far || look->forest.w <= 0.0 ? 0.0 : smoothstep(0.75 * look->forestRange.w, 0.95 * look->forestRange.w, eyeDistance)
        * smoothstep(look->forestRange.x - TreeLineBand, look->forestRange.x + TreeLineBand, input.farGround.x)
        * (1.0 - smoothstep(look->forestRange.y - (10.0 * TreeLineBand), look->forestRange.y + (10.0 * TreeLineBand), input.farGround.x))
        * smoothstep(look->forestRange.z - TreeSlopeBand, look->forestRange.z + TreeSlopeBand, input.farGround.y)
        * smoothstep(-30.0, 0.0, input.height);

    // Where the far field covers the ground whole and no Ground Cover map reaches (another View's may), nothing of the
    // layers shows but their mean occlusion, to which theirs fades with the patches: their textures are not sampled,
    // which costs more than the far field's noise.
    GroundCoverSample field = groundCoverAt(view, input.viewPosition, ddx(input.viewPosition), ddy(input.viewPosition));
    float3 colour = input.sward.rgb;
    float3 bent = n;
    float roughness = 1.0;
    float occlusion = 1.0;
    float3 tint = float3(1.0, 1.0, 1.0);
    float3 meanColour = float3(1.0, 1.0, 1.0);
    if (patches > 0.0 && forest < 1.0)
    {
        occlusion = (meanOcclusion(firstLayer) * firstWeight) + (meanOcclusion(secondLayer) * secondWeight);
    }

    bool covered = forest >= 1.0 || (patches >= 1.0 && swardRule >= 0.999 && field.known <= 0.0);
    if (!covered)
    {
        // Parallax on the dominant plane, by the first layer's height map, in that layer's repeats.
        float s = side[dominant];
        float2 shift = float2(0.0, 0.0);
        {
            uint slot = highSlot(firstLayer.emissiveHeight);
            float depth = heightScale(firstLayer);
            bool off = slot == NoTexture || depth <= 0.0;
            uint safe = off ? 0u : slot;
            float2 scale = unpackHalf2(firstLayer.textureScale);
            float2 uv = planeOf(t, dominant, s) * scale;
            float2 dx = planeOf(tdx, dominant, s) * scale;
            float2 dy = planeOf(tdy, dominant, s) * scale;
            uint width;
            uint height;
            textures[NonUniformResourceIndex(safe)].GetDimensions(width, height);
            float fade = off ? 0.0 : parallaxFade(float2(float(width), float(height)), dx, dy, length(input.viewPosition));
            fade *= saturate((planes[dominant] - PlaneParallaxNone) / (PlaneParallaxFull - PlaneParallaxNone));
            fade *= saturate((firstWeight - secondWeight) / LayerParallaxGap);
            float3 e = planeVector(normalize(-input.relative), dominant, s);
            float2 move = (float2(-e.x, e.y) / max(e.z, ParallaxMinNoV)) * (depth * fade);
            float2 shifted = parallaxShifted(safe, uv, dx, dy, move, fade > 0.0 ? parallaxSteps(e.z, view->windTime.z) : 0.0);
            shift = (shifted - uv) / scale;
        }

        // Each plane's samples apart, then the planes blend by height as the layers do, the two layers' heights mixed by
        // their weights so the score does not change where the layers swap. The height term scales with the plane's weight,
        // so a plane fading to 0 cannot win by height. Where two or three planes share the ground, as near the cube's
        // corners, it shows patches of each projection, not all three stretched over each other.
        // The second layer's share of the planes' height, ramped in from LayerSkip, where it starts being sampled.
        float secondMix = secondWeight * saturate((secondWeight / LayerSkip) - 1.0);
        LayerSum planeA[3];
        LayerSum planeB[3];
        float3 scores = float3(-1.0, -1.0, -1.0);
        for (uint p = 0; p < 3; p++)
        {
            planeA[p] = emptySum();
            planeB[p] = emptySum();
            float weight = planes[p];
            if (weight <= 0.0)
            {
                continue;
            }

            float2 uv = planeOf(t, p, side[p]) + (p == dominant ? shift : float2(0.0, 0.0));
            float2 dx = planeOf(tdx, p, side[p]);
            float2 dy = planeOf(tdy, p, side[p]);
            accumulate(planeA[p], firstLayer, uv, dx, dy, p, side[p], n, 1.0);
            if (secondWeight >= LayerSkip)
            {
                accumulate(planeB[p], secondLayer, uv, dx, dy, p, side[p], n, 1.0);
            }

            float height = lerp(planeA[p].height, planeB[p].height, secondMix);
            scores[p] = weight * (1.0 + (height * HeightBlendInfluence));
        }

        float bestPlane = max(scores.x, max(scores.y, scores.z));
        float3 planeBlend = max(scores - bestPlane + HeightBlendDepth, 0.0);
        planeBlend /= planeBlend.x + planeBlend.y + planeBlend.z;
        LayerSum a = emptySum();
        LayerSum b = emptySum();
        for (uint p = 0; p < 3; p++)
        {
            add(a, planeA[p], planeBlend[p]);
            add(b, planeB[p], planeBlend[p]);
        }

        float scoreA = firstWeight + (a.height * HeightBlendInfluence);
        float scoreB = secondWeight >= LayerSkip ? secondWeight + (b.height * HeightBlendInfluence) : -1.0;
        float best = max(scoreA, scoreB);
        float blendA = max(scoreA - best + HeightBlendDepth, 0.0);
        float blendB = max(scoreB - best + HeightBlendDepth, 0.0);
        float blendTotal = blendA + blendB;
        blendA /= blendTotal;
        blendB /= blendTotal;

        float along = eyeDistance * (view->projection.w / view->projection.y) * eyeRest.w / max(facing, 0.02);
        colour = (fadedColour(a, firstLayer, along) * blendA) + (fadedColour(b, secondLayer, along) * blendB);
        bent = normalize((a.normal * blendA) + (b.normal * blendB));
        roughness = (a.roughness * blendA) + (b.roughness * blendB);
        occlusion = lerp((a.occlusion * blendA) + (b.occlusion * blendB), occlusion, patches * swardRule);
        tint = (a.tint * blendA) + (b.tint * blendB);
        meanColour = (a.mean * blendA) + (b.mean * blendB);
    }

    float4 farOrigin = far ? look->origin : float4(0.0, 0.0, 0.0, 0.0);
    float3 farPoint = farOrigin.xyz + (input.relative * farOrigin.w);
    float farPixel = eyeDistance * (view->projection.w / view->projection.y) * farOrigin.w;
    float3 farTint = float3(1.0, 1.0, 1.0);
    float farRoughness = 1.0;
    if (patches > 0.0 && forest < 1.0)
    {
        float footprint = farPixel / max(facing, 0.02);
        float kind = farField(look->kindKey.xyz, farPoint, footprint) * patches;
        float light = farField(look->lightKey.xyz, farPoint, footprint) * patches;
        farTint = exp((look->tint.rgb * kind) + (look->tint.w * light));
        // Wet grass has a little sheen.
        farRoughness = 1.0 - (0.15 * saturate(-kind));
    }

    // The sward (TerrainMaterial.Sward) where Flat and Slope lie: grass-coloured ground, so neither the gaps between the
    // blades nor the ground past them show the layers' soil. Near the eye, where blades stand, the ground is the sward's
    // shaded base; past the blades it is what a real sward shows at this view angle, its tips more than its base by the
    // gap fraction. Bare ground keeps the layers, litter tints it, and both thin as the field's cover grows.
    {
        float known = field.known;
        // The layers' macro tint varies it over tens of metres, as it varies the soil, so a far slope is not one colour.
        // Past the map its fallback varies in the far field's patches instead: the macro tint repeats every 28 m,
        // a grid on a far slope.
        float3 kinds = lerp(input.sward.rgb * farTint, field.sward, known) * pow(max(tint, float3(0.05, 0.05, 0.05)), SwardTintPower * (1.0 - patches));
        float cover = lerp(1.0, field.cover, known);
        // The fallen leaves the grass draws near take their share of the litter's cover, so it is not counted twice:
        // DebrisCover of it to the leaves' far distance (groundCoverFade.w), fading over its last 15%.
        float leafFar = view->groundCoverFade.w;
        float drawnLeaves = leafFar > 0.0 ? DebrisCover * (1.0 - smoothstep(0.85 * leafFar, leafFar, length(input.viewPosition))) : 0.0;
        float litter = field.litter * known * (1.0 - drawnLeaves);
        float distance = length(input.viewPosition);
        float upward = saturate(dot(normalize(viewNormal), -input.viewPosition / max(distance, 1e-3)));
        float gap = exp(-0.5 * SwardLeafArea * cover / max(upward, 0.05));
        float3 base = kinds * SwardBase;
        float3 seen = lerp(kinds * SwardTip, base, gap);
        float4 fade = view->groundCoverFade;
        float bladesGone = fade.z > 0.0 ? max(smoothstep(fade.z * 0.6, fade.z * 0.85, distance), 1.0 - known) : 1.0;
        float3 sward = lerp(base, seen, bladesGone);
        // The layers' fine detail, their colour over its mean, kept under the sward and the litter, so neither reads as a
        // flat paint; far off the texture's mips filter it to about 1, but not along the view on a slope, where its
        // repeat drew stripes, so the far field fades it out.
        float detail = clamp(dot(colour, float3(0.2126, 0.7152, 0.0722)) / max(dot(meanColour, float3(0.2126, 0.7152, 0.0722)), 1e-4), SwardDetailLow, SwardDetailHigh);
        detail = lerp(detail, 1.0, patches);
        float herbs = HerbCover * litter * smoothstep(HerbFrom, HerbFull, cover);
        float3 ground = ((sward * cover) + (LitterColour * (litter - herbs)) + (kinds * HerbTip * herbs)) / max(cover + litter, 1e-3) * detail;
        float share = swardRule * saturate(cover + litter);
        colour = lerp(colour, ground, share);
        bent = normalize(lerp(bent, n, share));
        roughness = lerp(roughness, lerp(farRoughness, 1.0, known), share);
    }

    // The forest over every layer, in place of the sward.
    if (forest > 0.0)
    {
        float3 toEye = -input.relative / max(length(input.relative), 1e-3);
        float3 climb = toEye * (farOrigin.w * input.slope / max(dot(n, toEye), 0.08));
        // Crowns stand, so a pixel covers as much of one up as across.
        float shown = farShown(farPixel * float(CrownCells));
        float crowns = shown > 0.0 ? (crownsAt(look->forestKey.yzx, farPoint, climb) - CrownMean) * (CrownStrength * shown) : 0.0;
        float stands = farOctave(look->forestKey.xyz, farPoint, StandCells, farPixel / max(facing, 0.35)) * StandStrength;
        colour = lerp(colour, look->forest.rgb * exp(stands + crowns), forest);
        bent = normalize(lerp(bent, normalize(lerp(n, toEye, CrownLean)), forest));
        roughness = lerp(roughness, 1.0, forest);
        occlusion = lerp(occlusion, 1.0, forest);
    }

    float3 snow = float3(0.80, 0.82, 0.86);
    float3 seabed = float3(0.10, 0.11, 0.10);
    float snowy = smoothstep(2200.0, 2600.0, input.height) * smoothstep(0.70, 0.85, input.slope);
    colour = lerp(colour, snow, snowy);
    colour = lerp(seabed, colour, smoothstep(-30.0, 0.0, input.height));
    bent = normalize(lerp(bent, n, snowy));

    float3 normal = normalize(viewNormal);
    float3 shading = normalize(toView(turned(bent)));
    float visibility = smoothstep(-0.05, 0.05, dot(normal, view->toLight.xyz)) * sunLight(view->shadow, input.viewPosition, normal)
        * contactAt(view, input.position);
    return lit(input.viewPosition, viewNormal, groundSurface(input.viewPosition, viewNormal, shading, colour, lerp(roughness, 1.0, snowy), occlusion), visibility);
}

// The textured ground's pre-pass: the ground's normal, and its layers' roughness factors by their rule weights, without
// the textures, the height blend or the snow.
[shader("fragment")]
PrepassOut texturedPrepass(GroundOut input)
{
    float4 rules = rulesOf(input.height, input.slope);
    float roughness = 0.0;
    for (uint i = 0; i < 4; i++)
    {
        roughness += materialAt(rowOf(input.layers, i)).roughness * weightOf(rules, i);
    }

    return prepassOf(normalize(input.normal), roughness, groundByte(), motionOf(input.now, input.before));
}

// The wireframe Debug View's lines: as bright as lit white ground.
[shader("fragment")]
float4 wireFragment() : SV_Target
{
    return float4(view->light.rgb * (1.0 + view->light.w), 1.0);
}
