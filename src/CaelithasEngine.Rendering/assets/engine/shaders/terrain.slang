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
#include "tiling.slang"
#include "noise.slang"
import shading;
#include "ambient.slang"
#include "terrain-nodes.slang"

extern struct ShadingModel : IShadingModel;

// The Shading Preset's index (ShadingPreset.Index), which the pre-pass writes into its material byte.
[[vk::constant_id(0)]] const uint Preset = 0;

// 1 for the shading of a textured ground with a far field (TerrainMaterial.FarField); 0 leaves its code out.
[[vk::constant_id(1)]] const uint HasFarField = 0;

// 1 for a textured ground whose layers are read through hexagons (TerrainMaterial.HexTiled); 0 leaves its code out.
[[vk::constant_id(3)]] const uint HasHexTiles = 0;

// 1 for a textured ground whose layers go by the Surface Class of each point (TerrainMaterial.Classes); 0 leaves its code out. Such ground hands
// other values from vertex to pixel in the same places, as one more output lost an AMD integrated GPU the device (gpu-workarounds.md):
// height, slope and ruledBefore.z are the weights of the Node's first three classes, the fourth has the rest; ruledBefore.x is by how much
// the ground moves in a step, and ruledBefore.y how much of it is still to come. A Node so large that it often holds more than four has
// its point's colour in place of the weights (isLarge). They are read through the functions below alone.
[[vk::constant_id(4)]] const uint HasClasses = 0;

// Lighting rough ground by its Light Tiles (RenderingSettings.FineLight) has entry points of its own for the shading of textured ground, with "lit" in their
// names, and nothing the others read is changed for it: they are the same code as without it. They are compiled with FINE_LIGHT defined, where the function
// they call is no entry point itself: Slang 2026.7 never comes to an end, or crashes, on an entry point that calls another.
//
// They hand over what the others do, in the same places: one more output of the terrain's vertex shader has lost the device on an AMD GPU, even where no pixel
// read it (gpu-workarounds.md, #402). viewPosition is relative, turned, so the pixel works it out and its place takes where the pixel lies in its Node's tile;
// the tile's slot goes above the terrain's index.
static const uint LightQuads = 128;  // TerrainLight.Quads
static const uint LightTexels = (LightQuads + 1u) * (LightQuads + 1u);

// A Light Tile's normal: ten bits an axis, signed, x lowest (TerrainLight). Not of length 1.
float3 lightNormal(uint packed)
{
    int3 bits = int3(int(packed << 22) >> 22, int(packed << 12) >> 22, int(packed << 2) >> 22);
    return float3(bits) * (1.0 / 511.0);
}

#ifdef FINE_LIGHT
// The terrain's Light Tiles (LightPool), bound: no address is read out of a buffer for them (gpu-workarounds.md, #597).
[[vk::binding(0, 2)]] StructuredBuffer<uint> lightTiles;

// The normal the ground is lit by: that of its points, and as much of its Light Tile's as place.z says. place.xy: where in the tile, in its samples.
// A Node without a tile has 0 of slot 0. up: from high up the light leans to level (normalFromHigh), a tile's as the points', which own has done.
float3 litNormal(float3 own, float3 place, uint slot, float3 up)
{
    float3 normal = own;
    if (place.z > 0.0)
    {
        uint2 at = min(uint2(place.xy), uint2(LightQuads - 1u, LightQuads - 1u));
        float2 between = saturate(place.xy - float2(at));
        uint index = (slot * LightTexels) + (at.y * (LightQuads + 1u)) + at.x;
        float3 low = lerp(lightNormal(lightTiles[index]), lightNormal(lightTiles[index + 1u]), between.x);
        float3 high = lerp(lightNormal(lightTiles[index + LightQuads + 1u]), lightNormal(lightTiles[index + LightQuads + 2u]), between.x);
        normal = lerp(normalize(own), normalFromHigh(normalize(lerp(low, high, between.y)), up), place.z);
    }

    return normal;
}
#endif

// One terrain's far field in one View (TerrainLook), all 0 for none, and its shadows in a step: past the Ground Cover map the sward
// varies in patches by gradient noise in the body's axes, and past the drawn trees their crowns' colour lies on the
// ground they grow on. TerrainLook's static members are the CPU mirror.
struct TerrainLook
{
    float4 origin;       // xyz: the eye in cells of the noise, less whole periods; w: cells per metre
    float4 tint;         // rgb: ln(dry / wet) / 2; w: ln(1 + brightness)
    float4 patches;      // x: where the patches start, metres from the eye; y: where they are full; z: 1 where they vary bare ground too; w: 1 with a far field
    float4 forest;       // rgb: its crowns' colour; w: 1 with a forest
    float4 forestRange;  // x, y: the heights it grows between; z: its steepest slope's cosine; w: the trees' reach
    uint4 kindKey;       // the noise fields: the kind, the brightness, the forest's stands and crowns
    uint4 lightKey;
    uint4 forestKey;
    float4 shadowsToCome; // how much of a step's change was still to come when each cascade drew its casters
    float4 textures;     // x: 1 where a step swaps the ground's textures out of focus rather than dissolve them (heldTexture); y: the ground patterns' material
    uint4 classColours[16]; // what each Surface Class looks like from far, by its number, packed (ClassGrounds)
    float4 patterns;     // xyz: the eye in tiles of the ground patterns, less whole periods; w: tiles per metre, 0 without them
    uint4 classLooks[64]; // how each class is wooded, weathered and overgrown, by its number, packed (ClassGrounds.Liven)
};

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
    float3 ruledBefore : RULED;       // in a step: height and slope before it, and how much of it is still to come (rulesNow);
                                      // 0 without HasStep
};

// Vertex ids below GridVertices are the grid, row by row; the next 4 x 65 are skirts, one per edge vertex, by edge
// MinY, MaxX, MaxY, MinX. Every vertex entry point below places its vertex here, so the pre-pass and the shading draws
// give it the same bits, which depth EQUAL needs; each passes on only what its fragment shader reads.
TerrainOut placedTerrain(uint vertex, uint instance)
{
    NodeRecord node = nodes[instance];
    return placedTerrainOf(node, nodeVertex(node, vertex, false), false);
}

// A stored normal is the ground's at one point. For an eye high up the points stand a kilometre and more apart, and the
// slopes between them are noise: their shading speckles, so they lean towards level. By the eye's height alone, which
// every Node shares, so no edge or merge shows; near the ground nothing changes.
static const float FlatterFrom = 10000.0;
static const float FlatterTo = 60000.0;
static const float FlatterShare = 0.5;

float3 normalFromHigh(float3 normal, float3 up)
{
    float height = length(eyeHigh.xyz) - model0.w;
    return height <= FlatterFrom ? normal : normalize(lerp(normal, up, FlatterShare * smoothstep(FlatterFrom, FlatterTo, height)));
}

// A vertex's normal after the step or before it, as placedTerrainOf works out the drawn one.
float3 morphedNormal(NodeRecord node, NodeVertex place, bool isBefore, float3 up)
{
    float3 own;
    float3 a;
    float3 b;
    normalsOfOne(node, place, isBefore, own, a, b);
    return normalFromHigh(normalize(own + ((normalize(a + b) - own) * place.k)), up);
}

// How much of a sample is of the Node's first three classes. It is of two at most, 6 bits each, and in the last 4 how much of the second.
float3 classWeights(uint4 layers, TileSample s)
{
    uint3 classes = (layers.xyz >> 16) & 255u;
    float3 first = select(classes == ((s.lowZ >> 16) & 63u), float3(1.0, 1.0, 1.0), float3(0.0, 0.0, 0.0));
    float3 second = select(classes == ((s.lowZ >> 22) & 63u), float3(1.0, 1.0, 1.0), float3(0.0, 0.0, 0.0));
    return lerp(first, second, float(s.lowZ >> 28) * (1.0 / 15.0));
}

