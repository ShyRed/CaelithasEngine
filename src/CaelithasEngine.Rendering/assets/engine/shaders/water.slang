// Liquid on a terrain (CaelithasEngine.Rendering.Terrain.TerrainDraw, TerrainDraw.Water.cs): the terrain's own Nodes
// drawn a second time, lifted from the ground to the liquid's level, into the depth pre-pass after the ground and then
// shaded with depth EQUAL. The shoreline is where the two surfaces cross, tested per pixel by depth. Opaque: the sea
// floor's colour comes from the ground's own rules at the depth below, not from the pixel behind. docs/design/water.md
// gives the reasons. Lit by a Shading Preset's model, as terrain.slang is: compiled once per preset, linked with the
// preset's module.
// With CLEAR, a request of its own, one sees into it (docs/design/clear-water.md): drawn after all solid things are shaded, over what lies behind, which
// it blends with, or reads bent by its ripples from a copy (Bends). Without it nothing here differs from a file that never had it.

#include "instances.slang"
#include "shadows.slang"
#include "materials.slang"
#include "noise.slang"
import shading;
#include "ambient.slang"
#include "terrain-nodes.slang"

extern struct ShadingModel : IShadingModel;

// The Shading Preset's index (ShadingPreset.Index), which the pre-pass writes into its material byte.
[[vk::constant_id(0)]] const uint Preset = 0;
static const uint PresetAnime = 1;

// Whether these Nodes, or their parents, have a third river (SurfaceChunk.ThirdLines). Pipelines of their own, as few Nodes do: an AMD integrated GPU
// took up to 0.8 ms for asking at every wet one.
[[vk::constant_id(5)]] const uint HasThirds = 0;

// Whether these Nodes, or their parents, have a river at all. A sea's have none, and theirs are the most pixels: without one no line is read, and the
// pre-pass leaves no pixel out, so the depth test comes before it.
[[vk::constant_id(6)]] const uint HasRivers = 1;

#ifdef CLEAR
// SceneBehind's: what was shaded before the water, and how far away it is, reversed-Z, 0 where nothing was drawn.
[[vk::binding(0, 2)]] Sampler2D<float4> behindColour;
[[vk::binding(1, 2)]] Sampler2D<float> behindDepth;

// ClearWaterRules: where the image has gone with the distance, and the sines of the angles it goes between as the eye looks flatter.
[[vk::constant_id(7)]] const float Reach = 150.0;
[[vk::constant_id(8)]] const float Flattest = 0.12;
[[vk::constant_id(9)]] const float Steepest = 0.30;
// Whether what lies behind is read from the copy, bent: ClearWater.Bent. Otherwise the pipeline blends.
[[vk::constant_id(10)]] const uint Bends = 0;
#endif

static const uint WaveCount = 16;            // TerrainWater.Waves
static const uint NoRow = 0xFFFFFFFFu;

// One terrain's liquid in one View: TerrainWater. What one Node's liquid is made of comes with its record instead: its
// layers' four values are the absorption per metre and the refractive index, as float bits, its sward's the
// back-scatter per metre and the level.
struct TerrainWater
{
    float* depths;       // per Tile Pool slot 67 x 67: how far the level lies above the ground, metres; below 0 on dry
                         // ground, under NoLiquid where there is none
    uint* lines;         // likewise: how each sample lies to its river, SurfaceChunk.RiverLines
    uint* thirds;        // per slot: where its own begin, counted from here, 0 for none; then those of each slot that has some, SurfaceChunk.ThirdLines
    uint shoreRow;       // the TerrainMaterial's Shore layer, the sea floor's colour near the surface; NoRow for the
                         // stand-in colours
    float slope;         // each wave's steepest slope, before its lean takes from it
    float4 foam;         // xyz: the eye in cells of the foam's noise, less whole periods, body axes; w: cells per metre
    float4 sward;        // rgb: the ground's colour; w: 0 for none, 1 for one above the shore, 2 for one of all of it
    float4 swash;        // x: the shoreline's slow in and out, -1 to 1; yzw: how far the fine ripples have drifted, cells
    float4 waves[WaveCount]; // xyz: the wave's vector in body axes, radians per metre; w: its phase at the eye
};

// An art choice: Anime's flat tones take this share of the kind's back-scatter, which gives the default water the deep
// tones of a clear open sea. Photoreal draws the kind as it is.
static const float AnimeScatter = 1.0 / 6.0;

static const float NoLiquid = -1e30;
static const float3 Luma = float3(0.2126, 0.7152, 0.0722);

// The waves' share of the slopes that never fades into shape: ripples finer than the finest wave, as slope variance.
static const float FinestVariance = 0.004;
// What of it Photoreal shows as shape close to the eye (fineRipples).
static const float FineVariance = 0.0034;
// How far the reflections' mean ray leans up from the mirror's towards the horizon, per GGX alpha: the facets that can be
// seen there face the eye, and meet the sky about 14 degrees up at a light breeze's roughness.
static const float ReflectionLift = 1.87;
// The water's last centimetres, over which its ripples and reflection fade so it ends in its floor's colour.
static const float ShoreFade = 0.08;
static const uint FoamPeriod = 1024u;        // TerrainWater.FoamPeriod
static const float3 FoamColour = float3(0.50, 0.52, 0.53);
static const float FoamWidth = 0.8;          // metres of beach
static const uint3 FoamKey = uint3(0x5EA15EA1u, 0x0F0A3u, 0x7A5C3u);

// How far a river drawn between samples lies above the ground, of the way to the eye: a tenth of a pixel, so no rounding hides it.
static const float LineLift = 2e-4;

// Metres by which across changes a metre at a river's middle at most. From sample to sample it can't change by more than they lie apart,
// so over half a square of the grid by no more than this, the root of 2.
static const float SteepestAcross = 1.4143;

