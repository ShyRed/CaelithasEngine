using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Universe.Systems;

/// <summary>A body a System Brief speaks of.</summary>
public enum BodyRole : byte
{
    /// <summary>The home body: the planet the game is played on.</summary>
    Home,

    /// <summary>The home body's moon.</summary>
    Moon,
}

/// <summary>An art-direction constraint: <see cref="Target"/> looks <see cref="AngularDiameter"/> across from <see cref="Observer"/>'s surface.</summary>
/// <remarks>
/// A Sky Feature is met with physical values: the Generator sizes the moon's orbit for the angular diameter and tries up
/// to 16 seeded variations per constraint check that fails, then reports the checks it could not meet. To have the
/// size whatever physics says, Pin <see cref="SystemBrief.MoonAngularSize"/> instead. This slice supports
/// <c>SkyFeature(Home, Moon, size)</c>.
/// </remarks>
/// <param name="Observer">The body whose surface the feature is seen from: <see cref="BodyRole.Home"/>.</param>
/// <param name="Target">The body seen: <see cref="BodyRole.Moon"/>.</param>
/// <param name="AngularDiameter">The angular diameter at the zenith and the mean distance, in radians.</param>
[Deterministic]
public readonly record struct SkyFeature(BodyRole Observer, BodyRole Target, double AngularDiameter);

/// <summary>The values a Star System's Pins can state, so a constraint check can name the Pin that broke it.</summary>
public enum SystemPin : byte
{
    /// <summary>No Pin: the value was derived.</summary>
    None,

    /// <summary><see cref="SystemBrief.StarMass"/>.</summary>
    StarMass,

    /// <summary><see cref="SystemBrief.HomeSemiMajorAxis"/>.</summary>
    HomeSemiMajorAxis,

    /// <summary><see cref="SystemBrief.HomeEccentricity"/>.</summary>
    HomeEccentricity,

    /// <summary><see cref="SystemBrief.HomeInclination"/>.</summary>
    HomeInclination,

    /// <summary><see cref="SystemBrief.HomeMass"/>.</summary>
    HomeMass,

    /// <summary><see cref="SystemBrief.HomeRadius"/>.</summary>
    HomeRadius,

    /// <summary><see cref="SystemBrief.HomeDayLength"/>.</summary>
    HomeDayLength,

    /// <summary><see cref="SystemBrief.HomeAxialTilt"/>.</summary>
    HomeAxialTilt,

    /// <summary><see cref="SystemBrief.MoonAngularSize"/>.</summary>
    MoonAngularSize,

    /// <summary><see cref="SystemBrief.MoonSemiMajorAxis"/>.</summary>
    MoonSemiMajorAxis,

    /// <summary><see cref="SystemBrief.MoonPeriod"/>.</summary>
    MoonPeriod,

    /// <summary><see cref="SystemBrief.MoonMass"/>.</summary>
    MoonMass,

    /// <summary><see cref="SystemBrief.MoonRadius"/>.</summary>
    MoonRadius,

    /// <summary><see cref="SystemBrief.MoonEccentricity"/>.</summary>
    MoonEccentricity,

    /// <summary><see cref="SystemBrief.MoonInclination"/>.</summary>
    MoonInclination,
}