// The colour a sample's classes have from far.
float3 farColour(TerrainLook* row, TileSample s)
{
    uint first = (s.lowZ >> 16) & 63u;
    uint second = (s.lowZ >> 22) & 63u;
    return lerp(unpackedColour(row->classColours[first >> 2][first & 3u]), unpackedColour(row->classColours[second >> 2][second & 3u]), float(s.lowZ >> 28) * (1.0 / 15.0));
}

// last: place is the last Frame's (nodeVertexBefore), and the position is where that Frame's camera saw it.
TerrainOut placedTerrainOf(NodeRecord node, NodeVertex place, bool last)
{
    TileSample own = place.own;
    TileSample a = place.a;
    TileSample b = place.b;
    float k = place.k;
    float3 p = place.p;

    float3 normal;
    float3 normalA;
    float3 normalB;
    normalsOf(node, place, normal, normalA, normalB);
    float3 ownNormal = normal;
    float3 coarseNormal = normalize(normalA + normalB);
    normal = normalize(normal + ((coarseNormal - normal) * k));

    // The point from the body's centre, to about half a metre: enough for the way up and the height's colours.
    float3 body = own.high + lowOf(own) * model1.w;
    float3 up = normalize(body);
    if (place.skirt)
    {
        p -= up * node.morph.z;
    }

    normal = normalFromHigh(normal, up);

    TerrainOut output;
    float3 viewPosition;
    output.position = placedClip(place.motion, p, last, viewPosition);
    output.viewPosition = viewPosition;
    output.relative = p;
    output.bodyNormal = normal;
    output.height = length(body) - model0.w;
    output.slope = dot(normal, up);
    output.ruledBefore = float3(0.0, 0.0, 0.0);
    if (changes(node))
    {
        // The rules' slopes before and after the step, each morphed as the drawn one is.
        output.slope = dot(morphedNormal(node, place, false, up), up);
        // By how much the drawn point moves, between its neighbours' moves as it is between them.
        float higher = lerp(place.higher.x, (place.higher.y + place.higher.z) * 0.5, k);
        output.ruledBefore = float3(output.height - higher, dot(morphedNormal(node, place, true, up), up), place.left);
    }

    output.layers = node.layers;
    output.sward = node.sward;
    // The heights and slopes of the two even vertices the point morphs between: the point's own would step where a finer
    // Node meets a coarser one, and pop where a Node merges.
    output.farGround = float2(0.0, 0.0);
    if (HasFarField != 0u)
    {
        float middleHeight = ((length(a.high + lowOf(a) * model1.w) + length(b.high + lowOf(b) * model1.w)) * 0.5) - model0.w - ((place.higher.y + place.higher.z) * (0.5 * place.left));
        float middleSlope = dot(normalA + normalB, up) * 0.5;
        float2 ground = float2(output.height - (place.higher.x * place.left), dot(ownNormal, up));
        output.farGround = lerp(ground, float2(middleHeight, middleSlope), k);
    }

    if (HasClasses != 0u)
    {
        float3 weights;
        if (isLarge(node.layers))
        {
            TerrainLook* row = lookOf(uint(node.morph.w));
            weights = lerp(farColour(row, own), (farColour(row, a) + farColour(row, b)) * 0.5, k);
        }
        else
        {
            weights = lerp(classWeights(node.layers, own), (classWeights(node.layers, a) + classWeights(node.layers, b)) * 0.5, k);
        }

        float moves = 0.0;
        float left = 0.0;
        if (changes(node))
        {
            moves = lerp(place.higher.x, (place.higher.y + place.higher.z) * 0.5, k);
            left = place.left;
        }

        output.height = weights.x;
        output.slope = weights.y;
        output.ruledBefore = float3(moves, left, weights.z);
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

// How much is left of a tile at a vertex, where the Node beside shows less of its own or has none (TerrainLight.Lost): lost says how much is gone at each
// edge, at the smallest and the largest x, then y. Within an eighth of the Node it is whole again.
float tileLeft(NodeVertex place, float4 lost)
{
    float4 away = float4(float(place.i), float(LightQuads / 2u) - float(place.i), float(place.j), float(LightQuads / 2u) - float(place.j));
    float4 left = 1.0 - (lost * (1.0 - saturate(away * (1.0 / 8.0))));
    return min(min(left.x, left.y), min(left.z, left.w));
}

// What TerrainDraw.LightEdges packed above the edges' codes, and what LightCode did for the parent's tile.
float4 ownLost(NodeRecord node)
{
    uint code = node.change.y >> 16;
    return float4(float(code & 15u), float((code >> 4) & 15u), float((code >> 8) & 15u), float(code >> 12)) * (1.0 / 15.0);
}

float4 coarserLost(NodeRecord node)
{
    uint x = (node.change.w >> 22) & 31u;
    uint y = node.change.w >> 27;
    float2 share = float2(float(x >> 1), float(y >> 1)) * (1.0 / 15.0);
    bool2 isMax = bool2((x & 1u) != 0u, (y & 1u) != 0u);
    return float4(isMax.x ? 0.0 : share.x, isMax.x ? share.x : 0.0, isMax.y ? 0.0 : share.y, isMax.y ? share.y : 0.0);
}

// A vertex's normal where the parent's tile shows, as placedTerrainOf works it out where none does. Such a parent shows this Node's own normals: they are
// what its tile holds. So the light ends its morph there, not at the parent's.
float3 litVertexNormal(NodeRecord node, NodeVertex place)
{
    float3 own;
    float3 a;
    float3 b;
    normalsOf(node, place, own, a, b);
    float towards = place.k * (1.0 - (float((node.change.w >> 17) & 31u) * (1.0 / 31.0) * tileLeft(place, coarserLost(node))));
    return normalFromHigh(normalize(own + ((normalize(a + b) - own) * towards)), upOf(place.own));
}

// change.w of a Node's record, as TerrainDraw.LightCode packs it: its Light Tile's slot in 11 bits, how much of that shows in 6,
// how much of its parent's in 5, and how much of that is gone at the two edges they share in 5 each.
[shader("vertex")]
TerrainOut litTerrainVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    NodeRecord node = nodes[instance];
    NodeVertex place = nodeVertex(node, vertex, false);
    TerrainOut o = placedTerrainOf(node, place, false);
    o.bodyNormal = litVertexNormal(node, place);

    float shows = float((node.change.w >> 11) & 63u) * (1.0 / 63.0) * tileLeft(place, ownLost(node)) * (1.0 - place.k);
    o.viewPosition = float3(float(place.i) * 2.0, float(place.j) * 2.0, shows);
    o.terrain |= (node.change.w & 2047u) << 16;
    return o;
}

// What the stand-in colours' shading reads.
struct StandInOut
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 normal : NORMAL;
    float height : HEIGHT;
    float slope : SLOPE;
    float3 ruledBefore : RULED;       // as TerrainOut's
    nointerpolation uint terrain : TERRAIN;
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
    o.ruledBefore = p.ruledBefore;
    o.terrain = p.terrain;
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
    float3 ruledBefore : RULED;       // as TerrainOut's
    nointerpolation uint4 layers : LAYERS;
    centroid float3 now : NOW;
    centroid float3 before : BEFORE;
};

// A Node's vertex in the last Frame: this Frame's where nothing moved (terrainStill), so a still pixel's motion is
// exactly 0; otherwise placed again as the last Frame placed it, from the samples place holds.
float3 terrainBefore(NodeRecord node, NodeVertex place, float4 now)
{
    return terrainStill(node) ? now.xyw : placedTerrainOf(node, nodeVertexBefore(node, place), true).position.xyw;
}

