// Grass blades (CaelithasEngine.Rendering.Views.GrassDraw): every Frame, per View, from each Node's Grass Field.
// Compute first: the tile pass keeps the tiles in view and in reach, each a quad of the Node's Surface Chunk, and lists
// the candidates whose stratified roll can pass at its nearest point, sixteen to a work item; the blade pass places
// each candidate and appends the kept ones to a near or a far list, and the seeds of its flower heads and fallen leaves
// to two lists of cards; two one-thread fix-ups write the indirect dispatch and the four counted indirect draws, and the
// card pass finishes the kept cards in whole waves. Then the draws: a blade is a cubic Bezier of 15 vertices near or 7 far,
// placed from its record in the vertex shader, into the depth pre-pass with its motion and then shaded where its depth
// is EQUAL. BladePlacement is the CPU twin of the placement. docs/design/foliage.md and
// docs/research/nature-grass-blades.md give the reasons.

#include "instances.slang"
#include "shadows.slang"
#include "hiz-test.slang"
#include "wind.slang"
#include "gust-map.slang"
import shading;
#include "ambient.slang"
#include "materials.slang"

extern struct ShadingModel : IShadingModel;

[[vk::constant_id(0)]] const uint Preset = 0;

static const uint Quads = 64;             // SurfaceChunk.Quads: tiles along a Node's side
static const uint Samples = 65;           // ground points along a side
static const uint FieldSide = 257;        // GrassField.Side
static const uint TileTexels = 4;         // GrassField.TexelsPerQuad
static const uint ItemCandidates = 16;    // candidates per work item
static const uint MaxCandidates = 1024;   // BladePlacement.MaxCandidates
static const float HeightStep = 1.0 / 127.5;

// Clumps: their grid in metres. Kinds (the Grass Field's: meadow, wet, dry, woodland): linear base colour, inside N5a's
// leaf ranges and lighter for the dry kind, and base width in metres, two to three times the floras' blades
// (docs/research/nature-grass-blades.md).
static const float ClumpCell = 0.6;

// Root darkening: the light at a blade's root in a full sward, about exp(-0.5 LAI) with scattered light added
// (docs/research/nature-meadow-ground.md); past the knee it eases back to N6b's flat 0.8 by the far distance, so far
// roots do not read as dark spots (Ghost of Tsushima's lesson).
static const float RootFull = 0.55;
static const float RootFar = 0.8;

// The light at the root of a blade standing in a sward of this density (0 to 1) at this distance from the eye, with
// the View's distances (Rho0, Full, Knee, Far).
float rootLight(float density, float distance, float4 distances)
{
    float near = lerp(1.0, RootFull, saturate(density));
    return lerp(near, RootFar, smoothstep(distances.z, distances.w, distance));
}

// The share of the contact shadow a blade receives (see bladeFragment).
static const float BladeContact = 0.5;
static const float3 KindColors[4] = { float3(0.105, 0.185, 0.033), float3(0.076, 0.170, 0.045), float3(0.190, 0.180, 0.065), float3(0.064, 0.132, 0.033) };
static const float KindWidths[4] = { 0.008, 0.010, 0.006, 0.009 };

// Cards: a flower's head on its stem, or a fallen leaf lying flat, each one instance of CardVertices. Kinds 0 to 3 are
// the Grass Field's flower kinds (daisy, buttercup, campion, dandelion, FlowerHeadRecipe.DefaultHeads), 4 and 5 the
// fallen leaves. Their colours stand in until the head atlas arrives, and their sizes are the heads' diameters and the
// leaves' lengths in metres (docs/research/nature-meadow-ground.md).
static const uint CardKinds = 6;
static const float3 CardColors[6] = { float3(0.76, 0.74, 0.62), float3(0.66, 0.46, 0.03), float3(0.74, 0.18, 0.36), float3(0.70, 0.45, 0.03), float3(0.40, 0.25, 0.11), float3(0.52, 0.42, 0.14) };
static const float CardSizes[6] = { 0.040, 0.024, 0.022, 0.032, 0.070, 0.050 };
static const float StemWidth = 0.003;
// A head's stem thins out over its last metre to StemFar, past which the head floats on the sward alone (the
// maintainer: "Keep the density, drop the stems beyond 10 m"): a pixel-wide stem far off drew a field of sticks.
static const float StemFar = 10.0;

// No atlas yet: cards draw their flat colours.
static const uint AtlasNone = 0xFFFFFFFFu;

// The atlas's cells along a side (FlowerHeadRecipe.SideFor of 6) and their inset against bleeding at low mips.
static const float AtlasCells = 4.0;
static const float AtlasInset = 1.0 / 128.0;

// Under this many pixels across, a card draws a flat disc or ellipse: the atlas's cut-out would erode in its mips.
static const float AtlasPixels = 4.0;

// The head atlas's cells after the four open heads and the two leaves: each head half open, then in bud
// (FlowerHeadRecipe.CellsFor), at these shares of its open size. Of 256 heads, those under the first number are open and
// those under the second half open.
static const uint StateCells = 6;
static const float StateSizes[3] = { 1.0, 0.62, 0.36 };
static const float ClosedCells = 0.9 / 0.7; // FlowerHeadGenerator's Fill over its ClosedFill: they fill less of their cells
static const float ClosedRadius2 = 1.0 / (ClosedCells * ClosedCells);
static const uint2 StateShares = uint2(225, 245);

// A bud too small for the atlas: its sepals' colour with a little of the petals', shaded as the atlas's is.
static const float3 BudColor = float3(0.13, 0.15, 0.04);

// Near heads stand as they grew: each its own tilt and state. From the first distance to the second, in metres, they turn
// to face the camera halfway and open, so that a drift's cover and colour from afar don't change.
static const float2 OwnTilt = float2(5.0, 12.0);

// How a head's face bends from its middle to its rim, by kind: over 0 a cup, under 0 a dome.
static const float HeadCups[4] = { 0.2, 0.9, 0.3, -0.6 };

// A head's mean radius in metres, for the flower cover the blades and the ground carry past the heads.
static const float HeadRadius = 0.015;

// One resident Node in this View (GrassDraw.NodeRecord), 64 bytes. Read its fields through its pointer and never copy it whole: AMD's compiler has
// hung a GPU over the load of a whole struct that holds addresses (docs/plans/amd-safe-shaders.md). Each address is taken once, before any branch.
struct GrassNode
{
    uint2* field;        // its Grass Field: FieldSide squared texels, two words each
    float4* ground;      // its drawn ground points, Samples squared, in its axes
    uint hash;           // seeds its candidates (BladePlacement.Hash)
    uint group;          // its row in the View's GroupView table, this Frame's and the last's
    float2 place;        // its origin on the Interaction Field's map, texels from its corner (InteractionField.PlaceOf)
    float4 up;           // xyz: the Node's up in its own axes; w: its arrival, 0 to 1, which grows its blades in
    float4 east;         // xyz: the axis a facing of 0 points along; w: unused
};

// One work item of the tile pass: up to ItemCandidates candidates of one tile.
struct Item
{
    uint node;           // the Node's row in nodes
    uint tile;           // y * Quads + x
    uint first;          // its first candidate
    uint candidates;     // the tile's candidates, N
};

// One kept blade, 48 bytes (GrassDraw.BladeBytes; the probe reads its root and Node).
struct Blade
{
    float3 root;         // in the Node's axes, metres from its origin
    uint node;           // low 16 bits: the Node's row; bits 16 and 17: its kind
    uint size;           // height, metres, low half; base width, metres, high half
    uint fade;           // its roll's headroom over the share, low half; its sun visibility, high half
    uint push;           // how far the wind bends it this Frame, along the Node's east, low half, and its north (packPush)
    uint shape;          // facing in bits 0 to 9 (1024ths of a turn), lean 10 to 17, curl 18 to 24, twist 25 to 31
    uint color;          // linear RGB 8 bits each, then its phase in the top 8 bits
    uint shade;          // low half: the light its root gets, 0 to 1, by the sward's density around it (bladeFragment); high
                         // half: how much less it was pushed in the last Frame, a byte each way
    uint press;          // how far contacts press it down this Frame, 0 to 1, low half; the last Frame's, high half
    uint lay;            // while press is 0, where it stands: its tile, and Folded where the tile's other triangle holds it.
                         // Else the way it is pressed (grassPress), this Frame's in the low half and the last's in the
                         // high: bits 0 to 8 its direction (512ths of a turn from the Node's east), 9 to 15 how it climbs
                         // with the ground
};

