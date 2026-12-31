// The GPU Scatter (CaelithasEngine.Rendering.Views.GpuScatter): places one visual-only Scatter Layer, such as grass, on
// one Node, straight into the instance pool. Procedural's SurfaceScatter.PlaceMirror is the CPU mirror: every decision
// here repeats one of its steps in the same integer or float operations, compiled with -fp-mode precise so no add or
// multiply fuses, so the two keep the same cells with the same priorities. ScatterGpuInput documents the input words.
// docs/design/procedural-content.md#gpu-scatter gives the reasons.
//
// Two dispatches per Node: scatterCandidates, one thread per window cell (the Node's cells and two around them), finds
// each cell's candidate on its own face and whether it passes the density, altitude and slope masks; scatterPlace, one
// thread per Node cell, keeps a candidate that no stronger one within the spacing beats and that keeps its clearance
// from the CPU layers' instances, and appends its Instance record.

#include "instances.slang"

static const uint GroupSize = 64;

// A whole cell in the fixed point of an offset inside it: 2^20 (CubeLattice.One).
static const int One = 1 << 20;
static const float OneOver = 1.0 / 1048576.0;
static const int Reach = 2;

// A Surface Chunk's grid: 64 quads, samples with a one-sample border (SurfaceChunk.Stride, IndexOf).
static const int Quads = 64;
static const int Stride = 67;
static const uint ChunkSamples = 67 * 67;

// ScatterGpuInput's layout.
static const uint SlotWords = 96;
static const uint SlotStride = 16;
static const uint ClearanceStride = 6;

// One window cell's candidate.
struct Candidate
{
    int priority;        // its 12-bit priority, or -1 where there is none or a mask dropped it
    int u;               // its offset in its cell along the centre Node's face's s, in 2^-20 of a cell
    int v;
    uint keyLow;         // its cell on its own face: face << 58 | y << 29 | x
    uint keyHigh;
    uint slot;           // which of the nine Nodes holds it
};

// Whether the pipeline writes the probe, for tests.
[[vk::constant_id(0)]] const uint Probes = 0;

[[vk::push_constant]] cbuffer Place
{
    uint* words;           // ScatterGpuInput.Words
    float* heights;        // ScatterGpuInput.Heights: nine chunks
    float* points;         // ScatterGpuInput.Points: the centre chunk's ground points from the origin, three floats each
    Candidate* candidates; // one per window cell
    Instance* instances;   // the instance pool from the group's first slot
    uint* counts;          // [0]: instances appended; [1 + v]: of variant v
    uint4* probe;          // per appended instance its key and priority, written only by a pipeline that Probes
    uint* rows;            // per variant, its mesh's row
    float4 base;           // the quaternion from a mesh's axes into the body's: x east, y up, z east x up
};

uint word(uint index)
{
    return words[index];
}

int64_t signedWide(uint index)
{
    return int64_t(uint64_t(words[index]) | (uint64_t(words[index + 1]) << 32));
}

// SplitMix64's finaliser and Seed.At, as CaelithasEngine.Core.Generation.Seed has them.
uint64_t mix(uint64_t z)
{
    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ULL;
    z = (z ^ (z >> 27)) * 0x94D049BB133111EBULL;
    return z ^ (z >> 31);
}

static const uint64_t Gamma = 0x9E3779B97F4A7C15ULL;
static const uint64_t AtSalt = 0x5EEDA70000000002ULL;

uint64_t at(uint64_t seed, uint64_t index)
{
    return mix(mix(seed ^ AtSalt) + ((index + 1) * Gamma));
}

uint64_t layerSeed()
{
    return uint64_t(words[6]) | (uint64_t(words[7]) << 32);
}

// Which third of the 3 x 3 Nodes a cell coordinate falls in, from the low side: 0, 1 or 2. Non-negative on purpose,
// whatever the type: from the signed form, -1, 0 or 1, AMD's Windows shader compiler (driver 26.11.2) split the slot's
// constant into the load's immediate offset and left a negative 32-bit offset, which it zero-extends, so the rows above
// the Node read 4 GiB too far and the device was lost (#144).
uint third(int cell, int cells)
{
    return cell < 0 ? 0u : cell >= cells ? 2u : 1u;
}

// The fold's turn: four 2-bit fields, each -1, 0 or 1 plus one.
int turnPart(uint packed, uint field)
{
    return int((packed >> (2 * field)) & 3u) - 1;
}

