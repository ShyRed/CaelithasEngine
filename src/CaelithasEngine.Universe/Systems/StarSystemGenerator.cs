using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Galaxy;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Stars;

namespace CaelithasEngine.Universe.Systems;

/// <summary>Builds a Star System from a star's id and a System Brief: physics places every body, Pins win, and constraint checks report.</summary>
/// <remarks>
/// <para>
/// The star is the Galaxy's (<see cref="GalaxyGenerator.StarOf"/>), or a main-sequence
/// star of the pinned mass. The home body and its moon come first, as one configuration: the home inside the Habitable
/// Zone (<see cref="HabitableZone"/>), the moon between its Roche limit and 0.4 Hill radii, or at the distance its
/// angular size asks. The checks run in a fixed order (<see cref="ConstraintKind"/>); for each that fails, up to
/// <see cref="AttemptsPerConstraint"/> configurations drawn from child Seeds are tried, and the first that meets it
/// without breaking an earlier one that held is kept. A check that still fails names a Pin only if deriving that Pin
/// instead makes it hold; otherwise it is <see cref="CheckOutcome.Unmet"/> (ADR 0023). A candidate whose moon would touch
/// the home is drawn again, and Generate throws only when no draw can place it clear.
/// </para>
/// <para>
/// Then the other planets are laid out inward and outward from the home, 10 to 20 mutual Hill radii apart
/// (Chambers et al. 1996; Pu and Wu 2015), rocky inside the frost line at <c>2.7 √(L/L☉)</c> AU and mostly giants
/// beyond, with radii from Chen and Kipping 2017. Rocky planets may have a moon and giants up to four, each between the
/// Roche limit and 0.4 Hill radii. A body is tidally locked when Gladman et al. 1996's despin time is shorter than the
/// star's age. Sources: <c>docs/research/star-systems.md</c>; design: <c>docs/design/universe-systems.md</c>.
/// </para>
/// <para>
/// Every value comes from the Recipe's Seeds and <see cref="DetMath"/>, so every machine builds the same Star System
/// (ADR 0006). It allocates a working list of bodies, its copy as the output array, the checks array and the
/// <see cref="StarSystem"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var system = new StarSystemGenerator().Generate(new StarSystemRecipe(galaxySeed, id, brief), context);
/// var sky = system.HomeSky(HomeSky.StandardRefraction);
/// </code>
/// </example>
[Deterministic]
public sealed class StarSystemGenerator : Generator<StarSystemRecipe, StarSystem>
{
    /// <summary>The seeded configurations tried for each constraint check that fails.</summary>
    public const int AttemptsPerConstraint = 16;

    /// <summary>The fluid Roche limit's coefficient: <c>d = 2.44 R (ρ_planet / ρ_moon)^⅓</c>.</summary>
    public const double RocheCoefficient = 2.44;

    /// <summary>The share of the Hill radius inside which a prograde moon stays (Domingos et al. 2006 find 0.49 for circles).</summary>
    public const double HillFraction = 0.4;

    /// <summary>The closest planets are spaced, in mutual Hill radii.</summary>
    public const double MinSpacing = 10;

    /// <summary>The widest planets are spaced, in mutual Hill radii.</summary>
    public const double MaxSpacing = 20;

    /// <summary>
    /// The largest half-step <c>K x / 2</c> between neighbours, a ratio of 4 in semi-major axis: two giants too heavy for
    /// <see cref="MinSpacing"/> to fit within it are spaced at that ratio instead.
    /// </summary>
    public const double MaxSpacingStep = 0.6;

    /// <summary>The most planets a Star System has.</summary>
    public const int MaxPlanets = 12;

    private const int MaxMoonsPerGiant = 4;
    private const double Tau = 2 * Math.PI;
    private const double Degree = Math.PI / 180;
    private const double Au = 149_597_870_700;
    private const double EarthMass = 5.972_2e24;
    private const double EarthRadius = 6.371e6;
    private const double JupiterMass = 1.898_13e27;
    private const double Hour = 3_600e6; // microseconds
    private const double G = Orbit.GravitationalConstant;

    // The Pins each check depends on, in the order they are tried, and named.
    private static readonly SystemPin[] RochePins =
        [SystemPin.MoonSemiMajorAxis, SystemPin.MoonAngularSize, SystemPin.MoonEccentricity, SystemPin.MoonRadius, SystemPin.MoonMass, SystemPin.HomeRadius, SystemPin.HomeMass];