// A sample beside rivers, as it is drawn. Where samples lie farther apart than half a river's width they miss its bed, and it would break
// into pieces. There the water lies on the ground, and a pixel within half a width of the river's middle shows it. A river
// on its last way into another one is of the second kind (LiquidSample.IsJoining), so a sample knows both and each is drawn whole, right into the other.
// A third is there only in a Node where two of one kind come near each other.
struct RiverSide
{
    float3 across;       // metres from each river's middle, above 0 on its left
    float3 half;         // half the width drawn: from 0 where samples lie a quarter of a width apart to all of it at a half
    float share;         // the same from 0 to 1, of the river that has most
    float depth;         // of water that shows whatever the river does: a sea's, or the river's own where its bed is found
    float lift;          // from the ground to the liquid's surface
};

static const uint HasThird = 0x40000000u;    // SurfaceChunk.HasThird
static const uint SlotSamples = 67u * 67u;   // a Tile Pool slot's

// SurfaceChunk.UnpackRiver: across and the width.
float2 unpackedRiver(uint packed)
{
    float away = float(packed & 0xFFu);
    float wide = float((packed >> 9) & 63u);
    float across = away == 0.0 ? 0.0 : exp2(((away - 1.0) / 16.0) - 4.0);
    float width = wide == 0.0 ? -4096.0 : wide < 16.0 ? -exp2(2.0 + ((wide - 1.0) * 0.5)) : exp2(1.0 + ((wide - 16.0) * (11.0 / 47.0)));
    return float2((packed & 0x100u) != 0u ? -across : across, width);
}

// at: the sample's place among all slots'. spacing: how far apart samples lie, on the way to the coarser grid's twice as far, so both draw the same as
// one takes over. lines, thirds: the row's own, which the caller has read before any branch.
RiverSide besideRiver(uint* lines, uint* thirds, uint at, float depth, float spacing, float above)
{
    if (HasRivers == 0u)
    {
        RiverSide none;
        none.across = float3(0.0, 0.0, 0.0);
        none.half = float3(-2048.0, -2048.0, -2048.0);
        none.share = 0.0;
        none.depth = depth;
        none.lift = depth;
        return none;
    }

    uint line = lines[at];
    float2 one = unpackedRiver(line);
    float2 other = unpackedRiver(line >> 15);
    // As unpackedRiver(0) gives it: no river.
    float2 third = float2(0.0, -4096.0);
    if (HasThirds != 0u)
    {
        // Without another branch: the table's first number stands in where there is no third. Used in one alone, the compiler would read the row's
        // address there, wherever it stands here.
        uint slot = at / SlotSamples;
        uint start = thirds[slot];
        bool isThere = (line & HasThird) != 0u && start != 0u;
        uint packed = thirds[isThere ? start + (at - (slot * SlotSamples)) : 0u];
        third = unpackedRiver(isThere ? packed : 0u);
    }

    float3 width = float3(one.y, other.y, third.y);
    RiverSide o;
    o.across = float3(one.x, other.x, third.x);
    float3 share = select(width > 0.0, saturate((4.0 * spacing / max(width, 1e-3)) - 1.0), 0.0);
    o.half = 0.5 * width * select(width > 0.0, share, 1.0);
    o.share = max(max(share.x, share.y), share.z);
    // A river's own bed counts as dry as its line takes over: that of the river whose water the sample lies in, or a wide one that shows by its bed
    // would lose it beside a narrow one.
    bool3 isIn = abs(o.across) < 0.5 * width;
    float3 ins = select(isIn, share, 1.0);
    float bed = any(isIn) ? min(min(ins.x, ins.y), ins.z) : o.share;
    o.depth = (line & 0x80000000u) != 0u ? lerp(depth, min(depth, -0.01), bed) : depth;
    o.lift = lerp(depth, max(depth, above), o.share);
    return o;
}

RiverSide mixed(RiverSide x, RiverSide y, float k)
{
    RiverSide o;
    o.across = lerp(x.across, y.across, k);
    o.half = lerp(x.half, y.half, k);
    o.share = lerp(x.share, y.share, k);
    o.depth = lerp(x.depth, y.depth, k);
    o.lift = lerp(x.lift, y.lift, k);
    return o;
}

struct WaterVertex
{
    float4 position;
    float3 viewPosition;
    float3 relative;
    float3 up;
    RiverSide river;
    float slope;
};

TerrainWater* waterOf(NodeRecord node)
{
    return (TerrainWater*)view->terrainWater + uint(node.morph.w);
}

// What a pixel needs of a RiverSide, in two: across of each river and the share; and their halves and the depth.
float4 packedAcross(RiverSide side)
{
    return float4(side.across, side.share);
}

float4 packedHalves(RiverSide side)
{
    return float4(side.half, side.depth);
}

// A river thinner than a pixel is drawn a pixel wide, or pixels would hit and miss it along its way: gaps that wander as the eye moves. In full from
// this share of a pixel on, and thinner down to none at the other, or every brook would be a line from space.
static const float FullLineFrom = 0.25;
static const float NoLineBelow = 0.125;

// Half the width each river drawn between samples is drawn at, in metres; below 0 where there is none, as in half. pixel: how far across changes from
// pixel to pixel.
float3 drawnHalves(float3 half, float3 pixel)
{
    float3 share = 2.0 * half / max(pixel, 1e-3);
    return select(half > 0.0 && share < 1.0, 0.5 * pixel * saturate((share - NoLineBelow) / (FullLineFrom - NoLineBelow)), half);
}

// How far inside each of them a pixel lies, in metres; below 0 outside. half: drawnHalves.
float3 insideOf(float4 across, float3 half)
{
    return half - abs(across.xyz);
}

