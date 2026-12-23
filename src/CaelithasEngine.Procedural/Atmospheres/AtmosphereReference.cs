// The table parametrisations follow Hillaire's reference code (MIT, (c) 2020 Epic Games, Inc.) and Bruneton's
// transmittance mapping (BSD-3-Clause, (c) 2017 Eric Bruneton); see notices/ and docs/research/atmosphere.md.
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Procedural.Atmospheres;

/// <summary>
/// The CPU reference of Hillaire 2020's Atmosphere tables, in double precision: transmittance, multi-scattering and
/// sky-view. The GPU tables are tested against it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Tables.</b> Each is row-major, <c>table[row * width + column]</c>, one linear Rec.709 RGB value per texel
/// (<c>X</c> red, <c>Y</c> green, <c>Z</c> blue). Texture coordinates <c>(u, v)</c> run 0 to 1 across the table, so
/// texel <c>i</c> of <c>n</c> is centred on <c>(i + 0.5) / n</c>. Every parameter maps to a unit range first, and
/// texel <c>i</c> holds unit value <c>i / (n - 1)</c> exactly (Bruneton 2017's <c>GetTextureCoordFromUnitRange</c>),
/// so the first and last texels sit on the range's ends. Hillaire's code skips this on the transmittance table and
/// uses an inexact pair elsewhere; the GPU tables follow this class.
/// </para>
/// <list type="table">
/// <item><term>Transmittance, 256 × 64</term><description>Unitless, from a point to the top. <c>u</c> is
/// Bruneton's <c>x_mu = (d - d_min) / (d_max - d_min)</c> (distance to the top between straight up and the
/// horizon), <c>v</c> is <c>x_r = rho / H</c> (horizontal distance to the horizon over its value at the top). Rays
/// below the horizon are not stored: they meet the ground. Shared by a body's Views.</description></item>
/// <item><term>Multi-scattering, 32 × 32</term><description><c>Psi_ms</c> (Hillaire's equation 10): luminance per
/// illuminance, cd/m² per lux of sun (1/sr); in-scattering multiplies it by the scattering coefficient <c>σs</c>.
/// <c>u</c> maps the sun's zenith cosine from -1 to 1, <c>v</c> the altitude from the ground to the top. Independent of the sun's direction, so shared by a body's Views.</description></item>
/// <item><term>Sky-view, 192 × 108</term><description>Sky luminance in cd/m² for one view altitude, sun elevation
/// and sun illuminance: per View and frame. <c>v</c> is the view's zenith angle, squared towards the horizon
/// (which sits at <c>v = 0.5</c> for every altitude); <c>u</c> is the azimuth from the sun, squared towards the
/// sun, over half a circle (the sky is mirror-symmetric about the sun's vertical). No sun disc.</description></item>
/// <item><term>Aerial perspective, 32 slices a column</term><description>Per View and frame, a 32³ froxel volume
/// whose columns are view directions across the View's frustum; <see cref="AerialPerspective"/> fills one column.
/// Slice <c>k</c> holds the luminance scattered towards the viewer (cd/m²) and the transmittance over the ray from
/// the viewer to the distance <c>D ((k + 0.5) / 32)²</c>, with <c>D</c> = 128 km (32 slices of 4 km, squared
/// towards the viewer as in Hillaire's code), so a lookup at distance <c>t</c> reads <c>w = sqrt(t / D)</c> and the
/// first slice sits 31 m out. No sun disc, no ground bounce.</description></item>
/// </list>
/// <para>
/// <b>Integration.</b> Rays march in <c>n</c> segments whose ends lie at <c>t_max (s / n)²</c>, denser near the
/// start, with one sample at each segment's middle; this halves the transmittance error of Hillaire's uniform steps
/// and avoids his code's <c>(n - 0.7) / n</c> coverage. In-scattering integrates exactly over a segment of
/// constant medium (Hillaire 2015). Mie uses the Cornette–Shanks phase, Rayleigh <c>3/(16π) (1 + cos²)</c>. The
/// multi-scattering table averages 64 directions on a stratified 8 × 8 grid, isotropic phase, the ground bouncing
/// sunlight with its albedo into <c>L_2nd</c> only; then <c>Psi_ms = L_2nd / (1 - f_ms)</c>. A point whose sun ray
/// meets the ground sphere is in the body's shadow.
/// </para>
/// <para>
/// <b>Units.</b> A sun of illuminance <c>E</c> lux is white, <c>(E, E, E)</c>, so luminance comes out in cd/m² per
/// channel and <see cref="Luminance"/> gives its photometric Y. Transmittance and luminance never use
/// <see cref="Math.Exp"/>: exponentials are <see cref="DetMath"/>, so the tables have the same bits on every machine.
/// </para>
/// <para>
/// <b>Cost</b> (Bench <c>Atmosphere.*</c>): every texel marches, so building all three takes a few hundred
/// milliseconds on one core. Not for a frame: the GPU builds the frame's tables.
/// </para>
/// </remarks>
[Deterministic]
public static class AtmosphereReference
{
    /// <summary>The transmittance table's width (zenith angle axis).</summary>
    public const int TransmittanceWidth = 256;