// CubeLattice.ToCaller: an offset turned from the cell's own frame into the caller's; a flip takes it from the far side.
int2 toCaller(uint frame, int u, int v)
{
    int2 p = (frame & 1u) != 0 ? int2(v, u) : int2(u, v);
    return int2((frame & 2u) != 0 ? One - p.x : p.x, (frame & 4u) != 0 ? One - p.y : p.y);
}

// i and j are never -1 here (each caller's cell lies in its owning Node): the +1 border would fold into the immediate
// offset and leave a negative register offset, as in #144.
int chunkIndex(int i, int j)
{
    return ((j + 1) * Stride) + i + 1;
}

// LayerPlan.Grows: the altitude and slope masks on the owning chunk's triangle, in float adds and multiplies only.
bool grows(uint slot, int cx, int cy, int u, int v, float slopeS, float slopeT)
{
    float toQuads = asfloat(word(13));
    precise float fx = (float(cx) + (float(u) * OneOver)) * toQuads;
    precise float fy = (float(cy) + (float(v) * OneOver)) * toQuads;
    int i = min(int(fx), Quads - 1);
    int j = min(int(fy), Quads - 1);
    precise float tx = fx - float(i);
    precise float ty = fy - float(j);
    uint first = slot * ChunkSamples;
    float h00 = heights[first + chunkIndex(i, j)];
    float h10 = heights[first + chunkIndex(i + 1, j)];
    float h01 = heights[first + chunkIndex(i, j + 1)];
    float h11 = heights[first + chunkIndex(i + 1, j + 1)];
    precise float gs;
    precise float gt;
    if (tx >= ty)
    {
        gs = h10 - h00;
        gt = h11 - h10;
    }
    else
    {
        gs = h11 - h01;
        gt = h01 - h00;
    }

    precise float height = (h00 + (gs * tx)) + (gt * ty);
    precise float slope = ((gs * gs) * slopeS) + ((gt * gt) * slopeT);
    return height >= asfloat(word(8)) && height <= asfloat(word(9)) && slope <= asfloat(word(10));
}

[shader("compute")]
[numthreads(GroupSize, 1, 1)]
void scatterCandidates(uint3 id : SV_DispatchThreadID)
{
    int cells = int(word(0));
    int origin = int(word(1));
    int side = int(word(2));
    if (id.x >= uint(side * side))
    {
        return;
    }

    Candidate result;
    result.priority = -1;
    result.u = 0;
    result.v = 0;
    result.keyLow = 0;
    result.keyHigh = 0;
    result.slot = 0;
    int cx = int(id.x % uint(side)) - origin;
    int cy = int(id.x / uint(side)) - origin;
    uint slot = (third(cy, cells) * 3u) + third(cx, cells);
    uint s = SlotWords + (slot * SlotStride);
    if (word(s) == 0)
    {
        candidates[id.x] = result;
        return;
    }

    // The cell on its owning Node, then on that Node's face.
    uint turn = word(s + 2);
    int localX = (turnPart(turn, 0) * cx) + (turnPart(turn, 1) * cy) + int(word(s + 3));
    int localY = (turnPart(turn, 2) * cx) + (turnPart(turn, 3) * cy) + int(word(s + 4));
    uint64_t x = uint64_t(uint(localX) + word(s + 5));
    uint64_t y = uint64_t(uint(localY) + word(s + 6));
    uint face = word(s + 1);

    // LayerPlan.Dropped: inside a cube corner's square that another face owns.
    uint64_t faceCells = uint64_t(word(4)) | (uint64_t(word(5)) << 32);
    uint64_t corner = uint64_t(word(3));
    bool highX = x >= faceCells - corner;
    bool highY = y >= faceCells - corner;
    uint cornerBit = (highX ? 1u : 0u) | (highY ? 2u : 0u);
    if ((x < corner || highX) && (y < corner || highY) && (word(s + 8) & (1u << cornerBit)) != 0)
    {
        candidates[id.x] = result;
        return;
    }

    uint64_t key = (uint64_t(face) << 58) | (y << 29) | x;
    uint64_t hash = at(layerSeed(), key);
    int u = int(hash >> 44);
    int v = int((hash >> 24) & 0xFFFFFULL);
    if (int(hash & 0xFFFULL) >= int(word(s + 11)) || !grows(slot, localX, localY, u, v, asfloat(word(s + 12)), asfloat(word(s + 13))))
    {
        candidates[id.x] = result;
        return;
    }

    int2 caller = toCaller(word(s + 7), u, v);
    result.priority = int((hash >> 12) & 0xFFFULL);
    result.u = caller.x;
    result.v = caller.y;
    result.keyLow = uint(key);
    result.keyHigh = uint(key >> 32);
    result.slot = slot;
    candidates[id.x] = result;
}