// One View's grass (GrassDraw.Push): compute and draws read the same block.
// One View's grass settings for one Frame (GrassDraw.ViewRecord), in a per-frame-slot buffer.
struct GrassView
{
    float4 distances;    // BladeDistances: x Rho0, y Full, z Knee, w Far
    float4 planes;       // the frustum's side planes in view axes, as cull.slang's
    float4 wind;         // xy: the gust field's offset this Frame, zw the last's, in cells
    float4 windAxes;     // xyz: the field's x axis in frame axes; w: cells per metre
    float4 windAxisY;    // xyz: its y axis in frame axes; w: the camera's place on the field's x this Frame, cells
    float4 windCamera;   // x: the camera's place on y this Frame; z, w: on x and y the last Frame, cells
    float4 cards;        // CardDistances: x flower heads per m² at a full flowers byte, y fallen leaves per m² at full
                         // litter on bare ground, z the heads' far distance, w the leaves'
    uint4 atlas;         // x: the flower head atlas's row in the material table, or AtlasNone while it has none; y: 1 while layBefore holds
                         // the last Frame's field; z: 1 while the game hands in its air, for gusts
    float4 layEast;      // the Interaction Field's x axis in body-fixed axes; w: its texels a metre
    float4 layNorth;     // its y axis
    int4 layShift;       // xy: a texel's place in its buffers less its place on the map; zw: the texels the map's centre
                         // moved since the last field
    int4 layLive;        // the rectangle of the map this Frame's field was written in: xy its first texel, zw past its last;
                         // all grass outside stands
    int4 layLiveBefore;  // the last field's, on its own map
    uint2* layNow;       // this Frame's Interaction Field (grass-interaction.slang); no press pass reads it while no grass is pressed
    uint2* layBefore;    // the last Frame's; read only while atlas.y is 1
};

// One View's grass (GrassDraw.Push): compute and draws read the same block.
[[vk::push_constant]] cbuffer Grass
{
    ViewConstants* view;
    GroupView* groups;   // this View's, this Frame's; the last Frame's are view->previousGroups
    GrassNode* nodes;
    Item* items;
    Blade* blades;       // near list from 0, far list from farFirst, stemmed heads from stemmedFirst, quad cards from quadFirst
    uint* counts;        // 0 items, 1 near, 2 far, 3 overflow, then the dispatch (4 to 6), 7 the commands of each draw call
                         // (2, GrassDraw.DrawPair), the two blade draws (8 to 17),
                         // 18 stemmed heads and their draw (19 to 23), 24 quad cards and theirs (25 to 29), then the press pass's
                         // dispatch (30 to 32)
    GrassView* settings;
    uint nodeCount;
    uint nearCapacity;
    uint farCapacity;
    uint farFirst;
    uint2 area;          // the View's size in pixels
    uint levels;         // its Hi-Z pyramid's levels
    uint itemCapacity;
    uint stemmedCapacity;
    uint stemmedFirst;
    uint quadCapacity;
    uint quadFirst;
    // The gusts round the camera this Frame and the last (gust-map.slang), zeros while atlas.z is 0. Here and not in GrassView: AMD's
    // compiler gets an address wrong that a shader takes from a row (#597).
    GustHeader* gusts;
    uint2* gustTexels;
};

// The View's Hi-Z pyramid, which the tile pass tests against (cull.slang's).
// Set 2, as materials.slang's textures take set 0 for the cards (GrassDraw's layout).
[[vk::binding(0, 2)]] Texture2D<float> pyramid;

// BladePlacement.Hash and Unit.
uint bladeHash(uint a, uint b)
{
    uint state = ((a ^ (b * 0x9E3779B9u)) * 747796405u) + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}

float unitOf(uint h)
{
    return float(h >> 8u) * (1.0 / 16777216.0);
}

// BladeDistances.Share.
float shareAt(float d)
{
    float full = settings->distances.y;
    float knee = settings->distances.z;
    float far = settings->distances.w;
    float ring = full / max(d, 1e-6);
    float past = (full / knee) * (knee / max(d, 1e-6)) * (knee / max(d, 1e-6));
    return d <= full ? 1.0 : d <= knee ? ring : d <= far ? past : 0.0;
}

float3 groundAt(float4* ground, uint i, uint j)
{
    return ground[(j * Samples) + i].xyz;
}

// BladePlacement.OnGround.
float3 onGround(float4* ground, uint x, uint y, float u, float v)
{
    float3 p00 = groundAt(ground, x, y);
    float3 p10 = groundAt(ground, x + 1, y);
    float3 p01 = groundAt(ground, x, y + 1);
    float3 p11 = groundAt(ground, x + 1, y + 1);
    return u >= v ? p00 + ((p10 - p00) * u) + ((p11 - p10) * v) : p00 + ((p11 - p01) * u) + ((p01 - p00) * v);
}

// A point in a Node's axes, camera-relative in the frame's axes, as mesh.slang places an instance's origin.
float3 relativeOf(GroupView g, float3 p)
{
    precise float3 r = (g.high.xyz + turn(g, p)) + g.low.xyz;
    return r;
}

float3 toView(float3 r)
{
    return float3(dot(view->view0.xyz, r), dot(view->view1.xyz, r), dot(view->view2.xyz, r));
}

// ---------------------------------------------------------------------------------------------------------------------
// The tile pass: one thread per tile of every Node.

[shader("compute")]
[numthreads(64, 1, 1)]
void grassTiles(uint3 id : SV_DispatchThreadID)
{
    uint node = id.x / (Quads * Quads);
    uint tile = id.x % (Quads * Quads);
    bool valid = node < nodeCount;
    GrassNode* n = &nodes[valid ? node : 0];
    float4* ground = n->ground;
    GroupView g = groups[n->group & IndexMask];
    uint x = tile % Quads;
    uint y = tile / Quads;

    // The quad's corners from the camera, its box in frame axes, and its sphere grown by the tallest blade.
    float3 c00 = relativeOf(g, groundAt(ground, x, y));
    float3 c10 = relativeOf(g, groundAt(ground, x + 1, y));
    float3 c01 = relativeOf(g, groundAt(ground, x, y + 1));
    float3 c11 = relativeOf(g, groundAt(ground, x + 1, y + 1));
    float3 low = min(min(c00, c10), min(c01, c11));
    float3 high = max(max(c00, c10), max(c01, c11));
    float nearest = length(max(max(low, -high), float3(0.0)));
    float3 centre = (low + high) * 0.5;
    // Grown by the tallest blade a field holds (2 m) times the clump and blade jitter's most (1.25 x 1.2).
    float radius = (length(high - low) * 0.5) + 3.0;
    float3 v = toView(centre);
    bool outside = v.z - radius >= -view->projection.z
        || (v.x * settings->planes.x) + (v.z * settings->planes.y) > radius
        || (-v.x * settings->planes.x) + (v.z * settings->planes.y) > radius
        || (v.y * settings->planes.z) + (v.z * settings->planes.w) > radius
        || (-v.y * settings->planes.z) + (v.z * settings->planes.w) > radius;
    bool hidden = !outside && occludedBy(pyramid, view->projection, area, levels, v, radius);

    // BladePlacement.Candidates and Visited.
    // From the Node-local corners, as the twin counts them: camera-relative ones would round differently as it moves.
    float3 g00 = groundAt(ground, x, y);
    float3 g10 = groundAt(ground, x + 1, y);
    float3 g01 = groundAt(ground, x, y + 1);
    float3 g11 = groundAt(ground, x + 1, y + 1);
    float area2 = (0.5 * length(cross(g10 - g00, g11 - g00))) + (0.5 * length(cross(g11 - g00, g01 - g00)));
    uint candidates = clamp(uint(round(settings->distances.x * area2)), 1u, MaxCandidates);
    uint visited = min(candidates, uint(ceil((float(candidates) * shareAt(nearest)) + 1e-3)));
    bool keep = valid && !outside && !hidden && visited > 0 && nearest < settings->distances.w;
    uint itemsHere = keep ? (visited + ItemCandidates - 1) / ItemCandidates : 0;
    uint first;
    InterlockedAdd(counts[0], itemsHere, first);
    for (uint k = 0; k < itemsHere; k++)
    {
        if (first + k >= itemCapacity)
        {
            counts[3] = 1;
            continue;
        }

        Item item;
        item.node = node;
        item.tile = tile;
        item.first = k * ItemCandidates;
        item.candidates = (candidates & 0xFFFFu) | (visited << 16);
        items[first + k] = item;
    }
}

// The dispatch for the blade pass: four items a workgroup.
[shader("compute")]
[numthreads(1, 1, 1)]
void grassDispatch()
{
    counts[4] = (min(counts[0], itemCapacity) + 3) / 4;
    counts[5] = 1;
    counts[6] = 1;
}

// ---------------------------------------------------------------------------------------------------------------------
// The blade pass: sixteen threads per item, one per candidate.

// Two values in [0, range] as 16-bit fixed point: no 16-bit types, so no Float16 or Int16 capability.
float2 unpackPair(uint h, float2 range)
{
    return float2(float(h & 0xFFFFu), float(h >> 16u)) * (range / 65535.0);
}

uint packPair(float a, float b, float2 range)
{
    float2 q = round(saturate(float2(a, b) / range) * 65535.0);
    return uint(q.x) | (uint(q.y) << 16u);
}

// The packed fields' ranges: height and width in metres, the roll's headroom, the gusts.
static const float2 SizeRange = float2(2.0, 0.25);
static const float2 FadeRange = float2(1.0, 1.0);

