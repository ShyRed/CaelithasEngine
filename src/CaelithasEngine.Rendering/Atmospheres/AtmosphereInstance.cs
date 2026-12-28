using CaelithasEngine.Procedural.Clouds;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Rendering.Atmospheres;

/// <summary>An Orbital Body's Atmosphere placed in the renderer: its description, its centre and the sunlight it scatters.</summary>
/// <remarks>
/// <para>
/// Create one with <see cref="Renderer.AddAtmosphere"/>. Its transmittance and multi-scattering tables are built on the
/// GPU when it is added and again only when <see cref="Description"/> changes, and every View that uses it shares them.
/// Each View draws the sky of the Atmosphere whose centre is nearest its camera: a sky-view table and aerial-perspective
/// froxels for that View, then the sky where nothing was drawn and the haze over what was
/// (docs/design/atmosphere-and-sky.md).
/// </para>
/// <para>
/// The sun shines from <see cref="Renderer.Light"/>'s direction with <see cref="SunIlluminance"/>. In a View with an
/// Atmosphere, meshes are lit by that sunlight after the Atmosphere's transmittance at the camera, pre-exposed with
/// <see cref="Renderer.Exposure"/>, instead of the light's own colour. Owned by the main thread.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var sky = renderer.AddAtmosphere(AtmosphereDesc.Earth, new UniversePosition(zone, new double3(0, -AtmosphereDesc.Earth.GroundRadius, 0)));
/// renderer.Light = new DirectionalLight(zone, new double3(1, 0.05, 0), new float3(1), 0.2f);   // the sun just up
/// renderer.Exposure = new Exposure(12);
/// </code>
/// </example>
public sealed class AtmosphereInstance
{
    private AtmosphereDesc _description;
    private double _sunIlluminance = 128_000;
    private CloudRecipe? _clouds;
    private MistLayer? _mist;

    internal AtmosphereInstance(AtmosphereDesc description, UniversePosition centre)
    {
        _description = Checked(description);
        Centre = centre;
    }

    /// <summary>The Atmosphere's physical description, such as an <c>IAtmosphere.Desc</c>; setting it rebuilds the body's tables.</summary>
    /// <exception cref="ArgumentException">
    /// A radius, scale height or layer width is not positive and finite, the top is not above the ground, a scattering or
    /// absorption coefficient or the ground albedo is negative or not finite, or the Mie phase g is not between -1 and 1.
    /// </exception>
    public AtmosphereDesc Description
    {
        get => _description;
        set
        {
            _description = Checked(value);
            Version++;
        }
    }

    /// <summary>The body's centre; the Atmosphere is a shell around it.</summary>
    public UniversePosition Centre { get; set; }

    /// <summary>The sun's illuminance at the body, above its Atmosphere, in lux; 128,000 (our sun at Earth) by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or not finite.</exception>
    public double SunIlluminance
    {
        get => _sunIlluminance;
        set
        {
            if (!(value >= 0) || !double.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The sun's illuminance is in lux, zero or more.");
            }

            _sunIlluminance = value;
        }
    }

    /// <summary>The body's low cloud layer, or null (the default) for a clear sky.</summary>
    /// <remarks>
    /// Drawn as <see cref="RenderingSettings.Clouds"/> says, from the same Recipe: a volumetric layer at
    /// <see cref="CloudQuality.High"/>, a cheap flat one at <see cref="CloudQuality.Flat"/>, none at
    /// <see cref="CloudQuality.Off"/>. Either has its own history and lies behind every surface and inside the Aerial
    /// Perspective (docs/design/clouds-and-weather-look.md). The noise volumes follow the <see cref="CloudRecipe.Seed"/> of
    /// the first View that draws clouds and are baked again on the GPU when it changes; any other change shows from the next
    /// Frame. A change restarts the clouds' history. The flat layer also bakes one field from that first View's Recipe,
    /// again on every change: bodies seen at once share its <see cref="CloudRecipe.Coverage"/> and
    /// <see cref="CloudRecipe.Type"/>, and a Recipe that changes each Frame pays the bake each Frame.
    /// </remarks>
    public CloudRecipe? Clouds
    {
        get => _clouds;
        set
        {
            if (value != _clouds)
            {
                _clouds = value;
                CloudsVersion++;
            }
        }
    }

    /// <summary>A layer of mist over the ground, or null (the default) for none; drawn as <see cref="RenderingSettings.Mist"/> says.</summary>
    /// <remarks>Changing it costs nothing, so weather may move it every Frame.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">A scattering is not 0 to 1, the depth is not positive, or a value is not finite.</exception>
    public MistLayer? Mist
    {
        get => _mist;
        set
        {
            if (value is { } mist && (!(mist.Scattering is >= 0 and <= 1) || !(mist.UnderCanopy is >= 0 and <= 1) || !Positive(mist.Depth) || !double.IsFinite(mist.Altitude)))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Mist scatters 0 to 1 a metre, over a positive depth in metres, from a finite altitude.");
            }

            _mist = value;
        }
    }

    // Counts cloud changes: the clouds' history restarts when it differs from the last Frame's.
    internal int CloudsVersion { get; private set; }

    // Counts description changes; the tables are rebuilt when it differs from the version they were built from.
    internal int Version { get; private set; }

    // The body's GPU tables while the renderer draws it.
    internal AtmospherePass.BodyTables? Tables { get; set; }

    private static AtmosphereDesc Checked(AtmosphereDesc description)
    {
        ArgumentNullException.ThrowIfNull(description);
        var radiiPositive = description.GroundRadius > 0 && double.IsFinite(description.TopRadius) && description.TopRadius > description.GroundRadius;
        var heightsPositive = Positive(description.RayleighScaleHeight) && Positive(description.MieScaleHeight) &&
            Positive(description.AbsorberLayer.HalfWidth) && double.IsFinite(description.AbsorberLayer.PeakAltitude);
        var coefficientsValid = NonNegative(description.RayleighScattering) && NonNegative(description.MieScattering) &&
            NonNegative(description.MieAbsorption) && NonNegative(description.AbsorberAbsorption) && NonNegative(description.GroundAlbedo) &&
            description.MiePhaseG > -1 && description.MiePhaseG < 1;
        if (!radiiPositive || !heightsPositive || !coefficientsValid)
        {
            throw new ArgumentException(
                "An Atmosphere needs a positive ground radius below its top radius, positive finite scale heights and absorber layer width, " +
                "finite coefficients and ground albedo of zero or more, and a Mie phase g between -1 and 1. " +
                "The Atmosphere Generator's clamps keep a generated one in range.",
                nameof(description));
        }

        return description;
    }

    private static bool Positive(double value) => value > 0 && double.IsFinite(value);

    private static bool NonNegative(Brutal.Numerics.double3 value) =>
        value.X >= 0 && value.Y >= 0 && value.Z >= 0 && double.IsFinite(value.X) && double.IsFinite(value.Y) && double.IsFinite(value.Z);
}
