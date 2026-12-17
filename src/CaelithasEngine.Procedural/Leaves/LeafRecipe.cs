using Brutal.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Leaves;

/// <summary>How a leaf's secondary veins end (the Leaf Architecture Working Group's terms).</summary>
public enum SecondaryVeins
{
    /// <summary>Craspedodromous: each runs straight to the margin and ends in a tooth, as in beech and birch.</summary>
    Craspedodromous,

    /// <summary>
    /// Brochidodromous: each arches up before the margin and joins the one above in a loop. No vein ends at the margin,
    /// so the margin is entire: <see cref="LeafRecipe.ToothDepth"/> and <see cref="LeafRecipe.LobeDepth"/> draw nothing.
    /// </summary>
    Brochidodromous,
}

/// <summary>Whether the finest veins end freely or close into loops (Runions et al. 2005).</summary>
public enum Venation
{
    /// <summary>Open: the veinlets end freely inside the areoles.</summary>
    Open,

    /// <summary>Closed: every veinlet's free end joins the nearest other vein, so the finest veins form a mesh.</summary>
    Closed,
}

/// <summary>
/// The reference statistics a species' leaves should meet, from N0a's floras (docs/research/nature-leaf-reference.md):
/// Preview prints the Generator's measured numbers beside them. They do not change the output, so they are not part of
/// the Recipe's key.
/// </summary>
/// <param name="LengthCm">Blade length, petiole excluded, in centimetres.</param>
/// <param name="Aspect">Blade length over its widest width.</param>
/// <param name="SecondaryPairs">Secondary veins a side.</param>
/// <param name="TeethPerSide">Tooth tips on one side's margin, primary and minor together; 0 to 0 for an entire margin.</param>
public readonly record struct LeafTargets((double Min, double Max) LengthCm, (double Min, double Max) Aspect, (int Min, int Max) SecondaryPairs, (int Min, int Max) TeethPerSide);