// How far the wind bends grass: the way its tips go for each 1 of their height, level. A bend of 1 lies flat.
static const float PushRange = 4.0;       // of this Frame's, in a snorm half
static const float PushStep = 0.25;       // of what it changed since the last, in a snorm byte
static const float PushPerSpeed = 0.054;  // for each m/s at 5 m, where the gust map is read: 7 m/s at 10 m bend it by 0.33

// The small waves that run over a meadow, on top of the map's gusts, whose eddies end at 16 m: as large as the wind at the
// place lets them. Whole cells in the map's window, so they wrap with it.
static const float Waves = 0.36;
static const uint WaveCells = 80u;        // of 6.4 m

// Periodic value noise over so many cells, two octaves, from 0 to 1.
float gustNoise(float2 p, uint cells)
{
    float sum = 0.0;
    float weight = 0.0;
    float scale = 1.0;
    float amplitude = 1.0;
    for (uint octave = 0; octave < 2; octave++)
    {
        float2 q = p * scale;
        float2 i = floor(q);
        float2 f = q - i;
        float2 s = f * f * (3.0 - (2.0 * f));
        int period = int(cells * uint(scale));
        uint2 a = uint2(((int2(i) % period) + period) % period);
        uint2 b = (a + 1u) % uint(period);
        float h00 = unitOf(bladeHash(bladeHash(a.x, a.y), octave));
        float h10 = unitOf(bladeHash(bladeHash(b.x, a.y), octave));
        float h01 = unitOf(bladeHash(bladeHash(a.x, b.y), octave));
        float h11 = unitOf(bladeHash(bladeHash(b.x, b.y), octave));
        sum += amplitude * lerp(lerp(h00, h10, s.x), lerp(h01, h11, s.x), s.y);
        weight += amplitude;
        scale *= 2.0;
        amplitude *= 0.5;
    }

    return sum / weight;
}

// The gust at a camera-relative point (frame axes): this Frame's field, or the last's with before.
float gustAt(float3 r, bool before)
{
    float2 camera = before ? settings->windCamera.zw : float2(settings->windAxisY.w, settings->windCamera.x);
    float2 offset = before ? settings->wind.zw : settings->wind.xy;
    float2 p = float2(dot(r, settings->windAxes.xyz), dot(r, settings->windAxisY.xyz)) * settings->windAxes.w;
    return gustNoise(p + camera - offset, 64u);
}

// The small waves at a camera-relative point, about 0. They lie still in the frames that the two patterns of gusts drift in, so
// they never jump, however the wind turns.
float wavesOf(float4 axisX, float4 axisY, float4 place, float3 r)
{
    float2 cells = (place.xy + (float2(dot(r, axisX.xyz), dot(r, axisY.xyz)) / GustCell)) * (float(WaveCells) / float(GustSide));
    return axisX.w * ((2.0 * gustNoise(cells, WaveCells)) - 1.0);
}

// Of this Frame's header (0) or the last's, which follows it (1).
float wavesAt(uint which, float3 r)
{
    return wavesOf(gusts[which].old.axisX, gusts[which].old.axisY, gusts[which].old.place, r)
        + wavesOf(gusts[which].next.axisX, gusts[which].next.axisY, gusts[which].next.place, r);
}

// How far the wind bends grass whose root is at a camera-relative point, in frame axes, this Frame and the last: by the gust map where
// the game hands in its air, else by the one wind of the Views with a noise that travels along it.
void pushAt(float3 r, float3 rBefore, out float3 now, out float3 last)
{
    if (settings->atlas.z != 0u)
    {
        // The map's own gusts change too slowly to matter to a Frame's motion.
        float3 push = PushPerSpeed * (gusts->mean.xyz + gustAt(gusts, gustTexels, r));
        now = push * (1.0 + (Waves * wavesAt(0u, r)));
        last = push * (1.0 + (Waves * wavesAt(1u, rBefore)));
    }
    else
    {
        now = view->wind.xyz * (0.25 + (0.45 * gustAt(r, false)));
        last = view->previousWind.xyz * (0.25 + (0.45 * gustAt(rBefore, true)));
    }
}

// Both as a Blade keeps them, push and shade, along the Node's east and north in frame axes, with the light at the root.
uint2 packPush(float3 east, float3 north, float3 now, float3 last, float light)
{
    float2 push = float2(dot(now, east), dot(now, north));
    float2 less = push - float2(dot(last, east), dot(last, north));
    int2 p = int2(round(clamp(push / PushRange, -1.0, 1.0) * 32767.0));
    int2 l = int2(round(clamp(less / PushStep, -1.0, 1.0) * 127.0));
    return uint2(
        (uint(p.x) & 0xFFFFu) | (uint(p.y) << 16u),
        uint((saturate(light) * 65535.0) + 0.5) | ((uint(l.x) & 0xFFu) << 16u) | ((uint(l.y) & 0xFFu) << 24u));
}

float2 pushOf(uint pushed, uint shade, bool before)
{
    float2 push = float2(int2(int(pushed << 16u) >> 16, int(pushed) >> 16)) * (PushRange / 32767.0);
    float2 less = float2(int2(int(shade << 8u) >> 24, int(shade) >> 24)) * (PushStep / 127.0);
    return before ? push - less : push;
}

// The Interaction Field: InteractionLattice.Side, and the texels over which it fades out at its edge.
static const int LaySide = 512;
static const float LayEdge = 32.0;

// How untidily trampled grass lies along the way it was pressed: the most a blade's own seed turns it aside, radians, though most turn far less; the share of the press
// it may escape; and how long it stays down while the field rises, so that some rise before the rest and some after.
static const float LayTurn = 0.45;
static const float PressEscape = 0.3;
static const float2 PressStay = float2(1.2, 2.6);
static const float LayClimb = 1.5;

// Blade.lay's flag for a root in its tile's second triangle, v over u (onGround).
static const uint Folded = 0x80000000u;

// The field at a place on the map, bilinear: xy, the lay times the press; z, the press.
float3 fieldAt(uint2* field, float2 place, int2 shift, int4 live)
{
    float2 inside = min(place, float(LaySide) - place);
    float edge = saturate(min(inside.x, inside.y) / LayEdge);
    float3 sum = float3(0.0, 0.0, 0.0);
    if (edge > 0.0 && all(place >= float2(live.xy) + 0.5) && all(place <= float2(live.zw) - 0.5))
    {
        float2 q = place - 0.5;
        float2 low = floor(q);
        float2 f = q - low;
        int2 at = int2(low) + shift;
        for (int k = 0; k < 4; k++)
        {
            int2 o = int2(k & 1, k >> 1);
            int2 t = (at + o) & (LaySide - 1);
            uint2 word = field[(uint(t.y) * uint(LaySide)) + uint(t.x)];
            float2 share = lerp(1.0 - f, f, float2(o));
            float press = asfloat(word.y) * (share.x * share.y);
            float2 lay = float2(float(int(word.x << 16u) >> 16), float(int(word.x) >> 16)) * (1.0 / 32767.0);
            sum += float3(lay * press, press);
        }
    }

    return sum * edge;
}

// The lay of a blade or stem as Blade.lay packs it: the field's, turned by aside (its cosine and sine), along the
// ground's triangle. Its facing only stands in where the field has no way: blades of a clump share theirs, so whole clumps
// would lie aside together and part from the next.
uint packLay(float3 field, float2 facing, float2 aside, float2 east2, float2 north2, float2 climb)
{
    float2 lay = field.xy / max(field.z, 1e-6);
    float2 own = float2(dot(lay, east2), dot(lay, north2));
    float size = length(own);
    own = size > 1e-3 ? own / size : facing;
    own = float2((own.x * aside.x) - (own.y * aside.y), (own.x * aside.y) + (own.y * aside.x));
    uint angle = uint(int(round(atan2(own.y, own.x) * (512.0 / 6.28318530718)))) & 0x1FFu;
    float slope = clamp(dot(own, climb), -LayClimb, LayClimb);
    return angle | (uint(round(((slope / LayClimb) * 63.0) + 63.0)) << 9u);
}