    private static readonly SystemPin[] HillPins =
    [
        SystemPin.MoonSemiMajorAxis, SystemPin.MoonAngularSize, SystemPin.MoonEccentricity, SystemPin.MoonRadius, SystemPin.MoonMass,
        SystemPin.HomeSemiMajorAxis, SystemPin.HomeEccentricity, SystemPin.HomeRadius, SystemPin.HomeMass, SystemPin.StarMass,
    ];

    private static readonly SystemPin[] EastPins =
    [
        SystemPin.MoonPeriod, SystemPin.MoonSemiMajorAxis, SystemPin.MoonAngularSize, SystemPin.HomeDayLength, SystemPin.MoonInclination,
        SystemPin.HomeAxialTilt, SystemPin.HomeInclination, SystemPin.MoonRadius, SystemPin.MoonMass, SystemPin.HomeRadius,
        SystemPin.HomeMass, SystemPin.HomeSemiMajorAxis, SystemPin.StarMass,
    ];

    private static readonly SystemPin[] ZonePins = [SystemPin.HomeSemiMajorAxis, SystemPin.StarMass];

    /// <inheritdoc/>
    public override string Id => "star-system";

    /// <inheritdoc/>
    public override int Version => 2;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The Star Id's index is negative or names no Star Tier, and no <c>StarMass</c> is pinned.</exception>
    /// <exception cref="ArgumentException">A Pin or the Sky Feature is out of range, the moon's size, distance and radius are all pinned, or the Pins leave the moon no room outside the home body.</exception>
    public override StarSystem Generate(in StarSystemRecipe recipe, in GenContext context)
    {
        var brief = recipe.Brief;
        Validate(brief);
        var seed = recipe.Star.SeedIn(recipe.Galaxy);
        var star = StarOf(brief, recipe);
        var zone = HabitableZone.Of(star);

        // The home and its moon: one configuration, retried per failing check.
        var attempts = seed.Derive("home");
        if (!TryFirst(brief, star, zone, attempts, out var config, out var chosen))
        {
            throw new ArgumentException(
                $"The Pins leave the moon no room: in each of {AttemptsPerConstraint + 1} draws its orbit touches the home body. Pin a larger MoonSemiMajorAxis, or a smaller MoonRadius or HomeRadius.",
                nameof(recipe));
        }

        var held = Evaluate(config, star, zone);
        var checkCount = brief.HabitableHome ? 4 : 3;
        for (var check = 0; check < checkCount; check++)
        {
            if ((held & (1 << check)) != 0)
            {
                continue;
            }

            var earlier = (1 << check) - 1;
            for (var attempt = 1; attempt <= AttemptsPerConstraint; attempt++)
            {
                var candidateSeed = attempts.At(AttemptIndex(check, attempt));
                if (!TryDraw(brief, star, zone, candidateSeed, out var candidate))
                {
                    continue;
                }

                var candidateHeld = Evaluate(candidate, star, zone);
                if ((candidateHeld & (1 << check)) != 0 && (held & earlier & ~candidateHeld) == 0)
                {
                    config = candidate;
                    held = candidateHeld;
                    chosen = candidateSeed;
                    break;
                }
            }
        }

        var checks = new ConstraintResult[checkCount];
        for (var check = 0; check < checkCount; check++)
        {
            var kind = (ConstraintKind)check;
            checks[check] = (held & (1 << check)) != 0
                ? new ConstraintResult(kind, CheckOutcome.Held, SystemPin.None)
                : Attribute(brief, recipe, kind, chosen, attempts);
        }

        context.ThrowIfCancelled();
        var bodies = Layout(config, star, seed.Derive("planets"), out var home, out var moon);
        return new StarSystem(recipe.Star, star, zone, bodies, home, moon, checks);
    }

    // The Galaxy's star, or a main-sequence star of the pinned mass at an age inside its lifetime.
    private static Star StarOf(in SystemBrief brief, in StarSystemRecipe recipe) => brief.StarMass is { } mass
        ? StellarPopulation.AtAge(mass, recipe.Star.SeedIn(recipe.Galaxy).Derive("age").ToUnitDouble() * Math.Min(StellarPopulation.FormationSpan, MainSequence.Lifetime(mass)))
        : GalaxyGenerator.StarOf(recipe.Galaxy, recipe.Star);

    // Attempt seeds: 0 is the plain configuration, check k's attempts are k·16 + 1 to k·16 + 16, and spares for a moon
    // that touches its planet come after every check's.
    private static ulong AttemptIndex(int check, int attempt) => (ulong)((check * AttemptsPerConstraint) + attempt);

