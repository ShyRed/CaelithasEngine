using System.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Banners;

/// <summary>Starting Recipes of banners, in the colours of madder, woad, weld and undyed wool. Plain patterns of our own: nobody's arms and no country's flag.</summary>
/// <example>
/// <code>
/// BannerRecipe banner = Banners.Footed(Seed.From(4)) with { Length = 3 };
/// </code>
/// </example>
public static class Banners
{
    private static readonly Vector3 Madder = new(0.23f, 0.032f, 0.022f);
    private static readonly Vector3 Straw = new(0.6f, 0.42f, 0.15f);
    private static readonly Vector3 Undyed = new(0.6f, 0.53f, 0.4f);
    private static readonly Vector3 Moss = new(0.09f, 0.13f, 0.045f);
    private static readonly Vector3 Woad = new(0.05f, 0.1f, 0.19f);

    /// <summary>Red, with two thin lines of straw near its foot, and two points.</summary>
    /// <param name="seed">Picks its folds.</param>
    public static BannerRecipe Lined(Seed seed) => new(seed)
    {
        Width = 0.95, Length = 2.3, Weight = 0.55, Colour = Madder, Bands = [new BannerBand(0.62, 0.65, Straw), new BannerBand(0.69, 0.75, Straw)],
    };

    /// <summary>Undyed wool that stands in green up to its middle, with an edge like hills, and three short points.</summary>
    /// <param name="seed">Picks its folds.</param>
    public static BannerRecipe Footed(Seed seed) => new(seed)
    {
        Width = 1, Length = 2, Tails = 3, TailLength = 0.12, Weight = 0.55, Colour = Undyed, Bands = [new BannerBand(0.55, 1, Moss, Wave: 0.03, Waves: 1)],
    };

    /// <summary>Long and dark blue, one point, with three pale lines that come closer together towards it.</summary>
    /// <param name="seed">Picks its folds.</param>
    public static BannerRecipe Pointed(Seed seed) => new(seed)
    {
        Width = 0.8, Length = 2.6, Taper = 0.85, Tails = 1, TailLength = 0.22, Weight = 0.55, Colour = Woad,
        Bands = [new BannerBand(0.36, 0.385, Undyed), new BannerBand(0.54, 0.565, Undyed), new BannerBand(0.66, 0.685, Undyed)],
    };

    /// <summary>A long red pennant on a pole, straw at its end.</summary>
    /// <param name="seed">Picks its folds.</param>
    public static BannerRecipe Pennant(Seed seed) => new(seed)
    {
        Edge = BannerEdge.Side, Width = 0.5, Length = 2, Taper = 0.12, Tails = 1, TailLength = 0.03, Strips = 3, Weight = 0.2, Colour = Madder, Bands = [new BannerBand(0.6, 1, Straw)],
    };
}