    /// <summary>The transmittance table's height (altitude axis).</summary>
    public const int TransmittanceHeight = 64;

    /// <summary>Segments per transmittance texel.</summary>
    public const int TransmittanceSteps = 40;

    /// <summary>The multi-scattering table's width and height.</summary>
    public const int MultiScatteringSize = 32;

    /// <summary>Directions averaged per multi-scattering texel: an 8 × 8 grid on the sphere.</summary>
    public const int MultiScatteringDirections = 64;

    /// <summary>Segments per multi-scattering direction.</summary>
    public const int MultiScatteringSteps = 20;

    /// <summary>The sky-view table's width (azimuth axis).</summary>
    public const int SkyViewWidth = 192;

    /// <summary>The sky-view table's height (zenith angle axis).</summary>
    public const int SkyViewHeight = 108;

    /// <summary>Segments per sky-view texel.</summary>
    public const int SkyViewSteps = 30;

    /// <summary>The slices in an aerial-perspective column: the froxel volume's depth.</summary>
    public const int AerialPerspectiveSlices = 32;

    /// <summary>The distance in metres the aerial-perspective slices span: 32 slices of 4 km, squared towards the viewer.</summary>
    public const double AerialPerspectiveDistance = AerialPerspectiveSlices * 4_000.0;

    /// <summary>Segments per aerial-perspective slice, each from the previous slice's distance to its own.</summary>
    public const int AerialPerspectiveSteps = 2;

    private const int DirectionsPerAxis = 8;
    private const double IsotropicPhase = 1.0 / (4.0 * Math.PI);

    /// <summary>The photometric luminance Y of a linear Rec.709 colour: <c>0.2126 R + 0.7152 G + 0.0722 B</c>.</summary>
    public static double Luminance(double3 colour) => (0.2126 * colour.X) + (0.7152 * colour.Y) + (0.0722 * colour.Z);

    /// <summary>The optical depth per channel from <paramref name="radius"/> along a ray of zenith cosine <paramref name="cosZenith"/> to the top.</summary>
    /// <remarks>Ignores the ground: a ray below the horizon passes through it. Transmittance is <c>exp(-depth)</c>.</remarks>
    /// <param name="atmosphere">The Atmosphere.</param>
    /// <param name="radius">The start's distance from the body's centre, in metres, at most the top radius.</param>
    /// <param name="cosZenith">The cosine of the ray's angle from straight up.</param>
    /// <param name="steps">The segments to march, such as <see cref="TransmittanceSteps"/>.</param>
    public static double3 OpticalDepthToTop(AtmosphereDesc atmosphere, double radius, double cosZenith, int steps)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
        var length = DistanceToSphere(radius, cosZenith, atmosphere.TopRadius);
        var depth = default(Vec3);
        for (var s = 0; s < steps; s++)
        {
            Segment(length, s, steps, out var t, out var dt);
            var altitude = Math.Sqrt((radius * radius) + (t * t) + (2.0 * radius * cosZenith * t)) - atmosphere.GroundRadius;
            depth += Medium.At(atmosphere, altitude).Extinction * dt;
        }