// What contacts do to a blade or stem at a root, for Blade.press and Blade.lay: where none pressed, lay, which it has as it stands.
uint2 pressedAt(GrassNode* n, uint lay, float3 root, uint shape)
{
    float4* ground = n->ground;
    float2 place = n->place + (float2(dot(root, settings->layEast.xyz), dot(root, settings->layNorth.xyz)) * settings->layEast.w);
    float3 now = fieldAt(settings->layNow, place, settings->layShift.xy, settings->layLive);
    float3 before = float3(0.0, 0.0, 0.0);
    if (settings->atlas.y != 0u)
    {
        // The last map's centre: a texel's place in the buffers is the same, only its place on the map moved.
        before = fieldAt(settings->layBefore, place + float2(settings->layShift.zw), settings->layShift.xy - settings->layShift.zw, settings->layLiveBefore);
    }

    uint2 pressed = uint2(0u, lay);
    if (max(now.z, before.z) > 0.0)
    {
        // The field's axes on the Node's own, and how the ground's triangle here climbs along them.
        float3 up = n->up.xyz;
        float3 east = n->east.xyz;
        float3 north = cross(up, east);
        float2 east2 = float2(dot(settings->layEast.xyz, east), dot(settings->layNorth.xyz, east));
        float2 north2 = float2(dot(settings->layEast.xyz, north), dot(settings->layNorth.xyz, north));
        uint tile = lay & ~Folded;
        uint x = tile % Quads;
        uint y = tile / Quads;
        float3 p00 = groundAt(ground, x, y);
        float3 p11 = groundAt(ground, x + 1, y + 1);
        float3 normal = cross(p11 - p00, ((lay & Folded) == 0u ? groundAt(ground, x + 1, y) : groundAt(ground, x, y + 1)) - p00);
        float vertical = dot(normal, up);
        float2 climb = abs(vertical) > 1e-9 ? float2(dot(normal, east), dot(normal, north)) / -vertical : float2(0.0, 0.0);
        // Its own way of lying, from its shape's bits, the same in both Frames.
        uint seed = bladeHash(shape, 12u);
        float turned = (unitOf(seed) + unitOf(bladeHash(seed, 1u)) - 1.0) * LayTurn;
        float2 aside = float2(cos(turned), sin(turned));
        float stay = lerp(PressStay.x, PressStay.y, unitOf(bladeHash(seed, 2u)));
        float share = 1.0 - (PressEscape * unitOf(bladeHash(seed, 3u)));
        float2 facing = facingOf(shape);
        uint layNow = packLay(now, facing, aside, east2, north2, climb);
        uint layBefore = before.z > 0.0 ? packLay(before, facing, aside, east2, north2, climb) : layNow;
        float2 own = (1.0 - pow(1.0 - saturate(float2(now.z, before.z)), float2(stay))) * share;
        pressed = uint2(packPair(own.x, own.y, FadeRange), layNow | (layBefore << 16u));
    }

    return pressed;
}

float2 facingOf(uint shape)
{
    float angle = float(shape & 0x3FFu) * (6.28318530718 / 1024.0);
    return float2(cos(angle), sin(angle));
}

// Half of Blade.press, and of Blade.lay as a direction along the ground in the Node's axes.
float pressOf(Blade blade, bool before)
{
    float2 pair = unpackPair(blade.press, FadeRange);
    return before ? pair.y : pair.x;
}

float3 layOf(Blade blade, bool before, float3 up, float3 east, float3 north)
{
    uint bits = before ? blade.lay >> 16u : blade.lay & 0xFFFFu;
    float angle = float(bits & 0x1FFu) * (6.28318530718 / 512.0);
    float slope = ((float(bits >> 9u) - 63.0) / 63.0) * LayClimb;
    return normalize((east * cos(angle)) + (north * sin(angle)) + (up * slope));
}

[shader("compute")]
[numthreads(64, 1, 1)]
void grassBlades(uint3 group : SV_GroupID, uint3 thread : SV_GroupThreadID)
{
    uint itemIndex = (group.x * 4) + (thread.x / ItemCandidates);
    bool valid = itemIndex < min(counts[0], itemCapacity);
    Item item = items[valid ? itemIndex : 0];
    uint candidates = item.candidates & 0xFFFFu;
    uint visited = item.candidates >> 16;
    uint i = item.first + (thread.x % ItemCandidates);
    valid = valid && i < visited;
    GrassNode* n = &nodes[item.node];
    uint2* field = n->field;
    float4* ground = n->ground;
    uint seeds = n->hash;
    GroupView g = groups[n->group & IndexMask];
    GroupView before = view->previousGroups[n->group & IndexMask];
    uint x = item.tile % Quads;
    uint y = item.tile / Quads;

    // BladePlacement.Place, candidate i.
    uint h = bladeHash(bladeHash(seeds, item.tile), i);
    precise float roll = (float(i) + unitOf(h)) / float(candidates);
    h = bladeHash(h, 1u);
    float u = unitOf(h);
    h = bladeHash(h, 2u);
    float v = unitOf(h);
    float fx = (float(x) + u) * float(TileTexels);
    float fy = (float(y) + v) * float(TileTexels);
    uint ti = min(uint(fx), FieldSide - 2u);
    uint tj = min(uint(fy), FieldSide - 2u);
    float tx = fx - float(ti);
    float ty = fy - float(tj);
    uint base = (tj * FieldSide) + ti;
    uint a = field[base].x;
    uint b = field[base + 1].x;
    uint c = field[base + FieldSide].x;
    uint d = field[base + FieldSide + 1].x;
    float top = float(a & 0xFFu) + ((float(b & 0xFFu) - float(a & 0xFFu)) * tx);
    float bottom = float(c & 0xFFu) + ((float(d & 0xFFu) - float(c & 0xFFu)) * tx);
    float density = (top + ((bottom - top) * ty)) * (1.0 / 255.0);
    float hTop = float((a >> 8) & 0xFFu) + ((float((b >> 8) & 0xFFu) - float((a >> 8) & 0xFFu)) * tx);
    float hBottom = float((c >> 8) & 0xFFu) + ((float((d >> 8) & 0xFFu) - float((c >> 8) & 0xFFu)) * tx);
    float height = (hTop + ((hBottom - hTop) * ty)) * HeightStep;
    float3 root = onGround(ground, x, y, u, v);
    float3 r = relativeOf(g, root);
    float distance = length(r);
    float share = shareAt(distance) * density;
    bool kept = valid && density > 0.0 && roll < share && height > 0.01;

    // Its clump (Voronoi, Ghost's): the nearest of the 3 x 3 jittered points on a ClumpCell grid in the Node's
    // ground plane owns its facing, height, lean and a colour offset, so blades gather in tufts that lean together.
    float3 east = n->east.xyz;
    float3 north = cross(n->up.xyz, east);
    float2 plane = float2(dot(root, east), dot(root, north)) / ClumpCell;
    float2 cell = floor(plane);
    float best = 1e9;
    uint clump = 0;
    for (int cy = -1; cy <= 1; cy++)
    {
        for (int cx = -1; cx <= 1; cx++)
        {
            int2 c = int2(cell) + int2(cx, cy);
            uint ch = bladeHash(bladeHash(seeds ^ 0x5bd1e995u, uint(c.x)), uint(c.y));
            float2 point = float2(c) + float2(unitOf(ch), unitOf(bladeHash(ch, 9u)));
            float2 dd = plane - point;
            float d2 = dot(dd, dd);
            clump = d2 < best ? ch : clump;
            best = min(best, d2);
        }
    }

    // Its kind, by the Field's weights at the nearest texel.
    uint weights = field[(uint(round(fy)) * FieldSide) + uint(round(fx))].y;
    h = bladeHash(h, 8u);
    float pick = unitOf(h) * 255.0;
    float w0 = float(weights & 0xFFu);
    float w1 = w0 + float((weights >> 8u) & 0xFFu);
    float w2 = w1 + float((weights >> 16u) & 0xFFu);
    uint kind = pick < w0 ? 0u : pick < w1 ? 1u : pick < w2 ? 2u : 3u;

    // Its look: the clump's height, facing and lean, with the blade's own jitter on each; colour by kind, varied by
    // the clump and the blade.
    h = bladeHash(h, 3u);
    float clumpHeight = 0.75 + (0.5 * unitOf(bladeHash(clump, 1u)));
    float jitter = clumpHeight * (0.8 + (0.4 * unitOf(h)));
    h = bladeHash(h, 4u);
    uint facing = (bladeHash(clump, 2u) + ((h & 0x7Fu) * 2u) - 128u) & 0x3FFu;
    uint lean = min(255u, (((bladeHash(clump, 3u) >> 24u) + ((h >> 8u) & 0xFFu)) / 2u));
    uint shape = facing | (lean << 10u) | (h & 0xFFFC0000u);
    h = bladeHash(h, 5u);
    float3 color = KindColors[kind] * (0.85 + (0.3 * unitOf(bladeHash(clump, 4u)))) * (0.9 + (0.2 * unitOf(h)));

    // Past the heads' far distance a blade carries the drift's flower cover they no longer draw, flowerCover less the
    // drawn cover: with heads that keep their area as they thin, that is none while they draw (coverage conserved).
    // The field's flowers and flower kind at the candidate's corner texel, the word the density's bilinear read fetched.
    uint flowerWord = a;
    float flowerCover = settings->cards.x * float((flowerWord >> 16u) & 0xFFu) * (1.0 / 255.0) * 3.14159265 * HeadRadius * HeadRadius;
    float headsGone = smoothstep(0.85 * settings->cards.z, settings->cards.z, distance);
    color = lerp(color, CardColors[min((flowerWord >> 24u) & 0xFFu, 3u)], saturate(flowerCover * headsGone));
    uint phase = (bladeHash(clump, 5u) >> 24u) + ((bladeHash(h, 6u) >> 28u) & 0xFu);
    float width = KindWidths[kind] * (0.75 + (0.5 * unitOf(bladeHash(h, 7u))));

    // Near while it stands over 40 pixels tall on screen.
    float pixels = (height * jitter) * view->projection.y * float(area.y) * 0.5 / max(distance, 1e-3);
    bool near = pixels > 40.0;
    uint slot;
    uint limit = near ? nearCapacity : farCapacity;
    if (kept)
    {
        InterlockedAdd(counts[near ? 1 : 2], 1u, slot);
        if (slot < limit)
        {
            Blade blade;
            blade.root = root;
            blade.node = item.node | (kind << 16u);
            blade.size = packPair(height * jitter, width, SizeRange);
            // The sun's visibility, once per blade at 0.6 of its height, off the shadow maps (the maintainer's option A,
            // 2026-12-21): a per-pixel lookup cost about 1 ms on thin blades. Contact shadows stay per pixel.
            float3 up = n->up.xyz;
            float3 mid = toView(relativeOf(g, root + (up * (0.6 * height * jitter))));
            float3 upView = toView(turn(g, up));
            float sun = sunLight(view, mid, upView);
            blade.fade = packPair(share - roll, sun, FadeRange);
            float3 push;
            float3 lastPush;
            pushAt(r, relativeOf(before, root), push, lastPush);
            uint2 pushed = packPush(turn(g, n->east.xyz), turn(g, cross(up, n->east.xyz)), push, lastPush, rootLight(density, distance, settings->distances));
            blade.push = pushed.x;
            blade.shade = pushed.y;
            blade.shape = shape;
            blade.color = uint(saturate(color.r * 4.0) * 255.0) | (uint(saturate(color.g * 4.0) * 255.0) << 8u)
                | (uint(saturate(color.b * 4.0) * 255.0) << 16u) | ((phase & 0xFFu) << 24u);
            blade.press = 0;
            blade.lay = item.tile | (u >= v ? 0u : Folded);
            blades[(near ? 0u : farFirst) + slot] = blade;
        }
        else
        {
            counts[3] = 1;
        }
    }

    // Cards from the same candidate and roll, in bands below the blade's: a flower where the roll is under the share
    // times the field's flower density, a fallen leaf where it is under that plus its litter's, so a far card is always
    // a near one and their share never exceeds the blades'. Each lies at a point of its own on the tile.
    uint near0 = flowerWord;
    uint litterWord = weights >> 24u;
    float4 cards = settings->cards;
    float flowerDensity = (cards.x / settings->distances.x) * float((near0 >> 16u) & 0xFFu) * (1.0 / 255.0);
    float leafDensity = (cards.y / settings->distances.x) * float(litterWord) * (1.0 / 255.0) * (1.0 - density);
    float distanceShare = shareAt(distance);
    bool flower = valid && distance < cards.z && roll < distanceShare * flowerDensity;
    bool leaf = !flower && valid && distance < cards.w && roll < distanceShare * (flowerDensity + leafDensity);
    // Only the card's seed is written here: a card is kept in few threads of a wave, and the wave would wait on its
    // placement, sunlight and gusts. grassCards finishes the kept cards in whole waves.
    if (flower || leaf)
    {
        uint ch = bladeHash(h, 11u);
        uint cardKind = flower ? min((near0 >> 24u) & 0xFFu, 3u) : 4u + (bladeHash(ch, 2u) & 1u);
        float headroom = flower ? (distanceShare * flowerDensity) - roll : (distanceShare * (flowerDensity + leafDensity)) - roll;
        // A head sits among the sward's tips, its stem 0.8 to 1.15 of the grass's height, so the stems hide in the blades
        // (the buttercup-heads photograph); a leaf lies on the ground.
        float stem = flower ? height * (0.8 + (0.35 * unitOf(bladeHash(ch, 3u)))) : 0.0;
        // A head past StemFar has no stem to draw, so it goes to the quads' list with the leaves, which draws its quad's
        // six indices only (the maintainer: "Keep the density, drop the stems beyond 10 m").
        bool stemmed = flower && distance < StemFar;
        uint cardSlot;
        InterlockedAdd(counts[stemmed ? 18 : 24], 1u, cardSlot);
        if (cardSlot < (stemmed ? stemmedCapacity : quadCapacity))
        {
            Blade seed;
            // The tile and the hash in uint fields: as float bits a small tile is a denormal and a hash may be a NaN,
            // which a driver need not keep.
            seed.root = float3(headroom, stem, 0.0);
            seed.node = item.node | (cardKind << 16u);
            seed.size = 0;
            seed.fade = 0;
            seed.push = 0;
            seed.shape = ch;
            seed.color = item.tile;
            seed.shade = 0;
            seed.press = 0;
            seed.lay = 0;
            blades[(stemmed ? stemmedFirst : quadFirst) + cardSlot] = seed;
        }
        else
        {
            counts[3] = 1;
        }
    }
}

