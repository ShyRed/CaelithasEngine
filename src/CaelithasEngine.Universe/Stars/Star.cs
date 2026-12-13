using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe.Stars;

/// <summary>Where a star is in its life, which decides how its luminosity, radius and temperature follow from its mass.</summary>
public enum StarStage : byte
{
    /// <summary>Burning hydrogen in its core: Eker 2018's relations hold.</summary>
    MainSequence,

    /// <summary>Past the main sequence, swollen and cool: a red giant, clump star or supergiant.</summary>
    Giant,

    /// <summary>The cooling core left by a star under 8 solar masses.</summary>
    WhiteDwarf,

    /// <summary>A neutron star or black hole left by a heavier star: dark at visible wavelengths.</summary>
    Remnant,
}

/// <summary>A star as the Universe needs it: mass, light, size, colour temperature, stage and age, in SI units.</summary>
/// <remarks>
/// <see cref="MainSequence.Of"/> gives a main-sequence star from its mass; <see cref="StellarPopulation.Sample"/> draws one
/// from the present-day population. The solar constants are IAU 2015 Resolution B3's nominal values.
/// </remarks>
/// <param name="Mass">The mass, in kilograms; for a remnant, the remnant's mass.</param>
/// <param name="Luminosity">The bolometric luminosity, in watts.</param>
/// <param name="Radius">The photospheric radius, in metres.</param>
/// <param name="Temperature">The effective temperature, in kelvin; 0 for a <see cref="StarStage.Remnant"/>.</param>
/// <param name="Stage">Where the star is in its life.</param>
/// <param name="Age">Time since the star formed, in seconds.</param>
/// <param name="InitialMass">The mass the star formed with, in kilograms, which sets its life.</param>
[Deterministic]
public readonly record struct Star(double Mass, double Luminosity, double Radius, double Temperature, StarStage Stage, double Age, double InitialMass)
{
    /// <summary>The Sun's mass, in kilograms: IAU 2015's nominal GM☉ over CODATA 2018's G.</summary>
    public const double SolarMass = 1.988_409_870_698_051e30;

    /// <summary>The Sun's nominal luminosity, in watts (IAU 2015 B3).</summary>
    public const double SolarLuminosity = 3.828e26;

    /// <summary>The Sun's nominal radius, in metres (IAU 2015 B3).</summary>
    public const double SolarRadius = 6.957e8;

    /// <summary>The Sun's nominal effective temperature, in kelvin (IAU 2015 B3).</summary>
    public const double SolarTemperature = 5772;

    /// <summary>A billion Julian years, in seconds.</summary>
    public const double Gigayear = 3.155_76e16;
}
