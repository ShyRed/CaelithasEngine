// Material records and the bindless textures they name (CaelithasEngine.Rendering.Materials.MaterialTable). A record
// mirrors MaterialRecord byte for byte, and a test compares this file's struct and constants with C#'s.
// docs/design/rendering.md#materials gives the reasons.

// One material, 64 bytes, in the material table (MaterialRecord). Texture slots are 16-bit indices into textures,
// NoTexture for none or for one not on the GPU yet.
struct MaterialRecord
{
    float4 baseColor;                 // linear base colour and alpha
    float4 emissive;                  // xyz: emitted luminance, cd/m²; w: the normal map's scale
    uint baseColorNormal;             // base colour slot | normal slot << 16
    uint metallicRoughnessOcclusion;  // metallic-roughness slot | occlusion slot << 16
    uint emissiveHeight;              // emissive slot | height slot << 16
    uint textureScale;                // the texture coordinates' scale: u and v as halves
    float metallic;
    float roughness;                  // perceptual
    float occlusion;                  // how far the occlusion texture darkens, 0 to 1
    uint flags;                       // bits 0-1: alpha mode; bit 2: double-sided; bit 3: foliage, lit through from
                                      // behind (shading.slang's transmission); bits 4-15: the height map's depth,
                                      // in 1/16384 texture repeats (0: no parallax); bits 16-31: alpha cutoff, unorm16,
                                      // whose last bit says that the higher hexagon shows where two meet (tiling.slang)
                                      // and the one before that it is thin (contact-shadows.slang)
};

static const uint MaterialRecordBytes = 64;
static const uint NoTexture = 0xFFFF;
static const uint AlphaModeBits = 0x3;
static const uint DoubleSidedBit = 0x4;
static const uint FoliageBit = 0x8;
static const uint HigherHexagonBit = 0x10000;
static const uint ThinBit = 0x20000;
static const uint CutoffShift = 16;
static const uint HeightScaleShift = 4;
static const uint HeightScaleBits = 0xFFF;
static const float HeightScaleUnit = 1.0 / 16384.0;

// Every texture a material in use names, one combined image sampler each, linear and repeating, from slot 1; slot 0
// is a 1 x 1 white image. One set per frame slot, rewritten before the slot records.
[[vk::binding(0, 0)]] Sampler2D textures[];

uint lowSlot(uint packed)
{
    return packed & 0xFFFFu;
}

uint highSlot(uint packed)
{
    return packed >> 16;
}

// A slot's texel, or fallback when the slot is empty. An empty slot samples slot 0, the white image, and the select
// comes after: a GPU that runs both sides of a branch under a lane mask (llvmpipe) would still form the descriptor
// address of 0xFFFF, past the set. Draws in one multi-draw differ in material, hence the non-uniform index.
float4 sampleSlot(uint slot, float2 uv, float4 fallback)
{
    bool empty = slot == NoTexture;
    float4 texel = textures[NonUniformResourceIndex(empty ? 0u : slot)].Sample(uv);
    return empty ? fallback : texel;
}

// The same with explicit gradients, for coordinates a parallax shift moved: the shift jumps between steps, so its own
// derivatives would pick the wrong level along each jump. dx and dy are the unshifted coordinates' derivatives.
float4 sampleSlotGrad(uint slot, float2 uv, float2 dx, float2 dy, float4 fallback)
{
    bool empty = slot == NoTexture;
    float4 texel = textures[NonUniformResourceIndex(empty ? 0u : slot)].SampleGrad(uv, dx, dy);
    return empty ? fallback : texel;
}

// As sampleSlot, at mip level lod; a level past the last reads the last.
float4 sampleSlotLevel(uint slot, float2 uv, float lod, float4 fallback)
{
    bool empty = slot == NoTexture;
    float4 texel = textures[NonUniformResourceIndex(empty ? 0u : slot)].SampleLevel(uv, lod);
    return empty ? fallback : texel;
}

// A finite half's value, decoded in 32-bit integers: f16tof32 would need the Float16 and Int16 capabilities.
float halfToFloat(uint h)
{
    uint exponent = (h >> 10) & 0x1Fu;
    uint mantissa = h & 0x3FFu;
    float sign = (h & 0x8000u) != 0 ? -1.0 : 1.0;
    if (exponent == 0)
    {
        return sign * float(mantissa) * (1.0 / 16777216.0);
    }

    return sign * asfloat(((exponent + 112u) << 23) | (mantissa << 13));
}

float2 unpackHalf2(uint packed)
{
    return float2(halfToFloat(packed & 0xFFFFu), halfToFloat(packed >> 16));
}

// How deep the height map reaches below the surface, in texture repeats; 0 without parallax.
float heightScale(MaterialRecord m)
{
    return float((m.flags >> HeightScaleShift) & HeightScaleBits) * HeightScaleUnit;
}

float alphaCutoff(MaterialRecord m)
{
    return float(m.flags >> CutoffShift) * (1.0 / 65535.0);
}
