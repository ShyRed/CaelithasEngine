// The forest canopy map (CaelithasEngine.Rendering.Views.Canopy): the CPU Scatter's crowns, a Node at a time,
// splatted from above into a square around the first View's camera, then blurred into what ambient.slang reads: the
// share of the sky the crowns let through, and their tops' and bases' heights. Redrawn only when the map moves a texel or the crowns change.
// docs/design/sky-ambient.md gives the reasons.

// One Node's crowns for this map: where they are and how far its origin lies from the map's centre.
struct CanopyNode
{
    float4* crowns;      // per crown two: xyz its top from the Node's origin, w its radius (ScatterCanopy), body-fixed axes;
                         // then x the optical depth of its full cover, -ln of its transmittance (Canopy.DepthOf), y its
                         // depth below its top in metres
    uint count;
    uint pad;
    float4 offset;       // xyz: the Node's origin less the map's centre, body-fixed axes
};

[[vk::push_constant]] cbuffer Canopy
{
    CanopyNode* nodes;
    uint* cover;         // per texel the greatest optical depth, times DepthScale
    uint* tops;          // per texel the highest top above the map's plane, in centimetres plus TopBias
    uint* bases;         // per texel the highest crown base, as tops
    float4 east;         // the map's x axis in body-fixed axes; w: metres per texel
    float4 north;        // its y axis; w: texels per side
    float4 up;           // its plane's normal
};

[[vk::binding(0, 0)]] [format("rgba16f")] RWTexture2D<float4> canopyOut;

static const float TopBias = 100000.0;

// Optical depth in the cover buffer is stored in 1/8192ths: Canopy.MaxDepth's 6.9 fits with room to spare.
static const float DepthScale = 8192.0;

// A crown covers its disc fully out to 70% of its radius, then fades to its edge.
static const float CanopyCore = 0.7;

[shader("compute")]
[numthreads(64, 1, 1)]
void canopySplat(uint3 group : SV_GroupID, uint3 thread : SV_GroupThreadID)
{
    CanopyNode* node = &nodes[group.x]; // never by value: AMD's compiler gets a whole struct with addresses wrong (docs/plans/amd-safe-shaders.md, rule 3)
    float4* crowns = node->crowns;
    float texel = east.w;
    float side = north.w;
    for (uint i = thread.x; i < node->count; i += 64)
    {
        float4 crown = crowns[2 * i];
        float2 deep = crowns[(2 * i) + 1].xy;
        float depth = deep.x;
        float3 q = crown.xyz + node->offset.xyz;
        float2 centre = (float2(dot(q, east.xyz), dot(q, north.xyz)) / texel) + (side * 0.5);
        float height = dot(q, up.xyz);
        float radius = crown.w / texel;
        int2 low = max(int2(floor(centre - radius)), int2(0));
        int2 high = min(int2(ceil(centre + radius)), int2(int(side) - 1));
        uint top = uint(max(0.0, (height * 100.0) + TopBias));
        uint base = uint(max(0.0, ((height - deep.y) * 100.0) + TopBias));
        for (int y = low.y; y <= high.y; y++)
        {
            for (int x = low.x; x <= high.x; x++)
            {
                float d = length((float2(x, y) + 0.5) - centre) / max(radius, 1e-3);
                float c = saturate((1.0 - d) / (1.0 - CanopyCore));
                if (c <= 0.0)
                {
                    continue;
                }

                uint at = (uint(y) * uint(side)) + uint(x);
                InterlockedMax(cover[at], uint(c * depth * DepthScale));
                InterlockedMax(tops[at], top);
                InterlockedMax(bases[at], base);
            }
        }
    }
}

// The map ambient.slang samples: the light the texels let through averaged over a 7 x 7 texel square, as the sky a
// point sees is a mix of open and covered sky some metres around it, which adds linearly; the highest top and base over
// the same square, so a gap's floor still lies beneath its neighbours.
[shader("compute")]
[numthreads(8, 8, 1)]
void canopyBlur(uint3 id : SV_DispatchThreadID)
{
    int side = int(north.w);
    if (any(int2(id.xy) >= side))
    {
        return;
    }

    float sum = 0.0;
    uint top = 0;
    uint base = 0;
    for (int y = -3; y <= 3; y++)
    {
        for (int x = -3; x <= 3; x++)
        {
            int2 t = clamp(int2(id.xy) + int2(x, y), int2(0), int2(side - 1));
            uint at = (uint(t.y) * uint(side)) + uint(t.x);
            sum += exp(-float(cover[at]) / DepthScale);
            top = max(top, tops[at]);
            base = max(base, bases[at]);
        }
    }

    float height = top == 0 ? -TopBias / 100.0 : (float(top) - TopBias) / 100.0;
    float low = base == 0 ? height : (float(base) - TopBias) / 100.0;
    canopyOut[id.xy] = float4(sum / 49.0, height, low, 0.0);
}