// Whether a pixel lies between two rivers of one kind and not at one: samples on either side go by different rivers there, and across passes 0
// between them, but faster than at a river's own middle. By the triangle's slope along the ground as seen from above, so the same wherever the eye
// is. now: the clip position's xyw, in metres but for the projection; up: in view space.
bool3 isBetweenRivers(float4 across, float3 now, float3 up)
{
    float3 p = float3(now.xy / view->projection.xy, now.z);
    up = float3(up.x, -up.yz);
    float3 dx = ddx(p);
    float3 dy = ddy(p);
    dx -= up * dot(dx, up);
    dy -= up * dot(dy, up);
    float2 ax = ddx(across.xy);
    float2 ay = ddy(across.xy);
    float xx = dot(dx, dx);
    float xy = dot(dx, dy);
    float yy = dot(dy, dy);
    float2 slope = (ax * ax * yy) - (2.0 * ax * ay * xy) + (ay * ay * xx);
    float steepest = SteepestAcross * SteepestAcross * ((xx * yy) - (xy * xy));
    bool isThird = false;
    if (HasThirds != 0u)
    {
        float bx = ddx(across.z);
        float by = ddy(across.z);
        isThird = (bx * bx * yy) - (2.0 * bx * by * xy) + (by * by * xx) > steepest;
    }

    return bool3(slope > steepest, isThird);
}

// Whether a pixel of the surface laid on the ground shows no water: neither a depth nor one of the rivers. Where nothing is laid there, the depth
// test alone tells.
bool isBesideWater(float4 across, float4 halves, float3 pixel, bool3 isBetween)
{
    bool isLaid = across.w > 0.0 && halves.w <= 0.0;
    return isLaid && !any(insideOf(across, drawnHalves(halves.xyz, pixel)) > 0.0 && !isBetween);
}

// The floor's steepness at a sample: the tangent of the angle between its normal and the way up.
float steepnessOf(float3 normal, float3 up)
{
    float c = clamp(dot(normal, up), 0.05, 1.0);
    return sqrt(max(1.0 - (c * c), 0.0)) / c;
}

// The ground's vertex (nodeVertex) lifted by its depth, both morphed alike, so the liquid's surface and the ground cross
// exactly where the drawn depth is 0, at every moment of a morph. Every entry point places its vertex here.
WaterVertex placedWater(uint vertex, uint instance, bool last)
{
    NodeRecord node = nodes[instance];
    NodeVertex place = nodeVertex(node, vertex, last);
    // All it takes from the row, before any branch: AMD's compiler adds the wrong register to an address where it is read in one
    // (docs/design/gpu-workarounds.md, #533).
    TerrainWater* water = waterOf(node);
    float* depths = water->depths;
    uint* lines = water->lines;
    uint* thirds = water->thirds;
    // The parent's depths, or this Node's own there if the parent has none, as no liquid can rise above its ground.
    int di = place.i & int(node.info.z >> 24);
    int dj = place.j & int(node.info.z >> 24);
    uint2 coarser = (node.info.y & 2u) != 0u ? place.at.yz : uint2(ownIndex(node, place.i - di, place.j - dj), ownIndex(node, place.i + di, place.j + dj));
    // Ground drawn lower than it stands has as much more water over it, so the level holds through a step.
    float own = depths[place.at.x] + (place.higher.x * place.left);
    float a = depths[coarser.x] + (place.higher.y * place.left);
    float b = depths[coarser.y] + (place.higher.z * place.left);
    float3 normal;
    float3 normalA;
    float3 normalB;
    normalsOf(node, place, normal, normalA, normalB);
    float3 up = upOf(place.own);
    float3 upA = upOf(place.a);
    float3 upB = upOf(place.b);
    float spacing = node.morph.z * float(node.info.z >> 24);
    float above = LineLift * length(place.p);
    WaterVertex o;
    o.river = besideRiver(lines, thirds, place.at.x, own, spacing * (1.0 + place.k), above);
    float3 lift = up * o.river.lift;
    o.slope = steepnessOf(normal, up);
    // Where the parent has no liquid at one of the two, there is nothing to go to, and the depth stays until it takes over.
    if (place.k != 0.0 && min(a, b) >= NoLiquid)
    {
        RiverSide sideA = besideRiver(lines, thirds, coarser.x, a, 2.0 * spacing, above);
        RiverSide sideB = besideRiver(lines, thirds, coarser.y, b, 2.0 * spacing, above);
        float3 there = ((upA * sideA.lift) + (upB * sideB.lift)) * 0.5;
        lift = place.k == 1.0 ? there : lift + ((there - lift) * place.k);
        o.river = mixed(o.river, mixed(sideA, sideB, 0.5), place.k);
        o.slope += (((steepnessOf(normalA, upA) + steepnessOf(normalB, upB)) * 0.5) - o.slope) * place.k;
    }

    float3 p = place.p + lift;
    if (place.skirt)
    {
        p -= up * node.morph.z;
    }

    o.position = placedClip(place.motion, p, last, o.viewPosition);
    o.relative = p;
    o.up = up;
    // A sample without liquid has no surface to join: its triangles are dropped, as a NaN position drops them.
    if (own < NoLiquid)
    {
        o.position = float4(asfloat(0x7FC00000u));
        o.river.depth = 0.0;
    }

    return o;
}

struct WaterPrepassOut
{
    float4 position : SV_Position;
    float3 normal : NORMAL;
    centroid float3 now : NOW;
    centroid float3 before : BEFORE;
    float4 across : ACROSS;           // packedAcross
    float4 halves : HALVES;           // packedHalves
};

[shader("vertex")]
WaterPrepassOut waterPrepassVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    WaterVertex w = placedWater(vertex, instance, false);
    WaterPrepassOut o;
    o.position = w.position;
    o.normal = toView(turned(w.up));
    o.across = packedAcross(w.river);
    o.halves = packedHalves(w.river);
    o.now = w.position.xyw;
    o.before = terrainStill(nodes[instance]) ? w.position.xyw : placedWater(vertex, instance, true).position.xyw;
    return o;
}

// The pre-pass: the level's own normal, as the ripples are no shape GTAO or a line should follow, and their roughness.
[shader("fragment")]
PrepassOut waterPrepass(WaterPrepassOut input)
{
    if (HasRivers != 0u)
    {
        // Asked first and for every pixel: it compares pixels side by side, and those a branch has left have no numbers to compare.
        bool3 isBetween = isBetweenRivers(input.across, input.now, normalize(input.normal));
        float3 pixel = fwidth(input.across.xyz);
        if (isBesideWater(input.across, input.halves, pixel, isBetween))
        {
            discard;
        }
    }

    return prepassOf(normalize(input.normal), 0.36, Preset | (SurfaceWater << 2), motionOf(input.now, input.before));
}

