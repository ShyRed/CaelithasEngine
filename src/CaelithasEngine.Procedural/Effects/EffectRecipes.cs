using System.Numerics;

namespace CaelithasEngine.Procedural.Effects;

/// <summary>Starting Recipes for Effects: take one as it is, change it with <c>with</c>, or write your own.</summary>
/// <remarks>Nothing in the engine knows any of them by name.</remarks>
/// <example>
/// <code>
/// renderer.TryBurst(EffectRecipes.FootDust, foot, new() { Way = ground.Normal, Tint = EffectRecipes.DustOf(ground.Color) });
/// </code>
/// </example>
public static class EffectRecipes
{
    /// <summary>Dust that a step raises from dry ground, a low bank with a few grains flying ahead. Give its colour as the burst's tint: <see cref="DustOf"/>.</summary>
    public static EffectRecipe FootDust { get; } = new()
    {
        Parts =
        [
            new("dust")
            {
                Births = Births.Once(24), From = BirthPlace.Disc(0.09), Life = (0.7, 1.8),
                Motion = new() { Way = BirthWay.Outward, Speed = (0.25, 1.5), Spread = 0.55f, Lift = -0.1f, Drag = 4.5f, Wind = 0.2f },
                Width = [(0, 0.13), (0.25, 0.28), (1, 0.5)], Height = [(0, 0.15), (0.25, 0.32), (1, 0.52)],
                Opacity = [(0, 0.2), (0.1, 0.6), (0.3, 0.45), (1, 0)], Tint = 1,
            },
            new("grains")
            {
                Births = Births.Once(14), From = BirthPlace.Disc(0.09), Life = (0.15, 0.4),
                Motion = new() { Way = BirthWay.Outward, Speed = (0.8, 2.2), Spread = 1, Lift = -9.8f, Drag = 0.5f, Wind = 0 },
                Image = EffectImage.Dot, Width = 0.005, Height = 0.015, Opacity = 0.9, Tint = 1,
            },
        ],
    };

    /// <summary>Sparks that something hard strikes off, such as a hammer or a grinder: they fly along the burst's way and fall.</summary>
    public static EffectRecipe Sparks { get; } = new()
    {
        Parts =
        [
            new("sparks")
            {
                // As long as an eye sees them fly, a sixtieth of a second: 10 to 25 times as long as wide.
                Births = Births.Once(140), Life = (0.25, 0.9),
                Motion = new() { Speed = (1.5, 7), Spread = 0.6f, Lift = -9.8f, Drag = 1.2f, Wind = 0.2f },
                Image = EffectImage.Dot, Width = 0.003, Height = [(0, 0.075), (0.4, 0.05), (1, 0.03)],
                Glow = Glow.Body([(0, 2_300), (1, 1_300)], [(0, 40_000), (0.6, 9_000), (1, 0)]),
            },
        ],
    };

    /// <summary>The colour of the dust that ground of a colour raises: lighter and paler, as powder is.</summary>
    /// <remarks>
    /// Packed ground sends light from grain to grain and swallows some at each, so it is darker and richer than one grain. The share a
    /// single grain keeps follows from the ground's colour (Hapke's reflectance of a thick layer). In a puff light meets a few grains:
    /// its colour is the geometric mean of the two, and a third more, as a puff lies half in its own shade.
    /// </remarks>
    /// <param name="ground">The ground's colour, linear Rec. 709, 0 to 1.</param>
    public static Vector3 DustOf(Vector3 ground)
    {
        return new(Grain(ground.X), Grain(ground.Y), Grain(ground.Z));

        static float Grain(float ground)
        {
            var kept = Math.Clamp(ground, 0, 1);
            var swallowed = (1 - kept) / (1 + (2 * kept));
            return Math.Min(1.33f * MathF.Sqrt(kept * (1 - (swallowed * swallowed))), 1);
        }
    }
}
