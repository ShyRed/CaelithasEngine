using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Banners;
using CaelithasEngine.Procedural.Wood;

namespace CaelithasKingdoms;

/// <summary>
/// The banner on the ruined tower: one of the engine's plain patterns (<see cref="Banners"/>) on a crossbar, on a mast in the corner that still
/// stands high. So it is seen from everywhere and has no wall to blow against.
/// </summary>
/// <param name="Seed">Picks its folds and the wood's grain.</param>
public readonly record struct HomeBanner(Seed Seed)
{
    /// <summary>The sample's banner.</summary>
    public static HomeBanner Sample { get; } = new(Seed.From(12));

    /// <summary>Which of the patterns it has, from 0 to 2.</summary>
    public int Pattern { get; init; }

    /// <summary>The cloth. Its fixed edge runs along X.</summary>
    public BannerRecipe Cloth => Pattern switch
    {
        0 => Banners.Lined(Seed),
        1 => Banners.Footed(Seed),
        2 => Banners.Pointed(Seed),
        _ => throw new InvalidOperationException($"There are patterns 0 to 2, not {Pattern}."),
    };

    /// <summary>The bar the cloth hangs on, along X with its middle on the origin.</summary>
    public WoodRecipe Bar => new(Seed.Derive("bar")) { Length = Cloth.Width + 0.24, Thickness = 0.055, Taper = 0.05, Crook = 0.01 };

    /// <summary>The mast, along X with its middle on the origin.</summary>
    public WoodRecipe Mast => new(Seed.Derive("mast")) { Length = 4.8, Thickness = 0.12, Taper = 0.35, Crook = 0.006 };

    /// <summary>How far the bar is below the mast's top, in metres.</summary>
    public const float Below = 0.3f;

    /// <summary>How far the bar is from the mast's middle, on the side the wind blows to.</summary>
    public const float Beside = 0.09f;

    /// <summary>The mast's top, in the tower's axes: 1.4 m of it stand in the wall.</summary>
    /// <param name="corner">The tower's outer corner that stands high.</param>
    /// <param name="thickness">How thick its walls are.</param>
    public Vector3 Top(Vector2 corner, float thickness) =>
        new(corner.X - (Math.Sign(corner.X) * thickness * 0.5f), 9.5f + (float)Mast.Length, corner.Y - (Math.Sign(corner.Y) * thickness * 0.5f));
}
