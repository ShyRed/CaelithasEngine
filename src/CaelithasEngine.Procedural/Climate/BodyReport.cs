using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>What kind of world a body is, in a word.</summary>
public enum BodyFamily : byte
{
    /// <summary>With sea and land, and warm enough for water.</summary>
    Temperate,

    /// <summary>Hardly any land.</summary>
    Ocean,

    /// <summary>Air, but little sea or none.</summary>
    Dry,

    /// <summary>Its mean lies below −10 °C.</summary>
    Frozen,

    /// <summary>Without air to speak of.</summary>
    Bare,
}

/// <summary>What a check of a body looks at.</summary>
public enum BodyConstraint : byte
{
    /// <summary>The mean temperature asked for lies within 15 K of what light and air give.</summary>
    MeanTemperature,

    /// <summary>The sea can be there: some air, and not so hot that it boils.</summary>
    Sea,

    /// <summary>The Climate can describe the body by latitude and one wave a year: its sky turns many times a year, and
    /// neither its tilt nor its orbit's eccentricity is so large that a year has more than one summer.</summary>
    ClimateModel,

    /// <summary>The <see cref="BodyRecipe.Rainfall"/> asked for can fall: there is air for it, some sea, and light enough to
    /// lift so much water. A small sea is enough, though its body has little rain by itself. Without one, a
    /// <see cref="BodyRecipe.RainFactor"/> over 1 asks for no more than the light can lift; times no rain it is none, and that
    /// holds.</summary>
    Rain,

    /// <summary>Every value lies in the range its docs give. If not, the body is made with the nearest
    /// (<see cref="BodyReport.Made"/>).</summary>
    InRange,

    /// <summary>The <see cref="BodyRecipe.OceanShare"/> asked for has heights that part land and sea: on a smooth ball
    /// (<see cref="BodyRecipe.Relief"/> 0) there is only all or nothing.</summary>
    Shore,

    /// <summary>Every pinned volcano and range can have the <see cref="LandformPin.Height"/> asked for: on a body without land none stands
    /// above the sea, and on a smooth ball there is none. And no two pinned steep volcanoes come too near: the later one in
    /// <see cref="Bodies.Landforms.Pins"/> is left out. And a pinned archipelago has a sea with shores to stand in.
    /// And craters lie on a body without sea and rain: on one with them there are none for now, as its rivers and shores would run through them.</summary>
    Landforms,
}

/// <summary>The values of a <see cref="BodyRecipe"/> a check can name.</summary>
public enum BodyPin : byte
{
    /// <summary>No Pin: the value was derived.</summary>
    None,

    /// <summary><see cref="BodyRecipe.MeanTemperature"/>.</summary>
    MeanTemperature,

    /// <summary><see cref="BodyRecipe.Pressure"/>.</summary>
    Pressure,

    /// <summary><see cref="BodyRecipe.OceanShare"/>.</summary>
    OceanShare,

    /// <summary><see cref="BodyRecipe.Rainfall"/>.</summary>
    Rainfall,

    /// <summary><see cref="BodyRecipe.RainFactor"/>, where no <see cref="BodyRecipe.Rainfall"/> is set.</summary>
    RainFactor,
}

/// <summary>One check's result. None stops a Bake: a body is what was asked for, as far as it can be.</summary>
/// <param name="Kind">What was looked at.</param>
/// <param name="Outcome">Whether it holds, a Pin broke it, or the engine can't do it.</param>
/// <param name="BrokenBy">The Pin, when <paramref name="Outcome"/> is <see cref="CheckOutcome.BrokenByPin"/>.</param>
public readonly record struct BodyCheck(BodyConstraint Kind, CheckOutcome Outcome, BodyPin BrokenBy);

