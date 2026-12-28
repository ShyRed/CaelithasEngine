using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>A body's mass, air and sea: what its Recipe sets, and the rest derived.</summary>
/// <remarks>
/// <para>
/// Without an orbit nothing is known of the body's place, so it gets Earth's light, air and share of ocean. With one, mass and
/// light say whether it could keep an atmosphere, and the Seed picks among what such a body may have.
/// </para>
/// <para>
/// In the Habitable Zone a body with a sea has the greenhouse that keeps the sea open: over long times carbon dioxide gathers
/// in cold air and is washed out of warm. That is what the zone's outer edge assumes. Some Seeds are frozen all the same.
/// </para>
/// </remarks>
[Deterministic]
internal readonly record struct BodyNature
{
    /// <summary>In kilograms.</summary>
    public const double EarthMass = 5.9722e24;

    /// <summary>Below this pressure, in bar, no liquid water lasts: ice goes straight to vapour.</summary>
    public const double TriplePoint = 0.006_1;

    /// <summary>Below this pressure, in bar, air counts as gone.</summary>
    public const double LeastAir = 0.02;

    // Optical depth of Earth's air for the ground's heat, so that its balance gives Earth's mean.
    private const double EarthGreenhouse = 0.92;

    private BodyNature(BodyOrbit orbit, double mass, double gravity, double pressure, double oceanShare, double greenhouse, double radius)
    {
        (Orbit, Mass, Gravity, Pressure, OceanShare, Greenhouse) = (orbit, mass, gravity, pressure, oceanShare, greenhouse);
        Air = pressure / Math.Max(gravity, 0.01);
        var turns = Math.Min(1, orbit.Day / new BodyOrbit().Day);
        Transport = Air / (radius * radius) * turns * turns;
    }

    public BodyOrbit Orbit { get; }

    /// <summary>In kilograms.</summary>
    public double Mass { get; }

    /// <summary>At the surface, Earth's = 1.</summary>
    public double Gravity { get; }

    /// <summary>In bar.</summary>
    public double Pressure { get; }

    /// <summary>0 to 1.</summary>
    public double OceanShare { get; }

    /// <summary>The optical depth of the air for the ground's heat.</summary>
    public double Greenhouse { get; }

    /// <summary>The mass of air over a square metre, Earth's = 1.</summary>
    public double Air { get; }

    /// <summary>How well air carries heat between latitudes, Earth's = 1. It goes with the mass of air, against the way
    /// (Williams and Kasting 1997) and against a spin faster than Earth's; slower ones hardly change it (Kaspi and Showman
    /// 2015).</summary>
    public double Transport { get; }

    /// <summary>How much colder it gets with height, in K/m: 6.5 K/km under Earth's gravity and air.</summary>
    public double Lapse => 0.006_5 * Math.Min(3, Gravity) * EnergyBalance.Cover(Air);

    public static BodyNature Of(in BodyRecipe recipe)
    {
        var radius = recipe.Radius / 6_371_000;
        var mass = recipe.Mass / EarthMass ?? MassOf(radius);
        var gravity = mass / (radius * radius);
        if (recipe.Orbit is not { } orbit)
        {
            var bar = recipe.Pressure ?? 1;
            return new(new BodyOrbit(), mass * EarthMass, gravity, bar, recipe.OceanShare ?? 0.7, EarthGreenhouse * Math.Sqrt(bar), radius);
        }

        var seed = recipe.Seed.Derive("air");
        var pressure = recipe.Pressure ?? PressureOf(mass, radius, orbit.Light, seed);
        var light = orbit.Light / Math.Sqrt((1 - orbit.Eccentricity) * (1 + orbit.Eccentricity));
        var isWarmEnough = light <= orbit.MostLight;
        var ocean = recipe.OceanShare ?? (pressure < LeastAir || !isWarmEnough ? 0 : ShareOf(seed.Derive("sea")));
        var greenhouse = EarthGreenhouse * Math.Sqrt(pressure);
        if (ocean > 0 && pressure >= LeastAir && isWarmEnough && light > 0 && light >= orbit.LeastLight)
        {
            // What this light needs for the mean the Seed picks, before ice. A warm world has never less than such air has anyway;
            // a frozen one has lost its carbon dioxide, and its ice then cools it further.
            var draw = seed.Derive("warmth");
            var isFrozen = draw.At(0).ToUnitDouble() < 0.12;
            var mean = isFrozen ? 235 + (20 * draw.At(1).ToUnitDouble()) : 281 + (17 * draw.At(1).ToUnitDouble());
            var needed = ((5.670_374_419e-8 * mean * mean * mean * mean / (0.70 * light / 4)) - 1) / 0.75;
            greenhouse = Math.Max(isFrozen ? 0 : greenhouse, needed);
        }

        return new(orbit, mass * EarthMass, gravity, pressure, ocean, greenhouse, radius);
    }

    // Rock's law (Chen and Kipping 2017, R = M^0.279) where it was measured, up to two Earth masses. Smaller bodies are hardly
    // pressed together, and larger ones keep the gravity: no rock is so large, but a Recipe may be.
    private static double MassOf(double radius)
    {
        const double Least = 0.525_9, Most = 1.213;
        var fitted = DetMath.Pow(Math.Clamp(radius, Least, Most), 1 / 0.279);
        return radius < Least ? fitted * (radius * radius * radius / (Least * Least * Least))
            : radius > Most ? fitted * (radius * radius / (Most * Most))
            : fitted;
    }

    // Light against the fourth power of the speed of escape tells worlds with air from bare ones (Zahnle and Catling 2017).
    // Earth has 1, Venus 2.6, Mars 11, Mercury 320, the Moon 490.
    private static double PressureOf(double mass, double radius, double light, Seed seed)
    {
        var escape = mass / radius;
        var exposed = light / 1_361 / (escape * escape);
        var held = Math.Clamp((25 - exposed) / (25 - 3), 0, 1);
        return Math.Min(10, mass * held * DetMath.Pow(3, (2 * seed.Derive("pressure").ToUnitDouble()) - 1));
    }

    private static double ShareOf(Seed seed)
    {
        var (kind, share) = (seed.At(0).ToUnitDouble(), seed.At(1).ToUnitDouble());
        return kind < 0.60 ? 0.50 + (0.35 * share)
            : kind < 0.85 ? 0.02 + (0.33 * share)
            : 0.90 + (0.10 * share);
    }
}
