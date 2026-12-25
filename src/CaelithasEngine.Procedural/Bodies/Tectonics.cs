using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What shapes a body's large forms.</summary>
public enum TectonicStyle
{
    /// <summary>Plates that drift: continents, ocean basins, and mountain belts where two of them meet.</summary>
    Plates,

    /// <summary>No plates: heights from noise alone.</summary>
    None,
}

/// <summary>How a body's plates divide and move it. The defaults give a world like Earth; every value may be set.</summary>
/// <remarks>Lengths grow and shrink with the body, so a moon gets the same picture as a planet.</remarks>
/// <example>
/// <code>
/// var islands = new BodyRecipe { Seed = 7, OceanShare = 0.9, Tectonics = new Tectonics { Scatter = 1, CoastRaggedness = 2 } };
/// var pangaea = new BodyRecipe { Seed = 7, Tectonics = new Tectonics { Drift = 0, Scatter = 0 } };
/// </code>
/// </example>
public readonly record struct Tectonics : IRecipe
{
    /// <summary>The most plates a body can have.</summary>
    public const int MaxPlates = 64;

    /// <summary>Creates Earth's settings; change them with <c>with</c>.</summary>
    public Tectonics()
    {
    }

    /// <summary>Plates, or noise alone; without plates no other value here counts.</summary>
    public TectonicStyle Style { get; init; } = TectonicStyle.Plates;

    /// <summary>How many plates, 1 to <see cref="MaxPlates"/>; null for 18 to 30, from the Seed. One plate has no belts.</summary>
    public int? Plates { get; init; }

    /// <summary>How unlike the plates are in size: 0 for equal ones, 1 for a few large and many small ones, as on Earth.</summary>
    public double PlateSpread { get; init; } = 1;

    /// <summary>How high the belts rise and how deep the trenches sink, 0 to 3 times Earth's; 0 for none.</summary>
    public double Strength { get; init; } = 1;

    /// <summary>How far the pieces of the first continent have moved apart, 0 to 1: 0 leaves them together. Null for a value
    /// from the Seed.</summary>
    public double? Drift { get; init; }

    /// <summary>How much of the land lay apart from the first continent, 0 to 1: 0 for none, 1 for islands all over. Null for a
    /// value from the Seed.</summary>
    public double? Scatter { get; init; }

    /// <summary>How wide the shallow sea along the coasts is, 0 to 4 times Earth's.</summary>
    public double ShelfWidth { get; init; } = 1;

    /// <summary>How ragged the coasts are, 0 to 2: 0 for smooth ones. Its places differ within a body.</summary>
    public double CoastRaggedness { get; init; } = 1;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write((int)Style);
        writer.Write(Plates);
        writer.Write(PlateSpread);
        writer.Write(Strength);
        writer.Write(Drift);
        writer.Write(Scatter);
        writer.Write(ShelfWidth);
        writer.Write(CoastRaggedness);
    }

    internal void Check(string name)
    {
        if (Style is not (TectonicStyle.Plates or TectonicStyle.None))
        {
            throw new ArgumentOutOfRangeException(name, Style, "Expected one of the tectonic styles: Plates or None.");
        }

        if (Plates is < 1 or > MaxPlates)
        {
            throw new ArgumentOutOfRangeException(name, Plates, $"Expected 1 to {MaxPlates} plates, or null for a number from the Seed.");
        }

        BodyRecipe.CheckRange(name, nameof(PlateSpread), PlateSpread, 1);
        BodyRecipe.CheckRange(name, nameof(Strength), Strength, 3);
        BodyRecipe.CheckRange(name, nameof(Drift), Drift ?? 0, 1);
        BodyRecipe.CheckRange(name, nameof(Scatter), Scatter ?? 0, 1);
        BodyRecipe.CheckRange(name, nameof(ShelfWidth), ShelfWidth, 4);
        BodyRecipe.CheckRange(name, nameof(CoastRaggedness), CoastRaggedness, 2);
    }
}
