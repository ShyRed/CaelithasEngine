using Brutal.Numerics;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Procedural.Atmospheres;

/// <summary>
/// The CPU mirror of the renderer's sky-ambient pass: the light around a View as L2 spherical harmonics, cosine-convolved
/// (Ramamoorthi and Hanrahan 2001), so <see cref="Evaluate"/> gives what a white Lambertian surface shows. The GPU's
/// harmonics are tested against it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Axes.</b> The sky's local axes, as <see cref="AtmosphereReference.SkyView"/> places them: <c>z</c> straight up
/// and the sun in the <c>x</c>–<c>z</c> half-plane with positive <c>x</c>.
/// </para>
/// <para>
/// <b>Coefficients.</b> Nine per colour, in the order <c>1, y, z, x, xy, yz, 3z² − 1, xz, x² − y²</c>: the real
/// basis without its constants, each coefficient already holding its band's <c>A_l / π</c> times the basis
/// constant squared (<see cref="Band"/>). So a white Lambertian surface with unit normal <c>n</c> shows the sum of
/// coefficient times polynomial at <c>n</c>, clamped at 0, in the radiance's unit.
/// </para>
/// <para>
/// <b>Quadrature.</b> <see cref="Directions"/> directions over the upper hemisphere, a Fibonacci lattice, each the
/// centre of an equal share of <c>2π</c>. Below the horizon the light is one colour, whose harmonics are exact.
/// </para>
/// </remarks>
public static class SkyIrradiance
{
    /// <summary>The coefficients per colour: L2 harmonics.</summary>
    public const int Coefficients = 9;

    /// <summary>The directions the sky is read in, over the upper hemisphere.</summary>
    public const int Directions = 2048;

    private const double GoldenAngle = 2.39996322972865332;

    /// <summary>Each coefficient's factor: its band's <c>A_l / π</c> (1, 2/3, 1/4) times its basis constant squared.</summary>
    public static ReadOnlySpan<double> Band =>
    [
        0.0795774715, 0.1591549431, 0.1591549431, 0.1591549431, 0.2984155183, 0.2984155183, 0.0248679597, 0.2984155183, 0.0746038796,
    ];

