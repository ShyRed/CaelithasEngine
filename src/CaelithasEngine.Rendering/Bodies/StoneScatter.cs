using System.Collections.Immutable;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering.Materials;

namespace CaelithasEngine.Rendering.Bodies;

/// <summary>Turns a <see cref="StoneRecipe"/> into what <see cref="BodyLook.Scatter"/> takes.</summary>
public static class StoneScatter
{
    // A Quality's end is a share of the screen's height, and this is twice the tangent of half a field of view of 60 degrees.
    private const double ScreenAtOneMetre = 1.155;

    // One for all stones, whose colour is their vertices': a renderer keeps every material it drew until it is given back.
    private static readonly Material Rough = new() { Roughness = 0.9f };

    // Layers whose reaches differ less than this are placed together.
    private const double SameReach = 3;

    /// <summary>The Scatters that show a Recipe's stones, each stone as far as it is large enough to see.</summary>
    /// <param name="recipe">The stones.</param>
    /// <param name="end">The share of the screen's height below which a stone isn't drawn, above 0: 0.0045 for a strong GPU, 0.012
    /// for a weak one. The stones themselves are the same at each.</param>
    /// <param name="reach">How far any stone is placed at most, in metres.</param>
    /// <param name="smallest">Stones of a smaller diameter in metres are left out, for a GPU that many hold back; 0 for none.</param>
    /// <returns>One Scatter, or several with different reaches.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="recipe"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="end"/> or <paramref name="reach"/> is not above 0 and finite, or
    /// a value of the Recipe is outside its range.</exception>
    public static ImmutableArray<BodyScatter> Of(StoneRecipe recipe, float end, double reach, double smallest = 0)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(end);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reach);
        var shapes = ImmutableArray.CreateBuilder<BodyScatterShape>();
        for (var i = 0; i < recipe.Rocks().Length; i++)
        {
            var rock = i;
            shapes.Add(new BodyScatterShape(context => recipe.Make(rock, context).EndingAt(end), [Rough], rock / StoneRecipe.ShapesPerKind));
        }

        var (all, group) = (ImmutableArray.CreateBuilder<BodyScatter>(), ImmutableArray.CreateBuilder<ScatterLayer>());
        var (look, first) = (shapes.ToImmutable(), 0.0);
        foreach (var layer in recipe.Layers())
        {
            if (layer.MaxScale <= smallest)
            {
                continue;
            }

            var far = Math.Min(reach, Math.Max(1, layer.MaxScale / (ScreenAtOneMetre * end)));
            if (group.Count > 0 && far * SameReach < first)
            {
                Close();
            }

            first = group.Count == 0 ? far : first;
            group.Add(layer);
        }

        Close();
        return all.ToImmutable();

        void Close()
        {
            if (group.Count > 0)
            {
                all.Add(new BodyScatter(recipe.Seed, group.ToImmutable(), look) { Reach = first });
                group.Clear();
            }
        }
    }
}
