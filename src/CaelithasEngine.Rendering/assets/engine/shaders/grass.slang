// Grass blades (CaelithasEngine.Rendering.Views.GrassDraw): every Frame, per View, from each Node's Grass Field.
// Compute first: the tile pass keeps the tiles in view and in reach, each a quad of the Node's Surface Chunk, and lists
// the candidates whose stratified roll can pass at its nearest point, sixteen to a work item; the blade pass places
// each candidate and appends the kept ones to a near or a far list; two one-thread fix-ups write the indirect
// dispatch and the two counted indirect draws. Then the draws: a blade is a cubic Bezier of 15 vertices near or 7 far,
// placed from its record in the vertex shader, into the depth pre-pass with its motion and then shaded where its depth
// is EQUAL. BladePlacement is the CPU twin of the placement. docs/design/foliage.md and
// docs/research/nature-grass-blades.md give the reasons.

#include "instances.slang"
#include "shadows.slang"
#include "hiz-test.slang"
import shading;
#include "ambient.slang"

extern struct ShadingModel : IShadingModel;

[[vk::constant_id(0)]] const uint Preset = 0;

// 1: the draws pull every vertex from one non-instanced draw per list (the prototype's comparison), 0: instanced.
[[vk::constant_id(1)]] const uint Pull = 0;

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
static const float3 KindColors[4] = { float3(0.105, 0.185, 0.033), float3(0.076, 0.170, 0.045), float3(0.190, 0.180, 0.065), float3(0.064, 0.132, 0.033) };
static const float KindWidths[4] = { 0.008, 0.010, 0.006, 0.009 };

