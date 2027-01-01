// Hex tiling (Heitz and Neyret 2018, Burley 2019, Mikkelsen 2022): a surface without order, such as rock or soil, shows no repeat
// because every hexagon of a lattice reads its texture somewhere else, blended where hexagons meet. Used by terrain.slang; any
// surface with coordinates in repeats can use it. docs/design/texture-repeat.md gives the reasons and says what it doesn't fit.
// Hexagons are moved and never turned or mirrored, so a normal map's lit side stays where it is. Include after materials.slang.

// The lattice, in repeats of the texture: hexagons half a repeat apart, in rows 7/16 apart. A true hexagonal lattice's rows are 1% closer,
// but no whole number of repeats fits theirs: these come out even after any multiple of 7 repeats, so coordinates may leave out whole
// multiples of such a period without a hexagon changing its place in the texture. HexPeriod is the longest here (TerrainDraw.HexRepeats).
static const float HexAcross = 0.5;
static const float HexRow = 0.4375;
static const uint HexPeriod = 448u;
// Hexagons under this share aren't read; the rest are weighed anew, so none comes in with a step. With the weights' fourth power (Burley)
// 1.6 are read on average, not 3.
static const float HexSkip = 0.05;

struct HexTiles
{
    float2 move[3];      // what to add to the coordinates for each hexagon, in repeats
    float3 weight;       // how much of each shows; 0 where it isn't read
    float gain;          // what the blend's distance from the mean is multiplied by, as blending levels it out
    uint first;          // the one that shows most
    float lead;          // how far it is ahead of the next
};

// Where a hexagon reads the texture, by its numbers in the lattice, whichever whole periods the coordinates have left out.
float2 hexMove(int i, int j, uint period)
{
    // Non-negative first: whole periods up, then folded. A period of rows moves the columns by half as many.
    uint columns = period * 2u;
    uint rows = (period / 7u) * 16u;
    uint row = uint(j + int(64u * rows));
    uint periods = row / rows;
    uint column = uint(i + (int(rows / 2u) * (int(periods) - 64)) + int(1024u * columns)) % columns;
    uint h = (column * 1597334677u) ^ ((row % rows) * 3812015801u);
    h = (h ^ (h >> 16)) * 2246822519u;
    h = (h ^ (h >> 13)) * 3266489917u;
    h ^= h >> 16;
    return float2(float(h & 0xFFFFu), float(h >> 16)) / 65536.0;
}

// The hexagons a point lies in. uv: its coordinates, in repeats. period: a multiple of 7 repeats, and whole multiples of it are all the
// coordinates leave out; HexPeriod at most.
HexTiles hexTiles(float2 uv, uint period)
{
    float2 at = float2((uv.x / HexAcross) - (0.5 * uv.y / HexRow), uv.y / HexRow);
    float2 low = floor(at);
    float2 part = at - low;
    int2 cell = int2(low);
    bool upper = part.x + part.y > 1.0;
    int2 corner = upper ? cell + int2(1, 1) : cell;
    float3 weight = upper ? float3(part.x + part.y - 1.0, 1.0 - part.y, 1.0 - part.x) : float3(1.0 - part.x - part.y, part.x, part.y);
    weight *= weight;
    weight *= weight;
    weight /= weight.x + weight.y + weight.z;
    weight = max(weight - HexSkip, 0.0);
    weight /= weight.x + weight.y + weight.z;

    HexTiles tiles;
    tiles.move[0] = hexMove(corner.x, corner.y, period);
    tiles.move[1] = hexMove(cell.x + 1, cell.y, period);
    tiles.move[2] = hexMove(cell.x, cell.y + 1, period);
    tiles.weight = weight;
    tiles.gain = 1.0 / sqrt(dot(weight, weight));
    tiles.first = weight.x >= weight.y && weight.x >= weight.z ? 0u : weight.y >= weight.z ? 1u : 2u;
    float most = max(weight.x, max(weight.y, weight.z));
    float least = min(weight.x, min(weight.y, weight.z));
    tiles.lead = (2.0 * most) + least - 1.0;
    return tiles;
}

// How much more a hexagon counts at height 1 than at 0 where the higher one shows, and how near the best another has to come to show as well, as a share of
// it: no more than softens the edge between them. By the product, not the sum, so that one of hardly any weight never shows and none comes in with a step.
static const float HexHeightInfluence = 3.0;
static const float HexHeightDepth = 0.2;

// The red of a texture in each hexagon a point lies in, and of those not read the fallback.
float3 hexSampleEach(uint slot, HexTiles tiles, float2 uv, float2 dx, float2 dy, float fallback)
{
    float3 each = float3(fallback, fallback, fallback);
    for (uint k = 0; k < 3; k++)
    {
        if (tiles.weight[k] > 0.0)
        {
            each[k] = sampleSlotGrad(slot, uv + tiles.move[k], dx, dy, float4(fallback, fallback, fallback, fallback)).r;
        }
    }

    return each;
}

// Where hexagons meet, the higher one shows instead of a mix of all: single stones stay whole, where mixed they show through each other. Not for what runs on
// from one hexagon into the next, such as ripples: there the edge would show.
HexTiles hexHigher(HexTiles tiles, float3 heights, bool higher)
{
    float3 score = tiles.weight * (1.0 + (HexHeightInfluence * heights));
    float3 weight = max(score - (max(score.x, max(score.y, score.z)) * (1.0 - HexHeightDepth)), 0.0);
    weight /= weight.x + weight.y + weight.z;
    HexTiles joined = tiles;
    joined.weight = higher ? weight : tiles.weight;
    joined.gain = higher ? 1.0 / sqrt(dot(weight, weight)) : tiles.gain;
    return joined;
}

// A texture read through the hexagons, as sampleSlotGrad. Its contrast is a blend's: hexSharpened gives it back.
float4 hexSampleGrad(uint slot, HexTiles tiles, float2 uv, float2 dx, float2 dy, float4 fallback)
{
    float4 sum = float4(0.0, 0.0, 0.0, 0.0);
    for (uint k = 0; k < 3; k++)
    {
        if (tiles.weight[k] > 0.0)
        {
            sum += sampleSlotGrad(slot, uv + tiles.move[k], dx, dy, fallback) * tiles.weight[k];
        }
    }

    return sum;
}

// As sampleSlotLevel.
float4 hexSampleLevel(uint slot, HexTiles tiles, float2 uv, float lod, float4 fallback)
{
    float4 sum = float4(0.0, 0.0, 0.0, 0.0);
    for (uint k = 0; k < 3; k++)
    {
        if (tiles.weight[k] > 0.0)
        {
            sum += sampleSlotLevel(slot, uv + tiles.move[k], lod, fallback) * tiles.weight[k];
        }
    }

    return sum;
}

// A blend with a single sample's contrast about the texture's mean.
float3 hexSharpened(HexTiles tiles, float3 blend, float3 mean)
{
    return max(mean + ((blend - mean) * tiles.gain), 0.0);
}