// The card pass: one thread per slot of the stemmed and the quad lists, which lie next to each other. Each kept card's
// seed from the blade pass becomes its card, at a point of its own on the tile.
[shader("compute")]
[numthreads(64, 1, 1)]
void grassCards(uint3 id : SV_DispatchThreadID)
{
    bool quadList = id.x >= stemmedCapacity;
    uint slot = quadList ? id.x - stemmedCapacity : id.x;
    uint count = quadList ? min(counts[24], quadCapacity) : min(counts[18], stemmedCapacity);
    if (slot < count)
    {
        uint at0 = (quadList ? quadFirst : stemmedFirst) + slot;
        Blade seed = blades[at0];
        uint node = seed.node & 0xFFFFu;
        uint cardKind = seed.node >> 16u;
        uint tile = seed.color;
        uint ch = seed.shape;
        float headroom = seed.root.x;
        float stem = seed.root.y;
        GrassNode* n = &nodes[node];
        float4* ground = n->ground;
        GroupView g = groups[n->group & IndexMask];
        GroupView before = view->previousGroups[n->group & IndexMask];
        float3 at = onGround(ground, tile % Quads, tile / Quads, unitOf(ch), unitOf(bladeHash(ch, 1u)));
        float sizeHere = CardSizes[cardKind] * (0.8 + (0.4 * unitOf(bladeHash(ch, 4u))));
        float3 up = n->up.xyz;
        float3 top = toView(relativeOf(g, at + (up * stem)));
        float sun = sunLight(view, top, toView(turn(g, up)));
        Blade card;
        card.root = at;
        card.node = seed.node;
        card.size = packPair(stem, sizeHere, SizeRange);
        card.fade = packPair(headroom, sun, FadeRange);
        float3 push;
        float3 lastPush;
        pushAt(relativeOf(g, at), relativeOf(before, at), push, lastPush);
        uint2 pushed = packPush(turn(g, n->east.xyz), turn(g, cross(up, n->east.xyz)), push, lastPush, 1.0);
        card.push = pushed.x;
        card.shade = pushed.y;
        card.shape = bladeHash(ch, 5u);
        // Heads vary ±15 %, fallen leaves ±20 %, as fallen leaves do on a floor.
        float spread = cardKind >= 4u ? 0.4 : 0.3;
        float3 tint = CardColors[cardKind] * ((1.0 - (0.5 * spread)) + (spread * unitOf(bladeHash(ch, 6u))));
        card.color = uint(saturate(tint.r) * 255.0) | (uint(saturate(tint.g) * 255.0) << 8u) | (uint(saturate(tint.b) * 255.0) << 16u)
            | ((bladeHash(ch, 7u) >> 24u) << 24u);
        card.press = 0;
        card.lay = tile | (unitOf(ch) >= unitOf(bladeHash(ch, 1u)) ? 0u : Folded);
        blades[at0] = card;
    }
}

// The press pass, only while an Interaction Field is live: one thread per kept blade and card, over the four lists in
// turn (grassDraws' dispatch). A pass of its own, as the blade pass keeps few of a wave's candidates: the field's reads
// in its kept branch would make whole waves wait, and with no field live the blade pass costs what it did without one.
[shader("compute")]
[numthreads(64, 1, 1)]
void grassPress(uint3 id : SV_DispatchThreadID)
{
    uint slot = id.x;
    uint near = counts[9];
    uint far = counts[14];
    uint stemmed = counts[20];
    uint quads = counts[26];
    uint at;
    bool listed = true;
    if (slot < near)
    {
        at = slot;
    }
    else if (slot < near + far)
    {
        at = farFirst + (slot - near);
    }
    else if (slot < near + far + stemmed)
    {
        at = stemmedFirst + (slot - near - far);
    }
    else
    {
        at = quadFirst + (slot - near - far - stemmed);
        listed = slot < near + far + stemmed + quads;
    }

    if (listed)
    {
        // A fallen leaf, a card's kind of 4 or 5, lies already.
        uint node = blades[at].node;
        if ((node >> 16u) < 4u)
        {
            uint2 pressed = pressedAt(&nodes[node & 0xFFFFu], blades[at].lay, blades[at].root, blades[at].shape);
            if (pressed.x != 0u)
            {
                blades[at].press = pressed.x;
                blades[at].lay = pressed.y;
            }
        }
    }
}

