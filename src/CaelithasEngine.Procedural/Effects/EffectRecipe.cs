using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Effects;

/// <summary>What an Effect is made of, such as dust under a foot or a fire: parts that are born, move, look and go in their own way.</summary>
/// <remarks>
/// <para>
/// An Effect is only a look. It hits, burns and changes nothing, and nothing in a simulation can read it (ADR 0029). A game that
/// wants more adds its own rule beside it.
/// </para>
/// <para>
/// A Recipe is data without a GPU, so a server or a save can name one; <c>Renderer.AddEffect</c> and <c>Renderer.TryBurst</c> draw
/// it. Change a starting one from <see cref="EffectRecipes"/> with <c>with</c>, or write a new one: there is no fixed list of kinds.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var dust = new EffectRecipe
/// {
///     Parts =
///     [
///         new("dust")
///         {
///             Births = Births.Once(6), From = BirthPlace.Disc(0.09), Life = (0.6, 1.1),
///             Motion = new() { Way = BirthWay.Outward, Speed = (0.35, 0.9), Drag = 3 },
///             Width = [(0, 0.08), (1, 0.42)], Opacity = [(0, 0.45), (1, 0)], Tint = 1,
///         },
///     ],
/// };
/// </code>
/// </example>
[VisualOutput]
public sealed record EffectRecipe : IRecipe
{
    /// <summary>Picks every particle's own numbers. Two Effects of one Recipe still differ: each adds its own.</summary>
    public Seed Seed { get; init; }

    /// <summary>The parts, drawn in this order: what stands behind first, such as smoke before flames.</summary>
    public ImmutableArray<EffectPart> Parts { get; init; } = [];

    /// <summary>The lights it gives: none by default.</summary>
    public ImmutableArray<EffectLight> Lights { get; init; } = [];

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        var parts = Parts.IsDefault ? [] : Parts;
        writer.Write(parts.Length);
        foreach (var part in parts)
        {
            part.Write(ref writer);
        }

        var lights = Lights.IsDefault ? [] : Lights;
        writer.Write(lights.Length);
        foreach (var light in lights)
        {
            light.Write(ref writer);
        }
    }
}
