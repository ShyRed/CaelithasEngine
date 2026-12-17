using Brutal.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bark;

/// <summary>Which way a bark's fine fibres run.</summary>
public enum BarkFibres
{
    /// <summary>Along the trunk, as the bast fibres under a beech's or an oak's skin.</summary>
    Along,

    /// <summary>Around the trunk, as a birch's papery layers, which peel in horizontal strips.</summary>
    Across,
}

/// <summary>
/// The reference statistics a species' bark should meet at the Recipe's age, from N5c's Reference Set
/// (docs/research/nature-bark-generator.md): Preview prints the Generator's measured numbers beside them. They do not
/// change the output, so they are not part of the Recipe's key. A range of 0 to 0 means "none".
/// </summary>
/// <param name="FurrowSpacingCm">The mean distance around the trunk between furrows, in centimetres.</param>
/// <param name="PlateLengthCm">The mean length of a plate or scale along the trunk, in centimetres.</param>
/// <param name="FurrowDepthMm">The mean depth of a furrow below its plates, in millimetres.</param>
/// <param name="LenticelLengthMm">The mean length of a lenticel around the trunk, in millimetres.</param>
/// <param name="Luma">The mean albedo's sRGB luma, 0 to 255.</param>
public readonly record struct BarkTargets(
    (double Min, double Max) FurrowSpacingCm, (double Min, double Max) PlateLengthCm, (double Min, double Max) FurrowDepthMm,
    (double Min, double Max) LenticelLengthMm, (double Min, double Max) Luma);