// The four counted indirect draws (near and far blades, stemmed heads, quad cards), their counts clamped to the lists'
// capacities.
[shader("compute")]
[numthreads(1, 1, 1)]
void grassDraws()
{
    // VkDrawIndexedIndirectCommand: indexCount, instanceCount, firstIndex, vertexOffset, firstInstance.
    counts[7] = 2;
    counts[8] = 39;
    counts[9] = min(counts[1], nearCapacity);
    counts[10] = 0;
    counts[11] = 0;
    counts[12] = 0;
    counts[13] = 15;
    counts[14] = min(counts[2], farCapacity);
    counts[15] = 39;
    counts[16] = 0;
    counts[17] = farFirst;
    counts[19] = CardIndices;
    counts[20] = min(counts[18], stemmedCapacity);
    counts[21] = CardFirstIndex;
    counts[22] = 0;
    counts[23] = stemmedFirst;
    // A quad card, a far head or a leaf, has no stem: its quad's indices only.
    counts[25] = CardIndices / 2u;
    counts[26] = min(counts[24], quadCapacity);
    counts[27] = CardFirstIndex + (CardIndices / 2u);
    counts[28] = 0;
    counts[29] = quadFirst;

    // The press pass's dispatch, over every kept blade and card.
    counts[30] = (counts[9] + counts[14] + counts[20] + counts[26] + 63u) / 64u;
    counts[31] = 1;
    counts[32] = 1;
}


// ---------------------------------------------------------------------------------------------------------------------
// The draws.

struct BladeOut
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 normal : NORMAL;
    float3 color : COLOR;
    float2 along : TEXCOORD1;     // x: 0 at the root to 1 at the tip; y: -1 to 1 across
    nointerpolation float sun : TEXCOORD2; // the blade's sun visibility from the blade pass
    nointerpolation float rootShade : TEXCOORD3; // the light its root gets (Blade.shade)
};

struct BladePrepassOut
{
    float4 position : SV_Position;
    float3 normal : NORMAL;
    float3 now : TEXCOORD0;
    float3 before : TEXCOORD1;
};

// The pairs of a 15-vertex blade sit at t = i / 7; the 7-vertex blade's three pairs at 0, 3/7 and 5/7, a subset, so a
// blade switching lists keeps its points. The last vertex is the tip.
float alongOf(uint vertex, bool near)
{
    uint pair = vertex >> 1u;
    float farPair = pair == 0u ? 0.0 : pair == 1u ? 3.0 : 5.0;
    return near ? float(pair) / 7.0 : farPair / 7.0;
}

float3 bezier(float3 p0, float3 p1, float3 p2, float3 p3, float t)
{
    float s = 1.0 - t;
    return (p0 * (s * s * s)) + (p1 * (3.0 * s * s * t)) + (p2 * (3.0 * s * t * t)) + (p3 * (t * t * t));
}

float3 bezierTangent(float3 p0, float3 p1, float3 p2, float3 p3, float t)
{
    float s = 1.0 - t;
    return ((p1 - p0) * (3.0 * s * s)) + ((p2 - p1) * (6.0 * s * t)) + ((p3 - p2) * (3.0 * t * t));
}

struct Placed
{
    float4 position;
    float3 viewPosition;
    float3 normal;
};

// One vertex of a blade, placed by this Frame's pose or the last's: the shape in the Node's axes, bent by the gust,
// then camera-relative through the group transform exactly as mesh.slang places a vertex.
Placed placedBlade(Blade blade, uint vertex, bool near, bool before)
{
    GrassNode* n = &nodes[blade.node & 0xFFFFu];
    GroupView g = before ? view->previousGroups[n->group & IndexMask] : groups[n->group & IndexMask];
    float time = before ? view->previousWindTime.x : view->windTime.x;
    float2 size = unpackPair(blade.size, SizeRange);
    float headroom = unpackPair(blade.fade, FadeRange).x;

    // The blade's frame in the Node's axes: up, the facing it leans along, and the side its width spans.
    float3 up = n->up.xyz;
    float3 east = n->east.xyz;
    float3 north = cross(up, east);
    float facing = float(blade.shape & 0x3FFu) * (6.28318530718 / 1024.0);
    float3 forward = (east * cos(facing)) + (north * sin(facing));
    float3 side = cross(up, forward);
    float lean = 0.15 + (0.55 * float((blade.shape >> 10u) & 0xFFu) / 255.0);
    float curl = float((blade.shape >> 18u) & 0x7Fu) / 127.0;
    float twist = (float(blade.shape >> 25u) / 127.0 - 0.5) * 1.2;

    // Shrinks into the ground over the last 15% of its roll's headroom and of the far distance, and while its Node
    // arrives; widens with distance as the count thins, at least a pixel.
    float3 r0 = relativeOf(g, blade.root);
    float distance = length(r0);
    float far = settings->distances.w;
    float leave = min(saturate(headroom / 0.05), saturate((far - distance) / (0.15 * far))) * n->up.w;
    float height = size.x * smoothstep(0.0, 1.0, leave);
    float widen = distance <= settings->distances.y ? 1.0 : min(distance, settings->distances.z) / settings->distances.y;
    float pixel = 2.0 * distance / (view->projection.y * float(area.y));
    float width = max(size.y * widen, 1.2 * pixel);

    // The wind: the gust at its root bends the tip and the middle points downwind, a sway on the blade's phase rides on it.
    float2 blown = pushOf(blade.push, blade.shade, before);
    float bent = length(blown);
    float3 downwind = bent > 1e-4 ? ((east * blown.x) + (north * blown.y)) / bent : forward;
    // 48 cycles a wind period, 0.75 Hz: a whole number, so the clock wraps without a jump.
    float sway = sin(6.28318530718 * frac((48.0 * time / WindPeriod) + (float(blade.color >> 24u) / 255.0)));
    float bend = saturate(bent * (1.0 + (0.1 * sway)));

    // Pressed grass lies under the wind, and its width spans across the way it lies.
    float press = pressOf(blade, before);
    float3 lay = float3(0.0, 0.0, 0.0);
    if (press > 0.0)
    {
        lay = layOf(blade, before, up, east, north);
        bend *= 1.0 - press;
        float3 across = cross(up, lay);
        side = normalize(lerp(side, across * (dot(side, across) < 0.0 ? -1.0 : 1.0), press));
    }

    // The control points: the root, two shaping points and the tip; the lean and the curl first, then the wind.
    float3 p0 = blade.root;
    float3 p1 = p0 + (up * (height * 0.35));
    float3 p2 = p0 + (up * (height * (0.7 - (0.2 * lean)))) + (forward * (height * lean * 0.4));
    float3 p3 = p0 + (up * (height * (1.0 - (0.6 * lean * lean) - (0.3 * curl * lean)))) + (forward * (height * (lean + (0.2 * curl))));
    float3 push = downwind * (height * bend);
    p2 += push * 0.4;
    p3 += push - (up * (height * 0.35 * bend * bend));
    if (press > 0.0)
    {
        // Turned from there towards lying along the ground, the tip first and the base last, a little above it so that
        // the mat has some depth.
        float lift = height * (0.04 + (0.10 * curl));
        p1 = lerp(p1, p0 + (lay * (height * 0.3)) + (up * (lift * 0.6)), press * press);
        p2 = lerp(p2, p0 + (lay * (height * 0.65)) + (up * lift), press);
        p3 = lerp(p3, p0 + (lay * height) + (up * (lift * 0.7)), press * (2.0 - press));
    }

    // Keep the length: the cubic's arc estimate (Gravesen: the mean of chord and control polygon) is its height.
    float chord = length(p3 - p0);
    float polygon = length(p1 - p0) + length(p2 - p1) + length(p3 - p2);
    float scale = height / max(0.5 * (chord + polygon), 1e-5);
    p1 = p0 + ((p1 - p0) * scale);
    p2 = p0 + ((p2 - p0) * scale);
    p3 = p0 + ((p3 - p0) * scale);

    uint last = near ? 14u : 6u;
    bool tip = vertex == last;
    float t = tip ? 1.0 : alongOf(vertex, near);
    float across = tip ? 0.0 : ((vertex & 1u) == 0u ? -1.0 : 1.0);
    float3 at = bezier(p0, p1, p2, p3, t);
    // A blade that has sunk to nothing (its Node arriving, its roll at the edge) has no tangent: up stands in, so no
    // vertex is NaN.
    float3 rawTangent = bezierTangent(p0, p1, p2, p3, max(t, 0.02));
    float3 tangent = dot(rawTangent, rawTangent) > 1e-12 ? normalize(rawTangent) : up;

    // The width's profile: parallel-sided to 0.7 of the length, then to a point; the twist turns it about the tangent.
    float profile = t < 0.7 ? 1.0 : (1.0 - t) / 0.3;
    float angle = twist * t;
    float3 across3 = (side * cos(angle)) + (cross(tangent, side) * sin(angle));
    float3 local = at + (across3 * (0.5 * width * profile * across));

    // The normal: the face's, bent out across the width (a rounded blade), towards up with distance (specular
    // anti-aliasing from the clump's normal).
    float3 crossed = cross(across3, tangent);
    float3 face = dot(crossed, crossed) > 1e-12 ? normalize(crossed) : forward;
    float3 rounded = normalize(face + (across3 * (0.55 * across)));
    float3 normal = normalize(lerp(rounded, up, saturate(distance / 40.0) * 0.6));

    Pose pose = before ? poseBefore(view) : poseNow(view, groups);
    precise float3 relative = (g.high.xyz + turn(g, local)) + g.low.xyz;
    float3 viewPosition = toViewOf(pose, relative);
    Placed p;
    p.position = jittered(view, clipWith(pose.projection, view->depth, viewPosition));
    p.viewPosition = viewPosition;
    p.normal = toViewOf(pose, turn(g, normal));
    return p;
}