    /// <summary>Lattice direction <paramref name="index"/> of <see cref="Directions"/>, in the sky's local axes.</summary>
    public static double3 Direction(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Directions);
        var z = 1.0 - ((index + 0.5) / Directions);
        var r = Math.Sqrt(Math.Max(0, 1 - (z * z)));
        var phi = index * GoldenAngle;
        return new double3(r * Math.Cos(phi), r * Math.Sin(phi), z);
    }

    /// <summary>Projects the sky above the horizon: <paramref name="radiance"/> holds its radiance in each <see cref="Direction"/>.</summary>
    /// <param name="radiance">The radiance per lattice direction, <see cref="Directions"/> of them.</param>
    /// <param name="harmonics">Set to the sky's coefficients, <see cref="Coefficients"/> of them; below the horizon is dark.</param>
    /// <exception cref="ArgumentException">A span has the wrong length.</exception>
    public static void Project(ReadOnlySpan<double3> radiance, Span<double3> harmonics)
    {
        CheckLength(radiance.Length, Directions, nameof(radiance));
        CheckLength(harmonics.Length, Coefficients, nameof(harmonics));
        Span<double> basis = stackalloc double[Coefficients];
        harmonics.Clear();
        for (var i = 0; i < Directions; i++)
        {
            Basis(Direction(i), basis);
            for (var j = 0; j < Coefficients; j++)
            {
                harmonics[j] += radiance[i] * basis[j];
            }
        }

        var solidAngle = 2 * Math.PI / Directions;
        for (var j = 0; j < Coefficients; j++)
        {
            harmonics[j] *= Band[j] * solidAngle;
        }
    }

    /// <summary>Adds one radiance over the whole lower hemisphere: exactly <c>0.5 L (1 − z)</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="harmonics"/> has the wrong length.</exception>
    public static void AddBelowHorizon(Span<double3> harmonics, double3 radiance)
    {
        CheckLength(harmonics.Length, Coefficients, nameof(harmonics));
        harmonics[0] += radiance * 0.5;
        harmonics[2] -= radiance * 0.5;
    }

    /// <summary>What a white Lambertian surface facing <paramref name="normal"/> shows: irradiance over π, at least 0.</summary>
    /// <exception cref="ArgumentException"><paramref name="harmonics"/> has the wrong length.</exception>
    public static double3 Evaluate(ReadOnlySpan<double3> harmonics, double3 normal)
    {
        CheckLength(harmonics.Length, Coefficients, nameof(harmonics));
        Span<double> basis = stackalloc double[Coefficients];
        Basis(normal, basis);
        var sum = default(double3);
        for (var j = 0; j < Coefficients; j++)
        {
            sum += harmonics[j] * basis[j];
        }

        return new double3(Math.Max(0, sum.X), Math.Max(0, sum.Y), Math.Max(0, sum.Z));
    }

    /// <summary>
    /// The sky-ambient pass on the CPU: a sky-view table's harmonics, with the sun's mirror (the terms odd in <c>y</c>)
    /// dropped; one ground colour below the horizon, Lambertian, lit by <paramref name="directOnGround"/> and the sky;
    /// and an isotropic <paramref name="floor"/>.
    /// </summary>
    /// <param name="atmosphere">The Atmosphere.</param>
    /// <param name="skyView">The View's sky-view table, from <see cref="AtmosphereReference.SkyView"/>.</param>
    /// <param name="viewRadius">The viewer's distance from the body's centre, in metres.</param>
    /// <param name="groundAlbedo">The ground's albedo.</param>
    /// <param name="directOnGround">The direct light on level ground over π, in the table's unit.</param>
    /// <param name="floor">The isotropic radiance added everywhere, in the table's unit.</param>
    /// <param name="harmonics">Set to the light's coefficients, <see cref="Coefficients"/> of them.</param>
    /// <exception cref="ArgumentException">A span has the wrong length.</exception>
    public static void FromSkyView(
        AtmosphereDesc atmosphere,
        ReadOnlySpan<double3> skyView,
        double viewRadius,
        double3 groundAlbedo,
        double3 directOnGround,
        double floor,
        Span<double3> harmonics)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        CheckLength(harmonics.Length, Coefficients, nameof(harmonics));
        var radiance = new double3[Directions];
        for (var i = 0; i < Directions; i++)
        {
            var d = Direction(i);
            var flat = Math.Sqrt((d.X * d.X) + (d.Y * d.Y));
            var cosAzimuth = flat > 1e-6 ? d.X / flat : 1;
            radiance[i] = AtmosphereReference.SampleSkyView(atmosphere, skyView, viewRadius, d.Z, cosAzimuth);
        }

        Project(radiance, harmonics);
        harmonics[1] = default;
        harmonics[4] = default;
        harmonics[5] = default;
        var up = harmonics[0] + harmonics[2] + (harmonics[6] * 2);
        var skyOnGround = new double3(Math.Max(0, up.X), Math.Max(0, up.Y), Math.Max(0, up.Z));
        AddBelowHorizon(harmonics, groundAlbedo * (directOnGround + skyOnGround));
        harmonics[0] += new double3(floor);
    }

    private static void Basis(double3 d, Span<double> basis)
    {
        basis[0] = 1;
        basis[1] = d.Y;
        basis[2] = d.Z;
        basis[3] = d.X;
        basis[4] = d.X * d.Y;
        basis[5] = d.Y * d.Z;
        basis[6] = (3 * d.Z * d.Z) - 1;
        basis[7] = d.X * d.Z;
        basis[8] = (d.X * d.X) - (d.Y * d.Y);
    }

    private static void CheckLength(int length, int expected, string name)
    {
        if (length != expected)
        {
            throw new ArgumentException($"The span holds {length} values but must hold {expected}.", name);
        }
    }
}