    private static bool TryFirst(in SystemBrief brief, in Star star, HabitableZone zone, Seed attempts, out HomeConfig config, out Seed chosen)
    {
        for (var spare = 0; spare <= AttemptsPerConstraint; spare++)
        {
            chosen = attempts.At(spare == 0 ? 0 : AttemptIndex(4, spare));
            if (TryDraw(brief, star, zone, chosen, out config))
            {
                return true;
            }
        }

        config = default;
        chosen = default;
        return false;
    }

    // The home body and its moon, every value pinned or drawn; false when the moon's orbit would touch the home. Every
    // draw is taken before any Pin is applied, so a Pin never shifts the values drawn after it, and the same Seed with a
    // Pin derived instead gives the same configuration but for that value.
    private static bool TryDraw(in SystemBrief brief, in Star star, HabitableZone zone, Seed seed, out HomeConfig config)
    {
        var draw = new Draws(seed);
        double uHomeMass = draw.Next(), uHomeA = draw.Next(), uHomeE = draw.Next(), uHomeI = draw.Next();
        double uHomeNode = draw.Next(), uHomePeriapsis = draw.Next(), uHomeAnomaly = draw.Next();
        double uTilt = draw.Next(), uDay = draw.Next(), uMeridian = draw.Next();
        double uDensity = draw.Next(), uRatio = draw.Next(), uMoonE = draw.Next(), uMoonI = draw.Next();
        double uMoonNode = draw.Next(), uMoonPeriapsis = draw.Next(), uMoonAnomaly = draw.Next(), uPlacement = draw.Next();
        double uMoonDay = draw.Next(), uMoonTilt = draw.Next(), uMoonMeridian = draw.Next();

        // Home.
        var homeMass = brief.HomeMass ?? EarthMass * LogUniform(0.5, 2, uHomeMass);
        var homeRadius = brief.HomeRadius ?? PlanetRadius(homeMass);
        var inner = zone.Outer > 0 ? zone.Inner : 0.5 * Au;
        var outer = zone.Outer > 0 ? zone.Outer : 2 * Au;
        var homeA = brief.HomeSemiMajorAxis ?? LogUniform(inner, outer, uHomeA);
        var homeElements = new OrbitElements
        {
            Eccentricity = brief.HomeEccentricity ?? (0.05 * uHomeE),
            Inclination = brief.HomeInclination ?? (2 * Degree * uHomeI),
            AscendingNode = Tau * uHomeNode,
            ArgumentOfPeriapsis = Tau * uHomePeriapsis,
            MeanAnomalyAtEpoch = Tau * uHomeAnomaly,
        };
        var homeOrbit = Orbit.Physical(star.Mass, homeMass, homeA, homeElements);
        var tilt = brief.HomeAxialTilt ?? (30 * Degree * uTilt);
        var day = LogUniform(10 * Hour, 40 * Hour, uDay);
        var homeLocked = false;
        if (brief.HomeDayLength is { } solar)
        {
            // Sidereal from solar for a prograde spin: 1/sidereal = 1/solar + 1/year.
            day = 1 / ((1.0 / solar) + (1.0 / homeOrbit.PeriodMicroseconds));
        }
        else
        {
            homeLocked = DespinTime(Tau / (day / 1e6), homeA, homeMass, homeRadius, star.Mass, KindOf(homeMass)) < star.Age;
        }

        var homeSpin = homeLocked
            ? Spin.FromOrbit(homeOrbit, brief.HomeAxialTilt ?? 0, homeOrbit.PeriodMicroseconds, homeElements.ArgumentOfPeriapsis + homeElements.MeanAnomalyAtEpoch + Math.PI)
            : Spin.FromOrbit(homeOrbit, tilt, (long)Math.Round(day), Tau * uMeridian);

        // Moon: size, distance and radius tie together; a pinned or asked-for size sets the distance.
        var density = 3_000 + (500 * uDensity);
        var ratio = LogUniform(1e-3, 2e-2, uRatio);
        var size = brief.MoonAngularSize ?? brief.SkyFeature?.AngularDiameter;
        var moonElements = new OrbitElements
        {
            Eccentricity = brief.MoonEccentricity ?? (0.06 * uMoonE),
            Inclination = brief.MoonInclination ?? (6 * Degree * uMoonI),
            AscendingNode = Tau * uMoonNode,
            ArgumentOfPeriapsis = Tau * uMoonPeriapsis,
            MeanAnomalyAtEpoch = Tau * uMoonAnomaly,
        };
        double moonRadius;
        if (size is { } fromSize && brief.MoonSemiMajorAxis is { } pinnedA && brief.MoonRadius is null)
        {
            moonRadius = (pinnedA - homeRadius) * DetMath.Sin(fromSize / 2);
        }
        else if (brief.MoonRadius is { } pinnedRadius)
        {
            moonRadius = pinnedRadius;
        }
        else
        {
            moonRadius = SphereRadius(brief.MoonMass ?? (ratio * homeMass), density);
        }

        var moonMass = brief.MoonMass ?? (brief.MoonRadius.HasValue || (size.HasValue && brief.MoonSemiMajorAxis.HasValue)
            ? density * SphereVolume(moonRadius)
            : ratio * homeMass);
        var e = moonElements.Eccentricity;
        double moonA;
        if (brief.MoonSemiMajorAxis is { } a)
        {
            moonA = a;
        }
        else if (size is { } angular)
        {
            moonA = homeRadius + (moonRadius / DetMath.Sin(angular / 2));
        }
        else
        {
            var roche = Roche(homeMass, homeRadius, moonMass, moonRadius) / (1 - e);
            var hill = HillFraction * HillRadius(homeOrbit, homeMass, star.Mass) / (1 + e);
            moonA = roche * 1.1 < hill * 0.9 ? LogUniform(roche * 1.1, hill * 0.9, uPlacement) : roche * 1.1;
        }

        // A pinned distance inside the home, with a pinned size, would give the moon no radius at all.
        if (!(moonRadius > 0 && moonA > homeRadius + moonRadius))
        {
            config = default;
            return false;
        }

        var moonOrbit = brief.MoonPeriod is { } period
            ? Orbit.Pinned(moonA, period, moonElements)
            : Orbit.Physical(homeMass, moonMass, moonA, moonElements);
        var moonDay = LogUniform(10 * Hour, 40 * Hour, uMoonDay);
        var moonLocked = DespinTime(Tau / (moonDay / 1e6), moonA, moonMass, moonRadius, homeMass, BodyKind.Rocky) < star.Age;
        var moonSpin = moonLocked
            ? Spin.TidallyLocked(moonOrbit)
            : Spin.FromOrbit(moonOrbit, 10 * Degree * uMoonTilt, (long)Math.Round(moonDay), Tau * uMoonMeridian);

        config = new HomeConfig(
            new OrbitalBodyDesc(KindOf(homeMass), -1, homeMass, homeRadius, homeOrbit, homeSpin, homeLocked),
            new OrbitalBodyDesc(BodyKind.Rocky, 0, moonMass, moonRadius, moonOrbit, moonSpin, moonLocked));
        return true;
    }