struct WaterOut
{
    float4 position : SV_Position;
    float3 viewPosition : POSITION;
    float3 relative : TEXCOORD0;      // the point from the eye in body axes, metres
    float3 up : TEXCOORD1;            // body axes
    float4 across : TEXCOORD2;        // packedAcross
    float4 halves : TEXCOORD4;        // packedHalves
    float slope : TEXCOORD3;          // the floor's steepness
    nointerpolation float4 absorption : ABSORPTION; // rgb per metre; w: the refractive index
    nointerpolation float4 backscatter : BACKSCATTER; // rgb per metre; w: the level
    nointerpolation uint terrain : TERRAIN; // with CLEAR, from bit 16: LiquidKind.BackscatterShare in 65,535ths, 0 where nothing is to be seen through this Node
};

[shader("vertex")]
WaterOut waterVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    WaterVertex w = placedWater(vertex, instance, false);
    NodeRecord node = nodes[instance];
    WaterOut o;
    o.position = w.position;
    o.viewPosition = w.viewPosition;
    o.relative = w.relative;
    o.up = w.up;
    o.across = packedAcross(w.river);
    o.halves = packedHalves(w.river);
    o.slope = w.slope;
    o.absorption = asfloat(node.layers);
    o.backscatter = node.sward;
    o.terrain = uint(node.morph.w);
#ifdef CLEAR
    // No output of its own: one more made AMD's compiler spill (docs/design/gpu-workarounds.md, #402).
    o.terrain |= node.change.w << 16;
#endif
    return o;
}

// The dry ground's colour at a height above the radius, as terrain.slang's layers average out there: the sea floor's.
float3 floorColour(TerrainWater* w, float height, float steepness)
{
    if (w->shoreRow == NoRow)
    {
        return groundAlbedo(height, rsqrt(1.0 + (steepness * steepness)));
    }

    MaterialRecord shore = ((MaterialRecord*)view->materials)[w->shoreRow];
    float3 colour = shore.baseColor.rgb * sampleSlotLevel(shore.baseColorNormal & 0xFFFFu, float2(0.5, 0.5), 16.0, 1.0).rgb;
    colour = lerp(colour, w->sward.rgb, w->sward.w > 1.5 ? 1.0 : smoothstep(4.0, 40.0, height) * w->sward.w);
    return lerp(float3(0.10, 0.11, 0.10), colour, smoothstep(-30.0, 0.0, height));
}

// The liquid's body and its floor as one diffuse colour seen from above, for light that goes down and comes back up over
// path metres: what the liquid scatters back, and what is left of the floor's light (Maritorena, Morel and Gentili
// 1994's shape). 0.33 b / (a + b) is deep water's reflectance below its surface; what leaves through the surface is
// 0.51 R / (1 - 0.48 R).
float3 bodyColour(float3 absorption, float3 backscatter, float3 ground, float path)
{
    float3 lost = absorption + backscatter;
    float3 deep = 0.33 * backscatter / max(lost, float3(1e-6, 1e-6, 1e-6));
    float3 below = deep + ((ground - deep) * exp(-lost * path));
    return 0.51 * below / (1.0 - (0.48 * below));
}

// A step from 0 to 1 at edge, a pixel wide.
float flatStep(float edge, float x)
{
    float width = max(fwidth(x), 1e-5);
    return smoothstep(edge - width, edge + width, x);
}

// Noise fixed to the body at a point in cells, faded out as a pixel grows to a cell.
float foamNoise(uint3 key, float3 at, uint period, float cells)
{
    float shown = 1.0 - smoothstep(0.25, 0.7, cells);
    float3 gradient;
    return shown <= 0.0 ? 0.0 : gradientNoisePeriodic(key, at, uint3(period, period, period), gradient) * shown;
}

// How much of a pixel the foam along the shoreline covers: thick at the water's edge, thinning over FoamWidth of beach
// into patches and flecks where the noise lets it, the whole breathing in and out. beach: metres of beach from the
// shoreline, and how many of them a pixel spans; past a few pixels only the mean cover is left.
float foamAt(TerrainWater* w, float3 relative, float beach, float span)
{
    if (beach > (3.0 * FoamWidth) + span)
    {
        return 0.0;
    }

    float3 at = w->foam.xyz + (relative * w->foam.w);
    float cells = span * w->foam.w;
    float coarse = foamNoise(FoamKey, at, FoamPeriod, cells);
    float middle = foamNoise(FoamKey.yzx, at * 4.0, 4u * FoamPeriod, cells * 4.0);
    float fine = foamNoise(FoamKey.zxy, at * 16.0, 16u * FoamPeriod, cells * 16.0);
    float width = FoamWidth * (1.0 + (0.25 * w->swash.x) + (1.3 * coarse));
    float thick = 1.0 - (beach / max(width, 0.15));
    float near = smoothstep(0.0, 0.55, thick - 0.25 + (0.9 * middle) + (0.6 * fine));
    float far = saturate(0.5 * FoamWidth / span) * (1.0 - smoothstep(0.5, 1.0, beach / span));
    return lerp(near, far, smoothstep(0.3, 1.2, span / FoamWidth));
}

