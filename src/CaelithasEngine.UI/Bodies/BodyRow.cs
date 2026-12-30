using System.Globalization;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.UI.Bodies;

/// <summary>One value of a <see cref="BodyRecipe"/> as a row of the <see cref="BodyScreen"/>.</summary>
/// <remarks>The Screen shows whatever rows it is given, on a page for each <see cref="Page"/>, in an area that scrolls. So a new
/// kind of Landform is one more row in <see cref="All"/> and nothing else.</remarks>
/// <param name="Page">The page it is on, any but <c>Start</c>, which is the Screen's own.</param>
/// <param name="Label">What the player reads.</param>
/// <param name="Range">How far it goes in the player's unit, and by which steps.</param>
/// <param name="Get">Its value in the player's unit; null where the Recipe leaves it open.</param>
/// <param name="Set">The Recipe with this value, or with it left open for null. Its value is rounded to three decimals.</param>
/// <example>
/// <code>
/// // A game's own row, after the engine's:
/// var belts = new BodyRow("Ground", "Belts", new SliderRange(0, 3, 0.1f), r => r.Tectonics.Strength, (r, v) => r with { Tectonics = r.Tectonics with { Strength = v ?? 1 } });
/// var options = new BodyScreenOptions { Rows = [.. BodyRow.All, belts] };
/// </code>
/// </example>
public sealed record BodyRow(string Page, string Label, SliderRange Range, Func<BodyRecipe, double?> Get, Func<BodyRecipe, double?, BodyRecipe> Set)
{
    private const string Water = "Water and air";
    private const string Ground = "Ground";
    private const string Features = "Landforms";

    /// <summary>Its value while it is open, from the check; null where that shows only once the body is made.</summary>
    public Func<BodyReport, double?> Own { get; init; } = _ => null;

    /// <summary>Where its slider starts while its own value isn't known; null for the middle of the range.</summary>
    public double? Typical { get; init; }

    /// <summary>The number and its unit, for <see cref="string.Format(IFormatProvider, string, object)"/>.</summary>
    public string Format { get; init; } = "{0:0.##}";

    /// <summary>What it means, in 40 letters or so: what Confirm does follows it, and both share one line at the Screen's end.</summary>
    public string Help { get; init; } = "";