/// <summary>What a <see cref="BodyRecipe"/> comes to before anything is baked: the values it leaves open, derived, and what is
/// unusual about it.</summary>
/// <remarks>Made by <see cref="BodyRecipe.Check"/> in some 10 to 20 ms. With a <see cref="BodyRecipe.RainFactor"/> over 1 and no
/// <see cref="BodyRecipe.Rainfall"/> it takes some 60 ms, and up to a second on a few odd bodies, as it then works out how much rain the
/// body has by itself: don't ask on the thread that draws.</remarks>
[Deterministic]
[GameplayOutput]
public sealed class BodyReport
{
    // Metres a year that are no rain to speak of, as on a body without light.
    private const double LeastRain = 0.001;

    private readonly BodyCheck[] _checks;

    internal BodyReport(in BodyRecipe asked, in BodyRecipe recipe)
    {
        Made = recipe;
        Landforms = LandformParameters.AmountsOf(new BodyInput(recipe));
        var nature = BodyNature.Of(recipe);
        (Mass, Gravity, Pressure, OceanShare) = (nature.Mass, nature.Gravity * 9.806_65, nature.Pressure, nature.OceanShare);
        Span<double> land = stackalloc double[EnergyBalance.Bands];
        land.Fill(1 - OceanShare);
        var context = new GenContext(new GenScratch(1024));
        var free = EnergyBalance.Solve(ClimateParameters.Of(recipe with { MeanTemperature = null }, nature).Balance, land, context);
        var balance = recipe.MeanTemperature is null ? free : EnergyBalance.Solve(ClimateParameters.Of(recipe, nature).Balance, land, context);
        var derived = free.Mean;
        MeanTemperature = recipe.MeanTemperature ?? derived;
        (Coldest, Warmest) = (double.MaxValue, double.MinValue);
        for (var band = 0; band < EnergyBalance.Bands; band++)
        {
            Take(OceanShare < 1, balance.Land[band] - balance.Mean, balance.LandCosine[band], balance.LandSine[band], recipe);
            Take(OceanShare > 0, balance.Sea[band] - balance.Mean, balance.SeaCosine[band], balance.SeaSine[band], recipe);
        }

        Family = Pressure < 0.02 ? BodyFamily.Bare
            : MeanTemperature < 263 ? BodyFamily.Frozen
            : OceanShare < 0.4 ? BodyFamily.Dry
            : OceanShare > 0.88 ? BodyFamily.Ocean
            : BodyFamily.Temperate;

        // Water boils at 373 K under a bar, and at the pressure of its vapour elsewhere (Clausius and Clapeyron).
        var boils = Pressure < BodyNature.TriplePoint ? 0 : 1 / ((1 / 373.15) - (DetMath.Log(Pressure) * 8.314_46 / 40_660));
        var hasSea = OceanShare == 0 || MeanTemperature < boils;
        var orbit = nature.Orbit;
        var tilt = Math.Min(orbit.Tilt, Math.PI - orbit.Tilt) * 180 / Math.PI;
        var isModelled = orbit.DayOfYear < 0.1 && orbit.Eccentricity <= 0.3 && tilt <= 60;
        var hasAir = nature.Pressure >= BodyNature.TriplePoint;

        // What a body has by itself nobody asked for. Times a factor it may be more than its light can lift, and only a map tells how
        // much it has.
        var isRaised = recipe.Rainfall is null && recipe.RainFactor > 1 && hasAir && OceanShare > 0;
        var rain = (recipe.Rainfall ?? (isRaised ? RainStage.Expected(new BodyInput(recipe), context) : 0)) * recipe.RainFactor;
        _checks =
        [
            Result(BodyConstraint.MeanTemperature, Math.Abs(MeanTemperature - derived) <= 15, BodyPin.MeanTemperature),
            Result(BodyConstraint.Sea, hasSea, recipe.OceanShare.HasValue ? BodyPin.OceanShare : recipe.MeanTemperature.HasValue ? BodyPin.MeanTemperature : recipe.Pressure.HasValue ? BodyPin.Pressure : BodyPin.None),
            new(BodyConstraint.ClimateModel, isModelled ? CheckOutcome.Held : CheckOutcome.Unmet, BodyPin.None),
            Result(BodyConstraint.Rain, rain == 0 || (hasAir && OceanShare > 0 && rain <= RainParameters.MostUnder(RainParameters.LightOf(nature)) + LeastRain), !hasAir ? BodyPin.None : isRaised ? BodyPin.RainFactor : BodyPin.Rainfall),
            Result(BodyConstraint.InRange, asked with { OceanShare = null } == recipe with { OceanShare = null } && asked.OceanShare is null or (>= 0 and <= 1), BodyPin.None),
            Result(BodyConstraint.Shore, recipe.Relief > 0 || asked.OceanShare is null or <= 0 or >= 1, BodyPin.None),
            Result(BodyConstraint.Landforms, ((OceanShare < 1 && recipe.Relief > 0) || !HasPinnedHeight(recipe.Landforms)) && !LeavesOutPinned(recipe, OceanShare), BodyPin.None),
        ];

        static bool HasPinnedHeight(in Landforms landforms)
        {
            foreach (var pin in landforms.Pins)
            {
                if (pin.Height > 0 && pin.Kind != LandformKind.Crater)
                {
                    return true;
                }
            }

            return false;
        }

        static bool LeavesOutPinned(in BodyRecipe recipe, double sea)
        {
            var body = new BodyInput(recipe);
            return CraterGround.LeavesOut(body) || (LandformParameters.Of(body) is { } asked
                && ((asked.HasPin(LandformKind.Archipelago) && sea is <= 0 or >= 1) || new SteepVolcanoes(asked, HeightStage.ScaleOf(body), recipe.Seed).LeavesOutPinned(BodyGrid.Whole(BodyBakes.CoarseSize))));
        }

        static BodyCheck Result(BodyConstraint kind, bool holds, BodyPin pin) =>
            new(kind, holds ? CheckOutcome.Held : pin == BodyPin.None ? CheckOutcome.Unmet : CheckOutcome.BrokenByPin, holds ? BodyPin.None : pin);
    }