[shader("vertex")]
GroundOut prepassVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    NodeRecord node = nodes[instance];
    NodeVertex place = nodeVertex(node, vertex, false);
    TerrainOut p = placedTerrainOf(node, place, false);
    GroundOut o;
    o.position = p.position;
    o.normal = toView(turned(p.bodyNormal));
    o.height = p.height;
    o.slope = p.slope;
    o.ruledBefore = p.ruledBefore;
    o.layers = p.layers;
    o.now = p.position.xyw;
    o.before = terrainBefore(node, place, p.position);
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
    NodeRecord node = nodes[instance];
    NodeVertex place = nodeVertex(node, vertex, false);
    TerrainOut p = placedTerrainOf(node, place, false);
    PlainOut o;
    o.position = p.position;
    o.normal = toView(turned(p.bodyNormal));
    o.now = p.position.xyw;
    o.before = terrainBefore(node, place, p.position);
    return o;
}

// The wireframe Debug View's lines read nothing but where they are.
[shader("vertex")]
float4 wireVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID) : SV_Position
{
    return placedTerrain(vertex, instance).position;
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
    return stored(lightSurface<ShadingModel>(s, first, second, ambientAt(view, s, viewPosition, normalize(normal)), view->materials) + localLight<ShadingModel>(view, s, viewPosition));
}

TerrainLook* lookOf(uint terrain)
{
    return (TerrainLook*)view->terrainLooks + terrain;
}

// How much of a terrain's step was still to come when each cascade drew it; 0 without HasStep.
float4 sharesOf(uint terrain)
{
    return HasStep == 0u ? float4(0.0, 0.0, 0.0, 0.0) : lookOf(terrain)->shadowsToCome;
}

// Ground on its way through a step looks its shadow up where it was when that cascade was drawn: cached cascades take
// turns, one a Frame (SunShadows.Invalidate), so each holds the ground a few Frames back.
struct MovingGround : IReceiver
{
    float3 moves;
    float toCome;
    float4 shares;       // TerrainLook.shadowsToCome

    // Picked by comparing, as a local vector indexed by cascade is an array of its own.
    float3 at(ViewConstants* view, uint cascade, float3 p)
    {
        if (HasStep == 0u)
        {
            return p;
        }

        float share = cascade == 0u ? shares.x : cascade == 1u ? shares.y : cascade == 2u ? shares.z : shares.w;
        return p - (moves * (share - toCome));
    }

    // The eye rides along with ground that moves far in a Frame, and a cascade waiting for its turn stays where it was.
    float3 picks(ViewConstants* view, uint cascade, float3 p)
    {
        return at(view, cascade, p);
    }
};

// By how much ground moves in a step, in metres, and how much of that is still to come, from what the vertex shader hands on.
float movesOf(float height, float3 ruledBefore)
{
    return HasClasses != 0u ? ruledBefore.x : height - ruledBefore.x;
}

float leftOf(float3 ruledBefore)
{
    return HasClasses != 0u ? ruledBefore.y : ruledBefore.z;
}

// ruledBefore as TerrainOut's: with the height after the step it gives the whole move, along the way up, here in the
// View's axes. Worked out here, as one more output of the vertex shader for it lost an AMD integrated GPU the device, even
// with HasStep 0 (#402). shares: read by the caller where it starts (sharesOf), as further down an AMD driver reads another row's (#533).
float groundSun(float3 viewPosition, float3 normal, float height, float3 ruledBefore, float4 shares)
{
    MovingGround ground;
    ground.moves = float3(0.0, 0.0, 0.0);
    if (HasStep != 0u)
    {
        ground.moves = normalize(toView(turned(eyeHigh.xyz)) + viewPosition) * movesOf(height, ruledBefore);
    }

    ground.toCome = leftOf(ruledBefore);
    ground.shares = shares;
    return sunLight<MovingGround>(view, viewPosition, ground, normal);
}

