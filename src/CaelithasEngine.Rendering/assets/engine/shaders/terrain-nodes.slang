// A terrain's Nodes as every draw of them places them: terrain.slang's ground and water.slang's liquid include this
// after instances.slang, so both morph alike and their crossing, the shoreline, holds through every morph.
// TerrainMorph is the CPU mirror of the morph, TerrainPosition of the camera-relative position.

// One drawn Node, in a per-frame-slot ring: TerrainDraw.NodeRecord. Nothing here places a vertex: that comes from the
// sample and the View alone, so Nodes sharing a vertex draw it with the same bits.
struct NodeRecord
{
    float4 morph;        // x: where the morph starts, metres; y: where it ends; z: skirt depth; w: its terrain's index
                         // among the View's, a whole number, which names its TerrainMotion
    uint4 info;          // x: Tile Pool slot; y: edges facing a coarser Node, from bit 4 those facing finer Nodes, its mixed
                         // edges (SelectedNode.MixedEdges) in both, and from bit 8 where the mixed one along x ends its
                         // morph (TerrainMorph.EdgeCode); z:
                         // 0, or where its slot's changes start in poolLow, for a Node that holds the ground before and
                         // after the step its terrain goes through (TerrainInstance.ChangeTo); w: the step between the
                         // rows and columns drawn, 1 or 2 (TerrainGrid), and from bit 8 where the mixed one along y ends. The upper halves of w and y: how much of that
                         // change is still to come, of 65,535, in this Frame and in the last
    uint4 layers;        // the TerrainMaterial's layers' material rows: Shore, Flat, Slope, Steep
    float4 sward;        // rgb: TerrainMaterial.Sward or Tint, linear; w: 0 for neither, 1 for the sward, 2 for the tint,
                         // and 4 more without snow or 8 more with snow at every height
};