    /// <summary>What the body is made from: the Recipe asked about, or the nearest one there is.</summary>
    public BodyRecipe Made { get; }

    /// <summary>The body's volcanoes, old ranges, archipelagos and Resurfacing Age, with a number also where the Recipe leaves the amount to the body.</summary>
    public Landforms Landforms { get; }

    /// <summary>The warmest month anywhere, in kelvin, for ground of the mean height. Valleys are warmer, and so is
    /// the sea of a body that is mostly land, as it lies far below that.</summary>
    public double Warmest { get; private set; }

    /// <summary>The coldest month anywhere, in kelvin, for ground of the mean height: mountains are colder.</summary>
    public double Coldest { get; private set; }

    /// <summary>What kind of world it is.</summary>
    public BodyFamily Family { get; }

    /// <summary>In kilograms.</summary>
    public double Mass { get; }

    /// <summary>At the surface, in m/s².</summary>
    public double Gravity { get; }

    /// <summary>The air's pressure, in bar.</summary>
    public double Pressure { get; }

    /// <summary>How much of the surface lies below the sea.</summary>
    public double OceanShare { get; }

    /// <summary>The ground's mean over the body and the year, in kelvin. Not asked for, the finished body's may differ by a few
    /// kelvin, as it depends on where its land lies.</summary>
    public double MeanTemperature { get; }

    /// <summary>One result for each <see cref="BodyConstraint"/>, in that order.</summary>
    public ReadOnlySpan<BodyCheck> Checks => _checks;

    private void Take(bool isThere, double away, double cosine, double sine, in BodyRecipe recipe)
    {
        if (isThere)
        {
            // With the same limits as ClimateStage.
            var at = Math.Max(BodyClimate.Least, MeanTemperature + (away * recipe.TemperatureContrast));
            var swing = Math.Min(Math.Sqrt((cosine * cosine) + (sine * sine)) * recipe.SeasonSwing, at - BodyClimate.Least);
            (Coldest, Warmest) = (Math.Min(Coldest, at - swing), Math.Max(Warmest, at + swing));
        }
    }
}