Blade bladeAt(uint instance)
{
    return blades[instance];
}

[shader("vertex")]
BladeOut bladeVertex(uint vertex : SV_VertexID, uint instance : SV_VulkanInstanceID)
{
    bool near = instance < farFirst;
    Blade blade = bladeAt(instance);
    Placed p = placedBlade(blade, vertex, near, false);
    uint last = near ? 14u : 6u;
    BladeOut o;
    o.position = p.position;
    o.viewPosition = p.viewPosition;
    o.normal = p.normal;
    o.color = float3(float(blade.color & 0xFFu), float((blade.color >> 8u) & 0xFFu), float((blade.color >> 16u) & 0xFFu)) * (1.0 / (255.0 * 4.0));
    o.sun = unpackPair(blade.fade, FadeRange).y;
    o.rootShade = float(blade.shade & 0xFFFFu) * (1.0 / 65535.0);
    o.along = float2(vertex == last ? 1.0 : alongOf(vertex, near), vertex == last ? 0.0 : ((vertex & 1u) == 0u ? -1.0 : 1.0));
    return o;
}

[shader("vertex")]
BladePrepassOut bladePrepassVertex(uint vertex : SV_VertexID, uint instance : SV_VulkanInstanceID)
{
    bool near = instance < farFirst;
    Blade blade = bladeAt(instance);
    Placed now = placedBlade(blade, vertex, near, false);
    Placed before = placedBlade(blade, vertex, near, true);
    BladePrepassOut o;
    o.position = now.position;
    o.normal = now.normal;
    o.now = now.position.xyw;
    o.before = before.position.xyw;
    return o;
}

[shader("fragment")]
PrepassOut bladePrepass(BladePrepassOut input, bool front : SV_IsFrontFace)
{
    return prepassOf(normalize(input.normal) * (front ? 1.0 : -1.0), 0.55, Preset | (SurfaceSolid << 2) | SwaysBit, motionOf(input.now, input.before));
}

[shader("fragment")]
float4 bladeFragment(BladeOut input, bool front : SV_IsFrontFace) : SV_Target
{
    float3 n = normalize(input.normal) * (front ? 1.0 : -1.0);

    // Darker and greener at the base, lighter and yellower to the tip.
    float t = input.along.x;
    float3 base = input.color * lerp(float3(0.85, 0.88, 0.8), float3(1.25, 1.18, 0.85), t);

    // The midrib: a paler line down the blade's middle, where the leaf folds (the Reference Set's close-ups).
    base *= 1.0 + (0.12 * (1.0 - smoothstep(0.0, 0.18, abs(input.along.y))));
    SurfaceData s;
    s.normal = n;
    s.toEye = normalize(-input.viewPosition);
    s.baseColor = base;
    s.diffuseColor = base;
    s.f0 = float3(0.04, 0.04, 0.04);
    s.metallic = 0.0;
    s.perceptualRoughness = filteredPerceptualRoughness(0.55, n);
    // Root darkening: the light falls as the leaf area above grows, root^(1 - t) from the root to the tip.
    s.occlusion = pow(max(input.rootShade, 1e-3), 1.0 - t);
    s.threshold = 1.0;
    s.rim = 0.0;
    s.highlight = 0.0;
    // Lit through from behind, a blade glows yellow-green (the Reference Set's backlit blades): more than its own
    // colour passes, shifted towards yellow, within foliageColor's energy cap.
    s.transmission = foliageColor(base * float3(1.35, 1.3, 0.8));
    s.emitted = float3(0.0);
    LightSample first;
    LightSample second;
    // Contact shadows capped for thin occluders: a blade receives BladeContact of the contact shadow its neighbours
    // cast, so the sward keeps some depth without the sunlit view's 27% darkening (the maintainer, 2026-12-21).
    float contact = lerp(1.0, contactAt(view, input.position), BladeContact);
    lightsAt(view, input.sun * contact, input.viewPosition, first, second);
    AmbientSample ambient = ambientAt(view, s, input.viewPosition, n);
    return stored(lightSurface<ShadingModel>(s, first, second, ambient, view->materials) + localLight<ShadingModel>(view, s, input.viewPosition));
}

// ---------------------------------------------------------------------------------------------------------------------
// The cards: a flower's stem and head, or a fallen leaf, CardVertices each, drawn by GrassDraw's third indirect draw.

// GrassDraw.CardIndices: a stem quad (vertices 0 to 3) and a head quad (4 to 7), two triangles each, after the blades'.
static const uint CardIndices = 12;
static const uint CardFirstIndex = 54;

struct CardOut
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;          // the head's or leaf's quad, -1 to 1; y of the stem's vertices is past 2
    nointerpolation float3 color : COLOR;
    nointerpolation float sun : TEXCOORD1;
    nointerpolation uint kind : TEXCOORD2;
    nointerpolation float pixels : TEXCOORD3;
    nointerpolation uint cell : TEXCOORD4;
};

struct CardPrepassOut
{
    float4 position : SV_Position;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
    nointerpolation uint cell : TEXCOORD1;
    float3 now : TEXCOORD2;
    float3 before : TEXCOORD3;
    nointerpolation float pixels : TEXCOORD4;
};

struct PlacedCard
{
    float4 position;
    float3 viewPosition;
    float3 normal;
    float2 uv;
    float pixels;        // the head's or leaf's width on screen, pixels
    uint cell;           // its cell in the head atlas
};