// One Tile Pool sample, TerrainPosition.Sample: a ground point in the body-fixed frame as whole units (floats) plus
// 16-bit fractions of a unit, and its packed normal. The pool holds it as a uint4 and a uint2 (TilePool).
struct TileSample
{
    float3 high;
    uint normal;
    uint lowXY;          // x in the low half, y in the high half
    uint lowZ;           // z in the low half; in the high half the way to the coarser level's normal (turnedNormal)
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

// The packed normal the next coarser level has at a sample both share, TerrainPosition.Turned: each half of the octahedral pair moves by the
// square of eight bits with its sign, 0 where a level's normals are the ground's own. In the southern half the pair is folded over, so it is
// folded back before and again after.
int2 foldedNormal(int2 pair)
{
    return (32767 - abs(pair.yx)) * int2(pair.x < 0 ? -1 : 1, pair.y < 0 ? -1 : 1);
}

uint turnedNormal(uint packed, uint lowZ)
{
    int2 root = int2(int(lowZ << 8) >> 24, int(lowZ) >> 24);
    if (all(root == 0))
    {
        return packed;
    }

    int2 own = int2(int(packed << 16) >> 16, int(packed) >> 16);
    bool isSouthern = abs(own.x) + abs(own.y) > 32767;
    own = isSouthern ? foldedNormal(own) : own;
    int2 to = clamp(own + (root * abs(root)), -32767, 32767);
    to = isSouthern ? foldedNormal(to) : to;
    return (uint(to.x) & 0xFFFFu) | (uint(to.y) << 16);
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

// 1 for a terrain that goes through a step; 0 leaves the code out, as even its test per vertex takes an integrated GPU
// over a millisecond (docs/design/terrain-change.md).
[[vk::constant_id(2)]] const uint HasStep = 0;

// Whether a Node holds the ground before the step too.
bool changes(NodeRecord node)
{
    return HasStep != 0u && node.info.z != 0u;
}

// How much of the change is still to come, 1 to 0: in this Frame, or the last.
float toCome(NodeRecord node, bool last)
{
    return float((last ? node.info.y : node.info.w) >> 16) * (1.0 / 65535.0);
}

// A sample's change in a step, of a Node with info.z: x: by how many metres the point is higher than before it, float
// bits; y: the normal before, packed.
uint2 changeAt(NodeRecord node, int i, int j)
{
    return poolLow[node.info.z + uint((j + 1) * int(Stride) + i + 1)];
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

// A Node's vertex: its sample, the two even samples it morphs between, how far it has (k), and where that puts it from
// the eye in body axes, before a skirt drops it.
struct NodeVertex
{
    TileSample own;
    TileSample a;
    TileSample b;
    int i;
    int j;
    int di;              // the grid's step where i is odd in steps, else 0, and dj j: a and b are the samples at
                         // (i - di, j - dj) and (i + di, j + dj)
    int dj;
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

// The morph factor by the unmorphed vertex's distance, then the edge rules: odd vertices facing a coarser Node snap
// fully, those facing finer Nodes stay (TerrainMorph.EdgeFactor). An edge facing a Node of the same level that ends its
// morph elsewhere takes the one end both Nodes were given, on both sides, so the two draw it with the same bits.
float morphFactor(NodeRecord node, int i, int j, float3 v)
{
    float k = saturate((length(v) - node.morph.x) / (node.morph.y - node.morph.x));
    uint edge = i == 0 ? 1u : i == int(Quads) ? 2u : j == 0 ? 4u : j == int(Quads) ? 8u : 0u;

    // Both at once is a mixed edge. Only the pipelines with HasStep draw Nodes with one: in the others this alone, though never
    // true, cost an AMD integrated GPU 0.1 ms a Frame.
    if (HasStep != 0u && (node.info.y & edge) != 0 && (node.info.y & (edge << 4)) != 0)
    {
        uint code = ((edge < 4u ? node.info.y : node.info.w) >> 8) & 255u;
        return saturate(((length(v) / asfloat((code << 20) + 0x3F800000u)) - 0.75) / 0.2475);
    }

    return (node.info.y & edge) != 0 ? 1.0 : (node.info.y & (edge << 4)) != 0 ? 0.0 : k;
}

// Towards the midpoint of the two even vertices the coarser grid joins (TerrainMorph.Position). A vertex that
// does not move takes v itself, and the two targets are summed in an order fixed by their bits, not by the Node's
// orientation: a driver may reassociate without NoContraction, so shared vertices must take identical paths.
float3 morphed(float3 v, float3 ra, float3 rb, int di, int dj, float k)
{
    float3 first = before(rb, ra) ? rb : ra;
    float3 second = before(rb, ra) ? ra : rb;
    float3 middle = (first + second) * 0.5;
    return (di | dj) == 0 || k == 0.0 ? v : v + ((middle - v) * k);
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
    float3 higher = float3(0.0, 0.0, 0.0);
    float left = 0.0;
    if (changes(node))
    {
        left = toCome(node, last);
        higher.x = asfloat(changeAt(node, i, j).x);
        v -= upOf(own) * (higher.x * left);
    }

    if (last)
    {
        v += shift;
    }

    float k = morphFactor(node, i, j, v);

    // Every index drawn is a multiple of the grid's step; those odd in steps morph. The bits of info.w from 8 on meet no index.
    int di = i & int(node.info.w);
    int dj = j & int(node.info.w);
    TileSample a = sampleAt(tile, i - di, j - dj);
    TileSample b = sampleAt(tile, i + di, j + dj);
    float3 ra = relativeOf(a);
    float3 rb = relativeOf(b);
    if (changes(node))
    {
        higher.y = asfloat(changeAt(node, i - di, j - dj).x);
        higher.z = asfloat(changeAt(node, i + di, j + dj).x);
        ra -= upOf(a) * (higher.y * left);
        rb -= upOf(b) * (higher.z * left);
    }

    if (last)
    {
        ra += shift;
        rb += shift;
    }

    float3 p = morphed(v, ra, rb, di, dj, k);

    NodeVertex place;
    place.own = own;
    place.a = a;
    place.b = b;
    place.i = i;
    place.j = j;
    place.di = di;
    place.dj = dj;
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
    place.p = morphed(v, ra + shift, rb + shift, now.di, now.dj, place.k);
    return place;
}

// The normals at own, a and b, as they are drawn: in a step on their way from those before it. Own is this level's, a and b the coarser one's,
// which a morph leads to: a vertex both levels have is its own a and b.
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
    uint3 packed = uint3(place.own.normal, turnedNormal(place.a.normal, place.a.lowZ), turnedNormal(place.b.normal, place.b.lowZ));
    if (isBefore)
    {
        packed.x = changeAt(node, place.i, place.j).y;
        packed.y = changeAt(node, place.i - place.di, place.j - place.dj).y;
        packed.z = changeAt(node, place.i + place.di, place.j + place.dj).y;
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
        && all(asuint(float3(row0.w, row1.w, row2.w)) == 0u) && (!changes(node) || node.info.y >> 16 == node.info.w >> 16);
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