    // Bit k set when check k holds.
    private static int Evaluate(in HomeConfig config, in Star star, HabitableZone zone)
    {
        var home = config.Home;
        var moon = config.Moon;
        var e = moon.Orbit.Elements.Eccentricity;
        var held = 0;
        if (moon.Orbit.SemiMajorAxis * (1 - e) >= Roche(home.Mass, home.Radius, moon.Mass, moon.Radius))
        {
            held |= 1 << (int)ConstraintKind.RocheLimit;
        }

        if (moon.Orbit.SemiMajorAxis * (1 + e) <= HillFraction * HillRadius(home.Orbit, home.Mass, star.Mass))
        {
            held |= 1 << (int)ConstraintKind.HillStability;
        }

        // The sky turns at the home's sidereal rate; the moon moves the other way at its mean motion projected on the
        // equator. It rises in the east while the sky outruns it.
        var pole = Rotate(home.Spin.Pole, double3.UnitZ);
        var normal = moon.Orbit.Normal;
        var alongPole = (pole.X * normal.X) + (pole.Y * normal.Y) + (pole.Z * normal.Z);
        if (alongPole / moon.Orbit.PeriodMicroseconds < 1.0 / home.Spin.PeriodMicroseconds)
        {
            held |= 1 << (int)ConstraintKind.RisesInEast;
        }

        if (zone.IsModelled && zone.Contains(home.Orbit.SemiMajorAxis))
        {
            held |= 1 << (int)ConstraintKind.HabitableZone;
        }

        return held;
    }