// How ripples too fine for the plane waves lean the level at a point near the eye: three octaves of noise, 20 to 5 cm,
// each two sheets drifting apart, so they shimmer rather than slide. They break the waves' long straight crests, which
// would draw a grid of streaks through the sun's sparkles. across: a pixel's width in metres; shownVariance: the slope
// variance that shows as shape and so is no roughness.
float3 fineRipples(TerrainWater* w, float3 relative, float3 up, float across, out float shownVariance)
{
    static const float Sheets = 1.98; // the slope variance of two sheets along a surface, by Monte Carlo
    float3 sum = float3(0.0, 0.0, 0.0);
    shownVariance = 0.0;
    for (uint octave = 0; octave < 3; octave++)
    {
        uint times = 4u << octave;
        float shown = 1.0 - smoothstep(0.12, 0.4, across * w->foam.w * float(times));
        if (shown > 0.0)
        {
            float3 at = (w->foam.xyz + (relative * w->foam.w)) * float(times);
            float3 drift = w->swash.yzw * float(1u << octave);
            uint3 period = uint3(FoamPeriod * times, FoamPeriod * times, FoamPeriod * times);
            float3 a;
            float3 b;
            gradientNoisePeriodic(FoamKey.zyx + octave, at + drift, period, a);
            gradientNoisePeriodic(FoamKey.yxz + octave, at - drift.yzx, period, b);
            sum += (a + b) * shown;
            shownVariance += (FineVariance / 3.0) * shown * shown;
        }
    }

    return (sum - (up * dot(sum, up))) * sqrt(FineVariance / (3.0 * Sheets));
}

// Anime's sky for its sea: the clear sky seen in a direction, with the clouds over it as the harmonics tell them, whose
// smoothness its flat tones were approved with. The sky's image holds none, the harmonics do
// (docs/design/sky-ambient.md), so upwards the mean sky is known with and without them. Clouds are grey, so the blue left
// in that mean is the share of clear sky between them, and what else is in it is their light; without enough blue to tell,
// as at dusk, all of it counts as theirs. Sideways the harmonics give how bright the clouds low on that side are, once the
// half that is ground is taken out, but not their hue, which the ground's own colours.
float3 cloudedSky(AmbientLight* a, float3 clear, float3 seen)
{
    static const float3 Zenith = float3(0.0, 0.0, 1.0);
    float3 whole = shWhite(a->sh, Zenith);
    float3 open = skyLightAt(a, Zenith, 1.0);
    float blue = open.b - open.r;
    float least = 0.05 * (open.r + open.g + open.b);
    float share = saturate(((whole.b - whole.r) * blue) / max((blue * blue) + (least * least), 1e-12));
    float3 clouds = max(whole - (open * share), 0.0);
    float light = dot(clouds, Luma);

    float3 level = float3(normalize(seen.xy + float2(1e-6, 0.0)), 0.0);
    float3 side = (2.0 * (shWhite(a->sh, level) - (skyLightAt(a, level, 1.0) * share))) - (a->ground.rgb * (1.0 - share));
    float low = max(dot(side, Luma), 0.0);
    return (clear * share) + (clouds * (lerp(low, light, saturate(seen.z)) / max(light, 1e-6)));
}

#ifdef CLEAR
// floorColour's for any number of heights, from what it takes of the terrain's row: read once, before any branch (docs/design/gpu-workarounds.md, #533).
struct Floor
{
    float3 shore;
    float4 sward;
    bool isStandIn;
};

// table: the View's material table, which begins with the DFG table, so no row is 0: without a row the texture is the white one in slot 0, and nothing of it shows.
Floor floorOf(TerrainWater* w, float2* table)
{
    uint row = w->shoreRow;
    Floor o;
    o.sward = w->sward;
    o.isStandIn = row == NoRow;
    MaterialRecord shore = ((MaterialRecord*)table)[o.isStandIn ? 0u : row];
    uint slot = o.isStandIn ? 0u : shore.baseColorNormal & 0xFFFFu;
    o.shore = shore.baseColor.rgb * sampleSlotLevel(slot, float2(0.5, 0.5), 16.0, 1.0).rgb;
    return o;
}

float3 colourAt(Floor o, float height, float steepness)
{
    float3 colour = lerp(o.shore, o.sward.rgb, o.sward.w > 1.5 ? 1.0 : smoothstep(4.0, 40.0, height) * o.sward.w);
    return o.isStandIn ? groundAlbedo(height, rsqrt(1.0 + (steepness * steepness))) : lerp(float3(0.10, 0.11, 0.10), colour, smoothstep(-30.0, 0.0, height));
}

// What lies behind a point of the surface: its light, how deep under the level it is, and whether there is anything.
struct Behind
{
    float3 light;
    float depth;
    float isThere;
};

static const uint BendSteps = 8;
// How thick what is seen is taken for, metres: a ray that passes farther behind it goes on.
static const float BehindThickness = 0.3;
// A hit this far above the level is a bank or what stands out of the water, in metres.
static const float AboveLevel = 0.02;

// How far away what the copy holds at a place between its pixels' middles is, in metres along the view, without end where nothing was drawn. Depth is even across
// a plane's picture, so between four pixels of one surface it is exact; at an edge the nearest pixel's counts.
float farAt(float2 place, int2 size)
{
    // Never outside the copy.
    float2 at = clamp(place - 0.5, float2(0.0, 0.0), float2(size) - 1.0);
    int2 first = int2(floor(at));
    int2 last = min(first + 1, size - 1);
    float2 share = at - float2(first);
    float4 four = float4(
        behindDepth.Load(int3(first, 0)), behindDepth.Load(int3(last.x, first.y, 0)), behindDepth.Load(int3(first.x, last.y, 0)), behindDepth.Load(int3(last, 0)));
    float least = min(min(four.x, four.y), min(four.z, four.w));
    float most = max(max(four.x, four.y), max(four.z, four.w));
    uint nearest = (share.x >= 0.5 ? 1u : 0u) + (share.y >= 0.5 ? 2u : 0u);
    float depth = most > 1.1 * least ? four[nearest] : lerp(lerp(four.x, four.y, share.x), lerp(four.z, four.w, share.x), share.y);
    return view->projection.z / max(depth, 1e-12);
}

