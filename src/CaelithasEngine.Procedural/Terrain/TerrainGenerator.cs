using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>Makes a <see cref="TerrainSurface"/> from a <see cref="TerrainRecipe"/>.</summary>
/// <remarks>
/// Generating is cheap: it checks the Recipe and lays out each octave's noise field. The Surface Chunks come later, one
/// Node at a time, from <see cref="TerrainSurface.Build"/>, and they are this Generator's output for its golden tests:
/// a change to any height, normal, point, bound, estimate or liquid bumps <see cref="Version"/>.
/// </remarks>
[Deterministic]
public sealed class TerrainGenerator : Generator<TerrainRecipe, TerrainSurface>
{
    /// <summary>The smallest radius, in metres.</summary>
    public const double MinRadius = 1_000;

    /// <summary>The largest radius, in metres.</summary>
    public const double MaxRadius = 1e9;

    /// <summary>The most octaves in one layer.</summary>
    public const int MaxOctaves = 24;

    /// <summary>The finest octave's cells per radius: past this, cell coordinates lose the fraction they blend by.</summary>
    public const double MaxCellsPerRadius = 1 << 30;

    /// <inheritdoc/>
    public override string Id => "terrain";

    /// <inheritdoc/>
    /// <remarks>2: Surface Chunks hold exact ground points instead of floats relative to each Node's origin.</remarks>
    public override int Version => 2;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The radius is outside <see cref="MinRadius"/> to
    /// <see cref="MaxRadius"/>; a wavelength or height is not a positive finite number; a layer has more than
    /// <see cref="MaxOctaves"/> octaves or a finest cell finer than <see cref="MaxCellsPerRadius"/> allows; the
    /// heights could reach half the radius; or, with a liquid, the sea level is not closer to 0 than half the radius, or
    /// the liquid's density, viscosity or freezing point is not positive, its refractive index is below 1 or its
    /// absorption or back-scatter is negative.</exception>
    public override TerrainSurface Generate(in TerrainRecipe recipe, in GenContext context)
    {
        if (!(recipe.Radius >= MinRadius && recipe.Radius <= MaxRadius))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Radius, $"Expected a radius from {MinRadius} to {MaxRadius} m.");
        }

        if (!double.IsFinite(recipe.BaseHeight))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.BaseHeight, "Expected a finite base height.");
        }

        CheckLayer(recipe.Radius, recipe.ContinentWavelength, recipe.ContinentOctaves, recipe.ContinentHeight);
        CheckLayer(recipe.Radius, recipe.DetailWavelength, recipe.DetailOctaves, recipe.DetailHeight);
        if (recipe.Liquid is { } liquid)
        {
            CheckLiquid(liquid);
            if (!(Math.Abs(recipe.SeaLevel) < recipe.Radius / 2))
            {
                throw new ArgumentOutOfRangeException(nameof(recipe), recipe.SeaLevel, "Expected a sea level closer to 0 than half the radius. For a body without liquid, set Liquid to null.");
            }
        }

        var surface = new TerrainSurface(recipe);
        if (surface.Relief.Max >= recipe.Radius / 2 || -surface.Relief.Min >= recipe.Radius / 2)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), surface.Relief, "Heights could reach half the radius.");
        }

        return surface;
    }

    private static void CheckLiquid(LiquidKind liquid)
    {
        var (absorption, backscatter) = (liquid.Absorption, liquid.Backscatter);
        if (!(IsPositive(liquid.Density) && IsPositive(liquid.Viscosity) && IsPositive(liquid.FreezingPoint)
            && double.IsFinite(liquid.RefractiveIndex) && liquid.RefractiveIndex >= 1
            && IsShare(absorption.X) && IsShare(absorption.Y) && IsShare(absorption.Z)
            && IsShare(backscatter.X) && IsShare(backscatter.Y) && IsShare(backscatter.Z) && IsPositive(liquid.BackscatterShare) && liquid.BackscatterShare <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(liquid), liquid, "Expected finite values: a positive density, viscosity and freezing point, a refractive index of at least 1, no negative absorption or back-scatter, and a back-scatter share above 0 to 1.");
        }

        static bool IsPositive(double value) => double.IsFinite(value) && value > 0;

        static bool IsShare(double value) => double.IsFinite(value) && value >= 0;
    }

    private static void CheckLayer(double radius, double wavelength, int octaves, double height)
    {
        if (!(double.IsFinite(wavelength) && wavelength > 0 && double.IsFinite(height) && height > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(wavelength), (wavelength, height), "Expected a positive finite wavelength and height.");
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)octaves, (uint)MaxOctaves, nameof(octaves));
        if (octaves > 0 && radius / wavelength * (1L << (octaves - 1)) > MaxCellsPerRadius)
        {
            throw new ArgumentOutOfRangeException(nameof(octaves), octaves, $"The finest octave's cells would exceed {MaxCellsPerRadius} per radius.");
        }
    }
}