uint64_t keyOf(Candidate c)
{
    return uint64_t(c.keyLow) | (uint64_t(c.keyHigh) << 32);
}

// A 128-bit unsigned value as two 64-bit halves.
struct Wide
{
    uint64_t low;
    uint64_t high;
};

// a * b for a, b below 2^63, in 32-bit limbs: what SurfaceScatter.Clear squares in Int128.
Wide multiply(uint64_t a, uint64_t b)
{
    uint64_t a0 = a & 0xFFFFFFFFULL;
    uint64_t a1 = a >> 32;
    uint64_t b0 = b & 0xFFFFFFFFULL;
    uint64_t b1 = b >> 32;
    uint64_t p00 = a0 * b0;
    uint64_t p01 = a0 * b1;
    uint64_t p10 = a1 * b0;
    uint64_t middle = (p00 >> 32) + (p01 & 0xFFFFFFFFULL) + (p10 & 0xFFFFFFFFULL);
    Wide r;
    r.low = (middle << 32) | (p00 & 0xFFFFFFFFULL);
    r.high = (a1 * b1) + (p01 >> 32) + (p10 >> 32) + (middle >> 32);
    return r;
}

Wide add(Wide a, Wide b)
{
    Wide r;
    r.low = a.low + b.low;
    r.high = a.high + b.high + (r.low < a.low ? 1ULL : 0ULL);
    return r;
}

bool below(Wide a, Wide b)
{
    return a.high < b.high || (a.high == b.high && a.low < b.low);
}

int64_t magnitude(int64_t value)
{
    return value < 0 ? -value : value;
}

// SurfaceScatter.Clear: whether a point at (x, y), in 2^-20 of this layer's cells from the Node's corner, stands at
// least the clearance from every instance of earlier layer e, both scaled to 2^-20 / (cells x earlier cells) of a Node.
bool clear(uint e, uint slot, int64_t x, int64_t y)
{
    uint earlierCount = word(15);
    uint c = word(17) + (((slot * earlierCount) + e) * ClearanceStride);
    int64_t bound = signedWide(c);
    Wide limit;
    limit.low = uint64_t(word(c + 2)) | (uint64_t(word(c + 3)) << 32);
    limit.high = uint64_t(word(c + 4)) | (uint64_t(word(c + 5)) << 32);
    uint header = word(18) + (4 * e);
    int64_t earlierCells = int64_t(word(header));
    int earlierOrigin = int(word(header + 1));
    int earlierSide = int(word(header + 2));
    uint data = word(header + 3);
    int64_t cells = int64_t(word(0));
    int64_t px = x * earlierCells;
    int64_t py = y * earlierCells;
    int64_t unit = cells * int64_t(One);
    int reach = int(bound / unit) + 2;
    int ex = int(px / unit);
    int ey = int(py / unit);
    for (int cy = ey - reach; cy <= ey + reach; cy++)
    {
        for (int cx = ex - reach; cx <= ex + reach; cx++)
        {
            uint w = data + (2 * uint(((cy + earlierOrigin) * earlierSide) + cx + earlierOrigin));
            uint u = words[w];
            if (u == 0xFFFFFFFFu)
            {
                continue;
            }

            int64_t dx = (((int64_t(cx) * One) + int64_t(u)) * cells) - px;
            int64_t dy = (((int64_t(cy) * One) + int64_t(words[w + 1])) * cells) - py;
            if (magnitude(dx) < bound && magnitude(dy) < bound)
            {
                Wide sum = add(multiply(uint64_t(magnitude(dx)), uint64_t(magnitude(dx))), multiply(uint64_t(magnitude(dy)), uint64_t(magnitude(dy))));
                if (below(sum, limit))
                {
                    return false;
                }
            }
        }
    }

    return true;
}

// LayerPlan.Variant: the variant a 16-bit roll picks by the weights.
uint variantOf(int roll)
{
    uint variants = word(14);
    for (uint i = 0; i < variants; i++)
    {
        if (roll < int(word(32 + i)))
        {
            return i;
        }
    }

    return variants - 1;
}

// The Hamilton product a b: b's turn first, then a's.
float4 product(float4 a, float4 b)
{
    return float4(
        (a.w * b.xyz) + (b.w * a.xyz) + cross(a.xyz, b.xyz),
        (a.w * b.w) - dot(a.xyz, b.xyz));
}

