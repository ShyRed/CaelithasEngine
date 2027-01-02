using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What a rocky Orbital Body is made from, for a <see cref="BodyBakes"/>. A Seed alone is enough.</summary>
/// <remarks>
/// <para>Later stages bring their own parameters. Each has a default, so a Recipe written today keeps working.</para>
/// <para>
/// A value outside its range refuses nothing: the body is made with the nearest one, and <see cref="Check"/> says so
/// (<see cref="BodyConstraint.InRange"/>). Only what has no nearest value throws, such as NaN.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var home = new BodyRecipe { Seed = Seed.From(42) };
/// var moon = new BodyRecipe { Seed = Seed.From(9), Radius = 1_737_000 };
/// var wet = new BodyRecipe { Seed = Seed.From(42), OceanShare = 0.9, Relief = 0.5, Tectonics = new Tectonics { Plates = 12 } };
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

    private const double DefaultSmallestRiver = 10;

    // How narrow a river may have been that left a dry valley, against the narrowest with water, unless asked for. Real hills have up to twice as
    // many side valleys as rivers of ten metres and more make.
    private const double DryShare = 0.5;

    // Null for the default table, so that two Recipes with it are equal however they came by it.
    private readonly SurfaceClasses? _surfaceClasses;

    /// <summary>Creates the default Recipe, an Earth-sized body; change it with <c>with</c>.</summary>
    public BodyRecipe()
    {
    }

    /// <summary>Picks everything the other values leave open.</summary>
    public Seed Seed { get; init; }

    /// <summary>The body's reference radius, the zero of every height, in metres: <see cref="MinRadius"/> to
    /// <see cref="MaxRadius"/>.</summary>
    public double Radius { get; init; } = 6_371_000;

    /// <summary>Times the heights the body has otherwise, 0 to 3: 0 for a smooth ball, which is all land or all sea. On a small
    /// body the most is less, as heights stay below half the radius.</summary>
    public double Relief { get; init; } = 1;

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

    /// <summary>The narrowest river, in metres, 1 to 100,000: what is narrower is only a valley. A small body may have no river as wide as
    /// the default, and above the widest it has, a body has none. For large rivers alone, those of 100 m and more on a body of Earth's size, ask for no
    /// narrower <see cref="SmallestValley"/> either: then exact ground is there sooner.</summary>
    public double SmallestRiver { get; init; } = DefaultSmallestRiver;

    /// <summary>The narrowest river of old whose valley is still there, dry, in metres, 1 to 100,000: as wide as <see cref="SmallestRiver"/> or wider
    /// for no dry valleys. Null for half of that: real hills have more valleys than rivers. Narrower ones take more time and memory.</summary>
    public double? SmallestValley { get; init; }

    /// <summary>How far water has shaped the small hills, 0 to 1: at 1 they rise from the rivers and gullies run down them, at 0 they are noise
    /// and no river has a bed. Null for what the rain gives: a body with any to speak of has 1, one without 0.</summary>
    public double? Valleys { get; init; }

    /// <summary>How full its lakes are: every hollow to its sill unless asked for something else, such as <see cref="Lakes.Natural"/>.</summary>
    public Lakes Lakes { get; init; } = new();

    /// <summary>The ice on its sea, lakes and rivers that no summer melts, and that is ground to stand on: none unless asked for, such as by
    /// <see cref="LastingIce.Natural"/>.</summary>
    public LastingIce Ice { get; init; } = new();

    /// <summary>How its rivers look: as on Earth unless asked for something else.</summary>
    public Rivers Rivers { get; init; } = new();

    /// <summary>The body's plates.</summary>
    public Tectonics Tectonics { get; init; } = new();

    /// <summary>The body's volcanoes: none unless asked for.</summary>
    public Landforms Landforms { get; init; } = new();

    /// <summary>The kinds of ground there are and where each lies: forest, desert, ice and so on, from Climate and height.
    /// <see cref="SurfaceClasses.Default"/> unless set, <see cref="SurfaceClasses.None"/> for none. It changes no height.</summary>
    public SurfaceClasses SurfaceClasses
    {
        get => _surfaceClasses ?? SurfaceClasses.Default;
        init => _surfaceClasses = value is null || value.Equals(SurfaceClasses.Default) ? null : value;
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Radius);
        writer.Write(Relief);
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

        // Only what is asked for, so that bodies made before there was a choice keep their keys.
        if (SmallestRiver != DefaultSmallestRiver)
        {
            writer.Write(SmallestRiver);
        }

        if (SmallestValley is { } valley)
        {
            writer.Write("smallest-valley");
            writer.Write(valley);
        }

        if (Valleys is { } valleys)
        {
            writer.Write("valleys");
            writer.Write(valleys);
        }

        if (Lakes != new Lakes())
        {
            writer.Write("lakes");
            Lakes.Write(ref writer);
        }

        if (Ice != new LastingIce())
        {
            writer.Write("ice");
            Ice.Write(ref writer);
        }

        if (Rivers != new Rivers())
        {
            writer.Write("rivers");
            Rivers.Write(ref writer);
        }

        Landforms.Write(ref writer);
        if (_surfaceClasses is { } classes)
        {
            writer.Write("surface-classes");
            classes.Write(ref writer);
        }
    }

    /// <summary>A world like Earth: 15 °C and 70% sea.</summary>
    public static BodyRecipe Temperate { get; } = new() { MeanTemperature = 288, OceanShare = 0.7, Pressure = 1 };

    /// <summary>Hot, dry and without any sea: 40 °C in the mean, and warm up to the poles.</summary>
    public static BodyRecipe Desert { get; } = new() { MeanTemperature = 313, OceanShare = 0, Pressure = 1, TemperatureContrast = 0.6, SeasonSwing = 0.6 };

    /// <summary>All sea.</summary>
    public static BodyRecipe Ocean { get; } = new() { MeanTemperature = 290, OceanShare = 1, Pressure = 1 };

    /// <summary>Ice from pole to pole in every month: −60 °C in the mean, and never far from it. One walks on
    /// its sea.</summary>
    public static BodyRecipe Frozen { get; } = new() { MeanTemperature = 213, OceanShare = 0.7, Pressure = 1, TemperatureContrast = 0.5, SeasonSwing = 0.3, Ice = LastingIce.Natural };

    /// <summary>Bare rock, without air or sea.</summary>
    public static BodyRecipe Rocky { get; } = new() { OceanShare = 0, Pressure = 0 };

    /// <summary>Works out what this Recipe comes to, before anything is baked, and what is unusual about it. It refuses
    /// nothing.</summary>
    /// <example>
    /// <code>
    /// var report = recipe.Check();
    /// foreach (var check in report.Checks) { log.BodyCheck(check.Kind, check.Outcome, check.BrokenBy); }
    /// </code>
    /// </example>
    /// <exception cref="ArgumentOutOfRangeException">A value is NaN, or a mass, day or year isn't above 0 and finite.</exception>
    public BodyReport Check() => new(this, Nearest(nameof(BodyRecipe)));

    /// <summary>The widths from which on a river has a valley, and water in it.</summary>
    internal (double Valley, double Water) Narrowest => (Math.Min(SmallestRiver, SmallestValley ?? (SmallestRiver * DryShare)), SmallestRiver);

    /// <summary>The Recipe a body can be made from: this one, with values outside their ranges moved to the nearest end, and
    /// all sea or all land where no height parts the two.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value with no nearest one: NaN, or a mass, day or year that isn't above
    /// 0 and finite.</exception>
    internal BodyRecipe Nearest(string name)
    {
        if (Mass is { } mass && !(mass > 0 && double.IsFinite(mass)))
        {
            throw new ArgumentOutOfRangeException(name, mass, "Expected a mass above 0 kg.");
        }

        var made = this with
        {
            Radius = Within(name, nameof(Radius), Radius, MinRadius, MaxRadius),
            Relief = Within(name, nameof(Relief), Relief, 0, 3),
            Orbit = Orbit?.Nearest(name),
            Pressure = Within(name, nameof(Pressure), Pressure, 0, 10),
            OceanShare = Within(name, nameof(OceanShare), OceanShare, 0, 1),
            MeanTemperature = Within(name, nameof(MeanTemperature), MeanTemperature, 153, 393),
            TemperatureContrast = Within(name, nameof(TemperatureContrast), TemperatureContrast, 0, 3),
            SeasonSwing = Within(name, nameof(SeasonSwing), SeasonSwing, 0, 3),
            Rainfall = Within(name, nameof(Rainfall), Rainfall, 0, 5),
            RainFactor = Within(name, nameof(RainFactor), RainFactor, 0, 3),
            SmallestRiver = Within(name, nameof(SmallestRiver), SmallestRiver, 1, 100_000),
            SmallestValley = Within(name, nameof(SmallestValley), SmallestValley, 1, 100_000),
            Valleys = Within(name, nameof(Valleys), Valleys, 0, 1),
            Lakes = Lakes.Nearest(name),
            Ice = Ice.Nearest(name),
            Rivers = Rivers.Nearest(name),
            Tectonics = Tectonics.Nearest(name),
            Landforms = Landforms.Nearest(name, Within(name, nameof(Radius), Radius, MinRadius, MaxRadius)),
        };
        if (made.Relief == 0 && BodyNature.Of(made).OceanShare is > 0 and < 1 and var share)
        {
            made = made with { OceanShare = share < 0.5 ? 0 : 1 };
        }

        return made;
    }

    internal static double Within(string name, string value, double given, double least, double most) => double.IsNaN(given)
        ? throw new ArgumentOutOfRangeException(name, given, $"{value} is NaN: give it a number.")
        : Math.Clamp(given, least, most);

    internal static double? Within(string name, string value, double? given, double least, double most) =>
        given is { } number ? Within(name, value, number, least, most) : null;
}
