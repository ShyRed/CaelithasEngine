using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Procedural.Atmospheres;

/// <summary>The input of the reference Atmosphere tables: an Atmosphere, a viewer's altitude, and the sun as that viewer sees it.</summary>
/// <param name="Atmosphere">The Atmosphere, such as an Atmosphere Generator's output.</param>
/// <param name="ViewAltitude">The viewer's height above the ground, in metres; below 0 counts as 0. Must be finite.</param>
/// <param name="SunCosZenith">The cosine of the sun's angle from the viewer's straight up: 1 overhead, 0 on the horizon; clamped to [-1, 1]. Must not be NaN.</param>
/// <param name="SunIlluminance">The sun's illuminance above the Atmosphere, in lux (Earth's Sun: about 128,000). Must be finite and not negative.</param>
public readonly record struct AtmosphereTablesRecipe(AtmosphereDesc Atmosphere, double ViewAltitude, double SunCosZenith, double SunIlluminance) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        ArgumentNullException.ThrowIfNull(Atmosphere);
        RecipeValues.Write(ref writer, Atmosphere);
        writer.Write(ViewAltitude);
        writer.Write(SunCosZenith);
        writer.Write(SunIlluminance);
    }
}

/// <summary>Builds the reference Atmosphere tables with <see cref="AtmosphereReference"/>: the oracle for the GPU tables, and their Golden Tests.</summary>
/// <remarks>Allocates the three tables (about 0.6 MiB) and takes a few hundred milliseconds; never per frame.</remarks>
/// <example>
/// <code>
/// var tables = new AtmosphereTablesGenerator().Generate(
///     new AtmosphereTablesRecipe(AtmosphereDesc.Earth, ViewAltitude: 2, SunCosZenith: 0.5, SunIlluminance: 128_000), context);
/// double3 zenith = tables.SkyLuminance(viewCosZenith: 1, cosAzimuthToSun: 0);   // cd/m²
/// </code>
/// </example>
[VisualOutput]
public sealed class AtmosphereTablesGenerator : Generator<AtmosphereTablesRecipe, AtmosphereTables>
{
    /// <inheritdoc/>
    public override string Id => "atmosphere-tables";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    /// <remarks>1: from high up the sky-view march takes its fine steps near the ground.</remarks>
    public override int LookRevision => 1;

    /// <inheritdoc/>
    public override AtmosphereTables Generate(in AtmosphereTablesRecipe recipe, in GenContext context)
    {
        var atmosphere = recipe.Atmosphere ?? throw new ArgumentException("The Recipe has no Atmosphere. Pass an AtmosphereDesc, such as AtmosphereDesc.Earth.", nameof(recipe));
        if (!double.IsFinite(recipe.ViewAltitude))
        {
            throw new ArgumentException($"ViewAltitude is {recipe.ViewAltitude}. Pass a finite height above the ground, in metres.", nameof(recipe));
        }

        if (double.IsNaN(recipe.SunCosZenith))
        {
            throw new ArgumentException("SunCosZenith is NaN. Pass the cosine of the sun's angle from straight up, between -1 and 1.", nameof(recipe));
        }

        if (!double.IsFinite(recipe.SunIlluminance) || recipe.SunIlluminance < 0)
        {
            throw new ArgumentException($"SunIlluminance is {recipe.SunIlluminance}. Pass a finite illuminance of 0 lux or more.", nameof(recipe));
        }

        var viewAltitude = Math.Max(0, recipe.ViewAltitude);
        var sunCosZenith = Math.Clamp(recipe.SunCosZenith, -1, 1);
        var transmittance = new double3[AtmosphereReference.TransmittanceWidth * AtmosphereReference.TransmittanceHeight];
        var multiScattering = new double3[AtmosphereReference.MultiScatteringSize * AtmosphereReference.MultiScatteringSize];
        var skyView = new double3[AtmosphereReference.SkyViewWidth * AtmosphereReference.SkyViewHeight];

        AtmosphereReference.Transmittance(atmosphere, transmittance);
        context.ThrowIfCancelled();
        AtmosphereReference.MultiScattering(atmosphere, transmittance, multiScattering);
        context.ThrowIfCancelled();
        AtmosphereReference.SkyView(
            atmosphere, transmittance, multiScattering, atmosphere.GroundRadius + viewAltitude, sunCosZenith, recipe.SunIlluminance, skyView);
        return new AtmosphereTables(atmosphere, viewAltitude, transmittance, multiScattering, skyView);
    }
}

/// <summary>The reference Atmosphere tables for one viewer: transmittance, multi-scattering and sky-view, in double precision.</summary>
/// <remarks>Layouts, units and parametrisations: <see cref="AtmosphereReference"/>. Immutable and thread-safe.</remarks>
[VisualOutput]
public sealed class AtmosphereTables
{
    private readonly double3[] _transmittance;
    private readonly double3[] _multiScattering;
    private readonly double3[] _skyView;

    internal AtmosphereTables(AtmosphereDesc atmosphere, double viewAltitude, double3[] transmittance, double3[] multiScattering, double3[] skyView)
    {
        Atmosphere = atmosphere;
        ViewAltitude = viewAltitude;
        _transmittance = transmittance;
        _multiScattering = multiScattering;
        _skyView = skyView;
    }

    /// <summary>The Atmosphere the tables describe.</summary>
    public AtmosphereDesc Atmosphere { get; }

    /// <summary>The viewer's altitude the sky-view table was built for, in metres.</summary>
    public double ViewAltitude { get; }

    /// <summary>The transmittance table, unitless.</summary>
    public ReadOnlySpan<double3> Transmittance => _transmittance;

    /// <summary>The multi-scattering table <c>Psi_ms</c>: luminance per illuminance, cd/m² per lux (1/sr), multiplied by <c>σs</c> where used.</summary>
    public ReadOnlySpan<double3> MultiScattering => _multiScattering;

    /// <summary>The sky-view table, cd/m².</summary>
    public ReadOnlySpan<double3> SkyView => _skyView;

    /// <summary>The transmittance from <paramref name="altitude"/> metres up to space along a ray of zenith cosine <paramref name="cosZenith"/>.</summary>
    /// <remarks>Times the sun's illuminance above the Atmosphere, the sunlight arriving there in lux; times a Sky Object's luminance, its extinction.</remarks>
    public double3 TransmittanceToTop(double altitude, double cosZenith) =>
        AtmosphereReference.SampleTransmittance(Atmosphere, _transmittance, Atmosphere.GroundRadius + altitude, cosZenith);

    /// <summary>The multi-scattered light <c>Psi_ms</c> at <paramref name="altitude"/> metres, per lux, for the sun at zenith cosine <paramref name="sunCosZenith"/> there.</summary>
    public double3 MultiScatteringAt(double altitude, double sunCosZenith) =>
        AtmosphereReference.SampleMultiScattering(Atmosphere, _multiScattering, altitude, sunCosZenith);

    /// <summary>The sky's luminance in cd/m² in one direction, seen from <see cref="ViewAltitude"/>, without the sun disc.</summary>
    /// <param name="viewCosZenith">The cosine of the direction's angle from straight up.</param>
    /// <param name="cosAzimuthToSun">The cosine of the horizontal angle between the direction and the sun.</param>
    public double3 SkyLuminance(double viewCosZenith, double cosAzimuthToSun) =>
        AtmosphereReference.SampleSkyView(Atmosphere, _skyView, Atmosphere.GroundRadius + ViewAltitude, viewCosZenith, cosAzimuthToSun);
}