/// <summary>What a game asks of a Star System: art-direction constraints, and Pins for values physics would derive.</summary>
/// <remarks>
/// <para>
/// <c>default</c> asks for nothing: every value is physical. <see cref="HabitableHome"/> and <see cref="SkyFeature"/>
/// add constraint checks the Generator tries to meet with physical values. Each other property is a Pin (ADR 0023):
/// <c>null</c> derives the value, anything else wins over physics, and the checks it breaks report it by name
/// (<see cref="SystemPin"/>). SI units: metres, kilograms, radians; durations in microseconds of Universe Time.
/// </para>
/// <para>
/// The moon's size, distance and radius tie together (<c>size = 2 asin(radius / (distance − home radius))</c>), so Pin
/// at most two of <see cref="MoonAngularSize"/>, <see cref="MoonSemiMajorAxis"/> and <see cref="MoonRadius"/>; the third
/// follows. A pinned <see cref="MoonAngularSize"/> takes the place of a <see cref="SkyFeature"/>'s size.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // The sample's moon: about 5° across, with our moon's 27.3-day sidereal month, over a 24-hour day.
/// var brief = new SystemBrief
/// {
///     HabitableHome = true,
///     MoonAngularSize = 5 * Math.PI / 180,
///     MoonPeriod = 2_360_591_500_000,
///     HomeDayLength = 86_400_000_000,
/// };
/// </code>
/// </example>
[Deterministic]
public readonly record struct SystemBrief
{
    /// <summary>Constraint: the home body orbits inside its star's Habitable Zone (Kopparapu).</summary>
    public bool HabitableHome { get; init; }

    /// <summary>Constraint: the home's moon looks this large from its surface, met with physical values.</summary>
    public SkyFeature? SkyFeature { get; init; }

    /// <summary>Pin: the star's mass, in kilograms; the star is then on the main sequence. Derived: the Star Id's star.</summary>
    public double? StarMass { get; init; }

    /// <summary>Pin: the home body's semi-major axis, in metres. Derived: inside the Habitable Zone.</summary>
    public double? HomeSemiMajorAxis { get; init; }

    /// <summary>Pin: the home body's orbital eccentricity. Derived: up to 0.05.</summary>
    public double? HomeEccentricity { get; init; }

    /// <summary>Pin: the home body's orbital inclination to the Star System's reference plane, in radians. Derived: up to 2°.</summary>
    public double? HomeInclination { get; init; }

    /// <summary>Pin: the home body's mass, in kilograms. Derived: 0.5 to 2 Earth masses.</summary>
    public double? HomeMass { get; init; }

    /// <summary>Pin: the home body's radius, in metres. Derived: Chen and Kipping 2017 from its mass.</summary>
    public double? HomeRadius { get; init; }

    /// <summary>Pin: the home body's solar day, sunrise to sunrise, in microseconds. Derived: 10 to 40 hours, or tidal lock.</summary>
    public long? HomeDayLength { get; init; }

    /// <summary>Pin: the home body's axial tilt from its orbit's normal, in radians. Derived: up to 30°.</summary>
    public double? HomeAxialTilt { get; init; }

    /// <summary>Pin: the moon's angular diameter seen from the home's surface at the zenith and mean distance, in radians.</summary>
    public double? MoonAngularSize { get; init; }

    /// <summary>Pin: the moon's semi-major axis, in metres. Derived: between the Roche limit and 0.4 Hill radii, or from its size.</summary>
    public double? MoonSemiMajorAxis { get; init; }

    /// <summary>Pin: the moon's sidereal period, in microseconds. Derived: Kepler's third law from the masses.</summary>
    public long? MoonPeriod { get; init; }

    /// <summary>Pin: the moon's mass, in kilograms. Derived: 0.1% to 2% of the home's.</summary>
    public double? MoonMass { get; init; }

    /// <summary>Pin: the moon's radius, in metres. Derived: from its mass and a rocky density.</summary>
    public double? MoonRadius { get; init; }

    /// <summary>Pin: the moon's orbital eccentricity. Derived: up to 0.06.</summary>
    public double? MoonEccentricity { get; init; }

    /// <summary>Pin: the moon's orbital inclination to the Star System's reference plane, in radians. Derived: up to 6°.</summary>
    public double? MoonInclination { get; init; }

    /// <summary>Whether <paramref name="pin"/> is set.</summary>
    public bool IsPinned(SystemPin pin) => pin switch
    {
        SystemPin.StarMass => StarMass.HasValue,
        SystemPin.HomeSemiMajorAxis => HomeSemiMajorAxis.HasValue,
        SystemPin.HomeEccentricity => HomeEccentricity.HasValue,
        SystemPin.HomeInclination => HomeInclination.HasValue,
        SystemPin.HomeMass => HomeMass.HasValue,
        SystemPin.HomeRadius => HomeRadius.HasValue,
        SystemPin.HomeDayLength => HomeDayLength.HasValue,
        SystemPin.HomeAxialTilt => HomeAxialTilt.HasValue,
        SystemPin.MoonAngularSize => MoonAngularSize.HasValue,
        SystemPin.MoonSemiMajorAxis => MoonSemiMajorAxis.HasValue,
        SystemPin.MoonPeriod => MoonPeriod.HasValue,
        SystemPin.MoonMass => MoonMass.HasValue,
        SystemPin.MoonRadius => MoonRadius.HasValue,
        SystemPin.MoonEccentricity => MoonEccentricity.HasValue,
        SystemPin.MoonInclination => MoonInclination.HasValue,
        _ => false,
    };

    /// <summary>Writes every field, in declaration order, into a Recipe's canonical bytes.</summary>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(HabitableHome);
        writer.Write(SkyFeature.HasValue);
        if (SkyFeature is { } feature)
        {
            writer.Write((byte)feature.Observer);
            writer.Write((byte)feature.Target);
            writer.Write(feature.AngularDiameter);
        }

        writer.Write(StarMass);
        writer.Write(HomeSemiMajorAxis);
        writer.Write(HomeEccentricity);
        writer.Write(HomeInclination);
        writer.Write(HomeMass);
        writer.Write(HomeRadius);
        writer.Write(HomeDayLength);
        writer.Write(HomeAxialTilt);
        writer.Write(MoonAngularSize);
        writer.Write(MoonSemiMajorAxis);
        writer.Write(MoonPeriod);
        writer.Write(MoonMass);
        writer.Write(MoonRadius);
        writer.Write(MoonEccentricity);
        writer.Write(MoonInclination);
    }
}
