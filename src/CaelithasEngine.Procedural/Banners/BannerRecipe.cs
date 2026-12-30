using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Banners;

/// <summary>Which edge of a banner is fixed.</summary>
public enum BannerEdge
{
    /// <summary>Its top, on a beam along X: it hangs down from there.</summary>
    Top,

    /// <summary>Its side, on a pole along Y: a flag or a pennant, which lies along +X from there.</summary>
    Side,
}

/// <summary>A strip across a banner in another colour, with an edge that may run in waves.</summary>
/// <param name="From">Where it begins, as a share of the banner's length from its fixed edge.</param>
/// <param name="To">Where it ends; 1 for a last one that goes on to the hem, points included.</param>
/// <param name="Colour">Its colour, linear.</param>
/// <param name="Wave">How far its edges swing to each side, as a share of the length: 0 for straight ones.</param>
/// <param name="Waves">How many waves its edges have.</param>
public readonly record struct BannerBand(double From, double To, Vector3 Colour, double Wave = 0, int Waves = 2);

/// <summary>The input of the <see cref="BannerGenerator"/>: cloth fixed along one edge, with bones that let it swing, such as a banner on a beam, a flag or a pennant.</summary>
/// <remarks>The middle of the fixed edge is the origin. It is flat but for its folds; wind and weight shape it while the game runs.</remarks>
/// <example>
/// <code>
/// // Red with a pale foot, two points; and a long red pennant on a pole. More in Banners.
/// var banner = new BannerRecipe(Seed.From(1)) { Colour = red, Bands = [new BannerBand(0.6, 1, pale, Wave: 0.02)] };
/// var pennant = new BannerRecipe(Seed.From(2)) { Edge = BannerEdge.Side, Width = 0.5, Length = 2, Taper = 0.1, Tails = 1, Colour = red };
/// </code>
/// </example>
/// <param name="Seed">Picks how its folds lie.</param>
public readonly record struct BannerRecipe(Seed Seed) : IRecipe
{
    /// <summary>The most <see cref="Bands"/>.</summary>
    public const int MaxBands = 6;

    /// <summary>The most <see cref="Tails"/>.</summary>
    public const int MaxTails = 4;

    /// <summary>Which edge is fixed: the top by default.</summary>
    public BannerEdge Edge { get; init; }

    /// <summary>How long the fixed edge is, in metres, 0.05 to 20: 0.9 by default.</summary>
    public double Width { get; init; } = 0.9;

    /// <summary>How far it reaches from there, in metres, 0.05 to 40: 2.2 by default.</summary>
    public double Length { get; init; } = 2.2;

    /// <summary>How wide it is at its far end, as a share of <see cref="Width"/>, 0.05 to 1.5: 1 by default.</summary>
    public double Taper { get; init; } = 1;

    /// <summary>How many points it ends in, 0 for a straight hem, up to <see cref="MaxTails"/>: 2 by default.</summary>
    public int Tails { get; init; } = 2;

    /// <summary>How far the points reach beyond the cloth between them, as a share of the length, 0 to 0.6: 0.2 by default.</summary>
    public double TailLength { get; init; } = 0.2;

    /// <summary>How deep its folds are at the free end, as a share of how wide it is there, 0 to 0.1: 0.055 by default.</summary>
    public double Folds { get; init; } = 0.055;

    /// <summary>How long it has hung outside, from 0, new and even, to 1, faded in patches and soiled along its hem: 0.5 by default.</summary>
    public double Wear { get; init; } = 0.5;

    /// <summary>The cloth's colour, linear.</summary>
    public Vector3 Colour { get; init; } = new(0.75f, 0.7f, 0.6f);

    /// <summary>Strips across it in other colours, from the fixed edge on, none over another or over the points.</summary>
    public ImmutableArray<BannerBand> Bands { get; init; } = [];

    /// <summary>How many Chains of bones lie side by side, 2 to 8: 4 by default.</summary>
    public int Strips { get; init; } = 4;

    /// <summary>How many bones each has, 2 to 12: 6 by default. With all Strips 63 at most.</summary>
    public int Bones { get; init; } = 6;

    /// <summary>What it weighs, in kilograms per square metre: 0.35 by default, wool cloth.</summary>
    public double Weight { get; init; } = 0.35;

    /// <summary>Throws if a value is out of its range.</summary>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public void Validate()
    {
        if (!(Edge is BannerEdge.Top or BannerEdge.Side && Width is >= 0.05 and <= 20 && Length is >= 0.05 and <= 40 && Taper is >= 0.05 and <= 1.5 && Tails is >= 0 and <= MaxTails
            && TailLength is >= 0 and <= 0.6 && Folds is >= 0 and <= 0.1 && Wear is >= 0 and <= 1 && Weight is > 0 and <= 100))
        {
            throw new ArgumentException($"A banner is 0.05 to 20 m wide and 0.05 to 40 m long, with a Taper of 0.05 to 1.5, 0 to {MaxTails} Tails of 0 to 0.6 of its length, Folds of 0 to 0.1, Wear of 0 to 1 and a Weight above 0, not {this}.");
        }

        if (!(Strips is >= 2 and <= 8 && Bones is >= 2 and <= 12 && Strips * Bones < Skeleton.MaxBones))
        {
            throw new ArgumentException($"A banner has 2 to 8 Strips of 2 to 12 Bones, fewer than {Skeleton.MaxBones} in all, not {Strips} of {Bones}.");
        }

        var bands = Bands.IsDefault ? [] : Bands;
        var from = 0.0;
        var most = 1 - (Tails > 0 ? TailLength : 0);
        foreach (var band in bands)
        {
            if (!(band.Wave is >= 0 and <= 0.2 && band.Waves is >= 0 and <= 8 && band.From - band.Wave >= from && band.To - band.From >= 0.01 && (band.To == 1 ? band.From + band.Wave < most : band.To + band.Wave <= most)) || bands.Length > MaxBands)
            {
                throw new ArgumentException($"{band} doesn't fit: up to {MaxBands} Bands follow each other from the fixed edge, waves included, and end before the points begin, at {most:0.##}, or at 1 with the cloth.");
            }

            from = band.To == 1 ? double.PositiveInfinity : band.To + band.Wave;
        }
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write((byte)Edge);
        writer.Write(Width);
        writer.Write(Length);
        writer.Write(Taper);
        writer.Write(Tails);
        writer.Write(TailLength);
        writer.Write(Folds);
        writer.Write(Wear);
        Write(ref writer, Colour);
        var bands = Bands.IsDefault ? [] : Bands;
        writer.Write(bands.Length);
        foreach (var band in bands)
        {
            writer.Write(band.From);
            writer.Write(band.To);
            Write(ref writer, band.Colour);
            writer.Write(band.Wave);
            writer.Write(band.Waves);
        }

        writer.Write(Strips);
        writer.Write(Bones);
        writer.Write(Weight);
    }

    private static void Write(ref RecipeWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }
}
