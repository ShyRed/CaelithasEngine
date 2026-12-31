// The gusts round a View's camera (GustMap.cs), for any shader that bends or blows something: two patterns that drift with the wind, of which one
// fades as the other grows, each in two windows of 64 x 64 texels wrapped round. The processor writes them, out of what Gameplay asks.

static const int GustSide = 64;
static const int GustTexels = 2 * GustSide * GustSide; // of one pattern
static const float GustCoarser = 4.0;
static const float GustCell = 8.0;

struct GustRow
{
    float4 axisX;        // xyz: the lattice's first axis in the camera frame's axes; w: the pattern's share
    float4 axisY;        // xyz: its second; w: which pattern's texels, 0 or 1
    float4 place;        // xy: the camera's place in fine texels, wrapped to the window's side; zw: in coarse ones
    float4 reach;        // x: how many fine texels from the camera it reaches; y: coarse ones
};

struct GustHeader
{
    GustRow old;
    GustRow next;
    float4 along;        // xyz: m/s for each 1 of a pattern along the wind, in the camera frame's axes
    float4 across;       // xyz: across it
    float4 up;           // xyz: upwards
    float4 mean;         // xyz: the mean wind at the camera, m/s, also where there are no gusts
};

// Two halves of a word. f16tof32 would ask the device for 16-bit types, which the engine doesn't turn on.
float2 gustHalves(uint packed)
{
    return spirv_asm
    {
        result:$$float2 = OpExtInst glsl450 UnpackHalf2x16 $packed
    };
}

float3 gustTexel(uint2* texels, int first, int2 at)
{
    at &= GustSide - 1;
    uint2 bits = texels[first + (at.y * GustSide) + at.x];
    return float3(gustHalves(bits.x), gustHalves(bits.y).x);
}

// A window's numbers at a place in its texels, whose middles hold them.
float3 gustWindow(uint2* texels, int first, float2 at)
{
    at -= 0.5;
    int2 cell = int2(floor(at));
    float2 f = at - float2(cell);
    f = f * f * (3.0 - (2.0 * f));
    float3 low = lerp(gustTexel(texels, first, cell), gustTexel(texels, first, cell + int2(1, 0)), f.x);
    float3 high = lerp(gustTexel(texels, first, cell + int2(0, 1)), gustTexel(texels, first, cell + int2(1, 1)), f.x);
    return lerp(low, high, f.y);
}

float3 gustPattern(GustRow row, uint2* texels, float3 fromCamera)
{
    float2 metres = float2(dot(fromCamera, row.axisX.xyz), dot(fromCamera, row.axisY.xyz));
    int first = int(row.axisY.w) * GustTexels;
    float2 fine = metres / GustCell;
    float2 coarse = fine / GustCoarser;

    // Fine near by, coarse beyond, and nothing past what is filled.
    float isFine = 1.0 - smoothstep(row.reach.x - 6.0, row.reach.x, length(fine));
    float isCoarse = 1.0 - smoothstep(row.reach.y - 6.0, row.reach.y, length(coarse));
    float3 sum = 0.0;
    if (isFine > 0.0)
    {
        sum += isFine * gustWindow(texels, first, row.place.xy + fine);
    }

    if (isFine < 1.0 && isCoarse > 0.0)
    {
        sum += (1.0 - isFine) * isCoarse * gustWindow(texels, first + (GustSide * GustSide), row.place.zw + coarse);
    }

    return sum * row.axisX.w;
}

// The gust in m/s at a place given from the camera, both in the camera frame's axes.
float3 gustAt(GustHeader* header, uint2* texels, float3 fromCamera)
{
    float3 sum = gustPattern(header->old, texels, fromCamera) + gustPattern(header->next, texels, fromCamera);
    return (header->along.xyz * sum.x) + (header->across.xyz * sum.y) + (header->up.xyz * sum.z);
}
