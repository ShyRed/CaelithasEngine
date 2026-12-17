using System.Collections.Immutable;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Rendering.Shaders;

/// <summary>A preprocessor define for one shader permutation, such as <c>ALPHA_TEST=1</c>.</summary>
/// <param name="Name">The macro's name.</param>
/// <param name="Value">The macro's text; <c>1</c> for a flag.</param>
public readonly record struct ShaderDefine(string Name, string Value);

/// <summary>How Slang may treat a shader's float arithmetic.</summary>
public enum ShaderFloats
{
    /// <summary>Slang's default: the driver may fuse a multiply and an add, reassociate and flush denormals.</summary>
    Default,

    /// <summary>
    /// <c>-fp-mode precise</c>: every float add, subtract, multiply and negate carries <c>NoContraction</c>, so no
    /// driver fuses or reorders it, and a vertex shader's position is <c>Invariant</c>. For code that must match a CPU
    /// twin bit for bit, such as noise, and for vertices that two pipelines must place alike, as depth EQUAL needs.
    /// </summary>
    Precise,

    /// <summary><see cref="Precise"/>, and 32-bit denormals preserved (the <c>DenormPreserve</c> execution mode). Only for a
    /// device that reports <c>shaderDenormPreserveFloat32</c>.</summary>
    PreciseKeepDenormals,
}

/// <summary>One shader permutation to compile: a Slang module, its entry points, its defines and the modules linked to it.</summary>
/// <remarks>
/// A linked module supplies what the root module declares <c>extern</c>, such as a Shading Preset's
/// <c>export struct ShadingModel : IShadingModel = Anime;</c> (Slang's link-time specialisation): one root module then
/// compiles once per link without a define or a copy. Links keep their order. Defines are kept sorted by name, so two requests that list the same defines in another order are equal and share a
/// cache entry. Entry points keep their order: it is the order of the stages in the SPIR-V and in the layout.
/// </remarks>
/// <example>
/// <code>
/// var request = new ShaderRequest("shaders/triangle.slang", "vs", "fs") { Defines = [new("ALPHA_TEST", "1")] };
/// </code>
/// </example>
public sealed class ShaderRequest : IEquatable<ShaderRequest>
{
    private readonly ImmutableArray<ShaderDefine> _defines = [];

    /// <summary>Requests the <paramref name="entryPoints"/> of the Slang module at the Asset name <paramref name="module"/>.</summary>
    /// <exception cref="ArgumentException">The module is not an Asset name, or an entry point is missing or empty.</exception>
    public ShaderRequest(string module, params ReadOnlySpan<string> entryPoints)
    {
        Module = AssetName.Parse(module);
        if (entryPoints.IsEmpty)
        {
            throw new ArgumentException($"The shader request for '{module}' names no entry point. Name one, such as \"vs\".", nameof(entryPoints));
        }

        foreach (var entryPoint in entryPoints)
        {
            if (string.IsNullOrEmpty(entryPoint))
            {
                throw new ArgumentException($"The shader request for '{module}' has an empty entry point name.", nameof(entryPoints));
            }
        }

        EntryPoints = [.. entryPoints];
    }

    /// <summary>The Slang module's Asset name, such as <c>shaders/triangle.slang</c>.</summary>
    public AssetName Module { get; }

    /// <summary>The entry points to compile, in order.</summary>
    public ImmutableArray<string> EntryPoints { get; }

    /// <summary>The preprocessor defines, sorted by name.</summary>
    /// <exception cref="ArgumentException">A define has an empty name, or two have the same name.</exception>
    public ImmutableArray<ShaderDefine> Defines
    {
        get => _defines;
        init => _defines = Sorted(value);
    }

    /// <summary>How Slang may treat float arithmetic; <see cref="ShaderFloats.Default"/> unless set.</summary>
    public ShaderFloats Floats { get; init; }

    /// <summary>The Asset names of the modules linked to <see cref="Module"/>, in order; none unless set.</summary>
    /// <remarks>A linked module's file is part of the cache key, as an included file is.</remarks>
    public ImmutableArray<AssetName> Links
    {
        get;
        init => field = value.IsDefault ? [] : value;
    } = [];

    /// <inheritdoc/>
    public bool Equals(ShaderRequest? other) =>
        other is not null && Module == other.Module && EntryPoints.AsSpan().SequenceEqual(other.EntryPoints.AsSpan())
        && _defines.AsSpan().SequenceEqual(other._defines.AsSpan()) && Floats == other.Floats && Links.AsSpan().SequenceEqual(other.Links.AsSpan());

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as ShaderRequest);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Module);
        hash.Add(Floats);
        foreach (var entryPoint in EntryPoints)
        {
            hash.Add(entryPoint);
        }

        foreach (var define in _defines)
        {
            hash.Add(define);
        }

        foreach (var link in Links)
        {
            hash.Add(link);
        }

        return hash.ToHashCode();
    }

    /// <summary>Reads as <c>shaders/triangle.slang (vs, fs) ALPHA_TEST=1</c>, for log messages, with the float mode
    /// after the defines unless it is the default, then each linked module after a plus.</summary>
    public override string ToString()
    {
        var defines = string.Join(' ', _defines.Select(define => $"{define.Name}={define.Value}"));
        var floats = Floats == ShaderFloats.Default ? "" : $" [{Floats}]";
        var links = string.Concat(Links.Select(link => $" + {link}"));
        return $"{Module} ({string.Join(", ", EntryPoints)}){(defines.Length > 0 ? " " : "")}{defines}{floats}{links}";
    }

    private static ImmutableArray<ShaderDefine> Sorted(ImmutableArray<ShaderDefine> defines)
    {
        if (defines.IsDefaultOrEmpty)
        {
            return [];
        }

        var sorted = defines.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        for (var i = 0; i < sorted.Length; i++)
        {
            if (string.IsNullOrEmpty(sorted[i].Name) || sorted[i].Value is null)
            {
                throw new ArgumentException("A shader define needs a name and a value; use \"1\" for a flag.", nameof(defines));
            }

            if (i > 0 && sorted[i].Name == sorted[i - 1].Name)
            {
                throw new ArgumentException($"The shader define '{sorted[i].Name}' is set twice. Set each define once.", nameof(defines));
            }
        }

        return sorted;
    }
}
