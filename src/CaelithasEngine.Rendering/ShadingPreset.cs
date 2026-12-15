using System.Collections.Immutable;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Rendering;

/// <summary>A named art style that decides how lit surfaces look, such as Photoreal or Anime; materials stay the same when it changes.</summary>
/// <remarks>
/// <para>
/// Each View has one (<see cref="Views.View.ShadingPreset"/>), so a splitscreen may show both. A preset is a Slang module
/// that exports the <c>ShadingModel</c> the Views pass's shader declares <c>extern</c>; the renderer compiles the pass
/// once per preset, linked with that module, and builds every preset's pipelines at start, so switching a View costs
/// nothing and compiles nothing (docs/design/shading-presets.md).
/// </para>
/// <para>
/// The Post Effects and the tone curve work on the whole Scene Target, which every View shares, so the preset's
/// <see cref="PostEffects"/> are a record for <see cref="Renderer.PostEffects"/>, not applied by the View.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// view.ShadingPreset = ShadingPreset.Anime;
/// renderer.PostEffects = ShadingPreset.Anime.PostEffects;   // its bloom and tone curve
/// </code>
/// </example>
public sealed class ShadingPreset
{
    private ShadingPreset(string name, string module, PostEffects postEffects, bool outlines, int index)
    {
        Name = name;
        Module = AssetName.Parse(module);
        PostEffects = postEffects;
        Outlines = outlines;
        Index = index;
    }

    /// <summary>Physically based: Photoreal's GGX and Lambert, AgX. The default.</summary>
    public static ShadingPreset Photoreal { get; } = new("Photoreal", "engine/shaders/photoreal.slang", PostEffects.Photoreal, outlines: false, 0);

    /// <summary>Toon: a lit and a shaded tone, a binary highlight, a rim, outlines and its own tone curve.</summary>
    public static ShadingPreset Anime { get; } = new("Anime", "engine/shaders/anime.slang", PostEffects.Anime, outlines: true, 1);

    /// <summary>The preset's name, such as <c>Anime</c>.</summary>
    public string Name { get; }

    /// <summary>The Post Effects the preset is made for: set them on <see cref="Renderer.PostEffects"/>.</summary>
    public PostEffects PostEffects { get; }

    /// <summary>Whether a View with this preset draws outlines: an inverted hull around solid meshes and lines at creases.</summary>
    public bool Outlines { get; }

    // Every preset, by Index: the renderer builds pipelines for each.
    internal static ImmutableArray<ShadingPreset> All { get; } = [Photoreal, Anime];

    // The preset's Slang module, linked into the Views pass's shader.
    internal AssetName Module { get; }

    internal int Index { get; }

    /// <inheritdoc/>
    public override string ToString() => Name;
}