// The ray that the surface bends at p goes on under it until it meets something the View has drawn: in steps, as far as the bed under p and half as
// far again. p, normal and up in view axes; depth: of the bed under p, or where nothing would be left of an image if that is less, as steps of metres
// would pass what swims; pixel: p's own.
Behind bentBehind(float3 p, float3 normal, float3 up, float depth, float index, float2 pixel)
{
    uint2 size;
    behindDepth.GetDimensions(size.x, size.y);
    float4 projection = view->projection;
    float2 ndc = float2(p.x * projection.x, -p.y * projection.y) / -p.z;
    float2 half = float2(projection.y / projection.x, 1.0) / projection.w;
    float2 inside = 1.0 - projection.w;
    float3 straight = normalize(p);
    // Where it would meet a bed as deep as under p. Nearer to the picture's edge on that side than three times the way there, it bends by less, down to not at all at the edge: so it
    // stays inside, and the bed is stretched by half there at most. Held back only where it would leave, all rows there showed the last one, as streaks.
    float3 ray = refract(straight, normal, 1.0 / index);
    float3 bed = p + (ray * (depth / max(-dot(ray, up), 0.1)));
    float2 moved = (float2(bed.x * projection.x, -bed.y * projection.y) / max(-bed.z, projection.z)) - ndc;
    float2 room = (inside - (ndc * sign(moved))) / max(abs(moved), 1e-6);
    ray = normalize(lerp(straight, ray, saturate(min(room.x, room.y) / 3.0)));
    float down = max(-dot(ray, up), 0.1);
    float whole = 1.5 * depth / down;
    float2 spot = pixel;
    float beforeGap = -p.z - farAt(pixel, int2(size));
    float beforeWay = 0.0;
    // A step goes past a surface by its own length at most, and seen flat what lies that much higher is many times as far before it.
    float past = abs(ray.z) + (down / max(-dot(straight, up), 0.02));
    float last = 0.0;
    for (uint n = 1; n <= BendSteps; n++)
    {
        // Short steps first: an arm just under the surface is thin, and seen best.
        float share = float(n) / float(BendSteps);
        float way = whole * share * share;
        float thick = BehindThickness + ((way - last) * past);
        last = way;
        float3 q = p + (ray * way);
        if (-q.z <= projection.z)
        {
            break;
        }

        float2 at = clamp(float2(q.x * projection.x, -q.y * projection.y) / -q.z, -inside, inside);
        float2 there = pixel + ((at - ndc) * half);
        float far = farAt(there, int2(size));
        float gap = -q.z - far;
        if (gap >= 0.0)
        {
            if (gap > thick)
            {
                continue;
            }

            float deep = dot(p - (q * (far / -q.z)), up);
            if (deep < -AboveLevel)
            {
                break;
            }

            // Between this step and the one before, by how far each was from it. If that one saw something else far behind, where the ray is as deep as what is seen.
            float between = saturate(beforeGap / min(beforeGap - gap, -1e-6));
            q = p + (ray * (beforeGap < -2.0 * thick ? clamp(deep / down, beforeWay, way) : lerp(beforeWay, way, between)));
            at = clamp(float2(q.x * projection.x, -q.y * projection.y) / -q.z, -inside, inside);
            spot = pixel + ((at - ndc) * half);
            break;
        }

        spot = there;
        beforeGap = gap;
        beforeWay = way;
    }

    // Once more the pixel itself if that one shows what stands before or above the water: what is behind itself always does.
    Behind o;
    for (uint k = 0; k < 2; k++)
    {
        float2 at = ndc + ((spot - pixel) / half);
        float far = farAt(spot, int2(size));
        o.isThere = far < 1e9 ? 1.0 : 0.0;
        o.depth = dot(p - (float3(at.x / projection.x, -at.y / projection.y, -1.0) * far), up);
        if (o.depth >= -AboveLevel && far >= -p.z)
        {
            break;
        }

        spot = pixel;
    }

    o.depth = max(o.depth, 0.0);
    o.light = behindColour.SampleLevel(spot / float2(size), 0.0).rgb;
    return o;
}

struct ClearWaterOut
{
    [[vk::location(0)]] [[vk::index(0)]] float4 light : SV_Target0;
    [[vk::location(0)]] [[vk::index(1)]] float4 through : SV_Target1; // what is left of each channel of what lies behind, for a blend that takes it (dual-source)
};

