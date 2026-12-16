using Brutal.Numerics;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Galaxy;

namespace CaelithasEngine.Rendering.Atmospheres;

/// <summary>The sun disc, the moon, the stars and the galaxy glow drawn over an Atmosphere's sky.</summary>
/// <remarks>
/// <para>
/// Reach it through <see cref="Renderer.SkyObjects"/>. While an Atmosphere and a View exist, the <c>sky objects</c> pass
/// draws, after the sky, where no surface was drawn: the sun disc in <see cref="Renderer.Light"/>'s direction with the
/// nearest Atmosphere's <see cref="AtmosphereInstance.SunIlluminance"/>, <see cref="Moon"/>, and the Sky Objects given
/// to <see cref="SetStars"/>. Each is light in lux or cd/m² times <see cref="Brightness"/>, dimmed by the Atmosphere's
/// transmittance along the view ray and pre-exposed with <see cref="Renderer.Exposure"/>, so exposure and HDR work on
/// it as on the rest of the scene (docs/design/atmosphere-and-sky.md, "Sky Objects").
/// </para>
/// <para>
/// Owned by the main thread. The renderer never runs a <see cref="GalaxySky"/> query, and neither should the main
/// thread: a query from a new place costs a jump, about 10 ms. A worker owns the <see cref="GalaxySky"/> and queries
/// when the observer has moved far enough to change the sky (light-years, so never while on a planet), into one of two
/// output buffers it owns. It sends the filled buffer to the main thread through a queue; the main thread passes it to
/// <see cref="SetStars"/>, which copies it, and sends the buffer back. Once the buffers have grown, nothing allocates.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // On the worker that owns the sky:
/// var counts = sky.Query(observerInGalaxy, buffer);
/// filled.Enqueue((buffer, counts.Glow + counts.Stars));
///
/// // On the main thread, before the Frame:
/// if (filled.TryDequeue(out var result))
/// {
///     renderer.SkyObjects.SetStars(result.Buffer.AsSpan(0, result.Length), galaxyFrame);
///     free.Enqueue(result.Buffer);
/// }
///
/// renderer.SkyObjects.Moon = new SkyMoon(bodyFixed, moonDirection, moonSemiDiameter);
/// </code>
/// </example>
public sealed class SkyObjects
{
    /// <summary>The smallest <see cref="SunAngularRadius"/>, 1e-9 rad.</summary>
    public const double MinSunAngularRadius = 1e-9;

    // Glow luminance is stored in units of 1e-4 cd/m², so FP16 keeps a faint band's precision.
    internal const float GlowUnit = 1e-4f;

    private double _sunAngularRadius = SkyObjectLight.SunAngularRadius;
    private SkyMoon? _moon;
    private SkyBrightness _brightness = SkyBrightness.Physical;
    private double _twinkle = SkyObjectLight.DefaultTwinkle;
    private SkyObject[] _stars = [];
    private readonly Half[] _glow = new Half[GalaxySky.GlowTileCount * 4];

    internal SkyObjects()
    {
    }

    /// <summary>The sun disc's angular radius, in radians: our sun's from Earth, 16′, by default.</summary>
    /// <remarks>Rails draw a sun only within 1,000 AU, where ours is 4.6e-6 rad; below <see cref="MinSunAngularRadius"/> the disc's light would overflow float.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from <see cref="MinSunAngularRadius"/> to π/4.</exception>
    public double SunAngularRadius
    {
        get => _sunAngularRadius;
        set
        {
            if (!(value >= MinSunAngularRadius && value <= Math.PI / 4))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, $"The sun's angular radius is in radians, from {MinSunAngularRadius} to π/4.");
            }

