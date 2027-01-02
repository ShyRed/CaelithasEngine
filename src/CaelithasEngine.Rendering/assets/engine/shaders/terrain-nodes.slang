// A terrain's Nodes as every draw of them places them: terrain.slang's ground and water.slang's liquid include this
// after instances.slang, so both morph alike and their crossing, the shoreline, holds through every morph.
// TerrainMorph is the CPU mirror of the morph, TerrainPosition of the camera-relative position.

// One drawn Node, in a per-frame-slot ring: TerrainDraw.NodeRecord. Nothing here places a vertex: that comes from the
// sample and the View alone, so Nodes sharing a vertex draw it with the same bits.
struct NodeRecord
{
    float4 morph;        // x: where the morph starts, metres; y: where it ends; z: skirt depth; w: its terrain's index
                         // among the View's, a whole number, which names its TerrainMotion
    uint4 info;          // x: Tile Pool slot; y: where its parent's samples lie, which it morphs into (TerrainMorph.TileCode); z: what the
                         // vertices on its edges and corners do, two bits for each place (morphFactor), and from bit 24 the step between the
                         // rows and columns drawn, 1 or 2 (TerrainGrid); w: 0, or for a Node in a step of its terrain
                         // (TerrainInstance.ChangeTo) from bit 2 how many samples further its changes lie in poolLow, bit 0 for its own
                         // samples and bit 1 for its parent's
    uint4 layers;        // the TerrainMaterial's layers' material rows: Shore, Flat, Slope, Steep. By Surface Class (TerrainMaterial.Classes) those of
                         // the four classes that cover most of the Node, 16 bits each, then the class's number, and from bit 24 whether
                         // grass grows on it, whether it is tinted, whether the Node is a large one, and from bit 27 a tinted one's relief (ClassGrounds)
    float4 sward;        // rgb: TerrainMaterial.Sward, linear; w: 0 for none, 1 for one. By Surface Class the four's colours, packed
    uint4 change;        // with HasStep alone: x: how much of the step is still to come, of 65,535, in this Frame and from bit 16 in the last;
                         // y: where the mixed edge along x ends its morph (TerrainMorph.EdgeCode), from bit 8 the one along y, and from bit 16 what is gone of
                         // its Light Tile at each edge, HasStep or not (terrain.slang, ownLost); z: where
                         // each mixed corner does, a byte each; w: of the ground its Light Tile's code (terrain.slang), of liquid one sees into its
                         // LiquidKind.BackscatterShare in 65,535ths, HasStep or not (water.slang)
};

