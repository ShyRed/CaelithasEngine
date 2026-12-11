using System.Collections.Immutable;

namespace CaelithasEngine.Rendering.Shaders;

/// <summary>A pipeline stage an entry point runs in.</summary>
public enum ShaderStage
{
    /// <summary>A vertex shader.</summary>
    Vertex,

    /// <summary>A fragment (pixel) shader.</summary>
    Fragment,

    /// <summary>A compute shader.</summary>
    Compute,

    /// <summary>A task (amplification) shader, before mesh shaders.</summary>
    Task,

    /// <summary>A mesh shader.</summary>
    Mesh,
}

/// <summary>The Vulkan descriptor type a shader binding needs.</summary>
public enum ShaderDescriptorKind
{
    /// <summary>A type the engine does not map yet; the pipeline layout must not use it.</summary>
    Unknown,

    /// <summary><c>SamplerState</c>: <c>VK_DESCRIPTOR_TYPE_SAMPLER</c>.</summary>
    Sampler,

    /// <summary>A texture read with a sampler: <c>VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE</c>.</summary>
    SampledImage,

    /// <summary>A texture and sampler in one binding: <c>VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER</c>.</summary>
    CombinedImageSampler,

    /// <summary>A read-write texture: <c>VK_DESCRIPTOR_TYPE_STORAGE_IMAGE</c>.</summary>
    StorageImage,

    /// <summary>A constant buffer: <c>VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER</c>.</summary>
    UniformBuffer,

    /// <summary>A structured or byte-address buffer: <c>VK_DESCRIPTOR_TYPE_STORAGE_BUFFER</c>.</summary>
    StorageBuffer,

    /// <summary>A typed read-only buffer: <c>VK_DESCRIPTOR_TYPE_UNIFORM_TEXEL_BUFFER</c>.</summary>
    UniformTexelBuffer,

    /// <summary>A typed read-write buffer: <c>VK_DESCRIPTOR_TYPE_STORAGE_TEXEL_BUFFER</c>.</summary>
    StorageTexelBuffer,

    /// <summary>A ray tracing acceleration structure.</summary>
    AccelerationStructure,

    /// <summary>A subpass input: <c>VK_DESCRIPTOR_TYPE_INPUT_ATTACHMENT</c>.</summary>
    InputAttachment,
}

/// <summary>One entry point of a <see cref="CompiledShader"/>: its name in the SPIR-V and its stage.</summary>
/// <param name="Name">The name the pipeline passes as the stage's entry point.</param>
/// <param name="Stage">The stage it runs in.</param>
/// <param name="GroupSizeX">A compute, task or mesh shader's thread group width; 0 for other stages.</param>
/// <param name="GroupSizeY">The thread group height; 0 for other stages.</param>
/// <param name="GroupSizeZ">The thread group depth; 0 for other stages.</param>
public readonly record struct ShaderEntryPoint(string Name, ShaderStage Stage, int GroupSizeX = 0, int GroupSizeY = 0, int GroupSizeZ = 0);

/// <summary>One descriptor binding a <see cref="CompiledShader"/> reads: what the pipeline layout must provide.</summary>
/// <param name="Set">The descriptor set index.</param>
/// <param name="Binding">The binding index in the set.</param>
/// <param name="Kind">The descriptor type.</param>
/// <param name="Count">How many descriptors: 1, an array's length, or 0 for an unbounded array.</param>
public readonly record struct ShaderBinding(int Set, int Binding, ShaderDescriptorKind Kind, int Count);

/// <summary>What a pipeline needs to know about a compiled shader: entry points, bindings and push constants.</summary>
/// <remarks>Stored beside the SPIR-V in the Asset Cache, so a warm start builds pipelines without loading Slang.</remarks>
public sealed class ShaderLayout
{
    internal static readonly ShaderLayout Empty = new([], [], 0);

    internal ShaderLayout(ImmutableArray<ShaderEntryPoint> entryPoints, ImmutableArray<ShaderBinding> bindings, int pushConstantBytes)
    {
        EntryPoints = entryPoints;
        Bindings = bindings;
        PushConstantBytes = pushConstantBytes;
    }

    /// <summary>The entry points, in the request's order.</summary>
    public ImmutableArray<ShaderEntryPoint> EntryPoints { get; }

    /// <summary>The descriptor bindings, ordered by set, then binding.</summary>
    public ImmutableArray<ShaderBinding> Bindings { get; }

    /// <summary>The size of the push-constant block in bytes; 0 when there is none.</summary>
    public int PushConstantBytes { get; }
}

/// <summary>A compiled <see cref="ShaderRequest"/>: SPIR-V for every entry point and its <see cref="ShaderLayout"/>.</summary>
/// <remarks>
/// A shader that fails to compile is not an exception: <see cref="Succeeded"/> is false, <see cref="Spirv"/> is empty
/// and <see cref="Diagnostics"/> says why. The renderer then keeps its fallback, and a fixed file compiles next time.
/// </remarks>
public sealed class CompiledShader
{
    internal CompiledShader(ShaderRequest request, ReadOnlyMemory<byte> spirv, ShaderLayout layout, string diagnostics, bool fromCache)
    {
        Request = request;
        Spirv = spirv;
        Layout = layout;
        Diagnostics = diagnostics;
        FromCache = fromCache;
    }

    /// <summary>The permutation this is.</summary>
    public ShaderRequest Request { get; }

    /// <summary>One SPIR-V module holding every entry point; empty if compiling failed.</summary>
    public ReadOnlyMemory<byte> Spirv { get; }

    /// <summary>Entry points, bindings and push constants.</summary>
    public ShaderLayout Layout { get; }

    /// <summary>Slang's errors and warnings, or the reason compiling failed; empty when there were none.</summary>
    public string Diagnostics { get; }

    /// <summary>True when there is SPIR-V to build a pipeline from.</summary>
    public bool Succeeded => !Spirv.IsEmpty;

    /// <summary>True when this came from the Asset Cache, without loading Slang.</summary>
    public bool FromCache { get; }

    internal static CompiledShader Failed(ShaderRequest request, string reason) => new(request, default, ShaderLayout.Empty, reason, fromCache: false);
}