uint snorm(float value)
{
    return uint(int(round(clamp(value, -1.0, 1.0) * 32767.0))) & 0xFFFFu;
}

float3 pointAt(int i, int j)
{
    uint at = 3 * uint(chunkIndex(i, j));
    return float3(points[at], points[at + 1], points[at + 2]);
}

[shader("compute")]
[numthreads(GroupSize, 1, 1)]
void scatterPlace(uint3 id : SV_DispatchThreadID)
{
    int cells = int(word(0));
    int origin = int(word(1));
    int side = int(word(2));
    if (id.x >= uint(cells * cells))
    {
        return;
    }

    int cx = int(id.x % uint(cells));
    int cy = int(id.x / uint(cells));
    int w = ((cy + origin) * side) + cx + origin;
    Candidate self = candidates[w];
    if (self.priority < 0)
    {
        return;
    }

    // SurfaceScatter.Survivors: no passing candidate within the spacing with a higher priority, ties to the larger key.
    uint64_t key = keyOf(self);
    int64_t limit = signedWide(SlotWords + (self.slot * SlotStride) + 9);
    for (int dy = -Reach; dy <= Reach; dy++)
    {
        for (int dx = -Reach; dx <= Reach; dx++)
        {
            int o = w + (dy * side) + dx;
            Candidate other = candidates[o];
            if (other.priority < self.priority || o == w || (other.priority == self.priority && keyOf(other) < key))
            {
                continue;
            }

            int64_t ddx = (int64_t(dx) * One) + int64_t(other.u) - int64_t(self.u);
            int64_t ddy = (int64_t(dy) * One) + int64_t(other.v) - int64_t(self.v);
            int64_t pair = max(limit, signedWide(SlotWords + (other.slot * SlotStride) + 9));
            if ((ddx * ddx) + (ddy * ddy) < pair)
            {
                return;
            }
        }
    }

    // SurfaceScatter.Instances: the clearance from each earlier CPU layer's instances.
    int64_t x = (int64_t(cx) * One) + int64_t(self.u);
    int64_t y = (int64_t(cy) * One) + int64_t(self.v);
    uint earlier = word(15);
    for (uint e = 0; e < earlier; e++)
    {
        if (!clear(e, self.slot, x, y))
        {
            return;
        }
    }

    // SurfaceScatter.Emit: the ground point on the triangle the renderer draws, and the attributes from a second hash.
    float toQuads = asfloat(word(13));
    float fx = (float(cx) + (float(self.u) * OneOver)) * toQuads;
    float fy = (float(cy) + (float(self.v) * OneOver)) * toQuads;
    int i = min(int(fx), Quads - 1);
    int j = min(int(fy), Quads - 1);
    float tx = fx - float(i);
    float ty = fy - float(j);
    float3 p00 = pointAt(i, j);
    float3 p11 = pointAt(i + 1, j + 1);
    float3 ground = tx >= ty
        ? p00 + ((pointAt(i + 1, j) - p00) * tx) + ((p11 - pointAt(i + 1, j)) * ty)
        : p00 + ((p11 - pointAt(i, j + 1)) * tx) + ((pointAt(i, j + 1) - p00) * ty);

    uint64_t attributes = at(at(layerSeed(), key), 0);
    uint variant = variantOf(int(attributes >> 48));
    uint turnStep = uint((attributes >> 38) & 0x3FFULL);
    float scale = asfloat(word(11)) + (asfloat(word(12)) * float(uint((attributes >> 14) & 0xFFFFFFULL)) * (1.0 / 16777216.0));

    uint slotIndex;
    InterlockedAdd(counts[0], 1u, slotIndex);
    if (slotIndex >= word(16))
    {
        return;
    }

    InterlockedAdd(counts[1 + variant], 1u);

    // A turn about the mesh's up axis, then the base into the body's axes: about y by the angle turns x towards -z,
    // east towards north.
    float angle = float(turnStep) * (3.14159265358979 / 1024.0);
    float4 q = product(base, float4(0.0, sin(angle), 0.0, cos(angle)));
    Instance record;
    record.position = ground;
    record.scale = scale;
    record.rotation = uint2(snorm(q.x) | (snorm(q.y) << 16), snorm(q.z) | (snorm(q.w) << 16));
    record.mesh = (rows[variant] & IndexMask) | FlagScatter;
    record.albedo = 0x3FFFFFFFu;
    instances[slotIndex] = record;
    if (Probes != 0u)
    {
        probe[slotIndex] = uint4(self.keyLow, self.keyHigh, uint(self.priority), variant);
    }
}
