using System.Globalization;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.UI.Bodies;

/// <summary>One value of a <see cref="BodyRecipe"/> as a row of the <see cref="BodyScreen"/>.</summary>
/// <remarks>The Screen shows whatever rows it is given, on a page for each <see cref="Page"/>, in an area that scrolls. So a new
/// kind of Landform is one more row in <see cref="All"/> and nothing else.</remarks>
/// <param name="Page">The page it is on; rows of one page follow each other.</param>
/// <param name="Label">What the player reads.</param>
/// <param name="Range">How far it goes in the player's unit, and by which steps.</param>
/// <param name="Get">Its value in the player's unit; null where the Recipe leaves it open.</param>
/// <param name="Set">The Recipe with this value, or with it left open for null. Its value is rounded to three decimals.</param>
public sealed record BodyRow(string Page, string Label, SliderRange Range, Func<BodyRecipe, double?> Get, Func<BodyRecipe, double?, BodyRecipe> Set)
{
    private const string Water = "Water and air";
    private const string Ground = "Ground";

    /// <summary>Its value while it is open, from the check; null where that shows only once the body is made.</summary>
    public Func<BodyReport, double?> Own { get; init; } = _ => null;

    /// <summary>Where its slider starts while its own value isn't known; null for the middle of the range.</summary>
    public double? Typical { get; init; }

    /// <summary>The number and its unit, for <see cref="string.Format(IFormatProvider, string, object)"/>.</summary>
    public string Format { get; init; } = "{0:0.##}";

    /// <summary>What it means, in a sentence.</summary>
    public string Help { get; init; } = "";

    /// <summary>Every value the engine has a row for.</summary>
    public static IReadOnlyList<BodyRow> All { get; } =
    [
        new(Water, "Sea", new(0, 100, 5), r => r.OceanShare * 100, (r, v) => r with { OceanShare = v / 100 })
        {
            Own = report => report.OceanShare * 100, Format = "{0:0} %", Help = "How much of the planet lies under the sea.",
        },
        new(Water, "Mean temperature", new(-120, 115, 5), r => r.MeanTemperature - Freezing, (r, v) => r with { MeanTemperature = v + Freezing })
        {
            Own = report => report.MeanTemperature - Freezing, Format = "{0:0} °C", Help = "Of the ground, over the planet and the year.",
        },
        new(Water, "Air pressure", new(0, 10, 0.25f), r => r.Pressure, (r, v) => r with { Pressure = v })
        {
            Own = report => report.Pressure, Format = "{0:0.##} bar", Help = "0 is no air: a black sky, no rain, no sea. Earth has 1.",
        },
        new(Water, "Rain", new(0, 5, 0.25f), r => r.Rainfall, (r, v) => r with { Rainfall = v })
        {
            Own = report => report.OceanShare == 0 || report.Pressure == 0 ? 0 : null, Typical = 1, Format = "{0:0.##} m a year", Help = "Over sea and land. Earth has about 1.",
        },
        Times(Water, "Contrast of places", 3, r => r.TemperatureContrast, (r, v) => r with { TemperatureContrast = v }, "How far hot and cold places lie apart. 0 is the same everywhere."),
        Times(Water, "Seasons", 3, r => r.SeasonSwing, (r, v) => r with { SeasonSwing = v }, "How far summer and winter lie apart. 0 is none."),
        new(Ground, "Size", new(1_000, 12_000, 250), r => r.Radius == EarthRadius ? null : r.Radius / 1000, (r, v) => r with { Radius = v * 1000 ?? EarthRadius })
        {
            Own = _ => EarthRadius / 1000, Format = "{0:#,0} km", Help = "From the centre to the ground. Earth has 6,371.",
        },
        Times(Ground, "Heights", 3, r => r.Relief, (r, v) => r with { Relief = v }, "All heights and depths. 0 is a smooth ball, 3 has giant mountains."),
        Times(Ground, "Mountain belts", 3, r => r.Tectonics.Strength, (r, v) => r with { Tectonics = r.Tectonics with { Strength = v } }, "How high mountains rise where plates meet. 0 is none."),
        new(Ground, "Plates", new(0, Tectonics.MaxPlates, 1), r => r.Tectonics.Style == TectonicStyle.None ? 0 : r.Tectonics.Plates, WithPlates)
        {
            Typical = 24, Help = "Few make large continents and long belts. 0 is none: heights from noise alone.",
        },
        new(Ground, "Continents apart", new(0, 1, 0.05f), r => r.Tectonics.Drift, (r, v) => r with { Tectonics = r.Tectonics with { Drift = v } })
        {
            Help = "0 is one piece, 1 is far apart. The Seed decides until you set it.",
        },
        new(Ground, "Islands", new(0, 1, 0.05f), r => r.Tectonics.Scatter, (r, v) => r with { Tectonics = r.Tectonics with { Scatter = v } })
        {
            Help = "0 is none, 1 is islands all over. The Seed decides until you set it.",
        },
        new(Ground, "Sizes of plates", new(0, 1, 0.05f), r => r.Tectonics.PlateSpread == 1 ? null : r.Tectonics.PlateSpread, (r, v) => r with { Tectonics = r.Tectonics with { PlateSpread = v ?? 1 } })
        {
            Own = _ => 1, Help = "0 is all alike, 1 is a few large and many small ones, as on Earth.",
        },
        Times(Ground, "Shelves", 4, r => r.Tectonics.ShelfWidth, (r, v) => r with { Tectonics = r.Tectonics with { ShelfWidth = v } }, "How wide the shallow sea along the coasts is."),
        Times(Ground, "Ragged coasts", 2, r => r.Tectonics.CoastRaggedness, (r, v) => r with { Tectonics = r.Tectonics with { CoastRaggedness = v } }, "0 is smooth coasts."),
    ];

    private const double Freezing = 273.15;
    private const double EarthRadius = 6_371_000;

    // What stands beside the slider.
    internal string TextOf(in OpenValue value, bool isKnown) =>
        value.IsSet ? string.Create(CultureInfo.InvariantCulture, $"{Shown(value.Value)}, set") : isKnown ? Shown(value.Own) : "as it comes";

    // The Recipe with the row's value, to three decimals: 1.8 and not a float's 1.79999995, so that a planet from here is the
    // very one a developer writes in code.
    internal BodyRecipe Put(in BodyRecipe recipe, in OpenValue value) => Set(recipe, value.Set is { } set ? Math.Round((double)set, 3) : null);

    internal string Shown(float value) => string.Format(CultureInfo.InvariantCulture, Format, value);

    // Times what the planet has by itself: open and 1 are the same.
    private static BodyRow Times(string page, string label, float most, Func<BodyRecipe, double> get, Func<BodyRecipe, double, BodyRecipe> set, string help) =>
        new(page, label, new(0, most, 0.1f), r => get(r) is var value && value == 1 ? null : value, (r, v) => set(r, v ?? 1)) { Own = _ => 1, Format = "{0:0.##} ×", Help = help };

    private static BodyRecipe WithPlates(BodyRecipe recipe, double? plates) => recipe with
    {
        Tectonics = recipe.Tectonics with { Style = plates == 0 ? TectonicStyle.None : TectonicStyle.Plates, Plates = plates is > 0 ? (int)plates : null },
    };
}