// One Tile Pool sample, TerrainPosition.Sample: a ground point in the body-fixed frame as whole units (floats) plus
// 16-bit fractions of a unit, and its packed normal. The pool holds it as a uint4 and a uint2 (TilePool).
struct TileSample
{
    float3 high;
    uint normal;
    uint lowXY;          // x in the low half, y in the high half
    uint lowZ;           // z in the low half; in the high half its classes (SurfaceChunk.PackClasses)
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

static const uint Samples = 65;      // SurfaceChunk.Samples
static const uint Stride = 67;       // SurfaceChunk.Stride: the tile's row length, border included
static const uint Quads = 64;
static const uint GridVertices = Samples * Samples;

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

// The index of a Node's own sample (i, j). They are never -1 here (every caller's sample lies in the tile's 65 x 65 grid, the border unread): the
// +1 border would fold into the load's immediate offset and leave a negative 32-bit register offset, which AMD's Windows shader
// compiler zero-extends, so the read lands 4 GiB away (#144). A read of the border must build its index from
// non-negative terms instead, as scatter.slang's third() does.
uint ownIndex(NodeRecord node, int i, int j)
{
    return (node.info.x * Stride * Stride) + uint((j + 1) * int(Stride) + i + 1);
}

// The index of its parent's sample at the same place, i and j even in the grid's steps: every second one of the Node is the parent's next. A Node
// without a parent reads its own.
uint coarserIndex(NodeRecord node, int i, int j)
{
    uint shift = node.info.y & 1u;
    return (node.info.y >> 2) + ((uint(j) >> shift) * Stride) + (uint(i) >> shift);
}

TileSample sampleAt(uint index)
{
    uint4 high = pool[index];
    uint2 low = poolLow[index];
    TileSample s;
    s.high = asfloat(high.xyz);
    s.normal = high.w;
    s.lowXY = low.x;
    s.lowZ = low.y;
    return s;
}

// 1 for a terrain that goes through a step; 0 leaves the code out, as even its test per vertex takes an integrated GPU
// over a millisecond (docs/design/terrain-change.md).
[[vk::constant_id(2)]] const uint HasStep = 0;

// Whether a Node or its parent holds the ground before the step too.
bool changes(NodeRecord node)
{
    return HasStep != 0u && node.info.w != 0u;
}

// How much of the change is still to come, 1 to 0: in this Frame, or the last.
float toCome(NodeRecord node, bool last)
{
    return float(last ? node.change.x >> 16 : node.change.x & 0xFFFFu) * (1.0 / 65535.0);
}

// The change of the sample at an index in a step, of a Node that changes: x: by how many metres the point is higher than before it, float
// bits; y: the normal before, packed. of: 1 for the Node's own samples, 2 for its parent's; those that hold one ground alone are as they were.
uint2 changeAt(NodeRecord node, uint of, uint index, uint normal)
{
    return (node.info.w & of) == 0u ? uint2(0u, normal) : poolLow[(node.info.w >> 2) + index];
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

// The way up at a sample, from the body's centre: enough for the height's colours, and for a height to go along.
float3 upOf(TileSample s)
{
    return normalize(s.high + lowOf(s) * model1.w);
}

// Whether x orders before y by their bits, x first: the same answer from every Node holding both.
bool before(float3 x, float3 y)
{
    uint3 u = asuint(x);
    uint3 w = asuint(y);
    return u.x != w.x ? u.x < w.x : u.y != w.y ? u.y < w.y : u.z < w.z;
}

// A Node's vertex: its sample, the two of its parent's it morphs between, how far it has (k), and where that puts it from
// the eye in body axes, before a skirt drops it.
struct NodeVertex
{
    TileSample own;
    TileSample a;
    TileSample b;
    int i;
    int j;
    uint3 at;            // the indices of own, a and b
    float k;
    float3 p;
    bool skirt;
    float3 higher;       // by how much own, a and b are higher after the step than before, metres: 0 outside one
    float left;          // how much of that is still to come
    TerrainMotion motion; // the last Frame's, where asked for
};

// The motion of the Node's terrain since the last Frame.
TerrainMotion motionOfTerrain(NodeRecord node)
{
    uint at = uint(node.morph.w) * 3u;
    TerrainMotion motion;
    motion.row0 = view->terrainMotion[at];
    motion.row1 = view->terrainMotion[at + 1u];
    motion.row2 = view->terrainMotion[at + 2u];
    return motion;
}

// The morph factor by the unmorphed vertex's distance, unless the vertex lies on an edge or corner that others draw too: then by the rule all
// of them have for it (TerrainMorph.Rules), so they draw it with the same bits. 1: fully, as one of them is coarser; 2: not at all, as one is
// finer; 3: they are of one level and end their morphs elsewhere, so all take the first of those ends.
float morphFactor(NodeRecord node, int i, int j, float3 v)
{
    float k = saturate((length(v) - node.morph.x) / (node.morph.y - node.morph.x));
    uint place = (i == 0 ? 1u : i == int(Quads) ? 2u : 0u) | (j == 0 ? 4u : j == int(Quads) ? 8u : 0u);
    uint rule = (node.info.z >> (2u * place)) & 3u;

    // Only the pipelines with HasStep draw Nodes with the third: in the others this alone, though never
    // true, cost an AMD integrated GPU 0.1 ms a Frame.
    if (HasStep != 0u && rule == 3u)
    {
        uint corner = ((place >> 1) & 1u) | ((place >> 2) & 2u);
        uint code = (place & (place - 1u)) != 0u ? node.change.z >> (8u * corner) : node.change.y >> (place < 4u ? 0u : 8u);
        return saturate(((length(v) / asfloat(((code & 255u) << 20) + 0x3F800000u)) - 0.75) / 0.2475);
    }

    return rule == 0u ? k : float(rule & 1u);
}

// Towards the midpoint of the two samples the parent's grid joins (TerrainMorph.Position). A vertex that
// does not move takes v itself, one that is there the midpoint itself, and the two targets are summed in an order fixed by their bits, not by the Node's
// orientation: a driver may reassociate without NoContraction, so shared vertices must take identical paths.
float3 morphed(float3 v, float3 ra, float3 rb, float k)
{
    float3 first = before(rb, ra) ? rb : ra;
    float3 second = before(rb, ra) ? ra : rb;
    float3 middle = (first + second) * 0.5;
    return k == 0.0 ? v : k == 1.0 ? middle : v + ((middle - v) * k);
}

// last: placed as the last Frame placed it, for the pre-pass's motion. The samples are where the last Frame's eye saw
// them, the eye's move added to each, so the morph takes the distance the last Frame's took; then the last Frame's turn
// into the camera frame's axes and its camera's view. Where nothing moved, the same bits as this Frame's.
NodeVertex nodeVertex(NodeRecord node, uint vertex, bool last)
{
    TerrainMotion motion = {};
    if (last)
    {
        motion = motionOfTerrain(node);
    }

    float3 shift = float3(motion.row0.w, motion.row1.w, motion.row2.w);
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

    NodeVertex place;
    place.at.x = ownIndex(node, i, j);
    TileSample own = sampleAt(place.at.x);
    float3 v = relativeOf(own);
    float3 higher = float3(0.0, 0.0, 0.0);
    float left = 0.0;
    if (changes(node))
    {
        left = toCome(node, last);
        higher.x = asfloat(changeAt(node, 1u, place.at.x, 0u).x);
        v -= upOf(own) * (higher.x * left);
    }

    if (last)
    {
        v += shift;
    }

    float k = morphFactor(node, i, j, v);

    // Every index drawn is a multiple of the grid's step; those odd in steps lie between two of the parent's, the others on one.
    int di = i & int(node.info.z >> 24);
    int dj = j & int(node.info.z >> 24);
    place.at.y = coarserIndex(node, i - di, j - dj);
    place.at.z = coarserIndex(node, i + di, j + dj);
    TileSample a = sampleAt(place.at.y);
    TileSample b = sampleAt(place.at.z);
    float3 ra = relativeOf(a);
    float3 rb = relativeOf(b);
    if (changes(node))
    {
        higher.y = asfloat(changeAt(node, 2u, place.at.y, 0u).x);
        higher.z = asfloat(changeAt(node, 2u, place.at.z, 0u).x);
        ra -= upOf(a) * (higher.y * left);
        rb -= upOf(b) * (higher.z * left);
    }

    if (last)
    {
        ra += shift;
        rb += shift;
    }

    float3 p = morphed(v, ra, rb, k);

    place.own = own;
    place.a = a;
    place.b = b;
    place.i = i;
    place.j = j;
    place.k = k;
    place.p = p;
    place.skirt = skirt;
    place.higher = higher;
    place.left = left;
    place.motion = motion;
    return place;
}

// nodeVertex(node, vertex, true) from the samples now, this Frame's placement, has loaded: the same arithmetic, so the
// same bits, without reading them again. For the pre-pass alone: a pass that places a vertex once has nothing to share.
NodeVertex nodeVertexBefore(NodeRecord node, NodeVertex now)
{
    NodeVertex place = now;
    place.motion = motionOfTerrain(node);
    float3 shift = float3(place.motion.row0.w, place.motion.row1.w, place.motion.row2.w);
    float3 v = relativeOf(now.own);
    float3 ra = relativeOf(now.a);
    float3 rb = relativeOf(now.b);
    if (changes(node))
    {
        place.left = toCome(node, true);
        v -= upOf(now.own) * (now.higher.x * place.left);
        ra -= upOf(now.a) * (now.higher.y * place.left);
        rb -= upOf(now.b) * (now.higher.z * place.left);
    }

    v += shift;
    place.k = morphFactor(node, now.i, now.j, v);
    place.p = morphed(v, ra + shift, rb + shift, place.k);
    return place;
}

// The normals at own, a and b, as they are drawn: in a step on their way from those before it. Own is this level's, a and b the parent's,
// which a morph leads to.
void normalsOf(NodeRecord node, NodeVertex place, out float3 own, out float3 a, out float3 b)
{
    normalsOfOne(node, place, false, own, a, b);
    if (changes(node))
    {
        float3 ownBefore;
        float3 aBefore;
        float3 bBefore;
        normalsOfOne(node, place, true, ownBefore, aBefore, bBefore);
        own = normalize(lerp(own, ownBefore, place.left));
        a = normalize(lerp(a, aBefore, place.left));
        b = normalize(lerp(b, bBefore, place.left));
    }
}

// The same of the ground after the step, or before it.
void normalsOfOne(NodeRecord node, NodeVertex place, bool isBefore, out float3 own, out float3 a, out float3 b)
{
    uint3 packed = uint3(place.own.normal, place.a.normal, place.b.normal);
    if (isBefore)
    {
        packed.x = changeAt(node, 1u, place.at.x, packed.x).y;
        packed.y = changeAt(node, 2u, place.at.y, packed.y).y;
        packed.z = changeAt(node, 2u, place.at.z, packed.z).y;
    }

    own = decodeNormal(packed.x);
    a = decodeNormal(packed.y);
    b = decodeNormal(packed.z);
}

// A placed point's clip position, in this Frame or as the last saw it, and the point in view axes. A cascade's origin
// moves the point from the camera to the cascade's centre after the morph, which the camera's distance set.
float4 placedClip(TerrainMotion motion, float3 p, bool last, out float3 viewPosition)
{
    if (last)
    {
        float3 was = float3(dot(motion.row0.xyz, p), dot(motion.row1.xyz, p), dot(motion.row2.xyz, p)) + view->origin.xyz;
        viewPosition = toViewOf(poseBefore(view), was);
        return jittered(view, clipWith(view->previousProjection, view->depth, viewPosition));
    }

    viewPosition = toView(turned(p) + view->origin.xyz);
    return jittered(view, clipOf(viewPosition));
}

// Whether the camera, the eye, the body's turn and the ground itself are the same bits as in the last Frame (sameBits).
bool terrainStill(NodeRecord node)
{
    uint at = uint(node.morph.w) * 3u;
    float4 row0 = view->terrainMotion[at];
    float4 row1 = view->terrainMotion[at + 1u];
    float4 row2 = view->terrainMotion[at + 2u];
    return poseStill(view, false) && sameBits(float4(row0.xyz, 0.0), float4(model0.xyz, 0.0))
        && sameBits(float4(row1.xyz, 0.0), float4(model1.xyz, 0.0)) && sameBits(float4(row2.xyz, 0.0), float4(model2.xyz, 0.0))
        && all(asuint(float3(row0.w, row1.w, row2.w)) == 0u) && (!changes(node) || node.change.x >> 16 == (node.change.x & 0xFFFFu));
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
