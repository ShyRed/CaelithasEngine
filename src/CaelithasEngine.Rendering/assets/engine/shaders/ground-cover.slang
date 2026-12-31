// The Ground Cover map (CaelithasEngine.Rendering.Views.GroundCover): every drawn Node's Grass Field, splatted from
// above into a square around the first View's camera on a plane kept still between anchors, then resolved into what
// terrain.slang reads: the sward's colour, its cover, the litter that shows through it and whether a field reached
// the texel at all. Addressed toroidally: a texel's place in the images is its place on the anchor's lattice modulo the
// side, so when the centre moves only the band that enters is cleared, splatted and resolved, and when a Node arrives, grows
// in or leaves only the box it falls on. GroundCover.Twin is its CPU mirror; docs/design/ground-cover.md gives the reasons.

// One drawn Node for this map: its field and ground on the GPU (GrassDraw's slice), and how far its origin lies from
// the map's centre.
struct CoverNode
{
    uint2* field;        // its Grass Field: FieldSide squared texels, two words each (GrassFieldTexel)
    float4* ground;      // its ground points, Samples squared, from its origin in body-fixed axes
    float4 offset;       // xyz: the Node's origin less the map's anchor, body-fixed axes; w: its arrival, 0 to 1
};

[[vk::push_constant]] cbuffer GroundCoverPush
{
    CoverNode* nodes;
    uint* sums;          // Planes planes of Side squared: colour r, g, b in ColourScale, cover, litter shown and height
                         // in 255ths, each times the arrival in WeightScale; the weight; the samples
    float4 east;         // the map's x axis in body-fixed axes; w: metres per texel
    float4 north;        // its y axis; w: texels per side
    int4 bandA;          // the texels to draw, on the map from its corner: x0, y0, x1, y1, ends excluded; two rectangles
    int4 bandB;          // that never overlap, the whole map in bandA for a whole redraw
    int4 shift;          // xy: the centre's texels from the anchor's, which take a texel on the map to its place in the
                         // images (Physical)
    float flowerCover;   // a drift's cover from above at a full flowers byte: the Quality's FlowerRho heads per m² of
                         // grass.slang's HeadRadius, as the blades take past the heads
};

[[vk::binding(0, 0)]] [format("rgba8")] RWTexture2D<float4> swardOut;
[[vk::binding(1, 0)]] [format("rgba8")] RWTexture2D<float4> groundOut;

static const uint FieldSide = 257;
static const uint FieldPerQuad = 4;
static const uint Quads = 64;
static const uint Samples = Quads + 1;
static const uint Planes = 8;
static const float ColourScale = 65536.0;
static const float WeightScale = 256.0;

// The kinds' colours, grass.slang's KindColors: the sward's colour is theirs by the field's weights.
static const float3 CoverKinds[4] = { float3(0.105, 0.185, 0.033), float3(0.076, 0.170, 0.045), float3(0.190, 0.180, 0.065), float3(0.064, 0.132, 0.033) };

// The flower kinds' colours, grass.slang's CardColors; the sward carries a drift's colour past the heads by the push
// constants' flowerCover.
static const float3 CoverFlowers[4] = { float3(0.76, 0.74, 0.62), float3(0.66, 0.46, 0.03), float3(0.74, 0.18, 0.36), float3(0.70, 0.45, 0.03) };

bool inBand(int2 at, int4 band)
{
    return all(at >= band.xy) && all(at < band.zw);
}

// A texel on the map, from its corner, to its index in the images and the sums: its place on the anchor's lattice
// modulo the side.
uint physical(int2 at, int side)
{
    int2 p = ((at + shift.xy) % side + side) % side;
    return (uint(p.y) * uint(side)) + uint(p.x);
}