[shader("fragment")]
float4 terrainFragment(StandInOut input) : SV_Target
{
    float4 shares = sharesOf(input.terrain);
    float3 normal = normalize(input.normal);
    float3 albedo = groundAlbedo(input.height, input.slope);
    if (HasStep != 0u)
    {
        albedo = lerp(albedo, groundAlbedo(input.ruledBefore.x, input.ruledBefore.y), input.ruledBefore.z);
    }

    SurfaceData s = groundSurface(input.viewPosition, input.normal, normal, albedo, 1.0, 1.0);
    return lit(input.viewPosition, input.normal, s, groundSun(input.viewPosition, normal, input.height, input.ruledBefore, shares) * contactAt(view, input.position));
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
// Through hexagons it is 8 times larger, as an eighth of HexPeriod is a period of theirs again, and a seventh isn't.
static const float MacroHexRepeats = 8.0;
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

// In m: from where to where ground by Surface Class loses the layers' detail. Past it their colours and
// normals aren't sampled, and what repeats every few metres draws no grid.
static const float2 ClassPlain = float2(200.0, 800.0);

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
    float larger = HasHexTiles != 0u ? MacroHexRepeats : MacroRepeats;
    float2 macro = (float2(-uv.y, uv.x) / larger) + 0.37;
    float2 macroDx = float2(-dx.y, dx.x) / larger;
    float2 macroDy = float2(-dy.y, dy.x) / larger;
    uint colourSlot = lowSlot(m.baseColorNormal);
    uint texWidth;
    uint texHeight;
    textures[NonUniformResourceIndex(colourSlot == NoTexture ? 0u : colourSlot)].GetDimensions(texWidth, texHeight);
    float2 size = float2(float(texWidth), float(texHeight));
    float footprint = max(length(macroDx * size), length(macroDy * size));
    float macroLevel = max(MacroLevel, log2(max(footprint, 1e-6)));
    float3 mean = sampleSlotLevel(colourSlot, macro, 16.0, 1.0).rgb;
    uint normalSlot = highSlot(m.baseColorNormal);
    uint mrSlot = lowSlot(m.metallicRoughnessOcclusion);
    uint occlusionSlot = highSlot(m.metallicRoughnessOcclusion);
    float3 coarse;
    float3 colour;
    float2 xy;
    float4 mr;
    float occlusionTexel;
    float height;
    if (HasHexTiles != 0u)
    {
        // Colour and normals get back the contrast blending takes; the rest is only weighed by. The broad tint is done before anything else is held: both at once
        // took an AMD integrated GPU over 240 registers. Then the heights, as the higher hexagon may show.
        HexTiles broad = hexTiles(macro, HexPeriod / uint(MacroHexRepeats));
        coarse = hexSharpened(broad, hexSampleLevel(colourSlot, broad, macro, macroLevel, 1.0).rgb, mean);
        HexTiles tiles = hexTiles(uv, HexPeriod);
        float3 heights = hexSampleEach(highSlot(m.emissiveHeight), tiles, uv, dx, dy, 0.5);
        tiles = hexHigher(tiles, heights, (m.flags & HigherHexagonBit) != 0);
        height = dot(heights, tiles.weight);
        colour = hexSharpened(tiles, hexSampleGrad(colourSlot, tiles, uv, dx, dy, 1.0).rgb, mean);
        xy = ((hexSampleGrad(normalSlot, tiles, uv, dx, dy, float4(0.5, 0.5, 0.0, 0.0)).xy * 2.0) - 1.0) * tiles.gain;
        mr = hexSampleGrad(mrSlot, tiles, uv, dx, dy, 1.0);
        occlusionTexel = occlusionSlot == mrSlot ? mr.r : hexSampleGrad(occlusionSlot, tiles, uv, dx, dy, 1.0).r;
    }
    else
    {
        coarse = sampleSlotLevel(colourSlot, macro, macroLevel, 1.0).rgb;
        colour = sampleSlotGrad(colourSlot, uv, dx, dy, 1.0).rgb;
        xy = (sampleSlotGrad(normalSlot, uv, dx, dy, float4(0.5, 0.5, 0.0, 0.0)).xy * 2.0) - 1.0;
        mr = sampleSlotGrad(mrSlot, uv, dx, dy, 1.0);
        occlusionTexel = occlusionSlot == mrSlot ? mr.r : sampleSlotGrad(occlusionSlot, uv, dx, dy, 1.0).r;
        height = sampleSlotGrad(highSlot(m.emissiveHeight), uv, dx, dy, 0.5).r;
    }

    float3 tint = lerp(float3(1.0, 1.0, 1.0), coarse / max(mean, float3(1e-3, 1e-3, 1e-3)), MacroStrength);
    colour *= tint;
    float z = sqrt(saturate(1.0 - dot(xy, xy)));
    xy *= m.emissive.w;
    float3 ground = planeVector(n, a, s);
    float3 whiteout = float3(xy + ground.xy, z * ground.z);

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

uint layerOf(uint4 layers, uint i)
{
    return i == 0 ? layers.x : i == 1 ? layers.y : i == 2 ? layers.z : layers.w;
}

uint rowOf(uint4 layers, uint i)
{
    return HasClasses != 0u ? layerOf(layers, i) & 0xFFFFu : layerOf(layers, i);
}

// Of a Node's class: whether grass grows on it, and whether its colour takes the place of its textures' (ClassGrounds).
bool grows(uint4 layers, uint i)
{
    return HasClasses != 0u && (layerOf(layers, i) & (1u << 24)) != 0u;
}

bool isTinted(uint layer)
{
    return HasClasses != 0u && (layer & (1u << 25)) != 0u;
}

float weightOf(float4 weights, uint i)
{
    return i == 0 ? weights.x : i == 1 ? weights.y : i == 2 ? weights.z : weights.w;
}

// Whether it has a row in the look's classLooks.
bool isLively(uint layer)
{
    return HasClasses != 0u && (layer & (1u << 31)) != 0u;
}

// How much of its textures' detail shows on a tinted one.
float reliefOf(uint layer)
{
    return float((layer >> 27) & 15u) * (1.0 / 15.0);
}

bool isLarge(uint4 layers)
{
    return HasClasses != 0u && (layers.x & (1u << 26)) != 0u;
}

// The colour of a Node's class.
float3 classColour(float4 colours, uint i)
{
    return unpackedColour(asuint(weightOf(colours, i)));
}

// ClassGrounds.Pack.
float3 unpackedColour(uint packed)
{
    float3 root = float3(float((packed >> 20) & 1023u), float((packed >> 10) & 1023u), float(packed & 1023u)) * (1.0 / 1023.0);
    return root * root;
}

// GLSL's packHalf2x16 and its way back. Slang's own f32tof16 would need the Float16 and Int16 capabilities.
uint packHalves(float2 values)
{
    return spirv_asm
    {
        result:$$uint = OpExtInst glsl450 PackHalf2x16 $values
    };
}

float2 unpackHalves(uint packed)
{
    return spirv_asm
    {
        result:$$float2 = OpExtInst glsl450 UnpackHalf2x16 $packed
    };
}

// Four numbers in two registers, for what has to wait until the textures are read: that is where a pixel holds the most (over 240 registers an AMD
// GPU comes near to running out of them). Half precision is finer than any colour shown.
uint2 packedHalves(float3 colour, float other)
{
    return uint2(packHalves(colour.xy), packHalves(float2(colour.z, other)));
}

float4 unpackedHalves(uint2 packed)
{
    return float4(unpackHalves(packed.x), unpackHalves(packed.y));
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
// How far the far forest's normal leans from the ground's to the eye. It stands for crowns seen from the side: they stand
// upright, so the sides that show face the eye. From above their tops show, which face up, and the lean would only turn
// the forest away from the sun or towards it: it eases out as the view gets steep. Whole up to 30 degrees below the
// horizontal, where every forest seen from the ground lies; none from about 58 degrees.
static const float CrownLean = 0.65;
static const float CrownLeanFrom = 0.5;     // sines of the angle below the horizontal
static const float CrownLeanTo = 0.85;

// toEye: from the ground to the eye, unit, in body axes.
float crownLean(float3 toEye)
{
    float steep = dot(toEye, normalize(eyeHigh.xyz));
    return steep <= CrownLeanFrom ? CrownLean : CrownLean * (1.0 - smoothstep(CrownLeanFrom, CrownLeanTo, steep));
}
// The tree line's and the slope limit's soft edges: metres of height and of cosine.
static const float TreeLineBand = 3.0;
static const float TreeSlopeBand = 0.03;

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

// The rule weights of ground in a step: on their way from those before it to those after it (ruledBefore), not those of a
// height in between. Ground that rises by more than a rule's range would cross it in an instant, as grass turning to snow.
float4 rulesNow(float height, float slope, float3 before)
{
    if (HasClasses != 0u)
    {
        return float4(height, slope, before.z, saturate(1.0 - height - slope - before.z));
    }

    float4 rules = rulesOf(height, slope);
    return HasStep == 0u ? rules : lerp(rules, rulesOf(before.x, before.y), before.z);
}

// 1 on land, 0 on the sea floor from 30 m down. By Surface Class the sea's floor is one of them.
float landNow(float height, float3 before)
{
    if (HasClasses != 0u)
    {
        return 1.0;
    }

    float land = smoothstep(-30.0, 0.0, height);
    return HasStep == 0u ? land : lerp(land, smoothstep(-30.0, 0.0, before.x), before.z);
}

// How level ground is where snow begins to lie, and where it lies whole.
static const float2 SnowLean = float2(0.70, 0.85);

float snowOf(float height, float slope)
{
    return smoothstep(2200.0, 2600.0, height) * smoothstep(SnowLean.x, SnowLean.y, slope);
}

// A layer's fine detail and its tint over tens of metres, on another colour.
float3 onColour(float3 colour, float3 layer, float3 mean, float3 tint, float share)
{
    float3 luminance = float3(0.2126, 0.7152, 0.0722);
    float relief = clamp(dot(layer, luminance) / max(dot(mean, luminance), 1e-4), SwardDetailLow, SwardDetailHigh);
    return min(colour * lerp(1.0, relief * pow(max(dot(tint, luminance), 0.05), SwardTintPower), share), 1.0);
}

// What ground with classes looks like from far.
float3 farColourOf(TerrainOut input, float4 rules)
{
    if (isLarge(input.layers))
    {
        return float3(input.height, input.slope, input.ruledBefore.z);
    }

    float3 colour = float3(0.0, 0.0, 0.0);
    for (uint i = 0; i < 4; i++)
    {
        colour += classColour(input.sward, i) * weightOf(rules, i);
    }

    return colour;
}

// What the ground patterns make of a pixel: how much of it woods or bushes cover and in which colour, how bright the ground beside them is, and how much moss
// it has where the eye is too near for bushes.
struct LivelyGround
{
    float cover;
    float3 colour;
    float brightness;
    float moss;
};

// Metres from the eye: from where to where woods and bushes come in, as from nearer they look painted.
static const float3 MossTint = float3(0.62, 0.78, 0.48);
static const float2 WoodsFrom = float2(25.0, 110.0);
static const float2 BushesFrom = float2(30.0, 130.0);

// Metres of ground a pixel covers: from where to where the patterns' forms give way to their mean.
static const float2 PatternsGone = float2(1.2, 5.0);

// And from where to where how bright weathering makes the ground does: later, as streaks on a wall are seen from some km.
static const float2 WeatherGone = float2(3.0, 15.0);

// The ground patterns (Procedural.Textures.GroundPatterns) at a point: red growth, green brightness, blue cracks, alpha crowns. longer: how many times longer down
// the ground than across they are, by taking most of its height out of the point, so they stand still for every eye. scale: a whole number of 64ths.
float4 patternsAt(uint slot, float3 point, float3 rise, float longer, float scale, float3 planes, float3 dx, float3 dy)
{
    float3 at = (point - (rise * (1.0 - (1.0 / longer)))) * scale;
    float4 sum = float4(0.0, 0.0, 0.0, 0.0);
    for (uint p = 0; p < 3; p++)
    {
        float weight = p == 0u ? planes.x : p == 1u ? planes.y : planes.z;
        if (weight > 0.0)
        {
            float2 uv = p == 0u ? at.yz : p == 1u ? at.zx : at.xy;
            float2 u = (p == 0u ? dx.yz : p == 1u ? dx.zx : dx.xy) * scale;
            float2 v = (p == 0u ? dy.yz : p == 1u ? dy.zx : dy.xy) * scale;
            sum += textures[NonUniformResourceIndex(slot)].SampleGrad(uv, u, v) * weight;
        }
    }

    return sum;
}

static const float PatternTexels = 512.0; // GroundPatterns' side

// The same from one plain read of the plane that faces the ground most, for Low: on a wall that fills the picture three filtered ones take an integrated GPU too
// long. Where a second plane has nearly as much of the ground it gives way to the mean, so no seam shows where a wall turns.
float4 patternAt(uint slot, float3 point, float3 rise, float longer, float scale, float3 planes, float3 dx, float3 dy, float4 mean)
{
    float3 at = (point - (rise * (1.0 - (1.0 / longer)))) * scale;
    float most = max(planes.x, max(planes.y, planes.z));
    bool isX = planes.x == most;
    bool isY = !isX && planes.y == most;
    float2 uv = isX ? at.yz : isY ? at.zx : at.xy;
    float2 u = isX ? dx.yz : isY ? dx.zx : dx.xy;
    float2 v = isX ? dy.yz : isY ? dy.zx : dy.xy;
    float level = 0.5 * log2(max(max(dot(u, u), dot(v, v)) * scale * scale * PatternTexels * PatternTexels, 1e-8));
    return lerp(mean, textures[NonUniformResourceIndex(slot)].SampleLevel(uv, level), smoothstep(0.5, 0.65, most));
}

// What livelyGround needs of a terrain's row: the patterns' origin and material, and the row of each of the Node's four classes.
struct LivelyRow
{
    float4 patterns;
    uint material;
    uint4 first;
    uint4 second;
    uint4 third;
    uint4 fourth;
};

uint4 lookAt(LivelyRow row, uint i)
{
    return i == 0u ? row.first : i == 1u ? row.second : i == 2u ? row.third : row.fourth;
}

// groundX, groundY: how far the ground moves for each pixel. rules: the weights of the Node's classes, which come back with each pixel at a wood's edge in it or not at all. Where they end is a matter of the place on the
// body alone, and only how much of it is wooded one of the points drawn, so it is the same however finely the ground is drawn.
LivelyGround livelyGround(TerrainOut input, LivelyRow row, float3 viewNormal, float3 planes, float3 groundX, float3 groundY, inout float4 rules)
{
    LivelyGround lively;
    lively.cover = 0.0;
    lively.colour = float3(0.0, 0.0, 0.0);
    lively.brightness = 1.0;
    lively.moss = 0.0;
    float4 origin = row.patterns;
    if (origin.w <= 0.0)
    {
        return lively;
    }

    // Of all its classes: how much is wooded and in which colour, how much bushes cover beside that, and how strong the weather is, by the strongest's form.
    float height = max(input.farGround.x, 0.0);
    float wooded = 0.0;
    float bushes = 0.0;
    float3 woods = float3(0.0, 0.0, 0.0);
    float3 plants = float3(0.0, 0.0, 0.0);
    float strength = 0.0;
    float cracks = 0.0;
    float strongest = 0.0;
    uint form = (8u << 16) | (64u << 8);
    for (uint i = 0; i < 4; i++)
    {
        uint layer = layerOf(input.layers, i);
        float weight = weightOf(rules, i);
        if (!isLively(layer) || weight <= 0.0)
        {
            continue;
        }

        uint4 look = lookAt(row, i);
        if (look.w != 0u)
        {
            wooded += weight;
            woods += classColour(input.sward, i) * weight;
        }

        float share = weight * saturate((float(look.y & 255u) * (1.0 / 255.0) * exp(-height / max(float(look.y >> 16), 1.0))) + (float((look.y >> 8) & 255u) * (1.0 / 255.0)));
        bushes += share;
        plants += unpackedColour(look.z) * share;
        float weather = weight * float(look.x & 255u) * (2.0 / 255.0);
        strength += weather;
        cracks += weight * float(look.x >> 24) * (1.0 / 255.0);
        form = weather > strongest ? look.x : form;
        strongest = max(strongest, weather);
    }

    float cover = saturate(wooded + bushes);
    if (cover + strength + cracks <= 0.0)
    {
        return lively;
    }

    lively.colour = (woods + plants) / max(wooded + bushes, 1e-4);
    uint slot = lowSlot(materialAt(row.material).baseColorNormal);
    float3 up = normalize(eyeHigh.xyz + input.relative);
    float3 point = origin.xyz + (input.relative * origin.w);
    float3 rise = up * (input.farGround.x * origin.w);
    float3 dx = groundX * origin.w;
    float3 dy = groundY * origin.w;
    float away = length(input.viewPosition);
    float facing = max(saturate(dot(normalize(viewNormal), -input.viewPosition / max(away, 1e-3))), 0.15);
    float pixel = away * (view->projection.w / view->projection.y) / facing;

    float4 mean = float4(0.5, 0.5, 0.0, 0.62);
    float4 near = cover > 0.0 ? patternsAt(slot, point, rise, 1.6, 1.0, planes, dx, dy) : mean;

    // Where its height is taken out of a point it moves less for each pixel up a wall.
    float longer = float((form >> 16) & 255u) * (1.0 / 8.0);
    float4 down = mean;
    if (strength + cracks > 0.0)
    {
        if (HasHexTiles != 0u)
        {
            down = patternsAt(slot, point, rise, max(longer, 1.0), float((form >> 8) & 255u) * (1.0 / 64.0), planes, dx * 0.7, dy * 0.7);
        }
        else
        {
            down = patternAt(slot, point, rise, max(longer, 1.0), float((form >> 8) & 255u) * (1.0 / 64.0), planes, dx * 0.7, dy * 0.7, mean);
        }
    }

    // The same five times as large, against the tile's repeat on a long wall. Low goes without: its third read.
    float4 broad = HasHexTiles != 0u ? patternsAt(slot, point, rise, 1.5, 12.0 / 64.0, planes, dx, dy) : mean;
    float growth = HasHexTiles != 0u ? saturate(0.5 + ((lerp(near.r, broad.r, 0.35) - 0.5) * 1.35)) : near.r;
    growth = saturate(growth - (0.3 * down.b));
    float shown = 1.0 - smoothstep(PatternsGone.x, PatternsGone.y, pixel);
    float soft = 0.03 + (0.12 * saturate(pixel * (1.0 / 3.0)));
    float covered = cover >= 0.995 ? 1.0 : lerp(cover, smoothstep(cover + soft, cover - soft, growth), shown);

    // On a wall, bare rock with moss from near. In a wood the ground beneath it.
    float close = wooded > 0.995 ? 0.0 : (1.0 - smoothstep(BushesFrom.x, BushesFrom.y, away)) * smoothstep(0.7, 0.5, input.farGround.y);
    lively.moss = smoothstep(cover + 0.2, cover - 0.2, growth) * close * step(1e-4, cover);
    covered *= 1.0 - close;
    if (wooded > 0.0 && wooded < 1.0)
    {
        float inside = covered / wooded;
        float outside = (1.0 - covered) / (1.0 - wooded);
        for (uint i = 0; i < 4; i++)
        {
            uint layer = layerOf(input.layers, i);
            float by = isLively(layer) && lookAt(row, i).w != 0u ? inside : outside;
            rules *= float4(i == 0u ? by : 1.0, i == 1u ? by : 1.0, i == 2u ? by : 1.0, i == 3u ? by : 1.0);
        }
    }

    lively.cover = covered * smoothstep(WoodsFrom.x, WoodsFrom.y, away);
    // Each crown is light on top and dark at its foot, and they stand in darker and lighter groups.
    lively.colour *= exp(((near.a - mean.a) * 3.6) + ((0.5 - near.g) * 1.5) + ((broad.g - 0.5) * 1.1) - 0.15);
    // From high up all that is left of the patterns is their tile, over and over as a grid of dots, up to where Nodes too large for them begin.
    float weathered = 1.0 - smoothstep(WeatherGone.x, WeatherGone.y, pixel);
    lively.brightness = exp((strength * weathered * (((0.5 - down.g) * 2.3) + ((broad.g - 0.5) * 1.0)))) * (1.0 - (cracks * weathered * down.b));
    return lively;
}

// Where ground that moves in a step reads its textures. By its place in between they would slide under an eye that rides
// along, and TAA smears that. So it keeps those of its place before, and those of its place after come in over them. Under
// the half grid (TerrainGrid.Half, Low) it reads one set at a time, as two take an integrated GPU too long: they lose their detail, are swapped half way and get it back. Ground that hardly moves hardly blurs.
struct HeldTexture
{
    float3 before;       // what takes the coordinates to its place before, and after, in repeats
    float3 after;
    float share;         // how much of the set before shows
    float blur;          // how wide a pixel reads them at least, in repeats
};

static const float LeastBlur = 1.0 / 1024.0;
static const float MostBlur = 16.0;

HeldTexture heldTexture(TerrainOut input)
{
    HeldTexture held;
    held.before = float3(0.0, 0.0, 0.0);
    held.after = float3(0.0, 0.0, 0.0);
    held.share = 1.0;
    held.blur = 0.0;
    if (HasStep != 0u)
    {
        float moves = movesOf(input.height, input.ruledBefore) * eyeRest.w;
        float left = leftOf(input.ruledBefore);
        float3 whole = normalize(eyeHigh.xyz + input.relative) * moves;
        held.before = whole * (left - 1.0);
        held.after = whole * left;
        held.share = left;
        if (lookOf(input.terrain)->textures.x > 0.0)
        {
            float hidden = smoothstep(0.0, 1.0, 1.0 - abs((2.0 * left) - 1.0));
            held.blur = exp2(lerp(log2(LeastBlur), log2(clamp(2.0 * abs(moves), LeastBlur, MostBlur)), hidden));
            held.share = left > 0.5 ? 1.0 : 0.0;
        }
    }

    return held;
}

// The ground with a TerrainMaterial, triplanar in body-fixed axes. Rule weights: Steep where the ground leans more than
// about 22 to 37 degrees, Shore up to about 40 m above the radius, Slope (Flat's own textures when the material has
// none) on gentle slopes of about 10 to 18 degrees, Flat elsewhere; snow and the sea floor keep their stand-in colours.
#ifndef FINE_LIGHT
[shader("fragment")]
#endif
float4 texturedFragment(TerrainOut input) : SV_Target
{
    float4 shares = sharesOf(input.terrain);
    float3 n = normalize(input.bodyNormal);
    // Turned here, not interpolated too: each vertex output costs every pixel of ground, near ones as well.
    float3 viewNormal = toView(turned(input.bodyNormal));
    float3 origin = float3(model2.w, eyeHigh.w, eyeLow.w) + (input.relative * eyeRest.w);
    float3 t = origin;
    HeldTexture held = heldTexture(input);
    if (HasStep != 0u)
    {
        t += held.share > 0.5 ? held.before : held.after;
    }

    // Scaled by the Render Scale's mip bias, as mesh.slang's coordsOf.
    float3 tdx = ddx(t) * view->windTime.w;
    float3 tdy = ddy(t) * view->windTime.w;
    if (HasStep != 0u)
    {
        float wider = max(1.0, held.blur / max(max(length(tdx), length(tdy)), 1e-6));
        tdx *= wider;
        tdy *= wider;
    }

    float3 side = select(n >= 0.0, float3(1.0, 1.0, 1.0), float3(-1.0, -1.0, -1.0));

    float3 planes = max(abs(n) - PlaneTighten, 0.0);
    planes *= planes;
    planes /= max(planes.x + planes.y + planes.z, 1e-12);
    planes = max(planes - PlaneSkip, 0.0);
    planes /= max(planes.x + planes.y + planes.z, 1e-12);
    uint dominant = planes.x >= planes.y && planes.x >= planes.z ? 0u : planes.y >= planes.z ? 1u : 2u;

    // All this takes from its terrain's row is read here, where the row's address is worked out, outside of every branch and loop, and is used before the
    // layers, so none of it is held through their sampling. Read further down, inside a branch, an AMD driver adds another register to the address
    // (#533, gpu-workarounds.md): it read somewhere else, and far ground glowed or went dark in some launches.
    TerrainLook* row = lookOf(input.terrain);
    bool far = HasFarField != 0u;
    float4 none = float4(0.0, 0.0, 0.0, 0.0);
    float4 farOrigin = far ? row->origin : none;
    float4 farTints = far ? row->tint : none;
    float4 farPatches = far ? row->patches : none;
    float4 farForest = far ? row->forest : none;
    float4 forestRange = far ? row->forestRange : none;
    uint3 kindKey = far ? row->kindKey.xyz : uint3(0u, 0u, 0u);
    uint3 lightKey = far ? row->lightKey.xyz : uint3(0u, 0u, 0u);
    uint3 forestKey = far ? row->forestKey.xyz : uint3(0u, 0u, 0u);
    LivelyRow lookRow;
    if (HasClasses != 0u)
    {
        lookRow.patterns = row->patterns;
        lookRow.material = uint(row->textures.y);
        lookRow.first = row->classLooks[(input.layers.x >> 16) & 63u];
        lookRow.second = row->classLooks[(input.layers.y >> 16) & 63u];
        lookRow.third = row->classLooks[(input.layers.z >> 16) & 63u];
        lookRow.fourth = row->classLooks[(input.layers.w >> 16) & 63u];
    }

    // How far the ground moves for each pixel: taken here too, as within a branch that not every pixel of a quad takes it is anything.
    float3 groundX = HasClasses != 0u ? ddx(input.relative) : float3(0.0, 0.0, 0.0);
    float3 groundY = HasClasses != 0u ? ddy(input.relative) : float3(0.0, 0.0, 0.0);
    bool large = isLarge(input.layers);
    float4 rules = large ? float4(1.0, 0.0, 0.0, 0.0) : rulesNow(input.height, input.slope, input.ruledBefore);
    float dry = landNow(input.height, input.ruledBefore);
    LivelyGround lively;
    if (HasClasses != 0u && !large)
    {
        lively = livelyGround(input, lookRow, viewNormal, planes, groundX, groundY, rules);
    }
    else
    {
        lively.cover = 0.0;
        lively.colour = float3(0.0, 0.0, 0.0);
        lively.brightness = 1.0;
        lively.moss = 0.0;
    }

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
    float eyeDistance = length(input.viewPosition);
    float facing = saturate(dot(normalize(viewNormal), -input.viewPosition / max(eyeDistance, 1e-3)));
    float swardRule = (weightOf(rules, 1u) + weightOf(rules, 2u)) * (input.sward.w > 0.5 ? 1.0 : 0.0);
    float plain = HasClasses != 0u ? smoothstep(ClassPlain.x, ClassPlain.y, eyeDistance) : 0.0;
    if (large)
    {
        swardRule = 0.0;
        plain = 1.0;
    }
    else if (HasClasses != 0u)
    {
        swardRule = 0.0;
        for (uint i = 0; i < 4; i++)
        {
            swardRule += grows(input.layers, i) ? weightOf(rules, i) : 0.0;
        }
    }

    // Whether they vary ground without a sward too (TerrainFarField.VariesBareGround).
    bool bare = far && farPatches.z > 0.0;
    float patches = !far ? 0.0 : smoothstep(farPatches.x, max(farPatches.y, farPatches.x + 1.0), eyeDistance) * farPatches.w * (swardRule > 0.0 || bare ? 1.0 : 0.0);
    // The forest past the drawn trees, under the last of them: over every layer, as trees grow on ground the Steep layer
    // already holds most of, but not over the sea floor.
    float forest = !far || farForest.w <= 0.0 ? 0.0 : smoothstep(0.75 * forestRange.w, 0.95 * forestRange.w, eyeDistance)
        * smoothstep(forestRange.x - TreeLineBand, forestRange.x + TreeLineBand, input.farGround.x)
        * (1.0 - smoothstep(forestRange.y - (10.0 * TreeLineBand), forestRange.y + (10.0 * TreeLineBand), input.farGround.x))
        * smoothstep(forestRange.z - TreeSlopeBand, forestRange.z + TreeSlopeBand, input.farGround.y)
        * (HasClasses != 0u ? smoothstep(-30.0, 0.0, input.farGround.x) : dry);

    float3 farPoint = farOrigin.xyz + (input.relative * farOrigin.w);
    float farPixel = eyeDistance * (view->projection.w / view->projection.y) * farOrigin.w;
    float3 farTint = float3(1.0, 1.0, 1.0);
    float farRoughness = 1.0;
    float brighter = 1.0;
    if (patches > 0.0 && forest < 1.0)
    {
        float footprint = farPixel / max(facing, 0.02);
        float kind = farField(kindKey, farPoint, footprint) * patches;
        float light = farField(lightKey, farPoint, footprint) * patches;
        farTint = exp((farTints.rgb * kind) + (farTints.w * light));
        brighter = bare ? exp(farTints.w * light) : 1.0;
        // Wet grass has a little sheen.
        farRoughness = 1.0 - (0.15 * saturate(-kind));
    }

    // The forest's colour, which lies over every layer.
    float3 trees = lively.colour;
    if (forest > 0.0)
    {
        float3 toEye = -input.relative / max(length(input.relative), 1e-3);
        float3 climb = toEye * (farOrigin.w * (HasClasses != 0u ? input.farGround.y : input.slope) / max(dot(n, toEye), 0.08));
        // Crowns stand, so a pixel covers as much of one up as across.
        float shown = farShown(farPixel * float(CrownCells));
        float crowns = shown > 0.0 ? (crownsAt(forestKey.yzx, farPoint, climb) - CrownMean) * (CrownStrength * shown) : 0.0;
        float stands = farOctave(forestKey, farPoint, StandCells, farPixel / max(facing, 0.35)) * StandStrength;
        trees = farForest.rgb * exp(stands + crowns);
    }

    // A class's own woods and bushes lie over them in the same way.
    if (HasClasses != 0u)
    {
        trees = lerp(trees, lively.colour, lively.cover);
        forest = max(forest, lively.cover);
    }

    // Where the far field covers the ground whole and no Ground Cover map reaches (another View's may), nothing of the
    // layers shows but their mean occlusion, to which theirs fades with the patches: their textures are not sampled,
    // which costs more than the far field's noise.
    GroundCoverSample field = groundCoverAt(view, input.viewPosition, ddx(input.viewPosition), ddy(input.viewPosition));
    float3 colour = float3(0.0, 0.0, 0.0);
    float3 bent = n;
    float roughness = 1.0;
    float occlusion = 1.0;
    float3 tint = float3(1.0, 1.0, 1.0);
    float3 meanColour = float3(1.0, 1.0, 1.0);
    if ((patches > 0.0 && forest < 1.0) || plain > 0.0)
    {
        occlusion = (meanOcclusion(firstLayer) * firstWeight) + (meanOcclusion(secondLayer) * secondWeight);
    }

    // With classes, what the end needs of them is worked out here and waits in few registers.
    uint2 keptColour = uint2(0u, 0u);
    uint2 keptTint = uint2(0u, 0u);
    uint2 keptTrees = uint2(0u, 0u);
    uint2 own = uint2(0u, 0u);
    uint2 marks = uint2(0u, 0u);
    if (HasClasses != 0u)
    {
        // The patches' hues are a meadow's. Other ground only grows lighter and darker by them, snow hardly.
        float relief = 0.0;
        for (uint i = 0; i < 4; i++)
        {
            relief += weightOf(rules, i) * reliefOf(layerOf(input.layers, i));
        }

        keptColour = packedHalves(farColourOf(input, rules), lerp(1.0, brighter, relief) * lively.brightness);
        keptTint = packedHalves(farTint, farRoughness);
        keptTrees = packedHalves(trees, forest);
        own = uint2(asuint(weightOf(input.sward, first)), asuint(weightOf(input.sward, second)));
        marks = uint2(layerOf(input.layers, first), layerOf(input.layers, second));
    }

    bool covered = forest >= 1.0 || plain >= 1.0 || (patches >= 1.0 && swardRule >= 0.999 && field.known <= 0.0);
    if (covered)
    {
        colour = HasClasses != 0u ? unpackedHalves(keptColour).rgb : input.sward.rgb;
    }
    else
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
            fade *= abs((2.0 * held.share) - 1.0);
            // Through hexagons the ray meets the one that shows most, as far as it does.
            float2 rayFrom = uv;
            if (HasHexTiles != 0u)
            {
                HexTiles tiles = hexTiles(uv, HexPeriod);
                rayFrom += tiles.move[tiles.first];
                fade *= saturate(tiles.lead / LayerParallaxGap);
            }

            float3 e = planeVector(normalize(-input.relative), dominant, s);
            float2 move = (float2(-e.x, e.y) / max(e.z, ParallaxMinNoV)) * (depth * fade);
            float2 shifted = parallaxShifted(safe, rayFrom, dx, dy, move, fade > 0.0 ? parallaxSteps(e.z, view->windTime.z) : 0.0);
            shift = (shifted - rayFrom) / scale;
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

            float2 dx = planeOf(tdx, p, side[p]);
            float2 dy = planeOf(tdy, p, side[p]);
            for (uint h = 0; h < (HasStep != 0u ? 2u : 1u); h++)
            {
                float share = h == 0u ? held.share : 1.0 - held.share;
                if (share <= 0.0)
                {
                    continue;
                }

                float3 place = origin + (h == 0u ? held.before : held.after);
                float2 uv = planeOf(place, p, side[p]) + (p == dominant ? shift : float2(0.0, 0.0));
                accumulate(planeA[p], firstLayer, uv, dx, dy, p, side[p], n, share);
                if (secondWeight >= LayerSkip)
                {
                    accumulate(planeB[p], secondLayer, uv, dx, dy, p, side[p], n, share);
                }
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
        float3 colourA = fadedColour(a, firstLayer, along);
        float3 colourB = fadedColour(b, secondLayer, along);
        // Without hexagons the broad tint repeats, so the patches take its place: out of each layer before its class's colour comes on it, as that has
        // only the tint's lightness and would show the hue it is divided by.
        bool hasClassPatches = HasClasses != 0u && bare && HasHexTiles == 0u;
        if (hasClassPatches)
        {
            float3 whole = float3(1.0, 1.0, 1.0);
            float3 least = float3(0.05, 0.05, 0.05);
            float3 withoutA = lerp(whole, 1.0 / max(a.tint, least), patches);
            float3 withoutB = lerp(whole, 1.0 / max(b.tint, least), patches);
            colourA *= withoutA;
            colourB *= withoutB;
            a.mean *= withoutA;
            b.mean *= withoutB;
            a.tint = lerp(a.tint, whole, patches);
            b.tint = lerp(b.tint, whole, patches);
        }

        if (isTinted(marks.x))
        {
            float3 whole = unpackedColour(own.x);
            float relief = reliefOf(marks.x);
            colourA = onColour(whole, colourA, a.mean, a.tint, relief);
            a.normal = lerp(n, a.normal, relief);
            a.mean = whole;
        }

        if (isTinted(marks.y))
        {
            float3 whole = unpackedColour(own.y);
            float relief = reliefOf(marks.y);
            colourB = onColour(whole, colourB, b.mean, b.tint, relief);
            b.normal = lerp(n, b.normal, relief);
            b.mean = whole;
        }

        colour = (colourA * blendA) + (colourB * blendB);
        bent = normalize((a.normal * blendA) + (b.normal * blendB));
        roughness = (a.roughness * blendA) + (b.roughness * blendB);
        occlusion = lerp((a.occlusion * blendA) + (b.occlusion * blendB), occlusion, max(patches * swardRule, plain));
        tint = (a.tint * blendA) + (b.tint * blendB);
        meanColour = (a.mean * blendA) + (b.mean * blendB);
        if (bare && HasHexTiles == 0u)
        {
            // Without hexagons the normals and the broad tint repeat: the normals go where the colours' detail goes (fadedColour), and the
            // patches take the tint's place.
            bent = normalize(lerp(n, bent, farShown(along)));
            if (!hasClassPatches)
            {
                float3 without = lerp(float3(1.0, 1.0, 1.0), 1.0 / max(tint, float3(0.05, 0.05, 0.05)), patches);
                colour *= without;
                meanColour *= without;
                tint = lerp(tint, float3(1.0, 1.0, 1.0), patches);
            }
        }
    }

    float3 farColour = input.sward.rgb;
    if (HasClasses != 0u)
    {
        float4 kept = unpackedHalves(keptColour);
        farColour = kept.rgb;
        brighter = kept.w;
        kept = unpackedHalves(keptTint);
        farTint = kept.rgb;
        farRoughness = kept.w;
        kept = unpackedHalves(keptTrees);
        trees = kept.rgb;
        forest = kept.w;
    }

    colour *= brighter;
    meanColour *= brighter;
    if (HasClasses != 0u)
    {
        colour *= lerp(float3(1.0, 1.0, 1.0), MossTint, lively.moss);
    }

    // From far each class is its colour alone.
    if (HasClasses != 0u)
    {
        colour = lerp(colour, min(farColour * lerp(float3(brighter, brighter, brighter), farTint, saturate(swardRule)), 1.0), plain);
        bent = normalize(lerp(bent, n, plain));
        roughness = lerp(roughness, 1.0, plain);
    }

    // The sward (TerrainMaterial.Sward) where Flat and Slope lie, or a class it grows on: grass-coloured ground, so neither the gaps between the
    // blades nor the ground past them show the layers' soil. Near the eye, where blades stand, the ground is the sward's
    // shaded base; past the blades it is what a real sward shows at this view angle, its tips more than its base by the
    // gap fraction. Bare ground keeps the layers, litter tints it, and both thin as the field's cover grows.
    {
        float known = field.known;
        // The layers' macro tint varies it over tens of metres, as it varies the soil, so a far slope is not one colour.
        // Past the map its fallback varies in the far field's patches instead: the macro tint repeats every 28 m,
        // a grid on a far slope.
        float3 kinds = lerp(farColour * farTint, field.sward, known) * pow(max(tint, float3(0.05, 0.05, 0.05)), SwardTintPower * (1.0 - patches));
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
        colour = lerp(colour, trees, forest);
        bent = normalize(lerp(bent, normalize(lerp(n, toEye, crownLean(toEye))), forest));
        roughness = lerp(roughness, 1.0, forest);
        occlusion = lerp(occlusion, 1.0, forest);
    }

    float3 seabed = float3(0.10, 0.11, 0.10);
    float snowy = snowOf(input.height, input.slope);
    if (HasStep != 0u)
    {
        snowy = lerp(snowy, snowOf(input.ruledBefore.x, input.ruledBefore.y), input.ruledBefore.z);
    }

    // By Surface Class it is one of them.
    snowy = HasClasses != 0u ? 0.0 : snowy;
    colour = lerp(colour, float3(0.80, 0.82, 0.86), snowy);
    colour = lerp(seabed, colour, dry);
    bent = normalize(lerp(bent, n, snowy));

    float3 normal = normalize(viewNormal);
    float3 shading = normalize(toView(turned(bent)));
    float visibility = smoothstep(-0.05, 0.05, dot(normal, view->toLight.xyz))
        * groundSun(input.viewPosition, normal, input.height, input.ruledBefore, shares)
        * contactAt(view, input.position);
    return lit(input.viewPosition, viewNormal, groundSurface(input.viewPosition, viewNormal, shading, colour, lerp(roughness, 1.0, snowy), occlusion), visibility);
}

// The same, lit by the Light Tiles (litTerrainVertex).
#ifdef FINE_LIGHT
[shader("fragment")]
float4 litTexturedFragment(TerrainOut input) : SV_Target
{
    TerrainOut ground = input;
    ground.terrain = input.terrain & 0xFFFFu;
    ground.viewPosition = toView(turned(input.relative) + view->origin.xyz);
    ground.bodyNormal = litNormal(input.bodyNormal, input.viewPosition, input.terrain >> 16, normalize(eyeHigh.xyz + input.relative));
    return texturedFragment(ground);
}
#endif

// The textured ground's pre-pass: the ground's normal, and its layers' roughness factors by their rule weights, without
// the textures, the height blend or the snow.
[shader("fragment")]
PrepassOut texturedPrepass(GroundOut input)
{
    float4 rules = rulesNow(input.height, input.slope, input.ruledBefore);
    float roughness = 0.0;
    for (uint i = 0; i < 4; i++)
    {
        roughness += materialAt(rowOf(input.layers, i)).roughness * weightOf(rules, i);
    }

    // Colours in place of weights.
    roughness = isLarge(input.layers) ? 1.0 : roughness;

    return prepassOf(normalize(input.normal), roughness, groundByte(), motionOf(input.now, input.before));
}

// The wireframe Debug View's lines: as bright as lit white ground.
[shader("fragment")]
float4 wireFragment() : SV_Target
{
    return float4(view->light.rgb * (1.0 + view->light.w), 1.0);
}