    /// <summary>Every value the engine has a row for.</summary>
    public static IReadOnlyList<BodyRow> All { get; } =
    [
        new(Water, "Sea", new(0, 100, 5), r => r.OceanShare * 100, (r, v) => r with { OceanShare = v / 100 })
        {
            Own = report => report.OceanShare * 100, Format = "{0:0} %", Help = "How much of it lies under the sea.",
        },
        new(Water, "Mean temperature", new(-120, 115, 5), r => r.MeanTemperature - Freezing, (r, v) => r with { MeanTemperature = v is { } celsius ? Math.Round(celsius + Freezing, 2) : null })
        {
            Own = report => report.MeanTemperature - Freezing, Format = "{0:0} °C", Help = "Of the ground, over the whole year.",
        },
        new(Water, "Air pressure", new(0, 10, 0.25f), r => r.Pressure, (r, v) => r with { Pressure = v })
        {
            Own = report => report.Pressure, Format = "{0:0.##} bar", Help = "Earth has 1. 0 is no air and no rain.",
        },
        new(Water, "Rain", new(0, 5, 0.25f), r => r.Rainfall, (r, v) => r with { Rainfall = v })
        {
            Own = report => report.OceanShare == 0 || report.Pressure == 0 ? 0 : null, Typical = 1, Format = "{0:0.##} m a year", Help = "Earth has about 1.",
        },
        Times(Water, "Contrast of places", 3, r => r.TemperatureContrast, (r, v) => r with { TemperatureContrast = v }, "Between hot and cold places. 0 is none."),
        Times(Water, "Seasons", 3, r => r.SeasonSwing, (r, v) => r with { SeasonSwing = v }, "Between summer and winter. 0 is none."),
        new(Ground, "Size", new(1_000, 12_000, 250), r => r.Radius == EarthRadius ? null : r.Radius / 1000, (r, v) => r with { Radius = v * 1000 ?? EarthRadius })
        {
            Own = _ => EarthRadius / 1000, Format = "{0:#,0} km", Help = "To the centre. Earth has 6,371 km.",
        },
        Times(Ground, "Heights", 3, r => r.Relief, (r, v) => r with { Relief = v }, "0 is a smooth ball, 3 is giant heights."),
        new(Ground, "Valleys", new(0, 1, 0.1f), r => r.Valleys, (r, v) => r with { Valleys = v })
        {
            Typical = 1, Help = "Hills shaped by water. 0 is none of it.",
        },
        Times(Ground, "Mountain belts", 3, r => r.Tectonics.Strength, (r, v) => r with { Tectonics = r.Tectonics with { Strength = v } }, "Mountains where plates meet. 0 is none."),
        new(Ground, "Plates", new(0, Tectonics.MaxPlates, 1), r => r.Tectonics.Style == TectonicStyle.None ? 0 : r.Tectonics.Plates, WithPlates)
        {
            Typical = 24, Help = "Few give long belts. 0 is none at all.",
        },
        new(Ground, "Continents apart", new(0, 1, 0.05f), r => r.Tectonics.Drift, (r, v) => r with { Tectonics = r.Tectonics with { Drift = v } })
        {
            Help = "0 is one piece, 1 is far apart.",
        },
        new(Ground, "Islands", new(0, 1, 0.05f), r => r.Tectonics.Scatter, (r, v) => r with { Tectonics = r.Tectonics with { Scatter = v } })
        {
            Help = "0 is none, 1 is all over the sea.",
        },
        new(Ground, "Sizes of plates", new(0, 1, 0.05f), r => r.Tectonics.PlateSpread == 1 ? null : r.Tectonics.PlateSpread, (r, v) => r with { Tectonics = r.Tectonics with { PlateSpread = v ?? 1 } })
        {
            Own = _ => 1, Help = "0 is all alike, 1 is as on Earth.",
        },
        Times(Ground, "Shelves", 4, r => r.Tectonics.ShelfWidth, (r, v) => r with { Tectonics = r.Tectonics with { ShelfWidth = v } }, "The shallow sea along the coasts."),
        Times(Ground, "Ragged coasts", 2, r => r.Tectonics.CoastRaggedness, (r, v) => r with { Tectonics = r.Tectonics with { CoastRaggedness = v } }, "0 is smooth coasts."),
        new(Features, "Volcano chains", new(0, 5, 0.25f), r => r.Landforms.VolcanoChains, (r, v) => r with { Landforms = r.Landforms with { VolcanoChains = v } })
        {
            Own = report => report.Landforms.VolcanoChains, Format = "{0:0.##} ×", Help = "Rows of islands. Earth has 1, 0 is none.",
        },
        new(Features, "Steep volcanoes", new(0, 5, 0.25f), r => r.Landforms.SteepVolcanoes, (r, v) => r with { Landforms = r.Landforms with { SteepVolcanoes = v } })
        {
            Own = report => report.Landforms.SteepVolcanoes, Format = "{0:0.##} ×", Help = "Single cones with a crater. 0 is none.",
        },
        Times(Features, "Volcano heights", 3, r => r.Landforms.VolcanoHeight, (r, v) => r with { Landforms = r.Landforms with { VolcanoHeight = v } }, "Of all volcanoes. 3 is giant ones."),
        new(Features, "Old mountains", new(0, 5, 0.25f), r => r.Landforms.OldRanges, (r, v) => r with { Landforms = r.Landforms with { OldRanges = v } })
        {
            Own = report => report.Landforms.OldRanges, Format = "{0:0.##} ×", Help = "Worn ranges inland. Earth has 1, 0 is none.",
        },
        new(Features, "Young mountains", new(0, 2, 0.1f), r => r.Landforms.YoungRanges, (r, v) => r with { Landforms = r.Landforms with { YoungRanges = v } })
        {
            Own = report => report.Landforms.YoungRanges, Format = "{0:0.##} ×", Help = "Steep walls and crests. 1 is like the Alps.",
        },
        new(Features, "Islands off coasts", new(0, 10, 0.5f), r => r.Landforms.Archipelagos, (r, v) => r with { Landforms = r.Landforms with { Archipelagos = v } })
        {
            Own = report => report.Landforms.Archipelagos, Format = "{0:0.##} ×", Help = "Small ones by the hundred. 0 is none.",
        },
        new(Features, "Heights of islands", new(0.1f, 3, 0.1f), r => r.Landforms.Islands.Height == 1 ? null : r.Landforms.Islands.Height, (r, v) => WithIslands(r, r.Landforms.Islands with { Height = v ?? 1 }))
        {
            Own = _ => 1, Format = "{0:0.##} ×", Help = "0.1 is flat rocks, 3 is steep mountains.",
        },
        Times(Features, "Islands in clumps", 2, r => r.Landforms.Islands.Clumping, (r, v) => WithIslands(r, r.Landforms.Islands with { Clumping = v }), "0 is spread evenly."),
        new(Features, "Few large, many small", new(0, 1.5f, 0.1f), r => r.Landforms.Islands.SizeSpread == 0.6 ? null : r.Landforms.Islands.SizeSpread, (r, v) => WithIslands(r, r.Landforms.Islands with { SizeSpread = v ?? 0.6 }))
        {
            Own = _ => 0.6, Help = "More makes a few huge, 0 all alike.",
        },
        new(Features, "High among low", new(0, 1, 0.1f), r => r.Landforms.Islands.Unevenness == 0 ? null : r.Landforms.Islands.Unevenness, (r, v) => WithIslands(r, r.Landforms.Islands with { Unevenness = v ?? 0 }))
        {
            Own = _ => 0, Help = "1 is few high islands among flat ones.",
        },
        new(Features, "Age of the ground", new(0, 4.2f, 0.05f), r => r.Landforms.ResurfacingAge / 1_000, (r, v) => r with { Landforms = r.Landforms with { ResurfacingAge = v * 1_000 } })
        {
            Own = report => report.Landforms.ResurfacingAge / 1_000, Format = "{0:0.0#} billion", Help = "In years. Age brings craters.",
        },
        Times(Features, "Number of craters", 3, r => r.Landforms.Craters.Amount, (r, v) => WithCraters(r, r.Landforms.Craters with { Amount = v }), "0 is none, whatever the age."),
        Times(Features, "Wear of craters", 3, r => r.Landforms.Craters.Wear, (r, v) => WithCraters(r, r.Landforms.Craters with { Wear = v }), "0 keeps all as on their first day."),
        Times(Features, "Broken slopes in craters", 2, r => r.Landforms.Craters.Roughness, (r, v) => WithCraters(r, r.Landforms.Craters with { Roughness = v }), "Blocks in large ones. 0 is smooth."),
    ];

    private const double Freezing = 273.15;
    private const double EarthRadius = 6_371_000;

    // Where the slider stands while nobody knows better.
    internal float Middle => (float)(Typical ?? (Range.Min + Range.Max) / 2);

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

    private static BodyRecipe WithIslands(BodyRecipe recipe, IslandShape islands) => recipe with { Landforms = recipe.Landforms with { Islands = islands } };

    private static BodyRecipe WithCraters(BodyRecipe recipe, CraterShape craters) => recipe with { Landforms = recipe.Landforms with { Craters = craters } };

    private static BodyRecipe WithPlates(BodyRecipe recipe, double? plates) => recipe with
    {
        Tectonics = recipe.Tectonics with { Style = plates == 0 ? TectonicStyle.None : TectonicStyle.Plates, Plates = plates is > 0 ? (int)plates : null },
    };
}