            _sunAngularRadius = value;
        }
    }

    /// <summary>The home body's moon, or null for none.</summary>
    /// <exception cref="ArgumentException">A value is out of range: see <see cref="SkyMoon"/>.</exception>
    public SkyMoon? Moon
    {
        get => _moon;
        set
        {
            if (value is { } moon)
            {
                moon.Validate();
            }

            _moon = value;
        }
    }

    /// <summary>Multipliers on the physical moonlight, starlight and galaxy glow (ADR 0023); 1 is physical.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A multiplier is negative or not finite.</exception>
    public SkyBrightness Brightness
    {
        get => _brightness;
        set
        {
            value.Validate();
            _brightness = value;
        }
    }

    /// <summary>How strongly stars twinkle, 0 (off) to 1: the scintillation amplitude at the zenith, which grows towards the horizon.</summary>
    /// <remarks>Set it to 0 when the player asks for reduced motion: twinkling is motion the game adds (docs/research/sky-objects.md).</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not between 0 and 1.</exception>
    public double Twinkle
    {
        get => _twinkle;
        set
        {
            if (!(value >= 0 && value <= 1))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Twinkle runs from 0 (off) to 1.");
            }

            _twinkle = value;
        }
    }

    /// <summary>The stars drawn, from the last <see cref="SetStars"/>.</summary>
    public int StarCount { get; private set; }

    /// <summary>The Reference Frame whose axes are the Galaxy's, as <see cref="SetStars"/> named it.</summary>
    public FrameId GalaxyFrame { get; private set; }

    // Counts SetStars calls: the GPU copies are refreshed when it differs from theirs.
    internal int Version { get; private set; }

    internal ReadOnlySpan<SkyObject> Stars => _stars.AsSpan(0, StarCount);

    // The glow cube map, RGBA16F per Glow Tile in Vulkan's face order, in GlowUnit cd/m² before multipliers.
    internal ReadOnlySpan<Half> Glow => _glow;

    /// <summary>Draws the sky of a <see cref="GalaxySky.Query(in UniversePosition, Span{SkyObject})"/>: its Glow Tiles and its stars.</summary>
    /// <remarks>
    /// Copies <paramref name="sky"/>, so its buffer can go back to the worker that queried it; the GPU gets it at the
    /// next Frame. Call it when the query's output changes, not per Frame: a copy costs about 0.1 ms for the physical
    /// sky's 11,000 Sky Objects. It allocates only the first time a sky holds more stars than any before.
    /// </remarks>
    /// <param name="sky">The query's output: <see cref="GalaxySky.GlowTileCount"/> Glow Tiles in order, then the stars.</param>
    /// <param name="galaxy">The Reference Frame whose axes the directions are in: the Galaxy frame.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="sky"/> does not start with exactly <see cref="GalaxySky.GlowTileCount"/> Glow Tiles followed by
    /// stars only, a star's log flux is not finite, or a colour is past <see cref="BlackbodyColour.Count"/>.
    /// </exception>
    public void SetStars(ReadOnlySpan<SkyObject> sky, FrameId galaxy)
    {
        var tiles = GalaxySky.GlowTileCount;
        if (sky.Length < tiles)
        {
            throw new ArgumentException($"A sky starts with its {tiles} Glow Tiles; this one has {sky.Length} Sky Objects. Pass the query's output.", nameof(sky));
        }

        for (var i = 0; i < sky.Length; i++)
        {
            var item = sky[i];
            if ((item.Kind == SkyObjectKind.Glow) != (i < tiles))
            {
                throw new ArgumentException(
                    $"Sky Object {i} is a {item.Kind}: a sky holds its {tiles} Glow Tiles first, then stars only. Pass the query's output.", nameof(sky));
            }

            if (item.Colour >= BlackbodyColour.Count || (i >= tiles && !Half.IsFinite(item.LogFlux)))
            {
                throw new ArgumentException(
                    $"Sky Object {i} has colour {item.Colour} and log flux {item.LogFlux}: colours run below {BlackbodyColour.Count} and a star's flux is finite.", nameof(sky));
            }
        }

        var colours = BlackbodyColour.Table;
        for (var i = 0; i < tiles; i++)
        {
            var flux = Math.Pow(10, (double)sky[i].LogFlux);
            var luminance = double.IsFinite(flux) ? flux / GalaxySky.GlowTileSolidAngle(i) / GlowUnit : 0;
            var colour = sky[i].Colour * 3;
            _glow[(i * 4) + 0] = ToHalf(luminance * colours[colour]);
            _glow[(i * 4) + 1] = ToHalf(luminance * colours[colour + 1]);
            _glow[(i * 4) + 2] = ToHalf(luminance * colours[colour + 2]);
            _glow[(i * 4) + 3] = (Half)1;
        }

        var stars = sky[tiles..];
        if (_stars.Length < stars.Length)
        {
            _stars = new SkyObject[stars.Length];
        }

        stars.CopyTo(_stars);
        StarCount = stars.Length;
        GalaxyFrame = galaxy;
        Version++;
    }

    // A glow beyond FP16, over 6.55 cd/m² (a GlowStrength near 1e4), holds at its largest value instead of infinity.
    private static Half ToHalf(double value) => (Half)Math.Min(value, (double)Half.MaxValue);

    /// <summary>Removes the stars and the galaxy glow.</summary>
    public void ClearStars()
    {
        Array.Clear(_glow);
        StarCount = 0;
        Version++;
    }
}