    // ADR 0023: a Pin broke a check when, with that Pin derived instead, the check holds, for the configuration's own
    // draws or one of the check's attempts. When no single Pin does, the check's set Pins are derived together, and if
    // that holds the first is named. Otherwise physics could not meet the check: it is Unmet. Runs only for failed checks.
    private static ConstraintResult Attribute(in SystemBrief brief, in StarSystemRecipe recipe, ConstraintKind kind, Seed chosen, Seed attempts)
    {
        var pins = kind switch
        {
            ConstraintKind.RocheLimit => RochePins,
            ConstraintKind.HillStability => HillPins,
            ConstraintKind.RisesInEast => EastPins,
            _ => ZonePins,
        };

        var together = brief;
        var first = SystemPin.None;
        foreach (var pin in pins)
        {
            if (!brief.IsPinned(pin))
            {
                continue;
            }

            first = first == SystemPin.None ? pin : first;
            together = Without(together, pin);
            if (Meets(Without(brief, pin), recipe, kind, chosen, attempts))
            {
                return new ConstraintResult(kind, CheckOutcome.BrokenByPin, pin);
            }
        }

        return first != SystemPin.None && Meets(together, recipe, kind, chosen, attempts)
            ? new ConstraintResult(kind, CheckOutcome.BrokenByPin, first)
            : new ConstraintResult(kind, CheckOutcome.Unmet, SystemPin.None);
    }