// One resident Node in this View (GrassDraw.NodeRecord), 64 bytes.
struct GrassNode
{
    uint2* field;        // its Grass Field: FieldSide squared texels, two words each
    float4* ground;      // its drawn ground points, Samples squared, in its axes
    uint hash;           // seeds its candidates (BladePlacement.Hash)
    uint group;          // its row in the View's GroupView table, this Frame's and the last's
    uint2 pad;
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

// One kept blade (GrassDraw.BladeRecord), 48 bytes.
struct Blade
{
    float3 root;         // in the Node's axes, metres from its origin
    uint node;           // low 16 bits: the Node's row; bits 16 and 17: its kind
    uint size;           // height, metres, low half; base width, metres, high half
    uint fade;           // its roll's headroom over the share, low half; its sun visibility, high half
    uint gust;           // the travelling gust at its root this Frame, low half; the last Frame's, high half
    uint shape;          // facing in bits 0 to 9 (1024ths of a turn), lean 10 to 17, curl 18 to 24, twist 25 to 31
    uint color;          // linear RGB 8 bits each, then its phase in the top 8 bits
    uint pad0;
    uint pad1;
    uint pad2;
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
    float4 debug;        // N6b prototype: x the shading mode, 0 full, 1 no shadow taps, 2 no ambient lookup, 3 flat colour
};

// One View's grass (GrassDraw.Push): compute and draws read the same block.
[[vk::push_constant]] cbuffer Grass
{
    ViewConstants* view;
    GroupView* groups;   // this View's, this Frame's; the last Frame's are view->previousGroups
    GrassNode* nodes;
    Item* items;
    Blade* blades;       // near list from 0, far list from farFirst
    uint* counts;        // 0 items, 1 near, 2 far, 3 overflow, the dispatch (4 to 6), the two indexed draws (8 to 17),
                         // the two pulled draws (18 to 25), blades kept per distance band (26 to 28)
    GrassView* settings;
    uint nodeCount;
    uint nearCapacity;
    uint farCapacity;
    uint farFirst;
    uint2 area;          // the View's size in pixels
    uint levels;         // its Hi-Z pyramid's levels
    uint itemCapacity;
};

// The View's Hi-Z pyramid, which the tile pass tests against (cull.slang's).
[[vk::binding(0, 0)]] Texture2D<float> pyramid;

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

float3 groundAt(GrassNode n, uint i, uint j)
{
    return n.ground[(j * Samples) + i].xyz;
}

// BladePlacement.OnGround.
float3 onGround(GrassNode n, uint x, uint y, float u, float v)
{
    float3 p00 = groundAt(n, x, y);
    float3 p10 = groundAt(n, x + 1, y);
    float3 p01 = groundAt(n, x, y + 1);
    float3 p11 = groundAt(n, x + 1, y + 1);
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
    GrassNode n = nodes[valid ? node : 0];
    GroupView g = groups[n.group & IndexMask];
    uint x = tile % Quads;
    uint y = tile / Quads;

    // The quad's corners from the camera, its box in frame axes, and its sphere grown by the tallest blade.
    float3 c00 = relativeOf(g, groundAt(n, x, y));
    float3 c10 = relativeOf(g, groundAt(n, x + 1, y));
    float3 c01 = relativeOf(g, groundAt(n, x, y + 1));
    float3 c11 = relativeOf(g, groundAt(n, x + 1, y + 1));
    float3 low = min(min(c00, c10), min(c01, c11));
    float3 high = max(max(c00, c10), max(c01, c11));
    float nearest = length(max(max(low, -high), float3(0.0)));
    float3 centre = (low + high) * 0.5;
    float radius = (length(high - low) * 0.5) + 2.0;
    float3 v = toView(centre);
    bool outside = v.z - radius >= -view->projection.z
        || (v.x * settings->planes.x) + (v.z * settings->planes.y) > radius
        || (-v.x * settings->planes.x) + (v.z * settings->planes.y) > radius
        || (v.y * settings->planes.z) + (v.z * settings->planes.w) > radius
        || (-v.y * settings->planes.z) + (v.z * settings->planes.w) > radius;
    bool hidden = !outside && occludedBy(pyramid, view->projection, area, levels, v, radius);

    // BladePlacement.Candidates and Visited.
    float area2 = (0.5 * length(cross(c10 - c00, c11 - c00))) + (0.5 * length(cross(c11 - c00, c01 - c00)));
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
static const float2 GustRange = float2(1.0, 1.0);

// The gust field: periodic value noise over 64 cells, two octaves, from 0 to 1.
float gustNoise(float2 p)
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
        uint period = 64u * uint(scale);
        uint2 a = uint2(int2(i) & int(period - 1u));
        uint2 b = (a + 1u) & (period - 1u);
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
    return gustNoise(p + camera - offset);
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
    GrassNode n = nodes[item.node];
    GroupView g = groups[n.group & IndexMask];
    GroupView before = view->previousGroups[n.group & IndexMask];
    uint x = item.tile % Quads;
    uint y = item.tile / Quads;

    // BladePlacement.Place, candidate i.
    uint h = bladeHash(bladeHash(n.hash, item.tile), i);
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
    uint a = n.field[base].x;
    uint b = n.field[base + 1].x;
    uint c = n.field[base + FieldSide].x;
    uint d = n.field[base + FieldSide + 1].x;
    float top = float(a & 0xFFu) + ((float(b & 0xFFu) - float(a & 0xFFu)) * tx);
    float bottom = float(c & 0xFFu) + ((float(d & 0xFFu) - float(c & 0xFFu)) * tx);
    float density = (top + ((bottom - top) * ty)) * (1.0 / 255.0);
    float hTop = float((a >> 8) & 0xFFu) + ((float((b >> 8) & 0xFFu) - float((a >> 8) & 0xFFu)) * tx);
    float hBottom = float((c >> 8) & 0xFFu) + ((float((d >> 8) & 0xFFu) - float((c >> 8) & 0xFFu)) * tx);
    float height = (hTop + ((hBottom - hTop) * ty)) * HeightStep;
    float3 root = onGround(n, x, y, u, v);
    float3 r = relativeOf(g, root);
    float distance = length(r);
    float share = shareAt(distance) * density;
    bool kept = valid && density > 0.0 && roll < share && height > 0.01;

    // Its clump (Voronoi, Ghost's): the nearest of the 3 x 3 jittered points on a ClumpCell grid in the Node's
    // ground plane owns its facing, height, lean and a colour offset, so blades gather in tufts that lean together.
    float3 east = n.east.xyz;
    float3 north = cross(n.up.xyz, east);
    float2 plane = float2(dot(root, east), dot(root, north)) / ClumpCell;
    float2 cell = floor(plane);
    float best = 1e9;
    uint clump = 0;
    for (int cy = -1; cy <= 1; cy++)
    {
        for (int cx = -1; cx <= 1; cx++)
        {
            int2 c = int2(cell) + int2(cx, cy);
            uint ch = bladeHash(bladeHash(n.hash ^ 0x5bd1e995u, uint(c.x)), uint(c.y));
            float2 point = float2(c) + float2(unitOf(ch), unitOf(bladeHash(ch, 9u)));
            float2 dd = plane - point;
            float d2 = dot(dd, dd);
            clump = d2 < best ? ch : clump;
            best = min(best, d2);
        }
    }

    // Its kind, by the Field's weights at the nearest texel.
    uint weights = n.field[(uint(round(fy)) * FieldSide) + uint(round(fx))].y;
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
    uint phase = (bladeHash(clump, 5u) >> 24u) + ((bladeHash(h, 6u) >> 28u) & 0xFu);
    float width = KindWidths[kind] * (0.75 + (0.5 * unitOf(bladeHash(h, 7u))));

    // Near while it stands over 40 pixels tall on screen.
    float pixels = (height * jitter) * view->projection.y * float(area.y) * 0.5 / max(distance, 1e-3);
    bool near = pixels > 40.0;
    uint slot;
    uint limit = near ? nearCapacity : farCapacity;
    if (kept)
    {
        uint band = distance <= settings->distances.y ? 0u : distance <= settings->distances.z ? 1u : 2u;
        InterlockedAdd(counts[26 + band], 1u);
        InterlockedAdd(counts[near ? 1 : 2], 1u, slot);
        if (slot < limit)
        {
            Blade blade;
            blade.root = root;
            blade.node = item.node | (kind << 16u);
            blade.size = packPair(height * jitter, width, SizeRange);
            // The sun's visibility, once per blade at 0.6 of its height, off the shadow maps (the maintainer's option A,
            // 2026-12-21): a per-pixel lookup cost about 1 ms on thin blades. Contact shadows stay per pixel.
            float3 up = n.up.xyz;
            float3 mid = toView(relativeOf(g, root + (up * (0.6 * height * jitter))));
            float3 upView = toView(turn(g, up));
            float sun = sunLight(view->shadow, mid, upView);
            blade.fade = packPair(share - roll, sun, FadeRange);
            blade.gust = packPair(gustAt(r, false), gustAt(relativeOf(before, root), true), GustRange);
            blade.shape = shape;
            blade.color = uint(saturate(color.r * 4.0) * 255.0) | (uint(saturate(color.g * 4.0) * 255.0) << 8u)
                | (uint(saturate(color.b * 4.0) * 255.0) << 16u) | ((phase & 0xFFu) << 24u);
            blade.pad0 = 0;
            blade.pad1 = 0;
            blade.pad2 = 0;
            blades[(near ? 0u : farFirst) + slot] = blade;
        }
        else
        {
            counts[3] = 1;
        }
    }
}

// The two counted indirect draws, their counts clamped to the lists' capacities.
[shader("compute")]
[numthreads(1, 1, 1)]
void grassDraws()
{
    // VkDrawIndexedIndirectCommand: indexCount, instanceCount, firstIndex, vertexOffset, firstInstance.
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

    // VkDrawIndirectCommand, pulled: vertexCount, instanceCount, firstVertex, firstInstance.
    counts[18] = counts[9] * 39;
    counts[19] = 1;
    counts[20] = 0;
    counts[21] = 0;
    counts[22] = counts[14] * 15;
    counts[23] = 1;
    counts[24] = 0;
    counts[25] = farFirst;
}

// The index buffers' contents (GrassDraw.BladeIndices), for the pulled draws.
static const uint NearIndices[39] = { 0, 1, 3, 0, 3, 2, 2, 3, 5, 2, 5, 4, 4, 5, 7, 4, 7, 6, 6, 7, 9, 6, 9, 8, 8, 9, 11, 8, 11, 10,
    10, 11, 13, 10, 13, 12, 12, 13, 14 };
static const uint FarIndices[15] = { 0, 1, 3, 0, 3, 2, 2, 3, 5, 2, 5, 4, 4, 5, 6 };

// Which blade and which of its vertices a draw's vertex is: instanced, the instance and the indexed vertex; pulled,
// from the vertex id, with the list's first blade as the draw's first instance.
void bladeVertexOf(uint vertexId, uint instanceId, out uint blade, out uint vertex)
{
    bool near = instanceId < farFirst;
    uint per = near ? 39u : 15u;
    uint local = vertexId % per;
    uint pulled = near ? NearIndices[local] : FarIndices[local];
    blade = Pull != 0 ? instanceId + (vertexId / per) : instanceId;
    vertex = Pull != 0 ? pulled : vertexId;
}

// ---------------------------------------------------------------------------------------------------------------------
// The draws.

struct BladeOut
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 normal : NORMAL;
    float3 color : COLOR;
    float3 sway : TEXCOORD0;
    float2 along : TEXCOORD1;     // x: 0 at the root to 1 at the tip; y: -1 to 1 across
    nointerpolation float sun : TEXCOORD2; // the blade's sun visibility from the blade pass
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
    float3 sway;
};