/// <summary>A moon in the sky: where it is, how big it looks, and what it reflects.</summary>
/// <remarks>
/// <para>
/// Its phase follows from where it stands against the sun (<see cref="Renderer.Light"/>), as ADR 0023 asks: the disc
/// is a sphere lit from the sun's direction. Take the direction and size from the Rails, such as
/// <c>HomeSky.At(SkyBody.Moon, point, time)</c>. Its light is
/// <see cref="SkyObjectLight.MoonIlluminance"/>, <c>E = E_sun · p · (R/d)² · Φ(α)</c>, times
/// <see cref="SkyBrightness.Moonlight"/>; a 5° moon reflects about 92 times the light of ours, and the multiplier is
/// where a game chooses how much of that to keep.
/// </para>
/// <para>
/// Earthshine, sunlight the home body reflects onto the moon's night side, needs <see cref="HomeAngularRadius"/>: the
/// home body's angular radius seen from the moon, <c>asin(R_home / d)</c>. At 0 there is none.
/// </para>
/// </remarks>
/// <param name="Frame">The Reference Frame whose axes <paramref name="Direction"/> is in; the default frame means each camera's own.</param>
/// <param name="Direction">From the observer to the moon's centre; any length but zero.</param>
/// <param name="AngularRadius">The disc's angular radius, in radians, above 0 and at most π/4: <c>asin(R / d)</c>.</param>
public readonly record struct SkyMoon(FrameId Frame, double3 Direction, double AngularRadius)
{
    /// <summary>The moon's geometric albedo: <see cref="SkyObjectLight.LunarAlbedo"/>, our moon's, by default.</summary>
    public double Albedo { get; init; } = SkyObjectLight.LunarAlbedo;

    /// <summary>The home body's angular radius seen from the moon, in radians: <c>asin(R_home / d)</c>; 0 for no earthshine.</summary>
    public double HomeAngularRadius { get; init; }

    /// <summary>The home body's geometric albedo, for earthshine: <see cref="SkyObjectLight.EarthAlbedo"/> by default.</summary>
    public double HomeAlbedo { get; init; } = SkyObjectLight.EarthAlbedo;

    internal void Validate()
    {
        var length = Math.Sqrt(double3.Dot(Direction, Direction));
        if (!(length > 0) || !double.IsFinite(length) || !(AngularRadius > 0 && AngularRadius <= Math.PI / 4) ||
            !(HomeAngularRadius >= 0 && HomeAngularRadius <= Math.PI / 2) || !(Albedo >= 0 && Albedo <= 1) || !(HomeAlbedo >= 0 && HomeAlbedo <= 1))
        {
            throw new ArgumentException(
                "A moon needs a finite direction that is not zero, an angular radius above 0 and at most π/4, a home angular radius from 0 to π/2, " +
                "and albedos from 0 to 1.",
                "value");
        }
    }
}

/// <summary>Multipliers on the physical light of the moon, the stars and the galaxy glow (ADR 0023); 1 is physical.</summary>
/// <remarks>
/// The light stays in lux and cd/m², scaled, so exposure and HDR keep working. <see cref="GalaxyGlow"/> multiplies the
/// glow a query wrote, which <see cref="SkyParameters.GlowStrength"/> may already have scaled; this one costs nothing
/// to change per Frame. <c>default(SkyBrightness)</c> has every multiplier at 0, <see cref="Airglow"/> too: no moon,
/// stars, glow or night floor. Start from <see cref="Physical"/> or the constructor instead.
/// </remarks>
/// <param name="Moonlight">On the moon's disc, sunlit and earthshine alike, and on its light on surfaces; at 0 the moon is
/// not drawn, hides nothing and lights nothing.</param>
/// <param name="Starlight">On every star.</param>
/// <param name="GalaxyGlow">On the Glow Tiles.</param>
public readonly record struct SkyBrightness(double Moonlight, double Starlight, double GalaxyGlow)
{
    /// <summary>Physical light: every multiplier 1.</summary>
    public static SkyBrightness Physical => new(1, 1, 1);

    /// <summary>
    /// On the night's isotropic floor: airglow and unresolved starlight, 0.002 lux on level ground under a clear
    /// moonless sky, which lights every surface as sky ambient does. 1 from the constructor, 0 in <c>default</c>.
    /// </summary>
    public double Airglow { get; init; } = 1;

    internal void Validate()
    {
        if (!Valid(Moonlight) || !Valid(Starlight) || !Valid(GalaxyGlow) || !Valid(Airglow))
        {
            throw new ArgumentOutOfRangeException(nameof(SkyObjects.Brightness), this, "Brightness multipliers are finite and zero or more.");
        }
    }

    private static bool Valid(double value) => value >= 0 && double.IsFinite(value);
}