/// <summary>
/// The input of a <see cref="BarkGenerator"/>: a Seed, one square tile of bark and the species' fracture, relief, marks
/// and colours at an age.
/// </summary>
/// <remarks>
/// <para>
/// The tile's U runs around the trunk and its V up it, row 0 at the bottom of the tile, as the tree mesher's bark
/// UVs do; both are <see cref="TileMetres"/> long, so texels are square on the trunk. Lengths are in metres and colours
/// are linear albedos (0 to 1).
/// </para>
/// <para>
/// <see cref="Age"/> runs from a young limb's smooth skin (0) to an old trunk's bark (1). Furrows appear once the age
/// passes <see cref="CrackOnset"/>, then widen, deepen and space out as it rises: a thick old trunk gets wide plates.
/// </para>
/// <para>
/// The defaults are a beech-like smooth bark; <see cref="BarkSpecies"/> holds the sample's species and their sources.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var oak = BarkSpecies.Furrowed(Seed.From(4)) with { Size = 1024 };
/// BarkBundle bark = new BarkGenerator().Generate(oak, context);
/// </code>
/// </example>
public readonly record struct BarkRecipe : IRecipe
{
    /// <summary>Creates the default Recipe: old beech-like bark, 0.8 m a tile, at 512².</summary>
    public BarkRecipe()
    {
    }

    /// <summary>Picks the weakness map, the cracks, the marks and the colour patches.</summary>
    public Seed Seed { get; init; }

    /// <summary>
    /// Texels along each side, a power of two from 16 to 4096. The pattern is the same at every size, down to the detail
    /// a size can hold: noise finer than two texels is left out, and cracks narrower than a texel fade.
    /// </summary>
    public int Size { get; init; } = 512;

    /// <summary>The tile's side on the trunk, in metres, 0.1 to 4: at 1024 texels, 0.8 m gives 1,280 texels a metre.</summary>
    public double TileMetres { get; init; } = 0.8;

    /// <summary>The bark's age, 0 a young limb's smooth skin to 1 an old trunk's.</summary>
    public double Age { get; init; } = 1;

    /// <summary>The age at which the outer bark starts to fracture, 0 to 1; 1 never does, as a beech's.</summary>
    public double CrackOnset { get; init; } = 1;

    /// <summary>The mean distance around the trunk between furrows when they first open and at age 1, in metres.</summary>
    public (double Young, double Old) FurrowSpacing { get; init; } = (0.02, 0.05);

    /// <summary>How much the weakness map varies the bark's strength, 0 to 1: more makes cracks follow its weak lines.</summary>
    public double Weakness { get; init; } = 0.7;

    /// <summary>How much longer the weak lines run along the trunk than around it, 1 to 8.</summary>
    public double WeaknessStretch { get; init; } = 3;

    /// <summary>How freely a crack wanders sideways as it runs along the trunk and joins its neighbours, 0 to 1.</summary>
    public double Interlace { get; init; } = 0.5;

    /// <summary>
    /// How long the plates are, as a multiple of the furrow spacing, 0 or 0.5 to 8: cross breaks cut the ridges into
    /// plates or scales. 0 leaves unbroken ridges.
    /// </summary>
    public double PlateAspect { get; init; } = 2;

    /// <summary>The widest furrow's opening at age 1, in metres; younger cracks open less.</summary>
    public double FurrowWidth { get; init; } = 0.008;

    /// <summary>The deepest furrow's depth below the plates at age 1, in metres: at most the bark's thickness.</summary>
    public double FurrowDepth { get; init; } = 0.012;

    /// <summary>A cross break's opening and depth as a share of a furrow's, 0 to 1.</summary>
    public double BreakShare { get; init; } = 0.3;

    /// <summary>How far the plates' edges round off into the furrows, in metres.</summary>
    public double PlateRounding { get; init; } = 0.003;

    /// <summary>How much a plate's middle stands above its edges, in metres.</summary>
    public double PlateCrown { get; init; } = 0.002;

    /// <summary>How far the cracks' edges wander off their smooth line, in metres: broken, ragged plate edges.</summary>
    public double EdgeJitter { get; init; } = 0.0015;

    /// <summary>The relief of a plate's lumpy, finely cracked crust, in metres; 0 for a smooth skin.</summary>
    public double Crust { get; init; }

    /// <summary>The size of the crust's lumps, in metres.</summary>
    public double CrustSize { get; init; } = 0.012;

    /// <summary>How much each plate's tone and height differ from its neighbours', 0 to 0.5.</summary>
    public double PlateVariation { get; init; } = 0.15;

    /// <summary>How far a thin scale's edges curl up above its middle, in metres, all round it.</summary>
    public double EdgeCurl { get; init; }

    /// <summary>How far a scale's lower edge lifts off the trunk at a cross break, in metres, as a spruce's scales do.</summary>
    public double ScaleLift { get; init; }

    /// <summary>Which way the fine fibres run.</summary>
    public BarkFibres Fibres { get; init; } = BarkFibres.Along;

    /// <summary>The fibres' spacing across their run, in metres.</summary>
    public double FibreSpacing { get; init; } = 0.002;

    /// <summary>The fibres' relief, in metres.</summary>
    public double FibreDepth { get; init; } = 0.0002;

    /// <summary>The relief of shallow wrinkles around the trunk, in metres: a beech's elephant hide, 0 for none.</summary>
    public double Wrinkles { get; init; } = 0.0003;

    /// <summary>The spacing of those wrinkles along the trunk, in metres.</summary>
    public double WrinkleSpacing { get; init; } = 0.01;

    /// <summary>The relief of the surface's fine grain, in metres.</summary>
    public double Grain { get; init; } = 0.0002;

    /// <summary>
    /// The share of the bark where the outer layer has flaked off and shows <see cref="Under"/>, 0 to 1: whole plates or
    /// scales and parts of them where the bark fractures, strips along the <see cref="Fibres"/> where it does not.
    /// </summary>
    public double FlakeCover { get; init; }

    /// <summary>A flake's typical size, in metres.</summary>
    public double FlakeSize { get; init; } = 0.02;

    /// <summary>A flake's thickness, in metres.</summary>
    public double FlakeDepth { get; init; } = 0.001;

    /// <summary>Lenticels per square metre, 0 to 20,000.</summary>
    public double LenticelDensity { get; init; }

    /// <summary>A young lenticel's length around the trunk, a range, in metres.</summary>
    public (double Min, double Max) LenticelLength { get; init; } = (0.002, 0.006);

    /// <summary>A lenticel's height along the trunk, in metres.</summary>
    public double LenticelHeight { get; init; } = 0.0008;

    /// <summary>How much longer lenticels grow by age 1, as the girth stretches them, 0 to 8: 2 makes them three times as long.</summary>
    public double LenticelStretch { get; init; } = 1;

    /// <summary>The outer bark's albedo on a young tree.</summary>
    public double3 Outer { get; init; } = new(0.17, 0.155, 0.135);

    /// <summary>The outer bark's albedo where it has aged, such as a birch's black rhytidome.</summary>
    public double3 Aged { get; init; } = new(0.15, 0.14, 0.125);

    /// <summary>The share of the plates aged by age 1, 0 to 1, in patches.</summary>
    public double AgedCover { get; init; } = 0.3;

    /// <summary>A stain over large soft patches: algae's green on a beech, the orange-tan of a birch's inner layers.</summary>
    public double3 Stain { get; init; } = new(0.13, 0.15, 0.09);

    /// <summary>The share of the bark under <see cref="Stain"/>, 0 to 1.</summary>
    public double StainCover { get; init; }

    /// <summary>The fresh layer under a flake.</summary>
    public double3 Under { get; init; } = new(0.16, 0.13, 0.1);

    /// <summary>The albedo at a furrow's floor: fresh inner bark, often redder than the weathered plates.</summary>
    public double3 Furrow { get; init; } = new(0.07, 0.055, 0.04);

    /// <summary>The lenticels' albedo.</summary>
    public double3 Lenticel { get; init; } = new(0.06, 0.05, 0.045);

    /// <summary>Crustose lichen's albedo: each colony takes its own mix of this and <see cref="LichenTint"/>.</summary>
    public double3 Lichen { get; init; } = new(0.34, 0.35, 0.31);

    /// <summary>A second lichen colour: each colony takes its own mix of <see cref="Lichen"/> and this.</summary>
    public double3 LichenTint { get; init; } = new(0.2, 0.24, 0.16);

    /// <summary>Moss's albedo.</summary>
    public double3 Moss { get; init; } = new(0.05, 0.075, 0.02);

    /// <summary>Large patches of lighter and darker bark, 0 to 0.5.</summary>
    public double Mottle { get; init; } = 0.12;

    /// <summary>The share of the bark under lichen, 0 to 1, on its most exposed parts.</summary>
    public double LichenCover { get; init; } = 0.12;

    /// <summary>The share of the bark under moss, 0 to 1, in its furrows first.</summary>
    public double MossCover { get; init; }

    /// <summary>A lichen or moss patch's typical size, in metres.</summary>
    public double PatchSize { get; init; } = 0.04;

    /// <summary>The outer bark's roughness, 0 to 1.</summary>
    public double Roughness { get; init; } = 0.8;

    /// <summary>The roughness in the furrows and under flakes, 0 to 1.</summary>
    public double FurrowRoughness { get; init; } = 0.92;

    /// <summary>The species' reference statistics; not part of the key.</summary>
    public BarkTargets Targets { get; init; } = BarkSpecies.BeechTargets;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Size);
        WriteShape(ref writer);
    }

    // Every field but the Seed and size: what a bark material's texture op stores.
    internal void WriteShape(ref RecipeWriter writer)
    {
        writer.Write(TileMetres);
        writer.Write(Age);
        writer.Write(CrackOnset);
        writer.Write(FurrowSpacing.Young);
        writer.Write(FurrowSpacing.Old);
        writer.Write(Weakness);
        writer.Write(WeaknessStretch);
        writer.Write(Interlace);
        writer.Write(PlateAspect);
        writer.Write(FurrowWidth);
        writer.Write(FurrowDepth);
        writer.Write(BreakShare);
        writer.Write(PlateRounding);
        writer.Write(PlateCrown);
        writer.Write(EdgeJitter);
        writer.Write(Crust);
        writer.Write(CrustSize);
        writer.Write(PlateVariation);
        writer.Write(EdgeCurl);
        writer.Write(ScaleLift);
        writer.Write((int)Fibres);
        writer.Write(FibreSpacing);
        writer.Write(FibreDepth);
        writer.Write(Wrinkles);
        writer.Write(WrinkleSpacing);
        writer.Write(Grain);
        writer.Write(FlakeCover);
        writer.Write(FlakeSize);
        writer.Write(FlakeDepth);
        writer.Write(LenticelDensity);
        writer.Write(LenticelLength.Min);
        writer.Write(LenticelLength.Max);
        writer.Write(LenticelHeight);
        writer.Write(LenticelStretch);
        foreach (var colour in (ReadOnlySpan<double3>)[Outer, Aged, Stain, Under, Furrow, Lenticel, Lichen, LichenTint, Moss])
        {
            writer.Write(colour.X);
            writer.Write(colour.Y);
            writer.Write(colour.Z);
        }

        writer.Write(AgedCover);
        writer.Write(StainCover);
        writer.Write(Mottle);
        writer.Write(LichenCover);
        writer.Write(MossCover);
        writer.Write(PatchSize);
        writer.Write(Roughness);
        writer.Write(FurrowRoughness);
    }
}