/// <summary>
/// The input of a <see cref="LeafGenerator"/>: a Seed, an atlas of <see cref="Cells"/> × <see cref="Cells"/> leaves of
/// one species, and the species' contour, margin, venation and optics.
/// </summary>
/// <remarks>
/// <para>
/// Lengths are in metres, angles in radians, and colours are linear albedos (0 to 1). A leaf is drawn upright in its
/// cell, petiole at the bottom and tip at the top, as the tree mesher's cards expect. Shares are of the blade's length,
/// and widths of its widest half-width. Ranges pick a value per leaf from the Seed.
/// </para>
/// <para>
/// The defaults are a beech-like broadleaf; <see cref="LeafSpecies"/> holds the sample's species and their sources.
/// <see cref="Targets"/> names each species' reference statistics.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var birch = LeafSpecies.Birch(Seed.From(4)) with { Size = 1024, Cells = 2 };
/// LeafBundle leaves = new LeafGenerator().Generate(birch, context);
/// </code>
/// </example>
public readonly record struct LeafRecipe : IRecipe
{
    /// <summary>Creates the default Recipe: one beech-like leaf at 512².</summary>
    public LeafRecipe()
    {
    }

    /// <summary>Picks every leaf's size, shape, veins, colour and blemishes.</summary>
    public Seed Seed { get; init; }

    /// <summary>Texels along each side of the atlas, a power of two from 16 to 4096.</summary>
    public int Size { get; init; } = 512;

    /// <summary>Leaves along each side of the atlas, 1, 2 or 4: 2 makes the 2 × 2 single-leaf atlas the tree mesher reads.</summary>
    public int Cells { get; init; } = 1;

    /// <summary>The blade's length range, petiole excluded, in metres.</summary>
    public (double Min, double Max) Length { get; init; } = (0.04, 0.1);

    /// <summary>The blade's length over its widest width, a range, 1 to 30.</summary>
    public (double Min, double Max) Aspect { get; init; } = (1.5, 2.2);

    /// <summary>Where the blade is widest, as a share of its length from the base, 0.15 to 0.85.</summary>
    public double WidestAt { get; init; } = 0.45;

    /// <summary>The base's roundness: 1 a straight wedge (cuneate), 2 a quarter ellipse (rounded), 4 or more square (truncate).</summary>
    public double BaseRoundness { get; init; } = 2;

    /// <summary>The tip's shoulder: 1 a straight taper, 2 an elliptic curve, more a blunter tip.</summary>
    public double TipShoulder { get; init; } = 1.6;

    /// <summary>How drawn out the tip is: 1 plain, above 1 acuminate, its sides curving in to a long point.</summary>
    public double TipAcumen { get; init; } = 1.3;

    /// <summary>
    /// How far the tip is drawn out into a long point beyond the shoulder's curve, 0 to 4: 0 leaves the sides as
    /// <see cref="TipShoulder"/> and <see cref="TipAcumen"/> make them; above 0 they stay convex for most of their
    /// length and curve in only near the tip, as a birch's do.
    /// </summary>
    public double TipPoint { get; init; }

    /// <summary>The petiole's length as a share of the blade's, a range.</summary>
    public (double Min, double Max) Petiole { get; init; } = (0.08, 0.15);

    /// <summary>How unequal the two halves may be, as a share of the half-width, 0 to 0.2.</summary>
    public double Asymmetry { get; init; } = 0.05;

    /// <summary>Secondary veins a side, a range, 0 to 16.</summary>
    public (int Min, int Max) SecondaryPairs { get; init; } = (5, 8);

    /// <summary>The secondaries' angle from the midrib towards the tip, at the base of the blade, 0.2 to 1.4.</summary>
    public double SecondaryAngle { get; init; } = 0.87;

    /// <summary>How much the secondaries arch towards the tip as they near the margin, 0 to 2.</summary>
    public double SecondaryArch { get; init; } = 0.12;

    /// <summary>How the secondaries end.</summary>
    public SecondaryVeins Secondaries { get; init; } = SecondaryVeins.Craspedodromous;

    /// <summary>Percurrent tertiaries between two neighbouring secondaries, 0 to 12.</summary>
    public int Tertiaries { get; init; } = 6;

    /// <summary>Whether the veinlets end freely or close into a mesh. A leaf with no secondaries, such as a needle, has no veinlets.</summary>
    public Venation Veinlets { get; init; } = Venation.Closed;

    /// <summary>The spacing of the veinlets' sources, a share of the blade's length, 0.005 to 0.1: the areoles' size.</summary>
    public double VeinletSpacing { get; init; } = 0.012;

    /// <summary>A primary tooth's depth at each secondary's end, a share of the half-width, 0 to 0.3; 0 is an entire margin.</summary>
    public double ToothDepth { get; init; } = 0.008;

    /// <summary>Minor teeth between two primary teeth, 0 to 4: above 0 the margin is doubly serrate.</summary>
    public int MinorTeeth { get; init; }

    /// <summary>A minor tooth's depth as a share of a primary's, 0 to 1.</summary>
    public double MinorDepth { get; init; } = 0.5;

    /// <summary>The depth of the rounded sinuses between secondaries, a share of the half-width, 0 to 0.8: small values
    /// make a wavy (sinuate) margin, large ones lobes.</summary>
    public double LobeDepth { get; init; } = 0.035;

    /// <summary>The blade's bulge between secondaries, for the normal and height maps, a share of the half-width, 0 to 0.1.</summary>
    public double Undulation { get; init; } = 0.02;

    /// <summary>How far the veins sink into the upper face, a share of the midrib's width, 0 to 2; the back is the mirror.</summary>
    public double VeinRelief { get; init; } = 0.6;

    /// <summary>The upper (adaxial) face's albedo, before per-leaf variation.</summary>
    public double3 Front { get; init; } = new(0.055, 0.11, 0.032);

    /// <summary>The lower (abaxial) face's albedo.</summary>
    public double3 Back { get; init; } = new(0.078, 0.16, 0.048);

    /// <summary>The main veins' albedo on the upper face; the lower face's veins are lighter by the same ratio as its blade.</summary>
    public double3 Vein { get; init; } = new(0.085, 0.14, 0.04);

    /// <summary>The petiole's albedo.</summary>
    public double3 Stalk { get; init; } = new(0.08, 0.09, 0.03);

    /// <summary>The blade's diffuse transmittance between the veins.</summary>
    public double3 Transmittance { get; init; } = new(0.045, 0.11, 0.022);

    /// <summary>The upper face's roughness, 0 to 1: a waxy cuticle is glossier than the lower face.</summary>
    public double FrontRoughness { get; init; } = 0.5;

    /// <summary>The lower face's roughness, 0 to 1.</summary>
    public double BackRoughness { get; init; } = 0.82;

    /// <summary>The per-leaf hue and brightness spread, 0 to 0.3.</summary>
    public double Variation { get; init; } = 0.08;

    /// <summary>The most a leaf yellows with age at its margin and tip, 0 to 1.</summary>
    public double Age { get; init; } = 0.3;

    /// <summary>The mean number of necrotic spots on a leaf, 0 to 8.</summary>
    public double Blemishes { get; init; } = 0.8;

    /// <summary>The chance that a leaf has insect holes, 0 to 1.</summary>
    public double Holes { get; init; } = 0.15;

    /// <summary>The species' reference statistics; not part of the key.</summary>
    public LeafTargets Targets { get; init; } = LeafSpecies.BeechTargets;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Size);
        writer.Write(Cells);
        WriteShape(ref writer);
    }

    // Every field but the Seed, size and cells: what a leaf atlas's texture op stores.
    internal void WriteShape(ref RecipeWriter writer)
    {
        writer.Write(Length.Min);
        writer.Write(Length.Max);
        writer.Write(Aspect.Min);
        writer.Write(Aspect.Max);
        writer.Write(WidestAt);
        writer.Write(BaseRoundness);
        writer.Write(TipShoulder);
        writer.Write(TipAcumen);
        writer.Write(TipPoint);
        writer.Write(Petiole.Min);
        writer.Write(Petiole.Max);
        writer.Write(Asymmetry);
        writer.Write(SecondaryPairs.Min);
        writer.Write(SecondaryPairs.Max);
        writer.Write(SecondaryAngle);
        writer.Write(SecondaryArch);
        writer.Write((int)Secondaries);
        writer.Write(Tertiaries);
        writer.Write((int)Veinlets);
        writer.Write(VeinletSpacing);
        writer.Write(ToothDepth);
        writer.Write(MinorTeeth);
        writer.Write(MinorDepth);
        writer.Write(LobeDepth);
        writer.Write(Undulation);
        writer.Write(VeinRelief);
        foreach (var colour in (ReadOnlySpan<double3>)[Front, Back, Vein, Stalk, Transmittance])
        {
            writer.Write(colour.X);
            writer.Write(colour.Y);
            writer.Write(colour.Z);
        }

        writer.Write(FrontRoughness);
        writer.Write(BackRoughness);
        writer.Write(Variation);
        writer.Write(Age);
        writer.Write(Blemishes);
        writer.Write(Holes);
    }
}