// One vertex of a card, by this Frame's pose or the last's. A far head faces up, tipped half towards the camera so it shows
// from the side; a near one tilts its own way (OwnTilt), but never so far from the camera that it vanishes, as a real
// head's petals stand up. It sways downwind with the gust at its root; it shrinks away over the last 15% of its far distance and
// its roll's headroom, and widens to at least 1.5 pixels. A leaf lies on the ground, twice as long as it is wide.
PlacedCard placedCard(Blade card, uint vertex, bool before)
{
    GrassNode* n = &nodes[card.node & 0xFFFFu];
    GroupView g = before ? view->previousGroups[n->group & IndexMask] : groups[n->group & IndexMask];
    uint kind = (card.node >> 16u) & 0xFu;
    bool leaf = kind >= 4u;
    float2 size = unpackPair(card.size, SizeRange);
    float headroom = unpackPair(card.fade, FadeRange).x;
    float3 up = n->up.xyz;
    float3 east = n->east.xyz;
    float3 north = cross(up, east);

    float3 r0 = relativeOf(g, card.root);
    float distance = length(r0);
    float far = leaf ? settings->cards.w : settings->cards.z;
    float leave = min(saturate(headroom / 0.05), saturate((far - distance) / (0.15 * far))) * n->up.w;
    float grow = smoothstep(0.0, 1.0, leave);
    float pixel = 2.0 * distance / (view->projection.y * float(area.y));
    // Area-preserving: as the share thins the cards, each grows by 1 / sqrt(share), so their cover holds to their far
    // distance (critique 1), at least 1.5 pixels.
    float keep = rsqrt(max(shareAt(distance), 1e-3));
    float own = leaf ? 0.0 : 1.0 - smoothstep(OwnTilt.x, OwnTilt.y, distance);
    uint draw = (card.shape >> 10u) & 0xFFu;
    uint state = draw < StateShares.x ? 0u : draw < StateShares.y ? 1u : 2u;
    float opened = lerp(1.0, StateSizes[state], own) * (state == 0u || own < 0.5 ? 1.0 : ClosedCells);
    float across = max(size.y * opened * min(keep, 12.0), 1.5 * pixel) * grow;

    // The wind as the blades take it, two thirds of it.
    float2 blown = pushOf(card.push, card.shade, before);
    float bent = length(blown);
    float3 downwind = bent > 1e-4 ? ((east * blown.x) + (north * blown.y)) / bent : east;
    float stem = size.x * grow;
    float3 head = card.root + (up * stem) + (downwind * (stem * saturate(0.68 * bent)));
    float press = pressOf(card, before);
    if (press > 0.0 && stem > 0.0)
    {
        // A pressed head goes down with the blades around it, on its stem at its length.
        float3 lay = layOf(card, before, up, east, north);
        float3 standing = head - card.root;
        float3 lain = (lay * stem) + (up * max(stem * 0.12, 0.35 * size.y));
        float3 turned = lerp(standing, lain, press * (2.0 - press));
        head = card.root + (turned * (length(standing) / max(length(turned), 1e-5)));
    }

    // The head's plane: up, tipped half towards the camera across the ground; a leaf's, the ground turned by its facing.
    float3 toCamera = -float3(dot(g.row0.xyz, r0), dot(g.row1.xyz, r0), dot(g.row2.xyz, r0));
    toCamera -= up * dot(toCamera, up);
    float3 facingCamera = dot(toCamera, toCamera) > 1e-8 ? normalize(toCamera) : north;
    float turnAngle = float(card.shape & 0x3FFu) * (6.28318530718 / 1024.0);
    float3 spin = (east * cos(turnAngle)) + (north * sin(turnAngle));
    float3 normal = leaf ? up : normalize(up + facingCamera);
    if (own > 0.0)
    {
        // 15 to 60 degrees off upright towards a side of its own, with some of the turn towards the camera kept.
        float tilt = 0.26 + (0.79 * float((card.shape >> 18u) & 0x7Fu) / 127.0);
        float side = float(card.shape >> 25u) * (6.28318530718 / 128.0);
        float3 lean = (east * cos(side)) + (north * sin(side));
        float3 grown = normalize((up * cos(tilt)) + (lean * sin(tilt)) + (facingCamera * 0.5));
        float3 toEye = -normalize(float3(dot(g.row0.xyz, r0), dot(g.row1.xyz, r0), dot(g.row2.xyz, r0)));
        grown = normalize(grown + (toEye * max(0.85 - dot(grown, toEye), 0.0)));
        normal = normalize(lerp(normal, grown, own));
    }

    // Turned about its normal too, so no two heads show their petals alike.
    float3 tangent = leaf ? spin : normalize(spin - (normal * dot(spin, normal)) + (east * 1e-4));
    float3 bitangent = cross(normal, tangent);
    float length2 = leaf ? 2.0 : 1.0;

    float2 corner = float2((vertex & 1u) == 0u ? -1.0 : 1.0, (vertex & 2u) == 0u ? -1.0 : 1.0);
    float3 local;
    float2 uv;
    if (vertex < 4u)
    {
        // The stem: a thin strip from the root to the head, facing the camera; none under a leaf.
        float3 stemSide = normalize(cross(up, facingCamera) + (east * 1e-4));
        float stemFade = 1.0 - smoothstep(StemFar - 1.0, StemFar, distance);
        // At least half a pixel, which TAA resolves to a faint line: a stem of 3 mm is under a pixel past 2 m.
        float stemWidth = leaf ? 0.0 : max(StemWidth, 0.5 * pixel) * grow * stemFade;
        local = lerp(card.root, head, (corner.y + 1.0) * 0.5) + (stemSide * (0.5 * stemWidth * corner.x));
        uv = float2(0.0, 3.0);
    }
    else
    {
        local = (leaf ? card.root + (up * 0.005) : head) + (tangent * (0.5 * across * corner.x)) + (bitangent * (0.5 * across * length2 * corner.y));
        uv = corner;
        // A cup's rim looks inwards, a dome's outwards: the corners' normals, which the quad blends.
        normal -= ((tangent * corner.x) + (bitangent * corner.y)) * (own * HeadCups[min(kind, 3u)]);
    }

    Pose pose = before ? poseBefore(view) : poseNow(view, groups);
    precise float3 relative = (g.high.xyz + turn(g, local)) + g.low.xyz;
    float3 viewPosition = toViewOf(pose, relative);
    PlacedCard p;
    p.position = jittered(view, clipWith(pose.projection, view->depth, viewPosition));
    p.viewPosition = viewPosition;
    p.normal = toViewOf(pose, turn(g, vertex < 4u ? normalize(facingCamera + up * 0.3) : normal));
    p.uv = uv;
    p.pixels = across / max(pixel, 1e-6);
    p.cell = state == 0u || own < 0.5 ? kind : StateCells + (2u * kind) + (state - 1u);
    return p;
}

// The head atlas's texel for a card's quad point: its kind's and state's cell, inset by AtlasInset against its neighbours' bleed.
float4 atlasAt(uint at, float2 uv)
{
    MaterialRecord m = ((MaterialRecord*)view->materials)[settings->atlas.x];
    float2 cell = float2(float(at % 4u), float(at / 4u));
    float2 inside = (((uv * 0.5) + 0.5) * (1.0 - (2.0 * AtlasInset))) + AtlasInset;
    return sampleSlot(lowSlot(m.baseColorNormal), (cell + inside) / AtlasCells, float4(1.0, 1.0, 1.0, 1.0));
}

// Whether the atlas draws this card: there is one, and the card is wide enough on screen that its cut-out holds.
bool usesAtlas(float pixels)
{
    return settings->atlas.x != AtlasNone && pixels >= AtlasPixels;
}

// Whether a quad's point lies on the card: the stem always; the atlas's coverage where it draws, else inside the head's
// disc or the leaf's ellipse.
bool onCard(float2 uv, uint cell, float pixels)
{
    bool atlas = usesAtlas(pixels);
    float coverage = atlas ? atlasAt(cell, uv).a : 1.0;
    return uv.y > 2.0 || (atlas ? coverage > 0.5 : dot(uv, uv) <= (cell < StateCells ? 1.0 : ClosedRadius2));
}

[shader("vertex")]
CardOut cardVertex(uint vertex : SV_VertexID, uint instance : SV_VulkanInstanceID)
{
    Blade card = bladeAt(instance);
    PlacedCard p = placedCard(card, vertex, false);
    CardOut o;
    o.position = p.position;
    o.viewPosition = p.viewPosition;
    o.normal = p.normal;
    o.uv = p.uv;
    o.color = float3(float(card.color & 0xFFu), float((card.color >> 8u) & 0xFFu), float((card.color >> 16u) & 0xFFu)) * (1.0 / 255.0);
    o.sun = unpackPair(card.fade, FadeRange).y;
    o.kind = (card.node >> 16u) & 0xFu;
    o.pixels = p.pixels;
    o.cell = p.cell;
    return o;
}

[shader("vertex")]
CardPrepassOut cardPrepassVertex(uint vertex : SV_VertexID, uint instance : SV_VulkanInstanceID)
{
    Blade card = bladeAt(instance);
    PlacedCard now = placedCard(card, vertex, false);
    PlacedCard before = placedCard(card, vertex, true);
    CardPrepassOut o;
    o.position = now.position;
    o.normal = now.normal;
    o.uv = now.uv;
    o.cell = now.cell;
    o.now = now.position.xyw;
    o.before = before.position.xyw;
    o.pixels = now.pixels;
    return o;
}

[shader("fragment")]
PrepassOut cardPrepass(CardPrepassOut input, bool front : SV_IsFrontFace)
{
    if (!onCard(input.uv, input.cell, input.pixels))
    {
        discard;
    }

    return prepassOf(normalize(input.normal) * (front ? 1.0 : -1.0), 0.6, Preset | (SurfaceSolid << 2) | SwaysBit, motionOf(input.now, input.before));
}

[shader("fragment")]
float4 cardFragment(CardOut input, bool front : SV_IsFrontFace) : SV_Target
{
    float3 n = normalize(input.normal) * (front ? 1.0 : -1.0);
    // The atlas's colour, varied as the card's flat colour is against its kind's; the flat colour while it has none or
    // the card is too small for it; the stem green.
    bool stem = input.uv.y > 2.0;
    float3 flat = CardColors[min(input.kind, CardKinds - 1u)];
    float3 variation = input.color / max(flat, float3(1e-3, 1e-3, 1e-3));
    bool bud = input.cell >= StateCells && ((input.cell - StateCells) & 1u) != 0u;
    float3 drawn = usesAtlas(input.pixels) ? atlasAt(input.cell, input.uv).rgb * variation : bud ? BudColor * variation : input.color;
    // The stem in the sward's shade, darker than the blades' lit tips around it.
    float3 base = stem ? KindColors[0] * 0.6 : drawn;
    SurfaceData s;
    s.normal = n;
    s.toEye = normalize(-input.viewPosition);
    s.baseColor = base;
    s.diffuseColor = base;
    s.f0 = float3(0.04, 0.04, 0.04);
    s.metallic = 0.0;
    s.perceptualRoughness = filteredPerceptualRoughness(0.6, n);
    s.occlusion = 1.0;
    s.threshold = 1.0;
    s.rim = 0.0;
    s.highlight = 0.0;
    s.transmission = foliageColor(base * 0.6);
    s.emitted = float3(0.0);
    LightSample first;
    LightSample second;
    float contact = lerp(1.0, contactAt(view, input.position), BladeContact);
    lightsAt(view, input.sun * contact, input.viewPosition, first, second);
    AmbientSample ambient = ambientAt(view, s, input.viewPosition, n);
    return stored(lightSurface<ShadingModel>(s, first, second, ambient, view->materials) + localLight<ShadingModel>(view, s, input.viewPosition));
}
