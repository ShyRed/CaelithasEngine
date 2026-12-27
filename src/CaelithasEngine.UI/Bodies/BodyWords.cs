using System.Globalization;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.UI.Bodies;

// What a check of a Recipe says, in two lines for the player: what kind of world it is, and what is unusual about it.
internal sealed record BodyWords(string Kind, string Unusual, BodyReport Report)
{
    public string Both { get; } = $"{Kind}\n{Unusual}";

    // Checks take 10 to 20 ms each, so this runs on a worker.
    public static BodyWords Of(in BodyRecipe recipe)
    {
        var report = recipe.Check();
        var (first, isMade, more) = ((string?)null, true, 0);
        foreach (var check in report.Checks)
        {
            if (check.Outcome == CheckOutcome.Held)
            {
                continue;
            }

            if (first is null)
            {
                (first, isMade) = (Sentence(check.Kind, recipe, report), check.Outcome == CheckOutcome.BrokenByPin);
            }
            else
            {
                more++;
            }
        }

        var unusual = first is null ? "Nothing unusual."
            : $"{(isMade ? "Unusual, but made so" : "Not as asked")}: {first}{(more > 0 ? string.Create(CultureInfo.InvariantCulture, $" {more} more.") : "")}";
        return new BodyWords(KindOf(report), unusual, report);
    }

    private static string KindOf(BodyReport report)
    {
        var mean = Math.Round(report.MeanTemperature - 273.15);
        var sea = report.OceanShare switch
        {
            0 => "no sea",
            1 => "no land",
            var share => string.Create(CultureInfo.InvariantCulture, $"{share * 100:0} % sea"),
        };
        var kind = report.Family switch
        {
            BodyFamily.Bare => "Bare rock without air",
            BodyFamily.Dry => "Dry",
            BodyFamily.Ocean => "A water world",
            BodyFamily.Frozen => report.Warmest < 273.15 ? "Frozen all year" : "Frozen",
            _ => "Mild",
        };
        return string.Create(CultureInfo.InvariantCulture, $"{kind}, {mean:0} °C on average, {sea}.");
    }

    private static string Sentence(BodyConstraint kind, in BodyRecipe recipe, BodyReport report) => kind switch
    {
        BodyConstraint.MeanTemperature => (recipe with { MeanTemperature = null }).Check().MeanTemperature < report.MeanTemperature
            ? "warmer than its star's light would make it."
            : "colder than its star's light would make it.",
        BodyConstraint.Sea => report.Pressure < 0.01 ? "a sea without air above it." : "a sea so hot that it would boil away.",
        BodyConstraint.ClimateModel => "its days or seasons are too odd for this weather.",
        BodyConstraint.Rain => report.Pressure < 0.01 ? "there is no rain without air." : "more rain than its sea and light would bring.",
        BodyConstraint.Shore => "a smooth ball is all land or all sea.",
        _ => "a value is out of range, so the nearest is taken.",
    };
}
