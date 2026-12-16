// The frames of an octahedral Impostor (CaelithasEngine.Rendering.Views.ImpostorFrames is the CPU mirror), shared by
// the bake (impostor-bake.slang) and the draw (impostor.slang). A frame is an orthographic view of the mesh's bounding
// sphere from one direction; an N x N grid of them fills the atlas, cell (i, j) looking from the direction its grid
// point (i, j) / (N - 1) decodes to. The mesh's axes are y up. docs/design/impostors.md gives the reasons.

// MeshRow.info.w for a mesh whose Impostor is ready: its views per side in bits 0 to 7, whether it covers the whole
// sphere in bit 8, and the atlas's side as a power of two from bit 9. 0: no Impostor to draw.
static const uint ImpostorViewsMask = 0xFFu;
static const uint ImpostorFullBit = 1u << 8;
static const uint ImpostorSizeShift = 9;

// A unit vector by a square root and a divide, which round the same on every CPU, where normalize and rsqrt may start
// from the CPU's reciprocal square root estimate, whose last bits differ between vendors: CI's llvmpipe renders on
// Intel and AMD runners alike. The draw's coverage, sharpened to a pixel, turns such bits into a flipped edge pixel,
// so every vector its frames and their weights come from goes through this.
float3 unitExact(float3 v)
{
    return v / sqrt(dot(v, v));
}

float2 signNotZero(float2 v)
{
    return float2(v.x >= 0.0 ? 1.0 : -1.0, v.y >= 0.0 ? 1.0 : -1.0);
}

// A unit direction to [0, 1]^2: the whole sphere (Cigolle et al. 2014, y up), or the upper hemisphere turned 45° to
// fill the square, where a direction below the horizon clamps to it.
float2 frameEncode(float3 n, bool full)
{
    if (full)
    {
        float2 p = n.xz / (abs(n.x) + abs(n.y) + abs(n.z));
        if (n.y < 0.0)
        {
            p = (1.0 - abs(p.yx)) * signNotZero(p);
        }

        return (p * 0.5) + 0.5;
    }

    float y = max(n.y, 0.0);
    float2 q = n.xz / (abs(n.x) + y + abs(n.z) + 1e-9);
    return (float2(q.x + q.y, q.x - q.y) * 0.5) + 0.5;
}

float3 frameDecode(float2 e, bool full)
{
    e = (e * 2.0) - 1.0;
    if (full)
    {
        float3 n = float3(e.x, 1.0 - abs(e.x) - abs(e.y), e.y);
        if (n.y < 0.0)
        {
            n.xz = (1.0 - abs(n.zx)) * signNotZero(n.xz);
        }

        return unitExact(n);
    }

    float2 p = float2(e.x + e.y, e.x - e.y) * 0.5;
    return unitExact(float3(p.x, 1.0 - abs(p.x) - abs(p.y), p.y));
}

// The frame's image axes for a view from direction d: right and up span its plane, rows run down.
void frameBasis(float3 d, out float3 right, out float3 up)
{
    float3 reference = abs(d.y) > 0.999 ? float3(0.0, 0.0, 1.0) : float3(0.0, 1.0, 0.0);
    right = unitExact(cross(reference, d));
    up = cross(d, right);
}
