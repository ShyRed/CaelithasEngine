// Bends a mesh by its bones once a Frame (CaelithasEngine.Rendering.Views.Posing): reads a run of the source mesh's
// vertices and their Bone Weights in the mesh buffer and writes them bent, in the same 32-byte layout, into the shape's own
// run there. Every pass then draws the shape as any mesh, so nothing after this knows of bones (docs/design/posed-meshes.md).

[[vk::push_constant]] cbuffer Bend
{
    uint* data;          // the mesh buffer, in words
    float4* bones;       // this shape's: three rows a bone, from the mesh's axes at rest to its axes now
    uint source;         // the first vertex to read, in 32-byte units of the mesh buffer
    uint weights;        // that vertex's Bone Weights, in 8-byte units of it
    uint target;         // where it goes, in 32-byte units
    uint count;
};

static const uint VertexWords = 8;

// PackedVertex's octahedral pair back to a unit vector, and a vector to the nearest pair.
float3 octahedral(uint packed)
{
    float2 e = max(float2(float(int(packed << 16) >> 16), float(int(packed) >> 16)) * (1.0 / 32767.0), -1.0);
    float3 v = float3(e, 1.0 - abs(e.x) - abs(e.y));
    float t = saturate(-v.z);
    v.xy += select(v.xy >= 0.0, -t, t);
    return normalize(v);
}

uint packed(float3 v)
{
    float2 e = v.xy / max(abs(v.x) + abs(v.y) + abs(v.z), 1e-20);
    float2 folded = (1.0 - abs(e.yx)) * select(e >= 0.0, 1.0, -1.0);
    int2 s = int2(round(clamp(v.z < 0.0 ? folded : e, -1.0, 1.0) * 32767.0));
    return (uint(s.x) & 0xFFFFu) | (uint(s.y) << 16);
}

[shader("compute")]
[numthreads(64, 1, 1)]
void bend(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= count)
    {
        return;
    }

    uint* from = data + ((source + i) * VertexWords);
    float4 rest = float4(asfloat(from[0]), asfloat(from[1]), asfloat(from[2]), 1.0);
    uint hung = data[(weights + i) * 2];
    uint shares = data[((weights + i) * 2) + 1];

    // The mix of the bones' rows by their shares, which add up to 255.
    float4 row0 = float4(0.0);
    float4 row1 = float4(0.0);
    float4 row2 = float4(0.0);
    for (uint k = 0; k < 4; k++)
    {
        float share = float((shares >> (k * 8)) & 0xFF) * (1.0 / 255.0);
        if (share > 0.0)
        {
            float4* bone = bones + (((hung >> (k * 8)) & 0xFF) * 3);
            row0 += bone[0] * share;
            row1 += bone[1] * share;
            row2 += bone[2] * share;
        }
    }

    float3 normal = octahedral(from[3]);
    float3 tangent = octahedral(from[4]);
    uint* to = data + ((target + i) * VertexWords);
    to[0] = asuint(dot(row0, rest));
    to[1] = asuint(dot(row1, rest));
    to[2] = asuint(dot(row2, rest));
    to[3] = packed(float3(dot(row0.xyz, normal), dot(row1.xyz, normal), dot(row2.xyz, normal)));

    // The tangent's low bit is the bitangent's sign.
    to[4] = (packed(float3(dot(row0.xyz, tangent), dot(row1.xyz, tangent), dot(row2.xyz, tangent))) & ~1u) | (from[4] & 1u);
    to[5] = from[5];
    to[6] = from[6];
    to[7] = from[7];
}
