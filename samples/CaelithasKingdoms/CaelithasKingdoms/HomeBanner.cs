using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Banners;
using CaelithasEngine.Procedural.Wood;

namespace CaelithasKingdoms;

/// <summary>
/// The banner on the ruined tower: one of the engine's plain patterns (<see cref="Banners"/>), on a beam that sticks out of the wall beside the high corner. It turns
/// about the beam, so the wind swings it along the wall and never into it.
/// </summary>
/// <param name="Seed">Picks its folds and the beam's grain.</param>
public readonly record struct HomeBanner(Seed Seed)
{
    /// <summary>How far the cloth hangs from the wall, in metres.</summary>
    public const float Gap = 0.3f;

    /// <summary>How deep the beam sits in the wall.</summary>
    public const float Anchored = 0.3f;

    /// <summary>The sample's banner.</summary>
    public static HomeBanner Sample { get; } = new(Seed.From(12));

    /// <summary>Which of the patterns it has, from 0 to 2.</summary>
    public int Pattern { get; init; }

    /// <summary>The cloth. Its fixed edge runs along X, out from the wall.</summary>
    public BannerRecipe Cloth => Pattern switch
    {
        0 => Banners.Lined(Seed),
        1 => Banners.Footed(Seed),
        2 => Banners.Pointed(Seed),
        _ => throw new InvalidOperationException($"There are patterns 0 to 2, not {Pattern}."),
    };

    /// <summary>The beam, along X with its middle on the origin.</summary>
    public WoodRecipe Beam => new(Seed.Derive("beam")) { Length = Anchored + Gap + Cloth.Width + 0.12, Thickness = 0.09, Taper = 0.12, Crook = 0.01, To = WoodEnd.Chopped };

    /// <summary>Where the beam leaves the tower's outer face, in the tower's axes: the wall on +X, below where it broke off.</summary>
    /// <param name="wall">The outer face's x.</param>
    public Vector3 On(float wall) => new(wall, 7.4f, 0.6f);
}
