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

    /// <summary>A candle's flame: one that lasts, and leans in a draught.</summary>
    public static EffectRecipe Candle { get; } = new()
    {
        Parts =
        [
            new("flame")
            {
                Births = Births.Lasting(1), Image = EffectImage.Flame, Width = 0.013, Height = 0.036,
                Motion = new() { Speed = 0.3, Wind = 0.3f, Follow = 1, Drag = 8 },
                Glow = Glow.Body(1_900, 4_000),
            },
        ],
        Lights = [new(Candela: 1, Reach: 5) { Kelvin = 1_900, Height = 0.02f, SourceRadius = 0.01f, Flicker = Flicker.Calm }],
    };

    /// <summary>A torch's burning head, to carry in a hand: its flame trails when it is moved.</summary>
    /// <remarks>It burns all around a head of about 5 cm that stands 8 cm high in it, such as a <see cref="Wood.WrapRecipe"/>'s.</remarks>
    public static EffectRecipe Torch { get; } = new()
    {
        Parts =
        [
            // Narrow flames close about the head that lean in and meet over it, as one flame.
            OnHead(Body(0.12, 8, 1_600), 0.055, -0.4f),
            OnHead(Tongues(0.12, 12, 0.8f), [(0, 0.05), (1, 0.03)], -0.5f),
            Flying(0.12, 3),
        ],
        // The second is what comes round the head from the flame's sides, so that the stick in the head's shade isn't black.
        Lights =
        [
            new(Candela: 10, Reach: 20) { Height = 0.155f, SourceRadius = 0.12f, Flicker = Flicker.Fire(0.12) },
            new(Candela: 0.8f, Reach: 2) { Height = 0.05f, SourceRadius = 0.1f, CastsShadows = false, Flicker = Flicker.Fire(0.12) },
        ],
    };

    /// <summary>An open fire on the ground, by its width in metres, 0.2 to 2: a campfire has about 0.5.</summary>
    /// <remarks>Its light is a real fire's: 150 cd at half a metre, and by the area it covers for other widths. The logs are the game's, such as <see cref="Wood.WoodPile.Star"/>.</remarks>
    public static EffectRecipe Campfire(double width = 0.5) => new()
    {
        Parts =
        [
            Body(width, 6, 2_000),
            Tongues(width, 22, 1),
            Flying(width, 9),
        ],
        Lights =
        [
            new(Candela: (float)(600 * width * width), Reach: (float)(56 * Math.Sqrt(width)))
            {
                // Its flames shine from all their height, so what lies in the fire is lit less than one point would.
                Height = (float)(0.5 * width), SourceRadius = (float)(0.6 * width), Flicker = Flicker.Fire(width),
            },
        ],
    };

    /// <summary>What a bed of coals gives without a flame, by the width it glows over in metres, 0.1 to 3: a weak red light and now and then a spark.</summary>
    /// <remarks>
    /// <para>
    /// It goes by the bed's own glow and area: a seventh of the width's circle glows, at 56 cd/m² on the mean, which is 6.6 cd for a metre
    /// squared, all of it upwards, out of the gaps. A wall 0.75 m off then has a four-hundredth of the coals' brightness. No picture shows
    /// both: at night the coals are held (docs/design/local-lights.md), and at that strength the wall would outshine them. So the light is
    /// held with them, to a twelfth, and the coals stay the brightest thing.
    /// </para>
    /// <para>As they cool, turn down its <c>Effect.Strength</c> with the glow of the bed itself (<see cref="Wood.EmberBedMaterials.GlowOf"/>).</para>
    /// </remarks>
    public static EffectRecipe Embers(double width = 0.6) => new()
    {
        Parts = [Flying(width, 0.7)],
        Lights =
        [
            new(Candela: (float)(CoalCandela * CoalsHeld * width * width), Reach: (float)(10 * Math.Sqrt(width)))
            {
                Kelvin = 1_450, Height = (float)(0.3 * width), SourceRadius = (float)(0.5 * width), Cone = 1.5f, CastsShadows = false, Flicker = new Flicker(0.4f, 0.08f, 0),
            },

            // What comes to the sides from what sticks out.
            new(Candela: (float)(0.25 * CoalCandela * CoalsHeld * width * width), Reach: (float)(5 * Math.Sqrt(width)))
            {
                Kelvin = 1_450, Height = (float)(0.1 * width), SourceRadius = (float)(0.5 * width), CastsShadows = false, Flicker = new Flicker(0.4f, 0.08f, 0),
            },
        ],
    };

    // What a bed of fresh coals a metre wide sends straight up, and how much of its light a night's picture shows.
    private const double CoalCandela = 6.6;
    private const double CoalsHeld = 1.0 / 12;

    // How high a wood fire of a width burns, in metres: Heskestad's flame height, 0.235 Q^0.4 - 1.02 D, at 250 kW a square metre. That is
    // twice the width of a torch's head and 1.2 times a campfire's.
    private static double HeightOf(double width) => (1.94 * Math.Pow(width, 0.8)) - (1.02 * width);

    // What a fire is made of: a body that lasts, tongues that tear off it, and sparks. Higher flames move faster by the root of their
    // height.
    private static EffectPart Body(double width, int sheets, double brightness) => new("body")
    {
        Births = Births.Lasting(sheets), From = BirthPlace.Disc(0.3 * width), Image = EffectImage.Flame,
        Width = 0.7 * width, Height = 0.85 * HeightOf(width),
        Motion = new() { Speed = 1.5 * Math.Sqrt(width), Wind = 0.3f, Follow = 1, Drag = 5 },
        Glow = Glow.Body(1_850, brightness),
    };

    private static EffectPart Tongues(double width, double rate, float follow)
    {
        var pace = Math.Sqrt(width / 0.5);
        return new("tongues")
        {
            Births = Births.PerSecond(rate / pace), From = BirthPlace.Disc(0.25 * width), Life = (0.35 * pace, 0.7 * pace), Image = EffectImage.Flame,
            Width = [(0, 0.55 * width), (1, 0.3 * width)], Height = [(0, 0.5 * HeightOf(width)), (0.4, HeightOf(width)), (1, 0.5 * HeightOf(width))],
            Motion = new() { Speed = (0.5 * pace, 0.9 * pace), Spread = 0.25f, Lift = 1.2f, Drag = 1, Wind = 0.4f, Follow = follow },
            Glow = Glow.Body(1_850, [(0, 1_400), (0.3, 3_600), (1, 0)]),
        };
    }

    private static EffectPart OnHead(EffectPart flames, EffectCurve width, float spread) => flames with
    {
        From = BirthPlace.Ring(0.04) with { FacesEye = true }, Width = width, Motion = flames.Motion with { Spread = spread },
    };

    // Sparks of a campfire climb about 5 m, four times the height of one who sits by it (docs/design/effects.md).
    private static EffectPart Flying(double width, double rate) => new("sparks")
    {
        Births = Births.PerSecond(rate), From = BirthPlace.Disc(0.3 * width), Life = (0.8, 3.2), Image = EffectImage.Dot,
        Width = 0.003, Height = [(0, 0.025), (1, 0.01)],
        Motion = new() { Speed = (1, 2.6), Spread = 0.4f, Lift = 1.4f, Drag = 0.8f, Wind = 0.6f, Swirl = 0.15f },
        Glow = Glow.Body([(0, 1_900), (1, 1_200)], [(0, 9_000), (0.7, 1_500), (1, 0)]),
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
