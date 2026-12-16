// The Impostor bake's raster (CaelithasEngine.Rendering.Views.ImpostorBaker): Level 0 of a mesh drawn orthographically
// into one frame of a strip of the atlas at twice its resolution, with its materials: albedo, encoded to sRGB here,
// and coverage into a unorm target, the object-space normal and the depth along the view, both as unorm, into a second. A strip is one
// row of frames; impostor-resolve.slang then halves it into the atlas. docs/design/impostors.md gives the reasons.

#include "materials.slang"

// The pipeline's vertex kind (VertexKind), as mesh.slang's: Static reads the last vertex word as a colour, Foliage as a
// wind word, which the bake ignores: an Impostor is the mesh at rest.
static const uint KindStatic = 0;
[[vk::constant_id(0)]] const uint Kind = KindStatic;

// Linear to sRGB by the formula, in the shader: a target's own sRGB conversion may round differently by CPU on
// llvmpipe, and its bakes must match on every CI runner (ImpostorBaker's AlbedoFormat).
float linearToSrgb(float c)
{
    return c <= 0.0031308 ? c * 12.92 : (1.055 * pow(c, 1.0 / 2.4)) - 0.055;
}

// One frame and one Submesh.
[[vk::push_constant]] cbuffer Bake
{
    MaterialRecord* materials; // the material table by row
    uint material;             // the Submesh's material row
    float4 sphere;             // the frame's sphere in the mesh's axes: centre, radius
    float4 direction;          // xyz: the view's direction towards the camera, unit (ImpostorFrames.Decode)
    float4 right;              // xyz: the frame's right axis
    float4 up;                 // xyz: the frame's up axis
};

// A packed vertex, 32 bytes (PackedVertex), as mesh.slang reads it.
struct BakeIn
{
    [[vk::location(0)]] float3 position : POSITION;
    [[vk::location(1)]] uint normal : NORMAL;
    [[vk::location(2)]] uint tangent : TANGENT;
    [[vk::location(3)]] float2 uv : TEXCOORD0;
    [[vk::location(4)]] float4 color : COLOR;
};

struct BakeOut
{
    float4 position : SV_Position;
    float3 local : POSITION;   // from the sphere's centre, in the mesh's axes
    float3 normal : NORMAL;
    float4 tangent : TANGENT;  // xyz; w: the bitangent's sign
    float2 uv : TEXCOORD0;
    float4 color : COLOR;
};

struct BakeTargets
{
    float4 albedo : SV_Target0;
    float4 normalDepth : SV_Target1;
};

// PackedVertex's octahedral pair back to a unit vector, as mesh.slang's octahedral.
float3 unpackOctahedral(uint packed)
{
    float2 e = max(float2(float(int(packed << 16) >> 16), float(int(packed) >> 16)) * (1.0 / 32767.0), -1.0);
    float3 v = float3(e, 1.0 - abs(e.x) - abs(e.y));
    float t = saturate(-v.z);
    v.xy += select(v.xy >= 0.0, -t, t);
    return normalize(v);
}

// The sphere fills the frame: x right and y down across [-1, 1], depth 0 at its front and 1 at its back.
[shader("vertex")]
BakeOut bakeVertex(BakeIn input)
{
    float3 q = input.position - sphere.xyz;
    float inverse = 1.0 / sphere.w;
    BakeOut output;
    output.position = float4(dot(q, right.xyz) * inverse, -dot(q, up.xyz) * inverse, 0.5 - (dot(q, direction.xyz) * (0.5 * inverse)), 1.0);
    output.local = q;
    output.normal = unpackOctahedral(input.normal);
    output.tangent = float4(unpackOctahedral(input.tangent), (input.tangent & 1u) != 0 ? -1.0 : 1.0);
    output.uv = input.uv;
    output.color = Kind == KindStatic ? input.color : float4(1.0, 1.0, 1.0, 1.0);
    return output;
}

// The surface as mesh.slang's materials see it, without light: base colour, a cut-out's coverage, the normal map. A
// back face of a double-sided material flips its normal, as in the Views pass.
[shader("fragment")]
BakeTargets bakeFragment(BakeOut input, bool front : SV_IsFrontFace)
{
    MaterialRecord m = materials[material];
    float2 uv = input.uv * unpackHalf2(m.textureScale);
    uint baseSlot = lowSlot(m.baseColorNormal);
    float4 baseColor = m.baseColor * sampleSlot(baseSlot, uv, 1.0) * input.color;

    // A cut-out's shape from its finest level: a leaf a few texels across in a frame would take a level where its
    // coverage has averaged away. Each sample is then a point of the true shape, and the resolve and the atlas's
    // coverage-preserving levels average them.
    float shape = m.baseColor.a * input.color.a * (baseSlot == NoTexture ? 1.0 : textures[NonUniformResourceIndex(baseSlot == NoTexture ? 0u : baseSlot)].SampleLevel(uv, 0.0).a);
    if ((m.flags & AlphaModeBits) != 0 && shape < alphaCutoff(m))
    {
        discard;
    }

    float side = front ? 1.0 : -1.0;
    float3 n = normalize(input.normal) * side;
    float3 shading = n;
    uint normalSlot = highSlot(m.baseColorNormal);
    if (normalSlot != NoTexture)
    {
        float3 t = input.tangent.xyz - (n * dot(n, input.tangent.xyz));
        t = t * rsqrt(max(dot(t, t), 1e-12));
        float3 b = cross(n, t) * (input.tangent.w * side);
        float2 xy = (sampleSlot(normalSlot, uv, float4(0.5, 0.5, 0.0, 0.0)).xy * 2.0) - 1.0;
        float z = sqrt(saturate(1.0 - dot(xy, xy)));
        xy *= m.emissive.w;
        shading = normalize((t * xy.x) + (b * xy.y) + (n * z));
    }

    float height = dot(input.local, direction.xyz) / sphere.w;
    BakeTargets targets;
    float3 linearColour = saturate(baseColor.rgb);
    targets.albedo = float4(linearToSrgb(linearColour.r), linearToSrgb(linearColour.g), linearToSrgb(linearColour.b), 1.0);
    targets.normalDepth = float4((shading * 0.5) + 0.5, (height * 0.5) + 0.5);
    return targets;
}