// One vertex of a blade, placed by this Frame's pose or the last's: the shape in the Node's axes, bent by the gust,
// then camera-relative through the group transform exactly as mesh.slang places a vertex.
Placed placedBlade(Blade blade, uint vertex, bool near, bool before)
{
    GrassNode n = nodes[blade.node & 0xFFFFu];
    GroupView g = before ? view->previousGroups[n.group & IndexMask] : groups[n.group & IndexMask];
    float4 windNow = before ? view->previousWind : view->wind;
    float time = before ? view->previousWindTime.x : view->windTime.x;
    float2 size = unpackPair(blade.size, SizeRange);
    float2 gusts = unpackPair(blade.gust, GustRange);
    float headroom = unpackPair(blade.fade, FadeRange).x;

    // The blade's frame in the Node's axes: up, the facing it leans along, and the side its width spans.
    float3 up = n.up.xyz;
    float3 east = n.east.xyz;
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
    float leave = min(saturate(headroom / 0.05), saturate((far - distance) / (0.15 * far))) * n.up.w;
    float height = size.x * smoothstep(0.0, 1.0, leave);
    float widen = distance <= settings->distances.y ? 1.0 : min(distance, settings->distances.z) / settings->distances.y;
    float pixel = 2.0 * distance / (view->projection.y * float(area.y));
    float width = max(size.y * widen, 1.2 * pixel);

    // The wind: the travelling gust bends the tip and the middle points downwind, a sway on the blade's phase rides on
    // it. The Zone's wind is in frame axes: into the Node's through the group's turn.
    float3 windFrame = windNow.xyz;
    float3 windNode = float3(dot(g.row0.xyz, windFrame), dot(g.row1.xyz, windFrame), dot(g.row2.xyz, windFrame));
    windNode -= up * dot(windNode, up);
    float strength = length(windNode);
    float3 downwind = strength > 1e-5 ? windNode / strength : forward;
    float gust = before ? gusts.y : gusts.x;
    // 48 cycles a wind period, 0.75 Hz: a whole number, so the clock wraps without a jump.
    float sway = sin(6.28318530718 * frac((48.0 * time / 64.0) + (float(blade.color >> 24u) / 255.0)));
    float bend = saturate(strength * (0.25 + (0.45 * gust)) + (0.05 * strength * sway));

    // The control points: the root, two shaping points and the tip; the lean and the curl first, then the wind.
    float3 p0 = blade.root;
    float3 p1 = p0 + (up * (height * 0.35));
    float3 p2 = p0 + (up * (height * (0.7 - (0.2 * lean)))) + (forward * (height * lean * 0.4));
    float3 p3 = p0 + (up * (height * (1.0 - (0.6 * lean * lean) - (0.3 * curl * lean)))) + (forward * (height * (lean + (0.2 * curl))));
    float3 push = downwind * (height * bend);
    p2 += push * 0.4;
    p3 += push - (up * (height * 0.35 * bend * bend));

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
    float3 tangent = normalize(bezierTangent(p0, p1, p2, p3, max(t, 0.02)));

    // The width's profile: parallel-sided to 0.7 of the length, then to a point; the twist turns it about the tangent.
    float profile = t < 0.7 ? 1.0 : (1.0 - t) / 0.3;
    float angle = twist * t;
    float3 across3 = (side * cos(angle)) + (cross(tangent, side) * sin(angle));
    float3 local = at + (across3 * (0.5 * width * profile * across));

    // The normal: the face's, bent out across the width (a rounded blade), towards up with distance (specular
    // anti-aliasing from the clump's normal).
    float3 face = normalize(cross(across3, tangent));
    float3 rounded = normalize(face + (across3 * (0.55 * across)));
    float3 normal = normalize(lerp(rounded, up, saturate(distance / 40.0) * 0.6));

    Pose pose = before ? poseBefore(view) : poseNow(view, groups);
    precise float3 relative = (g.high.xyz + turn(g, local)) + g.low.xyz;
    float3 viewPosition = toViewOf(pose, relative);
    Placed p;
    p.position = jittered(view, clipWith(pose.projection, view->depth, viewPosition));
    p.viewPosition = viewPosition;
    p.normal = toViewOf(pose, turn(g, normal));
    p.sway = float3(0.0);
    return p;
}

