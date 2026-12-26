using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What a rocky Orbital Body is made from, for a <see cref="BodyBakes"/>. A Seed alone is enough.</summary>
/// <remarks>Later stages bring their own parameters. Each has a default, so a Recipe written today keeps working.</remarks>
/// <example>
/// <code>
/// var home = new BodyRecipe { Seed = Seed.From(42) };
/// var moon = new BodyRecipe { Seed = Seed.From(9), Radius = 1_737_000 };
/// var wet = new BodyRecipe { Seed = Seed.From(42), OceanShare = 0.9, Tectonics = new Tectonics { Plates = 12 } };
/// </code>
/// </example>
public readonly record struct BodyRecipe : IRecipe
{
    /// <summary>The smallest radius, in metres: heights are cut down on small bodies, as a Surface
    /// needs them to stay below half the radius, and here to about half of Earth's.</summary>
    public const double MinRadius = 20_000;

    /// <summary>The largest radius, in metres, as for <see cref="TerrainGenerator.MaxRadius"/>: a few times beyond it, noise
    /// with cells of 3 m would run out of digits.</summary>
    public const double MaxRadius = TerrainGenerator.MaxRadius;

    /// <summary>Creates the default Recipe, an Earth-sized body; change it with <c>with</c>.</summary>
    public BodyRecipe()
    {
    }

    /// <summary>Picks everything the other values leave open.</summary>
    public Seed Seed { get; init; }

    /// <summary>The body's reference radius, the zero of every height, in metres: <see cref="MinRadius"/> to
    /// <see cref="MaxRadius"/>.</summary>
    public double Radius { get; init; } = 6_371_000;

    /// <summary>The body's place in its Star System, which gives it light, days and seasons, and with the mass its air and
    /// sea. Null when nothing is known of it: then all of these are Earth's.</summary>
    public BodyOrbit? Orbit { get; init; }

    /// <summary>In kilograms. Null for what a rocky body of this <see cref="Radius"/> has.</summary>
    public double? Mass { get; init; }

    /// <summary>The air's pressure at sea level, in bar, 0 to 10: 0 for none. Null for what the mass, the light and the Seed
    /// give; without an <see cref="Orbit"/> 1.</summary>
    public double? Pressure { get; init; }

    /// <summary>How much of the surface lies below the sea, 0 to 1: 0 for no sea at all, 1 for no land. Null for what the
    /// light, the air and the Seed give; without an <see cref="Orbit"/> 0.7, about Earth's. It moves no plate.</summary>
    public double? OceanShare { get; init; }

    /// <summary>The mean temperature of the ground over the body and the year, in kelvin, 153 to 393. Null for what the light
    /// and the air give. The air gets whatever greenhouse this takes.</summary>
    public double? MeanTemperature { get; init; }

    /// <summary>How far places lie from the mean, 0 to 3 times what the body has by itself: 0 for the same temperature
    /// everywhere at one height.</summary>
    public double TemperatureContrast { get; init; } = 1;

    /// <summary>How far summer and winter lie apart, 0 to 3 times what the body has by itself: 0 for no seasons.</summary>
    public double SeasonSwing { get; init; } = 1;

    /// <summary>The mean rain over the whole body and the year, sea and land, in metres of water a year of 365.25 days, 0 to 5:
    /// Earth has about 1. Null for what sea, warmth and light give. On a body without a sea, this alone brings rain; without
    /// air nothing does.</summary>
    public double? Rainfall { get; init; }

    /// <summary>Times the rain the body has otherwise, 0 to 3: 0 for none.</summary>
    public double RainFactor { get; init; } = 1;

    /// <summary>The body's plates.</summary>
    public Tectonics Tectonics { get; init; } = new();

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Radius);
        writer.Write(Orbit.HasValue);
        Orbit?.Write(ref writer);
        writer.Write(Mass);
        writer.Write(Pressure);
        writer.Write(OceanShare);
        writer.Write(MeanTemperature);
        writer.Write(TemperatureContrast);
        writer.Write(SeasonSwing);
        writer.Write(Rainfall);
        writer.Write(RainFactor);
        Tectonics.Write(ref writer);
    }

    /// <summary>A world like Earth: 15 °C and 70% sea.</summary>
    public static BodyRecipe Temperate { get; } = new() { MeanTemperature = 288, OceanShare = 0.7, Pressure = 1 };

    /// <summary>Hot, dry and without any sea: 40 °C in the mean, and warm up to the poles.</summary>
    public static BodyRecipe Desert { get; } = new() { MeanTemperature = 313, OceanShare = 0, Pressure = 1, TemperatureContrast = 0.6, SeasonSwing = 0.6 };

    /// <summary>All sea.</summary>
    public static BodyRecipe Ocean { get; } = new() { MeanTemperature = 290, OceanShare = 1, Pressure = 1 };

    /// <summary>Ice from pole to pole in every month: −60 °C in the mean, and never far from it.</summary>
    public static BodyRecipe Frozen { get; } = new() { MeanTemperature = 213, OceanShare = 0.7, Pressure = 1, TemperatureContrast = 0.5, SeasonSwing = 0.3 };

    /// <summary>Works out what this Recipe comes to, before anything is baked, and what is unusual about it. It refuses
    /// nothing.</summary>
    /// <example>
    /// <code>
    /// var report = recipe.Check();
    /// foreach (var check in report.Checks) { log.BodyCheck(check.Kind, check.Outcome, check.BrokenBy); }
    /// </code>
    /// </example>
    /// <exception cref="ArgumentOutOfRangeException">A value outside the range its docs give.</exception>
    public BodyReport Check()
    {
        ThrowIfOutOfRange(nameof(BodyRecipe));
        return new BodyReport(this);
    }

    internal void ThrowIfOutOfRange(string name)
    {
        if (!(Radius >= MinRadius))
        {
            throw new ArgumentOutOfRangeException(name, Radius, $"Expected a radius of at least {MinRadius} m: heights must stay below half the radius, which on smaller bodies would leave little of them.");
        }

        if (!(Radius <= MaxRadius))
        {
            throw new ArgumentOutOfRangeException(name, Radius, $"Expected a radius of at most {MaxRadius} m: on larger bodies the noise can't resolve ground of a few metres.");
        }

        Orbit?.Check(name);
        if (Mass is { } mass && !(mass > 0 && double.IsFinite(mass)))
        {
            throw new ArgumentOutOfRangeException(name, mass, "Expected a mass above 0 kg.");
        }

        if (MeanTemperature is { } mean && !(mean >= 153 && mean <= 393))
        {
            throw new ArgumentOutOfRangeException(name, mean, "Expected MeanTemperature from 153 to 393 K.");
        }

        CheckRange(name, nameof(Pressure), Pressure ?? 0, 10);
        CheckRange(name, nameof(OceanShare), OceanShare ?? 0, 1);
        CheckRange(name, nameof(TemperatureContrast), TemperatureContrast, 3);
        CheckRange(name, nameof(SeasonSwing), SeasonSwing, 3);
        CheckRange(name, nameof(Rainfall), Rainfall ?? 0, 5);
        CheckRange(name, nameof(RainFactor), RainFactor, 3);
        Tectonics.Check(name);
    }

    // Written so that a NaN fails too.
    internal static void CheckRange(string name, string value, double given, double most)
    {
        if (!(given >= 0 && given <= most))
        {
            throw new ArgumentOutOfRangeException(name, given, $"Expected {value} from 0 to {most}.");
        }
    }
}