// Field texel (i, j) of a Node, a thread each: its ground point on the chunk's triangles, as SurfaceGrass places it,
// into the texel of the map under it, weighted by the Node's arrival.
[shader("compute")]
[numthreads(64, 1, 1)]
void groundCoverSplat(uint3 group : SV_GroupID, uint3 thread : SV_GroupThreadID)
{
    CoverNode* node = &nodes[group.z]; // never by value: AMD's compiler gets a whole struct with addresses wrong (docs/plans/amd-safe-shaders.md, rule 3)
    float4* ground = node->ground;
    uint2* field = node->field;
    uint i = min((group.x * 64u) + thread.x, FieldSide - 1u);
    uint j = group.y;
    bool inside = (group.x * 64u) + thread.x < FieldSide;
    uint qi = min(i / FieldPerQuad, Quads - 1u);
    uint qj = min(j / FieldPerQuad, Quads - 1u);
    float tx = float(i - (qi * FieldPerQuad)) / float(FieldPerQuad);
    float ty = float(j - (qj * FieldPerQuad)) / float(FieldPerQuad);
    float3 p00 = ground[(qj * Samples) + qi].xyz;
    float3 p10 = ground[(qj * Samples) + qi + 1u].xyz;
    float3 p01 = ground[((qj + 1u) * Samples) + qi].xyz;
    float3 p11 = ground[((qj + 1u) * Samples) + qi + 1u].xyz;
    float3 p = tx >= ty
        ? p00 + ((p10 - p00) * tx) + ((p11 - p10) * ty)
        : p00 + ((p11 - p01) * tx) + ((p01 - p00) * ty);
    float3 q = p + node->offset.xyz;
    float texel = east.w;
    float side = north.w;
    // Its texel on the lattice of a map centred on the anchor, which never moves while the camera walks, then on this map.
    float2 m = (float2(dot(q, east.xyz), dot(q, north.xyz)) / texel) + (side * 0.5);
    int2 at = int2(floor(m)) - shift.xy;
    bool onMap = inside && all(at >= int2(0, 0)) && all(at < int2(int(side), int(side))) && (inBand(at, bandA) || inBand(at, bandB));
    uint t = onMap ? physical(at, int(side)) : 0u;
    uint plane = uint(side) * uint(side);

    uint2 word = field[(j * FieldSide) + i];
    float density = float(word.x & 0xFFu);
    float height = float((word.x >> 8u) & 0xFFu);
    float w0 = float(word.y & 0xFFu);
    float w1 = float((word.y >> 8u) & 0xFFu);
    float w2 = float((word.y >> 16u) & 0xFFu);
    float w3 = max(255.0 - w0 - w1 - w2, 0.0);
    float litter = float(word.y >> 24u) * (255.0 - density) / 255.0;
    float3 colour = ((CoverKinds[0] * w0) + (CoverKinds[1] * w1) + (CoverKinds[2] * w2) + (CoverKinds[3] * w3)) / 255.0;
    float flowers = float((word.x >> 16u) & 0xFFu) * (flowerCover / 255.0);
    colour = lerp(colour, CoverFlowers[min(word.x >> 24u, 3u)], saturate(flowers));
    float a = node->offset.w;
    if (onMap)
    {
        InterlockedAdd(sums[t], uint((colour.r * a * ColourScale) + 0.5));
        InterlockedAdd(sums[plane + t], uint((colour.g * a * ColourScale) + 0.5));
        InterlockedAdd(sums[(2u * plane) + t], uint((colour.b * a * ColourScale) + 0.5));
        InterlockedAdd(sums[(3u * plane) + t], uint((density * a * WeightScale) + 0.5));
        InterlockedAdd(sums[(4u * plane) + t], uint((litter * a * WeightScale) + 0.5));
        InterlockedAdd(sums[(5u * plane) + t], uint((height * a * WeightScale) + 0.5));
        InterlockedAdd(sums[(6u * plane) + t], uint((a * WeightScale) + 0.5));
        InterlockedAdd(sums[(7u * plane) + t], 1u);
    }
}

// The sums of bandA's texels back to 0, before a band's splat; a whole redraw fills the buffer instead.
[shader("compute")]
[numthreads(8, 8, 1)]
void groundCoverClear(uint3 id : SV_DispatchThreadID)
{
    int side = int(north.w);
    int2 at = bandA.xy + int2(id.xy);
    if (!inBand(at, bandA))
    {
        return;
    }

    uint plane = uint(side) * uint(side);
    uint t = physical(at, side);
    for (uint c = 0; c < Planes; c++)
    {
        sums[(c * plane) + t] = 0u;
    }
}

// Each map texel of bandA: the mean of what fell in it, or of its 3 x 3 neighbours on the map where the lattice left it
// empty. The colour is stored as its square root, for precision in 8 bits; known is the share of the samples' full
// arrival.
[shader("compute")]
[numthreads(8, 8, 1)]
void groundCoverResolve(uint3 id : SV_DispatchThreadID)
{
    uint side = uint(north.w);
    int2 at = bandA.xy + int2(id.xy);
    if (!inBand(at, bandA))
    {
        return;
    }

    uint plane = side * side;
    uint t = physical(at, int(side));
    float4 sum0 = float4(float(sums[t]), float(sums[plane + t]), float(sums[(2u * plane) + t]), float(sums[(3u * plane) + t]));
    float4 sum1 = float4(float(sums[(4u * plane) + t]), float(sums[(5u * plane) + t]), float(sums[(6u * plane) + t]), float(sums[(7u * plane) + t]));
    bool empty = sum1.w < 0.5;
    float4 around0 = float4(0.0, 0.0, 0.0, 0.0);
    float4 around1 = float4(0.0, 0.0, 0.0, 0.0);
    for (int dy = -1; dy <= 1; dy++)
    {
        for (int dx = -1; dx <= 1; dx++)
        {
            int2 n = clamp(at + int2(dx, dy), int2(0, 0), int2(int(side) - 1, int(side) - 1));
            uint u = physical(n, int(side));
            around0 += float4(float(sums[u]), float(sums[plane + u]), float(sums[(2u * plane) + u]), float(sums[(3u * plane) + u]));
            around1 += float4(float(sums[(4u * plane) + u]), float(sums[(5u * plane) + u]), float(sums[(6u * plane) + u]), float(sums[(7u * plane) + u]));
        }
    }

    float4 s0 = empty ? around0 : sum0;
    float4 s1 = empty ? around1 : sum1;
    float weight = s1.z / WeightScale;
    float inverse = weight > 0.0 ? 1.0 / weight : 0.0;
    float3 colour = s0.rgb * (inverse / ColourScale);
    float cover = s0.a * (inverse / (WeightScale * 255.0));
    float litter = s1.x * (inverse / (WeightScale * 255.0));
    float height = s1.y * (inverse / (WeightScale * 255.0));
    float known = s1.w > 0.5 ? saturate(weight / s1.w) : 0.0;
    uint2 texel = uint2(t % side, t / side);
    swardOut[texel] = float4(sqrt(saturate(colour)), saturate(cover));
    groundOut[texel] = float4(saturate(litter), known, saturate(height), 0.0);
}
