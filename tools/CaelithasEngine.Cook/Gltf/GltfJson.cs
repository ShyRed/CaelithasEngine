using System.Text.Json.Serialization;

namespace CaelithasEngine.Cook.Gltf;

// The glTF 2.0 JSON the importer reads, as plain classes for System.Text.Json's source generator: no reflection.
// Properties a glTF leaves out keep the spec's defaults set here; indices it leaves out are null. Every reference-typed
// property is nullable, defaults included: an explicit JSON null overwrites a default (the generator does not enforce
// nullability), and GltfDocument refuses it. Unknown properties and extensions are skipped. GltfDocument checks every index and range before anything is read through them.

/// <summary>The root object.</summary>
internal sealed class GltfRoot
{
    public GltfAsset? Asset { get; init; }

    public string[]? ExtensionsUsed { get; init; }

    public string[]? ExtensionsRequired { get; init; }

    public GltfBuffer[]? Buffers { get; init; }

    public GltfBufferView[]? BufferViews { get; init; }

    public GltfAccessor[]? Accessors { get; init; }

    public GltfMesh[]? Meshes { get; init; }

    public GltfNode[]? Nodes { get; init; }

    public GltfScene[]? Scenes { get; init; }

    public int? Scene { get; init; }

    public GltfMaterial[]? Materials { get; init; }

    public GltfTexture[]? Textures { get; init; }

    public GltfImage[]? Images { get; init; }

    public GltfSampler[]? Samplers { get; init; }

    public GltfAnimation[]? Animations { get; init; }
}

internal sealed class GltfAsset
{
    public string? Version { get; init; }

    public string? MinVersion { get; init; }
}

internal sealed class GltfBuffer
{
    public string? Uri { get; init; }

    public long ByteLength { get; init; } = -1;

    public GltfBufferExtensions? Extensions { get; init; }
}

internal sealed class GltfBufferExtensions
{
    [JsonPropertyName("EXT_meshopt_compression")]
    public GltfMeshoptBuffer? ExtMeshopt { get; init; }

    [JsonPropertyName("KHR_meshopt_compression")]
    public GltfMeshoptBuffer? KhrMeshopt { get; init; }
}

internal sealed class GltfMeshoptBuffer
{
    public bool Fallback { get; init; }
}

internal sealed class GltfBufferView
{
    public int? Buffer { get; init; }

    public long ByteOffset { get; init; }

    public long ByteLength { get; init; } = -1;

    public int? ByteStride { get; init; }

    public GltfBufferViewExtensions? Extensions { get; init; }
}

internal sealed class GltfBufferViewExtensions
{
    [JsonPropertyName("EXT_meshopt_compression")]
    public GltfMeshoptView? ExtMeshopt { get; init; }

    [JsonPropertyName("KHR_meshopt_compression")]
    public GltfMeshoptView? KhrMeshopt { get; init; }
}

internal sealed class GltfMeshoptView
{
    public int? Buffer { get; init; }

    public long ByteOffset { get; init; }

    public long ByteLength { get; init; } = -1;

    public int ByteStride { get; init; }

    public int Count { get; init; }

    public string? Mode { get; init; }

    public string? Filter { get; init; } = "NONE";
}

internal sealed class GltfAccessor
{
    public int? BufferView { get; init; }

    public long? ByteOffset { get; init; }

    public int ComponentType { get; init; }

    public bool Normalized { get; init; }

    public int Count { get; init; }

    public string? Type { get; init; }

    public GltfSparse? Sparse { get; init; }
}

internal sealed class GltfSparse
{
    public int Count { get; init; }

    public GltfSparseIndices? Indices { get; init; }

    public GltfSparseValues? Values { get; init; }
}

internal sealed class GltfSparseIndices
{
    public int? BufferView { get; init; }

    public long ByteOffset { get; init; }

    public int ComponentType { get; init; }
}

internal sealed class GltfSparseValues
{
    public int? BufferView { get; init; }

    public long ByteOffset { get; init; }
}

internal sealed class GltfMesh
{
    public GltfPrimitive[]? Primitives { get; init; }
}

internal sealed class GltfPrimitive
{
    public Dictionary<string, int>? Attributes { get; init; }

    public int? Indices { get; init; }

    public int? Material { get; init; }

    public int Mode { get; init; } = 4;

    public GltfPrimitiveExtensions? Extensions { get; init; }
}

internal sealed class GltfPrimitiveExtensions
{
    [JsonPropertyName("KHR_draco_mesh_compression")]
    public GltfAnyObject? Draco { get; init; }
}

