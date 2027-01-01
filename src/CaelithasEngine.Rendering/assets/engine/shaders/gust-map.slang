// The gusts round a View's camera (GustMap.cs), for any shader that bends or blows something: two patterns that drift with the wind, of which one
// fades as the other grows, each in two windows of 64 x 64 texels wrapped round. The processor writes them, out of what Gameplay asks.
//
// AMD's compiler gets device addresses wrong in some forms (docs/design/gpu-workarounds.md, #402, #494, #597), so whoever reads the map:
// - takes both addresses from a push constant or a binding of its own, never out of a row of some other buffer, and never null: a flag says
//   whether there is a map, and without one zeros stand for the header and some buffer of GustMap.Texels words of 64 bits or more for the texels;
// - reads fields through the header's pointer and hands them on, and copies no GustRow or GustHeader by value;
// - builds the index of a texel from unsigned terms alone.

static const uint GustSide = 64u;
static const uint GustTexels = 2u * GustSide * GustSide; // of one pattern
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

// The texel of a window at a cell that has been wrapped into it.
float3 gustTexel(uint2* texels, uint first, uint2 cell)
{
    uint2 bits = texels[first + (cell.y * GustSide) + cell.x];
    return float3(gustHalves(bits.x), gustHalves(bits.y).x);
}

// A window's numbers at a place in its texels, whose middles hold them.
float3 gustWindow(uint2* texels, uint first, float2 at)
{
    at -= 0.5;
    float2 low = floor(at);
    float2 f = at - low;
    f = f * f * (3.0 - (2.0 * f));
    uint2 a = uint2(int2(low)) & (GustSide - 1u);
    uint2 b = (a + 1u) & (GustSide - 1u);
    float3 near = lerp(gustTexel(texels, first, a), gustTexel(texels, first, uint2(b.x, a.y)), f.x);
    float3 far = lerp(gustTexel(texels, first, uint2(a.x, b.y)), gustTexel(texels, first, b), f.x);
    return lerp(near, far, f.y);
}

// One pattern, from the fields of its row (GustRow).
float3 gustPattern(float4 axisX, float4 axisY, float4 place, float4 reach, uint2* texels, float3 fromCamera)
{
    float2 metres = float2(dot(fromCamera, axisX.xyz), dot(fromCamera, axisY.xyz));
    uint first = uint(axisY.w) * GustTexels;
    float2 fine = metres / GustCell;
    float2 coarse = fine / GustCoarser;

    // Fine near by, coarse beyond, and nothing past what is filled. Both windows are read everywhere: a branch would save little and is one more
    // place into which a compiler may move the read of an address.
    float isFine = 1.0 - smoothstep(reach.x - 6.0, reach.x, length(fine));
    float isCoarse = (1.0 - isFine) * (1.0 - smoothstep(reach.y - 6.0, reach.y, length(coarse)));
    float3 sum = isFine * gustWindow(texels, first, place.xy + fine);
    sum += isCoarse * gustWindow(texels, first + (GustSide * GustSide), place.zw + coarse);
    return sum * axisX.w;
}

// The gust in m/s at a place given from the camera, both in the camera frame's axes.
float3 gustAt(GustHeader* header, uint2* texels, float3 fromCamera)
{
    float3 sum = gustPattern(header->old.axisX, header->old.axisY, header->old.place, header->old.reach, texels, fromCamera)
        + gustPattern(header->next.axisX, header->next.axisY, header->next.place, header->next.reach, texels, fromCamera);
    return (header->along.xyz * sum.x) + (header->across.xyz * sum.y) + (header->up.xyz * sum.z);
}