Blade bladeAt(uint instance)
{
    return blades[instance];
}

[shader("vertex")]
BladeOut bladeVertex(uint vertexId : SV_VertexID, uint instanceId : SV_VulkanInstanceID)
{
    uint instance;
    uint vertex;
    bladeVertexOf(vertexId, instanceId, instance, vertex);
    bool near = instanceId < farFirst;
    Blade blade = bladeAt(instance);
    Placed p = placedBlade(blade, vertex, near, false);
    uint last = near ? 14u : 6u;
    BladeOut o;
    o.position = p.position;
    o.viewPosition = p.viewPosition;
    o.normal = p.normal;
    o.color = float3(float(blade.color & 0xFFu), float((blade.color >> 8u) & 0xFFu), float((blade.color >> 16u) & 0xFFu)) * (1.0 / (255.0 * 4.0));
    o.sway = p.sway;
    o.sun = unpackPair(blade.fade, FadeRange).y;
    o.along = float2(vertex == last ? 1.0 : alongOf(vertex, near), vertex == last ? 0.0 : ((vertex & 1u) == 0u ? -1.0 : 1.0));
    return o;
}

[shader("vertex")]
BladePrepassOut bladePrepassVertex(uint vertexId : SV_VertexID, uint instanceId : SV_VulkanInstanceID)
{
    uint instance;
    uint vertex;
    bladeVertexOf(vertexId, instanceId, instance, vertex);
    bool near = instanceId < farFirst;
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
    s.occlusion = lerp(0.8, 1.0, t);
    s.threshold = 1.0;
    s.rim = 1.0;
    // Lit through from behind, a blade glows yellow-green (the Reference Set's backlit blades): more than its own
    // colour passes, shifted towards yellow, within foliageColor's energy cap.
    s.transmission = foliageColor(base * float3(1.35, 1.3, 0.8));
    s.emitted = float3(0.0);
    uint mode = uint(settings->debug.x);
    if (mode == 3u)
    {
        return stored(base * view->light.rgb * 0.3);
    }

    LightSample first;
    LightSample second;
    float shadow = mode == 1u ? 1.0 : input.sun * contactAt(view, input.position);
    lightsAt(view, shadow, input.viewPosition, first, second);
    AmbientSample ambient;
    if (mode == 2u)
    {
        ambient.irradiance = view->sky.rgb;
        ambient.radiance = view->sky.rgb;
        ambient.average = view->sky.rgb;
        ambient.visibility = 1.0;
        ambient.canopy = 1.0;
    }
    else
    {
        ambient = ambientAt(view, s, input.viewPosition, n);
    }

    return stored(lightSurface<ShadingModel>(s, first, second, ambient, view->materials));
}
