// The Impostor bake's resolve (CaelithasEngine.Rendering.Views.ImpostorBaker): one strip of frames, drawn at twice the
// atlas's resolution, halved into the atlas's rows in a host-visible buffer. Each texel averages the 2 x 2 samples
// the mesh covered (albedo in linear light, the normal renormalised, the depth) and keeps the share it covered as its
// coverage. ImpostorAtlas.Finish then dilates, mips and encodes on a worker. docs/design/impostors.md.

// The strip's two targets: albedo as sRGB values in a unorm target, decoded here, with 1 where the mesh drew; the
// normal and depth.
[[vk::binding(0, 0)]] Texture2D<float4> albedoStrip;
[[vk::binding(1, 0)]] Texture2D<float4> normalStrip;

[[vk::push_constant]] cbuffer Resolve
{
    uint* albedo;        // the atlas's albedo, RGBA8 with sRGB colour and linear coverage, row by row
    uint* normalDepth;   // the atlas's normal and depth, RGBA8 unorm
    uint width;          // texels the strip fills across
    uint rows;           // the strip's rows of atlas texels
    uint firstRow;       // the strip's first row in the atlas
    uint side;           // the atlas's side in texels
};

float linearToSrgb(float c)
{
    return c <= 0.0031308 ? c * 12.92 : (1.055 * pow(c, 1.0 / 2.4)) - 0.055;
}

float srgbToLinear(float c)
{
    return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4);
}

uint pack(float4 v)
{
    uint4 b = uint4(round(saturate(v) * 255.0));
    return b.x | (b.y << 8) | (b.z << 16) | (b.w << 24);
}

[shader("compute")]
[numthreads(8, 8, 1)]
void bakeResolve(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= width || id.y >= rows)
    {
        return;
    }

    float covered = 0.0;
    float3 colour = float3(0.0);
    float3 normal = float3(0.0);
    float depth = 0.0;
    for (uint s = 0; s < 4; s++)
    {
        int3 at = int3((id.x * 2) + (s & 1u), (id.y * 2) + (s >> 1), 0);
        float4 a = albedoStrip.Load(at);
        if (a.a > 0.5)
        {
            float4 n = normalStrip.Load(at);
            covered += 1.0;
            colour += float3(srgbToLinear(a.r), srgbToLinear(a.g), srgbToLinear(a.b));
            normal += (n.xyz * 2.0) - 1.0;
            depth += n.w;
        }
    }

    float4 outAlbedo = float4(0.0);
    float4 outNormal = float4(0.5, 1.0, 0.5, 0.5);
    if (covered > 0.0)
    {
        float3 c = colour / covered;
        outAlbedo = float4(linearToSrgb(c.r), linearToSrgb(c.g), linearToSrgb(c.b), covered * 0.25);
        float length2 = dot(normal, normal);
        float3 n = length2 > 1e-12 ? normal * rsqrt(length2) : float3(0.0, 1.0, 0.0);
        outNormal = float4((n * 0.5) + 0.5, depth / covered);
    }

    uint index = ((firstRow + id.y) * side) + id.x;
    albedo[index] = pack(outAlbedo);
    normalDepth[index] = pack(outNormal);
}