/// <summary>An object whose presence matters and whose content is not read.</summary>
internal sealed class GltfAnyObject;

internal sealed class GltfAnimation
{
    public string? Name { get; init; }

    public GltfChannel[]? Channels { get; init; }

    public GltfAnimationSampler[]? Samplers { get; init; }
}

internal sealed class GltfChannel
{
    public int? Sampler { get; init; }

    public GltfTarget? Target { get; init; }
}

internal sealed class GltfTarget
{
    public int? Node { get; init; }

    public string? Path { get; init; }
}

internal sealed class GltfAnimationSampler
{
    public int? Input { get; init; }

    public int? Output { get; init; }

    public string? Interpolation { get; init; } = "LINEAR";
}

internal sealed class GltfNode
{
    public string? Name { get; init; }

    public int[]? Children { get; init; }

    public int? Mesh { get; init; }

    public float[]? Matrix { get; init; }

    public float[]? Translation { get; init; }

    public float[]? Rotation { get; init; }

    public float[]? Scale { get; init; }
}

internal sealed class GltfScene
{
    public int[]? Nodes { get; init; }
}

internal sealed class GltfMaterial
{
    public GltfPbr? PbrMetallicRoughness { get; init; }

    public GltfTextureInfo? NormalTexture { get; init; }

    public GltfTextureInfo? OcclusionTexture { get; init; }

    public GltfTextureInfo? EmissiveTexture { get; init; }

    public float[]? EmissiveFactor { get; init; } = [0, 0, 0];

    public string? AlphaMode { get; init; } = "OPAQUE";

    public float AlphaCutoff { get; init; } = 0.5f;

    public bool DoubleSided { get; init; }

    public GltfMaterialExtensions? Extensions { get; init; }
}

internal sealed class GltfMaterialExtensions
{
    [JsonPropertyName("KHR_materials_emissive_strength")]
    public GltfEmissiveStrength? EmissiveStrength { get; init; }
}

internal sealed class GltfEmissiveStrength
{
    public float EmissiveStrength { get; init; } = 1;
}

internal sealed class GltfPbr
{
    public float[]? BaseColorFactor { get; init; } = [1, 1, 1, 1];

    public GltfTextureInfo? BaseColorTexture { get; init; }

    public float MetallicFactor { get; init; } = 1;

    public float RoughnessFactor { get; init; } = 1;

    public GltfTextureInfo? MetallicRoughnessTexture { get; init; }
}

/// <summary>A material's texture reference; <c>Scale</c> is the normal scale, <c>Strength</c> the occlusion strength.</summary>
internal sealed class GltfTextureInfo
{
    public int? Index { get; init; }

    public int TexCoord { get; init; }

    public float Scale { get; init; } = 1;

    public float Strength { get; init; } = 1;

    public GltfTextureInfoExtensions? Extensions { get; init; }
}

internal sealed class GltfTextureInfoExtensions
{
    [JsonPropertyName("KHR_texture_transform")]
    public GltfTextureTransform? TextureTransform { get; init; }
}

internal sealed class GltfTextureTransform
{
    public float[]? Offset { get; init; } = [0, 0];

    public float Rotation { get; init; }

    public float[]? Scale { get; init; } = [1, 1];

    public int? TexCoord { get; init; }
}

internal sealed class GltfTexture
{
    public int? Sampler { get; init; }

    public int? Source { get; init; }

    public GltfTextureExtensions? Extensions { get; init; }
}

internal sealed class GltfTextureExtensions
{
    [JsonPropertyName("KHR_texture_basisu")]
    public GltfBasisu? Basisu { get; init; }
}

internal sealed class GltfBasisu
{
    public int? Source { get; init; }
}

internal sealed class GltfImage
{
    public string? Uri { get; init; }

    public string? MimeType { get; init; }

    public int? BufferView { get; init; }
}

internal sealed class GltfSampler
{
    public int MagFilter { get; init; }

    public int MinFilter { get; init; }

    public int WrapS { get; init; } = 10497;

    public int WrapT { get; init; } = 10497;
}

// No RespectNullableAnnotations: a glTF may put null nowhere, but a null array item is caught by the document's
// checks with a better message. MaxDepth bounds nesting, so hostile JSON can't exhaust the stack.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    MaxDepth = 64,
    NumberHandling = JsonNumberHandling.Strict)]
[JsonSerializable(typeof(GltfRoot))]
internal sealed partial class GltfJsonContext : JsonSerializerContext;