[shader("fragment")]
ClearWaterOut waterFragment(WaterOut input)
#else
[shader("fragment")]
float4 waterFragment(WaterOut input) : SV_Target
#endif
{
    // Only where the pre-pass left water: the depth test is EQUAL.
#ifdef CLEAR
    TerrainWater* w = (TerrainWater*)view->terrainWater + (input.terrain & 0xFFFFu);
    float backscatterShare = float(input.terrain >> 16) / 65535.0;
    float2* table = view->materials;
    Floor reckoned = floorOf(w, table);
#else
    TerrainWater* w = (TerrainWater*)view->terrainWater + input.terrain;
#endif
    float inside = 0.0;
    float bed = 0.0;
    // How far the nearest river's own way changes from pixel to pixel.
    float change = 0.0;
    if (HasRivers != 0u)
    {
        // A river's bed is a parabola as deep as RiverShape.DepthOf says for its width.
        // Of several the one the pixel lies deepest in.
        float3 changes = fwidth(input.across.xyz);
        float3 insides = insideOf(input.across, drawnHalves(input.halves.xyz, changes));
        uint deepest = insides.y > insides.x ? 1u : 0u;
        deepest = insides.z > insides[deepest] ? 2u : deepest;
        float halfWidth = input.halves[deepest];
        change = changes[deepest];
        // Of a river thinner than a pixel each pixel shows the middle. One beside it comes here too where the water laid on the ground is just as deep as
        // that: it takes the floor's colour.
        inside = insides[deepest] <= 0.0 ? 0.0
            : lerp(halfWidth, max(halfWidth - abs(input.across[deepest]), 0.0), saturate((2.0 * halfWidth / max(change, 1e-3)) - 1.0));
        float off = 1.0 - (inside / max(halfWidth, 1e-3));
        bed = halfWidth > 0.0 ? 0.405 * pow(halfWidth / 3.6, 0.8) * (1.0 - (off * off)) : 0.0;
    }

    float depth = max(input.halves.w, bed);
    float steepness = max(input.slope, 0.02);
    float distance = max(length(input.relative), 1e-3);
    float3 toEye = -input.relative / distance;
    float3 up = normalize(input.up);
    float facing = max(dot(up, toEye), 1e-3);
    float beach = max(max(input.halves.w, 0.0) / steepness, inside);
    float span = max(lerp(fwidth(input.halves.w) / steepness, change, input.across.w), 1e-4);
    float shore = smoothstep(0.0, ShoreFade, depth);

    // A pixel on the level: this wide across the view, and this long along it. From the distance and the view's lean, not
    // from screen derivatives, which are constant over a triangle and would show the far grid's facets.
    float across = distance * (view->projection.w / view->projection.y);
    float along = across / max(facing, 0.01);
    float3 away = toEye - (up * facing);
    float3 alongWay = away / max(length(away), 1e-4);
    float3 acrossWay = cross(up, alongWay);

    // The ripples: plane waves in the body's axes, each cut by the level's surface. One nearly square to the surface would
    // show as long false waves, so its lean takes it out. One finer than a pixel turns into roughness, well before half a
    // wave a pixel. A slow noise bends the crests, which plane waves would draw as straight lines to the horizon; a crest
    // ends within a few waves, so it counts as Crest of its number along itself too.
    static const float Crest = 0.3;
    float3 bend;
    gradientNoisePeriodic(FoamKey, (w->foam.xyz + (input.relative * w->foam.w)) * 0.125, uint3(FoamPeriod / 8u, FoamPeriod / 8u, FoamPeriod / 8u), bend);
    float3 ripples = float3(0.0, 0.0, 0.0);
    float hidden = FinestVariance;
    float3 crook = float3(0.0, 0.0, 0.0);
    if (Preset != PresetAnime)
    {
        float shownVariance;
        ripples = fineRipples(w, input.relative, up, along, shownVariance);
        hidden -= shownVariance;

        // Close up the crests also crook within a metre. By the width across: by the length along, they draw a grid again from
        // some 10 m on, and TAA holds what a pixel then misses.
        float crooked = 1.0 - smoothstep(0.1, 0.4, across * w->foam.w);
        if (crooked > 0.0)
        {
            gradientNoisePeriodic(FoamKey.zxy, w->foam.xyz + (input.relative * w->foam.w), uint3(FoamPeriod, FoamPeriod, FoamPeriod), crook);
            crook *= crooked;
        }
    }

    for (uint n = 0; n < WaveCount; n++)
    {
        float4 wave = w->waves[n];
        float3 flat = wave.xyz - (up * dot(wave.xyz, up));
        float share = dot(flat, flat) / dot(wave.xyz, wave.xyz);
        float number = sqrt(dot(flat, flat));
        float footprint = ((max(abs(dot(flat, alongWay)), Crest * number) * along) + (abs(dot(flat, acrossWay)) * across)) * (0.5 / Pi);
        float shown = 1.0 - smoothstep(0.16, 0.5, footprint);
        float slope = w->slope * share;
        ripples += flat * (rsqrt(max(dot(flat, flat), 1e-12)) * slope * shown * cos(dot(wave.xyz, input.relative) + wave.w + (dot((1.8 * bend) + (1.4 * crook), wave.zxy) * rsqrt(dot(wave.xyz, wave.xyz)))));
        hidden += 0.5 * slope * slope * (1.0 - (shown * shown));
    }

    float alpha = sqrt(hidden);
    float roughness = sqrt(alpha);
    float3 bent = normalize(up - (ripples * shore));
    // A slope that faces away is hidden behind the one before it: the eye sees that one's crest.
    bent = normalize(bent + (toEye * max(0.02 - dot(bent, toEye), 0.0)));

    float foam = foamAt(w, input.relative, beach, span);

    // Light comes down at about 45 degrees and goes up to the eye bent by the surface.
    float index = max(input.absorption.w, 1.0);
    float sinBelow = sqrt(1.0 - (facing * facing)) / index;
    float path = depth * (1.18 + rsqrt(1.0 - (sinBelow * sinBelow)));
    float height = input.backscatter.w - depth;
#ifdef CLEAR
    float3 ground = colourAt(reckoned, height, steepness);
#else
    float3 ground = floorColour(w, height, steepness);
#endif
    float3 body;
    if (Preset == PresetAnime)
    {
        // Three flat tones by depth, with an edge a pixel wide between them.
        float3 scatter = input.backscatter.rgb * AnimeScatter;
        float3 shallow = bodyColour(input.absorption.rgb, scatter, ground, 0.8);
        float3 middle = bodyColour(input.absorption.rgb, scatter, ground, 7.0);
        float3 deep = bodyColour(input.absorption.rgb, scatter, ground, 60.0);
        body = lerp(lerp(shallow, middle, flatStep(1.2, depth)), deep, flatStep(6.0, depth));
        foam = flatStep(0.45, foam);
    }
    else
    {
        body = bodyColour(input.absorption.rgb, input.backscatter.rgb, ground, path);
    }

    float3 viewUp = normalize(toView(turned(up)));
    float3 normal = normalize(toView(turned(bent)));
#ifdef CLEAR
    // How much of the image behind shows at all: no river drawn by its line, which lies on the dry ground, nothing far away or seen too flat.
    float visible = backscatterShare > 0.0
        ? (1.0 - saturate(input.across.w)) * (1.0 - smoothstep(0.7 * Reach, Reach, distance)) * smoothstep(Flattest, Steepest, facing)
        : 0.0;
    float3 image = float3(0.0, 0.0, 0.0);
    float3 behind = float3(0.0, 0.0, 0.0);
    if (visible > 0.0)
    {
        float3 lost = input.absorption.rgb + input.backscatter.rgb;
        float3 beam = input.absorption.rgb + (input.backscatter.rgb / backscatterShare);
        float hit = depth;
        if (Bends != 0u)
        {
            // Four times as deep as it takes the channel that lasts longest to fall to 1/e.
            float3 fades = (1.18 * lost) + beam;
            float sight = 4.0 / max(min(fades.r, min(fades.g, fades.b)), 1e-3);
            Behind found = bentBehind(input.viewPosition, normal, viewUp, min(depth, sight), index, input.position.xy);
            visible *= found.isThere;
            behind = found.light;
            hit = found.isThere > 0.0 ? found.depth : depth;
        }

        // The light goes down to what is seen and comes up again. Its brightness is lost to absorption and what is scattered back; its image also to
        // what is scattered aside, which then is light without an image: that of the water and the bed around, as opaque liquid has it, whatever floats in it
        // (docs/design/clear-water.md).
        float up = rsqrt(1.0 - (sinBelow * sinBelow));
        float3 deep = 0.33 * input.backscatter.rgb / max(lost, float3(1e-6, 1e-6, 1e-6));
        float3 whole = deep + ((ground - deep) * exp(-lost * path));
        float3 left = exp(-lost * (hit * (1.18 + up)));
        float3 straight = visible * exp(-(beam - lost) * (hit * up));
        float3 leaves = 0.51 / (1.0 - (0.48 * whole));
        body = leaves * (whole - (max(whole - (deep * (1.0 - left)), 0.0) * straight));
        image = leaves * left * straight;
    }

#endif
    float f0 = (index - 1.0) / (index + 1.0);
    f0 *= f0;
    SurfaceData s;
    s.normal = normal;
    s.toEye = normalize(-input.viewPosition);
    s.baseColor = lerp(body, FoamColour, foam);
    s.diffuseColor = s.baseColor;
    s.f0 = float3(f0, f0, f0);
    s.metallic = 0.0;
    s.perceptualRoughness = lerp(max(roughness, MinPerceptualRoughness), 1.0, foam);
    s.occlusion = 1.0;
    s.threshold = 1.0;
    s.rim = 0.0;
    s.highlight = 1.0 - foam;
    s.transmission = float3(0.0, 0.0, 0.0);
    s.emitted = float3(0.0, 0.0, 0.0);

    LightSample first;
    LightSample second;
#ifdef CLEAR
    // The contact shadows and the occlusion of this Frame are those of what lies behind.
    float visibility = sunLight(view, input.viewPosition, viewUp);
    image *= (1.0 - specularAlbedoOf(s, table)) * (1.0 - foam) * shore;
#else
    float visibility = sunLight(view, input.viewPosition, viewUp) * contactAt(view, input.position);
#endif
    lightsAt(view, visibility, input.viewPosition, first, second);
    AmbientSample ambient = ambientAt(view, s, input.viewPosition, viewUp);

    // The sky along the mean reflected ray of the facets that can be seen, never below the horizon: the mirror ray would
    // half read the ground's light there.
    float3 mirror = reflect(-s.toEye, normal);
    float3 local = toLocal(view, mirror);
    float rise = max(dot(mirror, viewUp), 0.0);
    float lift = ReflectionLift * alpha;
    float3 seen = normalize(float3(local.xy, sqrt((rise * rise) + (lift * lift))));
    float3 sky = skyLightAt(view->ambient, seen, s.perceptualRoughness);
    if (view->ambient->ground.w > 0.0)
    {
        if (Preset == PresetAnime)
        {
            // As bright as its sky makes it, but as blue as the sky between the clouds.
            sky *= dot(cloudedSky(view->ambient, sky, seen), Luma) / max(dot(sky, Luma), 1e-6);
        }
        else
        {
            // The sky's image holds no clouds: what they change of it comes from the directions the clouds pass traces.
            sky = max(sky + cloudChange(view->ambient, seen), 0.0);
        }
    }

    ambient.radiance = sky;

    float3 lit;
    if (Preset == PresetAnime)
    {
        // The tones stay flat: the ripples only shape the highlight's sparkles and the edges of the sky's tint, which comes
        // in two steps. The preset's own ambient has no reflection.
        SurfaceData flat = s;
        flat.normal = viewUp;
        flat.highlight = 0.0;
        float3 tone = lightSurface<ShadingModel>(flat, first, second, ambient, view->materials);
        float3 whole = lightSurface<ShadingModel>(s, first, second, ambient, view->materials);
        float3 sparkle = max(whole - tone, 0.0) * smoothstep(0.05, 0.02, hidden) * flatStep(0.5, whole.g / max(first.color.g, 1e-6));
        float grazing = pow5(1.0 - saturate(facing + (0.6 * dot(ripples, toEye))));
        float tint = (0.10 + (0.22 * flatStep(0.25, grazing)) + (0.22 * flatStep(0.62, grazing))) * (1.0 - foam) * shore;
        lit = lerp(tone, sky, tint) + sparkle;
    }
    else
    {
        lit = lightSurface<ShadingModel>(s, first, second, ambient, view->materials);
        if (shore < 1.0)
        {
            // The last centimetres: a wet film over the floor, so no hard edge ends the liquid.
            SurfaceData film = s;
            film.normal = viewUp;
            film.baseColor = lerp(ground, FoamColour, foam);
#ifdef CLEAR
            film.baseColor = lerp(ground * (1.0 - visible), FoamColour, foam);
            image += visible * (1.0 - foam) * (1.0 - shore);
#endif
            film.diffuseColor = film.baseColor;
            film.f0 = float3(0.04, 0.04, 0.04);
            film.perceptualRoughness = 1.0;
            lit = lerp(lightSurface<ShadingModel>(film, first, second, ambientAt(view, film, input.viewPosition, viewUp), view->materials), lit, shore);
        }
    }

#ifdef CLEAR
    ClearWaterOut o;
    o.light = stored(lit + (behind * image) + localLight<ShadingModel>(view, s, input.viewPosition));
    o.through = float4(image, 0.0);
    return o;
#else
    return stored(lit + localLight<ShadingModel>(view, s, input.viewPosition));
#endif
}