        return depth.ToDouble3();
    }

    /// <summary>Fills the transmittance table, <see cref="TransmittanceWidth"/> × <see cref="TransmittanceHeight"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="table"/> has the wrong length.</exception>
    public static void Transmittance(AtmosphereDesc atmosphere, Span<double3> table)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        CheckLength(table.Length, TransmittanceWidth * TransmittanceHeight, nameof(table));
        for (var row = 0; row < TransmittanceHeight; row++)
        {
            for (var column = 0; column < TransmittanceWidth; column++)
            {
                var (radius, cosZenith) = TransmittanceParameters(atmosphere, Centre(column, TransmittanceWidth), Centre(row, TransmittanceHeight));
                var depth = OpticalDepthToTop(atmosphere, radius, cosZenith, TransmittanceSteps);
                table[(row * TransmittanceWidth) + column] = new double3(DetMath.Exp(-depth.X), DetMath.Exp(-depth.Y), DetMath.Exp(-depth.Z));
            }
        }
    }

    /// <summary>Fills the multi-scattering table, <see cref="MultiScatteringSize"/> squared, from a transmittance table.</summary>
    /// <exception cref="ArgumentException">A table has the wrong length.</exception>
    public static void MultiScattering(AtmosphereDesc atmosphere, ReadOnlySpan<double3> transmittance, Span<double3> table)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        CheckLength(transmittance.Length, TransmittanceWidth * TransmittanceHeight, nameof(transmittance));
        CheckLength(table.Length, MultiScatteringSize * MultiScatteringSize, nameof(table));
        for (var row = 0; row < MultiScatteringSize; row++)
        {
            var radius = atmosphere.GroundRadius + (ToUnit(Centre(row, MultiScatteringSize), MultiScatteringSize) * atmosphere.Thickness);
            var origin = new Vec3(0, 0, radius);
            for (var column = 0; column < MultiScatteringSize; column++)
            {
                var sunCosZenith = (2.0 * ToUnit(Centre(column, MultiScatteringSize), MultiScatteringSize)) - 1.0;
                var sun = new Vec3(Math.Sqrt(Math.Max(0, 1 - (sunCosZenith * sunCosZenith))), 0, sunCosZenith);
                var secondOrder = default(Vec3);
                var transfer = default(Vec3);
                for (var i = 0; i < DirectionsPerAxis; i++)
                {
                    var theta = 2.0 * Math.PI * (i + 0.5) / DirectionsPerAxis;
                    var cosTheta = DetMath.Cos(theta);
                    var sinTheta = DetMath.Sin(theta);
                    for (var j = 0; j < DirectionsPerAxis; j++)
                    {
                        // Uniform on the sphere: uniform in cos(phi) and in theta.
                        var cosPhi = 1.0 - (2.0 * (j + 0.5) / DirectionsPerAxis);
                        var sinPhi = Math.Sqrt(Math.Max(0, 1 - (cosPhi * cosPhi)));
                        var direction = new Vec3(cosTheta * sinPhi, sinTheta * sinPhi, cosPhi);
                        var ray = new Ray(atmosphere, transmittance, default, origin, direction, sun, MultiScatteringSteps, illuminance: 1, isotropic: true, groundBounce: true);
                        ray.March(out var luminance, out var fraction);
                        secondOrder += luminance;
                        transfer += fraction;
                    }
                }

                // The mean over the sphere (Hillaire's equations 5 and 7), then the geometric series of every order (9, 10).
                secondOrder *= 1.0 / MultiScatteringDirections;
                transfer *= 1.0 / MultiScatteringDirections;
                table[(row * MultiScatteringSize) + column] = new double3(
                    Series(secondOrder.X, transfer.X), Series(secondOrder.Y, transfer.Y), Series(secondOrder.Z, transfer.Z));
            }
        }
    }

    /// <summary>Fills the sky-view table, <see cref="SkyViewWidth"/> × <see cref="SkyViewHeight"/>, in cd/m².</summary>
    /// <param name="atmosphere">The Atmosphere.</param>
    /// <param name="transmittance">Its transmittance table.</param>
    /// <param name="multiScattering">Its multi-scattering table, or empty for single scattering only.</param>
    /// <param name="viewRadius">The viewer's distance from the body's centre, in metres, at least the ground radius.</param>
    /// <param name="sunCosZenith">The cosine of the sun's angle from the viewer's straight up.</param>
    /// <param name="sunIlluminance">The sun's illuminance above the Atmosphere, in lux.</param>
    /// <param name="table">The table to fill.</param>
    /// <exception cref="ArgumentException">A table has the wrong length.</exception>
    public static void SkyView(
        AtmosphereDesc atmosphere,
        ReadOnlySpan<double3> transmittance,
        ReadOnlySpan<double3> multiScattering,
        double viewRadius,
        double sunCosZenith,
        double sunIlluminance,
        Span<double3> table)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        CheckLength(transmittance.Length, TransmittanceWidth * TransmittanceHeight, nameof(transmittance));
        if (!multiScattering.IsEmpty)
        {
            CheckLength(multiScattering.Length, MultiScatteringSize * MultiScatteringSize, nameof(multiScattering));
        }

        CheckLength(table.Length, SkyViewWidth * SkyViewHeight, nameof(table));
        var sun = new Vec3(Math.Sqrt(Math.Max(0, 1 - (sunCosZenith * sunCosZenith))), 0, sunCosZenith);
        for (var row = 0; row < SkyViewHeight; row++)
        {
            for (var column = 0; column < SkyViewWidth; column++)
            {
                var (cosZenith, cosAzimuth) = SkyViewParameters(atmosphere, viewRadius, Centre(column, SkyViewWidth), Centre(row, SkyViewHeight));
                var sinZenith = Math.Sqrt(Math.Max(0, 1 - (cosZenith * cosZenith)));
                var sinAzimuth = Math.Sqrt(Math.Max(0, 1 - (cosAzimuth * cosAzimuth)));
                var direction = new Vec3(sinZenith * cosAzimuth, sinZenith * sinAzimuth, cosZenith);
                var origin = new Vec3(0, 0, viewRadius);
                var luminance = default(Vec3);
                var dense = FromHigh(atmosphere, viewRadius);
                if (EnterAtmosphere(atmosphere, ref origin, direction))
                {
                    var ray = new Ray(atmosphere, transmittance, multiScattering, origin, direction, sun, SkyViewSteps, sunIlluminance, isotropic: false, groundBounce: false);
                    ray.March(out luminance, out _, dense);
                }

                table[(row * SkyViewWidth) + column] = luminance.ToDouble3();
            }
        }
    }

    /// <summary>Fills one aerial-perspective column: what the air between the viewer and each slice adds and lets through.</summary>
    /// <remarks>
    /// <paramref name="direction"/> is in the viewer's local axes: <c>z</c> straight up and the sun in the <c>x</c>–<c>z</c>
    /// half-plane with positive <c>x</c>, as <see cref="SkyView"/> places it. Slice <c>k</c> covers the ray up to
    /// <see cref="AerialPerspectiveSliceDistance"/>; each slice's span marches in <see cref="AerialPerspectiveSteps"/>
    /// equal segments sampled at their middles, continuing the previous slice. A ray that meets the ground stops
    /// there, so deeper slices repeat its last value; air above the top adds nothing. A viewer above the top sees
    /// through empty space until the ray enters.
    /// </remarks>
    /// <param name="atmosphere">The Atmosphere.</param>
    /// <param name="transmittance">Its transmittance table.</param>
    /// <param name="multiScattering">Its multi-scattering table, or empty for single scattering only.</param>
    /// <param name="viewRadius">The viewer's distance from the body's centre, in metres, at least the ground radius.</param>
    /// <param name="direction">The unit view direction in the viewer's local axes.</param>
    /// <param name="sunCosZenith">The cosine of the sun's angle from the viewer's straight up.</param>
    /// <param name="sunIlluminance">The sun's illuminance above the Atmosphere, in lux.</param>
    /// <param name="luminance">Per slice, the luminance scattered towards the viewer, in cd/m².</param>
    /// <param name="transmittanceTo">Per slice, the transmittance from the viewer to the slice.</param>
    /// <exception cref="ArgumentException">A table or slice span has the wrong length.</exception>
    public static void AerialPerspective(
        AtmosphereDesc atmosphere,
        ReadOnlySpan<double3> transmittance,
        ReadOnlySpan<double3> multiScattering,
        double viewRadius,
        double3 direction,
        double sunCosZenith,
        double sunIlluminance,
        Span<double3> luminance,
        Span<double3> transmittanceTo)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        CheckLength(transmittance.Length, TransmittanceWidth * TransmittanceHeight, nameof(transmittance));
        if (!multiScattering.IsEmpty)
        {
            CheckLength(multiScattering.Length, MultiScatteringSize * MultiScatteringSize, nameof(multiScattering));
        }

        CheckLength(luminance.Length, AerialPerspectiveSlices, nameof(luminance));
        CheckLength(transmittanceTo.Length, AerialPerspectiveSlices, nameof(transmittanceTo));
        var sun = new Vec3(Math.Sqrt(Math.Max(0, 1 - (sunCosZenith * sunCosZenith))), 0, sunCosZenith);
        var ray = new Ray(atmosphere, transmittance, multiScattering, new Vec3(0, 0, viewRadius), Vec3.From(direction), sun, AerialPerspectiveSteps, sunIlluminance, isotropic: false, groundBounce: false);
        ray.MarchSlices(luminance, transmittanceTo);
    }

    /// <summary>The distance in metres from the viewer that aerial-perspective slice <paramref name="slice"/> holds: <c>D ((k + 0.5) / 32)²</c>.</summary>
    public static double AerialPerspectiveSliceDistance(int slice)
    {
        var w = (slice + 0.5) / AerialPerspectiveSlices;
        return AerialPerspectiveDistance * w * w;
    }

    /// <summary>The transmittance table's texture coordinates for a point at <paramref name="radius"/> looking up at <paramref name="cosZenith"/>.</summary>
    /// <remarks>A ray below the horizon maps to the horizon's column. The inverse of <see cref="TransmittanceParameters"/>.</remarks>
    public static (double U, double V) TransmittanceCoordinates(AtmosphereDesc atmosphere, double radius, double cosZenith)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        var bottom = atmosphere.GroundRadius;
        var top = atmosphere.TopRadius;
        var horizon = Math.Sqrt((top * top) - (bottom * bottom));
        var rho = Math.Sqrt(Math.Max(0, (radius * radius) - (bottom * bottom)));
        var d = DistanceToSphere(radius, cosZenith, top);
        var dMin = top - radius;
        var dMax = rho + horizon;
        return (FromUnit((d - dMin) / (dMax - dMin), TransmittanceWidth), FromUnit(rho / horizon, TransmittanceHeight));
    }

    /// <summary>The radius and zenith cosine the transmittance table holds at texture coordinates <c>(u, v)</c>.</summary>
    public static (double Radius, double CosZenith) TransmittanceParameters(AtmosphereDesc atmosphere, double u, double v)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        var bottom = atmosphere.GroundRadius;
        var top = atmosphere.TopRadius;
        var horizon = Math.Sqrt((top * top) - (bottom * bottom));
        var rho = horizon * ToUnit(v, TransmittanceHeight);
        var radius = Math.Sqrt((rho * rho) + (bottom * bottom));
        var dMin = top - radius;
        var dMax = rho + horizon;
        var d = dMin + (ToUnit(u, TransmittanceWidth) * (dMax - dMin));
        var cosZenith = d == 0 ? 1.0 : ((horizon * horizon) - (rho * rho) - (d * d)) / (2.0 * radius * d);
        return (radius, Math.Clamp(cosZenith, -1.0, 1.0));
    }

    /// <summary>The multi-scattering table's texture coordinates for an altitude and the sun's zenith cosine there.</summary>
    public static (double U, double V) MultiScatteringCoordinates(AtmosphereDesc atmosphere, double altitude, double sunCosZenith)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        return (FromUnit(Math.Clamp((sunCosZenith * 0.5) + 0.5, 0, 1), MultiScatteringSize),
            FromUnit(Math.Clamp(altitude / atmosphere.Thickness, 0, 1), MultiScatteringSize));
    }

    /// <summary>The sky-view table's texture coordinates for a view direction, seen from <paramref name="viewRadius"/>.</summary>
    /// <param name="atmosphere">The Atmosphere.</param>
    /// <param name="viewRadius">The viewer's distance from the body's centre, in metres.</param>
    /// <param name="viewCosZenith">The cosine of the view direction's angle from straight up.</param>
    /// <param name="cosAzimuthToSun">The cosine of the horizontal angle between the view direction and the sun.</param>
    public static (double U, double V) SkyViewCoordinates(AtmosphereDesc atmosphere, double viewRadius, double viewCosZenith, double cosAzimuthToSun)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        var (beta, zenithHorizonAngle) = Horizon(atmosphere, viewRadius);
        var zenith = Acos(viewCosZenith);
        var y = zenith < zenithHorizonAngle
            ? 0.5 * (1.0 - Math.Sqrt(1.0 - (zenith / zenithHorizonAngle)))
            : 0.5 + (0.5 * Math.Sqrt(Math.Min(1.0, (zenith - zenithHorizonAngle) / beta)));
        var x = Math.Sqrt(Math.Clamp(0.5 - (0.5 * cosAzimuthToSun), 0, 1));
        return (FromUnit(x, SkyViewWidth), FromUnit(y, SkyViewHeight));
    }

    /// <summary>The view direction the sky-view table holds at texture coordinates <c>(u, v)</c>, seen from <paramref name="viewRadius"/>.</summary>
    public static (double ViewCosZenith, double CosAzimuthToSun) SkyViewParameters(AtmosphereDesc atmosphere, double viewRadius, double u, double v)
    {
        ArgumentNullException.ThrowIfNull(atmosphere);
        var (beta, zenithHorizonAngle) = Horizon(atmosphere, viewRadius);
        var y = ToUnit(v, SkyViewHeight);
        double zenith;
        if (y < 0.5)
        {
            var below = 1.0 - (2.0 * y);
            zenith = zenithHorizonAngle * (1.0 - (below * below));
        }
        else
        {
            var coord = (2.0 * y) - 1.0;
            zenith = zenithHorizonAngle + (beta * coord * coord);
        }

        var x = ToUnit(u, SkyViewWidth);
        return (DetMath.Cos(zenith), 1.0 - (2.0 * x * x));
    }

    /// <summary>Samples a transmittance table bilinearly, as a GPU sampler with clamped edges does.</summary>
    public static double3 SampleTransmittance(AtmosphereDesc atmosphere, ReadOnlySpan<double3> table, double radius, double cosZenith)
    {
        var (u, v) = TransmittanceCoordinates(atmosphere, radius, cosZenith);
        return Bilinear(table, TransmittanceWidth, TransmittanceHeight, u, v).ToDouble3();
    }

    /// <summary>Samples a multi-scattering table bilinearly.</summary>
    public static double3 SampleMultiScattering(AtmosphereDesc atmosphere, ReadOnlySpan<double3> table, double altitude, double sunCosZenith)
    {
        var (u, v) = MultiScatteringCoordinates(atmosphere, altitude, sunCosZenith);
        return Bilinear(table, MultiScatteringSize, MultiScatteringSize, u, v).ToDouble3();
    }

    /// <summary>Samples a sky-view table bilinearly, for the view altitude it was built for.</summary>
    public static double3 SampleSkyView(AtmosphereDesc atmosphere, ReadOnlySpan<double3> table, double viewRadius, double viewCosZenith, double cosAzimuthToSun)
    {
        var (u, v) = SkyViewCoordinates(atmosphere, viewRadius, viewCosZenith, cosAzimuthToSun);
        return Bilinear(table, SkyViewWidth, SkyViewHeight, u, v).ToDouble3();
    }

    // Hillaire's equation 9 and 10, guarded for a hand-made Atmosphere dense enough to bounce everything back.
    private static double Series(double secondOrder, double transfer) => secondOrder / (1.0 - Math.Min(transfer, 0.999));

    // The horizon's dip below horizontal (beta) and its zenith angle, pi - beta, seen from radius.
    private static (double Beta, double ZenithHorizonAngle) Horizon(AtmosphereDesc atmosphere, double viewRadius)
    {
        var radius = Math.Max(viewRadius, atmosphere.GroundRadius);
        var toHorizon = Math.Sqrt(Math.Max(0, (radius * radius) - (atmosphere.GroundRadius * atmosphere.GroundRadius)));
        var beta = Acos(toHorizon / radius);
        return (beta, Math.PI - beta);
    }

    // How far a viewer has left the air it looks down on: 0 near the ground, 1 from 0.3 of the air's thickness up. The
    // sky-view march's fine steps then move from the viewer's end to the ground's, where the air is.
    private static double FromHigh(AtmosphereDesc atmosphere, double viewRadius)
    {
        var t = Math.Clamp((((viewRadius - atmosphere.GroundRadius) / atmosphere.Thickness) - 0.15) / 0.15, 0, 1);
        return t * t * (3 - (2 * t));
    }

    // Moves a viewer above the top onto it along the view ray; false if the ray misses the Atmosphere.
    private static bool EnterAtmosphere(AtmosphereDesc atmosphere, ref Vec3 origin, Vec3 direction)
    {
        var radius = origin.Length;
        var top = atmosphere.TopRadius;
        if (radius <= top)
        {
            return true;
        }

        var cosZenith = Vec3.Dot(origin, direction) / radius;
        var discriminant = (radius * radius * ((cosZenith * cosZenith) - 1.0)) + (top * top);
        if (cosZenith >= 0 || discriminant < 0)
        {
            return false;
        }

        origin += direction * ((-radius * cosZenith) - Math.Sqrt(discriminant));
        return true;
    }

    // The distance from radius along a ray of zenith cosine cosZenith to where it leaves a sphere it starts inside.
    private static double DistanceToSphere(double radius, double cosZenith, double sphere) =>
        Math.Max(0, (-radius * cosZenith) + Math.Sqrt(Math.Max(0, (radius * radius * ((cosZenith * cosZenith) - 1.0)) + (sphere * sphere))));

    // Segment s of n along a ray of the given length: ends at length (s / n)², sampled at its middle.
    private static void Segment(double length, int s, int n, out double t, out double dt)
    {
        var start = (double)s / n;
        var end = (double)(s + 1) / n;
        var t0 = length * start * start;
        var t1 = length * end * end;
        t = 0.5 * (t0 + t1);
        dt = t1 - t0;
    }

    // An arc cosine from DetMath, accurate near ±1.
    private static double Acos(double x)
    {
        var clamped = Math.Clamp(x, -1.0, 1.0);
        return 2.0 * DetMath.Atan2(Math.Sqrt(1.0 - clamped), Math.Sqrt(1.0 + clamped));
    }

    private static double Centre(int index, int size) => (index + 0.5) / size;

    private static double FromUnit(double x, int size) => (0.5 / size) + (x * (1.0 - (1.0 / size)));

    private static double ToUnit(double u, int size) => (u - (0.5 / size)) / (1.0 - (1.0 / size));

    private static Vec3 Bilinear(ReadOnlySpan<double3> table, int width, int height, double u, double v)
    {
        CheckLength(table.Length, width * height, nameof(table));
        var x = Math.Clamp((u * width) - 0.5, 0, width - 1);
        var y = Math.Clamp((v * height) - 0.5, 0, height - 1);
        var x0 = (int)Math.Floor(x);
        var y0 = (int)Math.Floor(y);
        var x1 = Math.Min(x0 + 1, width - 1);
        var y1 = Math.Min(y0 + 1, height - 1);
        var fx = x - x0;
        var fy = y - y0;
        var top = (Vec3.From(table[(y0 * width) + x0]) * (1 - fx)) + (Vec3.From(table[(y0 * width) + x1]) * fx);
        var bottom = (Vec3.From(table[(y1 * width) + x0]) * (1 - fx)) + (Vec3.From(table[(y1 * width) + x1]) * fx);
        return (top * (1 - fy)) + (bottom * fy);
    }

    private static void CheckLength(int length, int expected, string name)
    {
        if (length != expected)
        {
            throw new ArgumentException($"The table holds {length} texels but must hold {expected}. Allocate it with the AtmosphereReference size constants.", name);
        }
    }

    // One ray marched through the Atmosphere, as Hillaire's IntegrateScatteredLuminance.
    private readonly ref struct Ray(
        AtmosphereDesc atmosphere,
        ReadOnlySpan<double3> transmittance,
        ReadOnlySpan<double3> multiScattering,
        Vec3 origin,
        Vec3 direction,
        Vec3 sun,
        int steps,
        double illuminance,
        bool isotropic,
        bool groundBounce)
    {
        private readonly ReadOnlySpan<double3> _transmittance = transmittance;
        private readonly ReadOnlySpan<double3> _multiScattering = multiScattering;

        // luminance: light scattered towards the origin. fraction: f_ms's integrand, the scattering seen along the ray.
        // dense: how far a ray to the ground takes its fine steps at the ground's end and not at its start (FromHigh).
        public void March(out Vec3 luminance, out Vec3 fraction, double dense = 0)
        {
            luminance = default;
            fraction = default;
            var radius = origin.Length;
            var cosZenith = Vec3.Dot(origin, direction) / radius;
            var bottom = atmosphere.GroundRadius;
            var groundDiscriminant = (radius * radius * ((cosZenith * cosZenith) - 1.0)) + (bottom * bottom);
            var hitsGround = cosZenith < 0 && groundDiscriminant >= 0;
            var length = hitsGround
                ? Math.Max(0, (-radius * cosZenith) - Math.Sqrt(groundDiscriminant))
                : DistanceToSphere(radius, cosZenith, atmosphere.TopRadius);

            var cosTheta = Vec3.Dot(sun, direction);
            var rayleighPhase = 3.0 / (16.0 * Math.PI) * (1.0 + (cosTheta * cosTheta));
            var miePhase = CornetteShanks(atmosphere.MiePhaseG, cosTheta);
            var throughput = new Vec3(1, 1, 1);
            for (var s = 0; s < steps; s++)
            {
                Segment(length, s, steps, out var t, out var dt);
                if (dense > 0 && hitsGround)
                {
                    Segment(length, steps - 1 - s, steps, out var back, out var backStep);
                    t += (length - back - t) * dense;
                    dt += (backStep - dt) * dense;
                }

                Scatter(t, dt, rayleighPhase, miePhase, ref throughput, ref luminance, ref fraction);
            }

            if (groundBounce && hitsGround)
            {
                // Sunlight reaching the ground, reflected evenly (Lambert) towards the origin.
                var point = origin + (direction * length);
                var pointRadius = point.Length;
                var sunCosZenith = Vec3.Dot(point, sun) / pointRadius;
                var lit = Vec3.From(SampleTransmittance(atmosphere, _transmittance, pointRadius, sunCosZenith)) * (Math.Max(0, sunCosZenith) * illuminance / Math.PI);
                luminance += throughput * lit * Vec3.From(atmosphere.GroundAlbedo);
            }
        }

        // Slice k of the aerial-perspective column: the ray to AerialPerspectiveSliceDistance(k), marched on from slice k - 1.
        public void MarchSlices(Span<double3> luminance, Span<double3> transmittanceTo)
        {
            var radius = origin.Length;
            var cosZenith = Vec3.Dot(origin, direction) / radius;
            var bottom = atmosphere.GroundRadius;
            var groundDiscriminant = (radius * radius * ((cosZenith * cosZenith) - 1.0)) + (bottom * bottom);
            var ground = cosZenith < 0 && groundDiscriminant >= 0
                ? Math.Max(0, (-radius * cosZenith) - Math.Sqrt(groundDiscriminant))
                : double.PositiveInfinity;
            var cosTheta = Vec3.Dot(sun, direction);
            var rayleighPhase = 3.0 / (16.0 * Math.PI) * (1.0 + (cosTheta * cosTheta));
            var miePhase = CornetteShanks(atmosphere.MiePhaseG, cosTheta);
            var throughput = new Vec3(1, 1, 1);
            var scattered = default(Vec3);
            var fraction = default(Vec3);
            var start = 0.0;
            for (var k = 0; k < luminance.Length; k++)
            {
                var end = Math.Min(AerialPerspectiveSliceDistance(k), ground);
                var dt = (end - start) / steps;
                for (var s = 0; s < steps && dt > 0; s++)
                {
                    // Above the top only for a viewer outside it: empty space.
                    var t = start + ((s + 0.5) * dt);
                    if ((origin + (direction * t)).Length <= atmosphere.TopRadius)
                    {
                        Scatter(t, dt, rayleighPhase, miePhase, ref throughput, ref scattered, ref fraction);
                    }
                }

                start = Math.Max(start, end);
                luminance[k] = scattered.ToDouble3();
                transmittanceTo[k] = throughput.ToDouble3();
            }
        }

        // One segment of length dt centred t along the ray: its in-scattering, seen through what came before.
        private void Scatter(double t, double dt, double rayleighPhase, double miePhase, ref Vec3 throughput, ref Vec3 luminance, ref Vec3 fraction)
        {
            var bottom = atmosphere.GroundRadius;
            var point = origin + (direction * t);
            var pointRadius = point.Length;
            var medium = Medium.At(atmosphere, pointRadius - bottom);
            var segment = Vec3.Exp(medium.Extinction * -dt);
            var sunCosZenith = Vec3.Dot(point, sun) / pointRadius;
            var phaseTimesScattering = isotropic
                ? medium.Scattering * IsotropicPhase
                : (medium.Rayleigh * rayleighPhase) + (medium.Mie * miePhase);
            var direct = InShadow(pointRadius, sunCosZenith)
                ? default
                : Vec3.From(SampleTransmittance(atmosphere, _transmittance, pointRadius, sunCosZenith)) * phaseTimesScattering;
            var multiple = _multiScattering.IsEmpty
                ? default
                : Vec3.From(SampleMultiScattering(atmosphere, _multiScattering, pointRadius - bottom, sunCosZenith)) * medium.Scattering;
            var source = (direct + multiple) * illuminance;
            luminance += throughput * Vec3.OverSegment(source, medium.Extinction, segment, dt);
            fraction += throughput * Vec3.OverSegment(medium.Scattering, medium.Extinction, segment, dt);
            throughput *= segment;
        }

        // The body's shadow: the sun ray meets the ground sphere.
        private bool InShadow(double radius, double sunCosZenith) =>
            sunCosZenith < 0 && ((radius * radius * ((sunCosZenith * sunCosZenith) - 1.0)) + (atmosphere.GroundRadius * atmosphere.GroundRadius)) >= 0;

        private static double CornetteShanks(double g, double cosTheta)
        {
            var g2 = g * g;
            var k = 3.0 / (8.0 * Math.PI) * (1.0 - g2) / (2.0 + g2);
            var denominator = 1.0 + g2 - (2.0 * g * cosTheta);
            return k * (1.0 + (cosTheta * cosTheta)) / (denominator * Math.Sqrt(denominator));
        }
    }

    // The medium at one altitude: Rayleigh and Mie scattering, and the extinction of every species.
    private readonly struct Medium
    {
        public readonly Vec3 Rayleigh;
        public readonly Vec3 Mie;
        public readonly Vec3 Scattering;
        public readonly Vec3 Extinction;

        private Medium(Vec3 rayleigh, Vec3 mie, Vec3 extinction)
        {
            Rayleigh = rayleigh;
            Mie = mie;
            Scattering = rayleigh + mie;
            Extinction = extinction;
        }

        public static Medium At(AtmosphereDesc atmosphere, double altitude)
        {
            var height = Math.Max(0, altitude);
            var rayleighDensity = DetMath.Exp(-height / atmosphere.RayleighScaleHeight);
            var mieDensity = DetMath.Exp(-height / atmosphere.MieScaleHeight);
            var absorberDensity = atmosphere.AbsorberLayer.Density(height);
            var rayleigh = Vec3.From(atmosphere.RayleighScattering) * rayleighDensity;
            var mie = Vec3.From(atmosphere.MieScattering) * mieDensity;
            var extinction = rayleigh + mie + (Vec3.From(atmosphere.MieAbsorption) * mieDensity) + (Vec3.From(atmosphere.AbsorberAbsorption) * absorberDensity);
            return new Medium(rayleigh, mie, extinction);
        }
    }

    // Three doubles with plain, deterministic arithmetic: no SIMD, no fused multiply-add, a fixed order.
    private readonly struct Vec3(double x, double y, double z)
    {
        public readonly double X = x;
        public readonly double Y = y;
        public readonly double Z = z;

        public double Length => Math.Sqrt((X * X) + (Y * Y) + (Z * Z));

        public static Vec3 From(double3 value) => new(value.X, value.Y, value.Z);

        public static double Dot(Vec3 a, Vec3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

        public static Vec3 Exp(Vec3 value) => new(DetMath.Exp(value.X), DetMath.Exp(value.Y), DetMath.Exp(value.Z));

        // The integral over a segment of constant medium of source x transmittance: (S - S T) / extinction (Hillaire 2015).
        public static Vec3 OverSegment(Vec3 source, Vec3 extinction, Vec3 segment, double dt) => new(
            Over(source.X, extinction.X, segment.X, dt), Over(source.Y, extinction.Y, segment.Y, dt), Over(source.Z, extinction.Z, segment.Z, dt));

        public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static Vec3 operator *(Vec3 a, Vec3 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);

        public static Vec3 operator *(Vec3 a, double b) => new(a.X * b, a.Y * b, a.Z * b);

        public double3 ToDouble3() => new(X, Y, Z);

        private static double Over(double source, double extinction, double segment, double dt) =>
            extinction > 0 ? (source - (source * segment)) / extinction : source * dt;
    }
}