    private static bool Meets(in SystemBrief brief, in StarSystemRecipe recipe, ConstraintKind kind, Seed chosen, Seed attempts)
    {
        var star = StarOf(brief, recipe);
        var zone = HabitableZone.Of(star);
        var bit = 1 << (int)kind;
        for (var attempt = 0; attempt <= AttemptsPerConstraint; attempt++)
        {
            var seed = attempt == 0 ? chosen : attempts.At(AttemptIndex((int)kind, attempt));
            if (TryDraw(brief, star, zone, seed, out var config) && (Evaluate(config, star, zone) & bit) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static SystemBrief Without(in SystemBrief brief, SystemPin pin) => pin switch
    {
        SystemPin.StarMass => brief with { StarMass = null },
        SystemPin.HomeSemiMajorAxis => brief with { HomeSemiMajorAxis = null },
        SystemPin.HomeEccentricity => brief with { HomeEccentricity = null },
        SystemPin.HomeInclination => brief with { HomeInclination = null },
        SystemPin.HomeMass => brief with { HomeMass = null },
        SystemPin.HomeRadius => brief with { HomeRadius = null },
        SystemPin.HomeDayLength => brief with { HomeDayLength = null },
        SystemPin.HomeAxialTilt => brief with { HomeAxialTilt = null },
        SystemPin.MoonAngularSize => brief with { MoonAngularSize = null },
        SystemPin.MoonSemiMajorAxis => brief with { MoonSemiMajorAxis = null },
        SystemPin.MoonPeriod => brief with { MoonPeriod = null },
        SystemPin.MoonMass => brief with { MoonMass = null },
        SystemPin.MoonRadius => brief with { MoonRadius = null },
        SystemPin.MoonEccentricity => brief with { MoonEccentricity = null },
        SystemPin.MoonInclination => brief with { MoonInclination = null },
        _ => brief,
    };

    // The planets around the home, in order of semi-major axis, then their moons.
    private static OrbitalBodyDesc[] Layout(in HomeConfig config, in Star star, Seed seed, out int home, out int moon)
    {
        var draw = new Draws(seed);
        var luminosity = Math.Max(star.Luminosity / Star.SolarLuminosity, 1e-6);
        var frost = 2.7 * Au * Math.Sqrt(luminosity);
        var innerLimit = Math.Max(4 * star.Radius, 0.01 * Au);
        var outerLimit = 30 * Au * Math.Sqrt(star.Mass / Star.SolarMass) * (0.5 + draw.Next());

        // Semi-major axes and masses: inward from the home, then outward.
        Span<double> axes = stackalloc double[MaxPlanets];
        Span<double> masses = stackalloc double[MaxPlanets];
        axes.Clear();
        masses.Clear();
        var homeA = config.Home.Orbit.SemiMajorAxis;
        var inward = 0;
        double a = homeA, m = config.Home.Mass;
        while (inward < MaxPlanets / 2)
        {
            var next = PlanetMass(a, frost, draw.Next(), draw.Next());
            var step = Step(m, next, star.Mass, draw.Next());
            var closer = a * (1 - step) / (1 + step);
            if (closer < innerLimit)
            {
                break;
            }

            axes[inward] = closer;
            masses[inward] = next;
            inward++;
            (a, m) = (closer, next);
        }

        // Reverse the inner planets so axes run outward, then put the home after them.
        axes[..inward].Reverse();
        masses[..inward].Reverse();
        home = inward;
        axes[inward] = homeA;
        masses[inward] = config.Home.Mass;
        var count = inward + 1;
        (a, m) = (homeA, config.Home.Mass);
        while (count < MaxPlanets)
        {
            var next = PlanetMass(a, frost, draw.Next(), draw.Next());
            var step = Step(m, next, star.Mass, draw.Next());
            var farther = a * (1 + step) / (1 - step);
            if (farther > outerLimit)
            {
                break;
            }

            axes[count] = farther;
            masses[count] = next;
            count++;
            (a, m) = (farther, next);
        }

        // Planets, then moons grouped by planet.
        var bodies = new List<OrbitalBodyDesc>(count * 2);
        for (var p = 0; p < count; p++)
        {
            bodies.Add(p == home ? config.Home : Planet(axes[p], masses[p], star, ref draw));
        }

        moon = -1;
        for (var p = 0; p < count; p++)
        {
            if (p == home)
            {
                moon = bodies.Count;
                bodies.Add(config.Moon with { Parent = home });
                continue;
            }

            AddMoons(bodies, p, star, ref draw);
        }

        return bodies.ToArray();
    }

    private static OrbitalBodyDesc Planet(double a, double mass, in Star star, ref Draws draw)
    {
        var kind = KindOf(mass);
        var elements = new OrbitElements
        {
            Eccentricity = 0.08 * draw.Next(),
            Inclination = 2 * Degree * draw.Next(),
            AscendingNode = Tau * draw.Next(),
            ArgumentOfPeriapsis = Tau * draw.Next(),
            MeanAnomalyAtEpoch = Tau * draw.Next(),
        };
        var orbit = Orbit.Physical(star.Mass, mass, a, elements);
        var radius = PlanetRadius(mass);
        var day = kind == BodyKind.Rocky ? LogUniform(10 * Hour, 40 * Hour, draw.Next()) : LogUniform(8 * Hour, 20 * Hour, draw.Next());
        var tilt = 30 * Degree * draw.Next();
        var meridian = Tau * draw.Next();
        var locked = DespinTime(Tau / (day / 1e6), a, mass, radius, star.Mass, kind) < star.Age;
        var spin = locked ? Spin.TidallyLocked(orbit) : Spin.FromOrbit(orbit, tilt, (long)Math.Round(day), meridian);
        return new OrbitalBodyDesc(kind, -1, mass, radius, orbit, spin, locked);
    }

    // A rocky planet has a moon three times in ten, a giant up to four; each between the Roche limit and 0.4 Hill radii,
    // spaced 10 to 20 mutual Hill radii apart.
    private static void AddMoons(List<OrbitalBodyDesc> bodies, int parent, in Star star, ref Draws draw)
    {
        var planet = bodies[parent];
        var rocky = planet.Kind == BodyKind.Rocky;
        var count = rocky ? (draw.Next() < 0.3 ? 1 : 0) : (int)(draw.Next() * (MaxMoonsPerGiant + 1));
        var limit = HillFraction * HillRadius(planet.Orbit, planet.Mass, star.Mass);
        var a = 0.0;
        var previous = 0.0;
        for (var i = 0; i < count; i++)
        {
            var mass = planet.Mass * (rocky ? LogUniform(1e-4, 1e-2, draw.Next()) : LogUniform(1e-5, 1e-4, draw.Next()));
            var density = rocky ? 3_000 + (500 * draw.Next()) : 1_500 + (1_000 * draw.Next());
            var radius = SphereRadius(mass, density);
            var e = 0.05 * draw.Next();
            var roche = Roche(planet.Mass, planet.Radius, mass, radius) / (1 - e);
            var spacing = draw.Next();
            var step = Step(previous, mass, planet.Mass, spacing);
            a = i == 0 ? roche * LogUniform(1.5, 6, spacing) : Math.Max(a * (1 + step) / (1 - step), roche);
            var elements = new OrbitElements
            {
                Eccentricity = e,
                Inclination = 5 * Degree * draw.Next(),
                AscendingNode = Tau * draw.Next(),
                ArgumentOfPeriapsis = Tau * draw.Next(),
                MeanAnomalyAtEpoch = Tau * draw.Next(),
            };
            var day = LogUniform(10 * Hour, 40 * Hour, draw.Next());
            var meridian = Tau * draw.Next();
            if (a * (1 + e) > limit || a <= planet.Radius + radius)
            {
                break;
            }

            var orbit = Orbit.Physical(planet.Mass, mass, a, elements);
            var locked = DespinTime(Tau / (day / 1e6), a, mass, radius, planet.Mass, BodyKind.Rocky, icy: !rocky) < star.Age;
            var spin = locked ? Spin.TidallyLocked(orbit) : Spin.FromOrbit(orbit, 0, (long)Math.Round(day), meridian);
            bodies.Add(new OrbitalBodyDesc(BodyKind.Rocky, parent, mass, radius, orbit, spin, locked));
            previous = mass;
        }
    }

    // Inside the frost line rocky, 0.1 to 4 Earth masses; beyond it a giant of 10 to 1,000 Earth masses seven times in ten.
    private static double PlanetMass(double a, double frost, double kind, double size) =>
        a < frost || kind >= 0.7
            ? EarthMass * LogUniform(0.1, 4, size)
            : EarthMass * LogUniform(10, 1_000, size);

    // The half-step K x / 2 between neighbours of masses m1 and m2 around a parent of mass M, with K from 10 to 20 and
    // x = ((m1 + m2) / 3M)^⅓, so a2 = a1 (1 + s) / (1 − s) puts them K mutual Hill radii apart.
    private static double Step(double m1, double m2, double parent, double u)
    {
        var k = MinSpacing + ((MaxSpacing - MinSpacing) * u);
        return Math.Min(k * Cbrt((m1 + m2) / (3 * parent)) / 2, MaxSpacingStep);
    }

    // Chen and Kipping 2017: R = 1.008 R⊕ M^0.279 to 2.04 M⊕, M^0.589 to 0.414 MJ, M^−0.044 above, continuous.
    private static double PlanetRadius(double mass)
    {
        var earths = mass / EarthMass;
        const double Terran = 2.04;
        var neptunian = 0.414 * JupiterMass / EarthMass;
        var atTerran = 1.008 * DetMath.Pow(Terran, 0.279);
        if (earths <= Terran)
        {
            return EarthRadius * 1.008 * DetMath.Pow(earths, 0.279);
        }

        var atNeptunian = atTerran * DetMath.Pow(neptunian / Terran, 0.589);
        return earths <= neptunian
            ? EarthRadius * atTerran * DetMath.Pow(earths / Terran, 0.589)
            : EarthRadius * atNeptunian * DetMath.Pow(earths / neptunian, -0.044);
    }

    private static BodyKind KindOf(double mass) =>
        mass <= 2.04 * EarthMass ? BodyKind.Rocky : mass <= 0.414 * JupiterMass ? BodyKind.IceGiant : BodyKind.GasGiant;

    private static double Roche(double planetMass, double planetRadius, double moonMass, double moonRadius) =>
        RocheCoefficient * planetRadius * Cbrt(planetMass / SphereVolume(planetRadius) / (moonMass / SphereVolume(moonRadius)));

    // At the body's periapsis, as Domingos et al. 2006 measure it.
    private static double HillRadius(in Orbit orbit, double mass, double parentMass) =>
        orbit.SemiMajorAxis * (1 - orbit.Elements.Eccentricity) * Cbrt(mass / (3 * parentMass));

    // Gladman et al. 1996: t = ω a⁶ I Q / (3 G m_p² k₂ R⁵) with I = 0.4 m R². Rock: μ = 3e10 Pa, ice: 4e9, Q = 100,
    // k₂ = 1.5 / (1 + 19μ / (2ρgR)). Giants: k₂ = 0.4 and Q = 1e5, a rough fluid body.
    private static double DespinTime(double spin, double a, double mass, double radius, double perturber, BodyKind kind, bool icy = false)
    {
        double k2, q;
        if (kind == BodyKind.Rocky)
        {
            var rigidity = icy ? 4e9 : 3e10;
            var density = mass / SphereVolume(radius);
            var gravity = G * mass / (radius * radius);
            k2 = 1.5 / (1 + (19 * rigidity / (2 * density * gravity * radius)));
            q = 100;
        }
        else
        {
            k2 = 0.4;
            q = 1e5;
        }

        var a3 = a * a * a;
        return spin * a3 * a3 * 0.4 * mass * q / (3 * G * perturber * perturber * k2 * radius * radius * radius);
    }

    private static void Validate(in SystemBrief brief)
    {
        if (brief.StarMass is { } star && !(star >= MainSequence.MinMass && star <= MainSequence.MaxMass))
        {
            throw new ArgumentOutOfRangeException(nameof(brief), star, "StarMass must be from 0.08 to 150 solar masses.");
        }

        Positive(brief.HomeSemiMajorAxis, nameof(SystemBrief.HomeSemiMajorAxis));
        Positive(brief.HomeMass, nameof(SystemBrief.HomeMass));
        Positive(brief.HomeRadius, nameof(SystemBrief.HomeRadius));
        Positive(brief.MoonSemiMajorAxis, nameof(SystemBrief.MoonSemiMajorAxis));
        Positive(brief.MoonMass, nameof(SystemBrief.MoonMass));
        Positive(brief.MoonRadius, nameof(SystemBrief.MoonRadius));
        Angle(brief.HomeInclination, Math.PI, nameof(SystemBrief.HomeInclination));
        Angle(brief.HomeAxialTilt, Math.PI, nameof(SystemBrief.HomeAxialTilt));
        Angle(brief.MoonInclination, Math.PI, nameof(SystemBrief.MoonInclination));
        Eccentricity(brief.HomeEccentricity, nameof(SystemBrief.HomeEccentricity));
        Eccentricity(brief.MoonEccentricity, nameof(SystemBrief.MoonEccentricity));
        if (brief.MoonAngularSize is { } size && !(size > 0 && size < Math.PI))
        {
            throw new ArgumentOutOfRangeException(nameof(brief), size, "MoonAngularSize must be between 0 and π radians.");
        }

        if (brief.HomeDayLength is <= 0 || brief.MoonPeriod is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(brief), "HomeDayLength and MoonPeriod must be positive.");
        }

        if (brief.SkyFeature is { } feature)
        {
            if (feature.Observer != BodyRole.Home || feature.Target != BodyRole.Moon)
            {
                throw new ArgumentException($"A SkyFeature({feature.Observer}, {feature.Target}) is not supported; use SkyFeature(Home, Moon, size).", nameof(brief));
            }

            if (!(feature.AngularDiameter > 0 && feature.AngularDiameter < Math.PI))
            {
                throw new ArgumentOutOfRangeException(nameof(brief), feature.AngularDiameter, "A Sky Feature's angular diameter must be between 0 and π radians.");
            }
        }

        if (brief.MoonAngularSize.HasValue && brief.MoonSemiMajorAxis.HasValue && brief.MoonRadius.HasValue)
        {
            throw new ArgumentException("Pin at most two of MoonAngularSize, MoonSemiMajorAxis and MoonRadius: the third follows from them.", nameof(brief));
        }

        static void Positive(double? value, string name)
        {
            if (value is { } v && !(v > 0 && double.IsFinite(v)))
            {
                throw new ArgumentOutOfRangeException(nameof(brief), v, $"{name} must be positive and finite.");
            }
        }

        static void Angle(double? value, double max, string name)
        {
            if (value is { } v && !(v >= 0 && v <= max))
            {
                throw new ArgumentOutOfRangeException(nameof(brief), v, $"{name} must be from 0 to {max} radians.");
            }
        }

        static void Eccentricity(double? value, string name)
        {
            if (value is { } v && !(v >= 0 && v <= KeplerSolver.MaxBoundEccentricity))
            {
                throw new ArgumentOutOfRangeException(nameof(brief), v, $"{name} must be from 0 to 0.999.");
            }
        }
    }

    private static double LogUniform(double low, double high, double u) => low * DetMath.Exp(u * DetMath.Log(high / low));

    private static double Cbrt(double x) => DetMath.Pow(x, 1.0 / 3);

    private static double SphereVolume(double radius) => 4.0 / 3 * Math.PI * radius * radius * radius;

    private static double SphereRadius(double mass, double density) => Cbrt(mass / (density * (4.0 / 3 * Math.PI)));

    private static double3 Rotate(doubleQuat q, double3 v)
    {
        var u = new double3(q.X, q.Y, q.Z);
        var t = Cross(u, v) * 2;
        return v + (t * q.W) + Cross(u, t);
    }

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private readonly record struct HomeConfig(OrbitalBodyDesc Home, OrbitalBodyDesc Moon);

    // Numbers in [0, 1) from a Seed, one per call, in order.
    private struct Draws(Seed seed)
    {
        private ulong _next;

        public double Next() => seed.At(_next++).ToUnitDouble();
    }
}
