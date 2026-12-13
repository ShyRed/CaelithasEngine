using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>The input of the terrain Generator: a body's radius and the two noise layers its ground is made of.</summary>
/// <remarks>
/// <para>
/// A height is <see cref="BaseHeight"/> plus continents plus detail, in metres above <see cref="Radius"/>; the sea is
/// at height 0. Each layer is <see cref="Noise.Fbm"/>: its first octave's lattice cells are a wavelength apart on the
/// ground, and each further octave halves the cell and the amplitude. Continents are the few low-frequency octaves and
/// decide where land is; detail adds relief down to the finest octave's cell, about
/// <c>DetailWavelength / 2^(DetailOctaves − 1)</c>. Plates, erosion, rivers and biomes come in later Versions.
/// </para>
/// <para>
/// Lengths are metres. The defaults make an Earth-sized body, mostly sea at heights near zero, with detail down to about
/// 3 m. <see cref="TerrainGenerator"/> states the limits.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var moon = new TerrainRecipe { Seed = Seed.From(9), Radius = 1_737_000, BaseHeight = 500, DetailHeight = 3_000 };
/// TerrainSurface ground = new TerrainGenerator().Generate(moon, context);
/// </code>
/// </example>
public readonly record struct TerrainRecipe : IRecipe
{
    /// <summary>Creates the default Recipe; change it with <c>with</c>.</summary>
    public TerrainRecipe()
    {
    }

    /// <summary>Picks the noise fields.</summary>
    public Seed Seed { get; init; }

    /// <summary>The body's radius at sea level, in metres.</summary>
    public double Radius { get; init; } = 6_371_000;

    /// <summary>Added to every height, in metres: positive raises land out of the sea.</summary>
    public double BaseHeight { get; init; }

    /// <summary>The first continent octave's lattice cell on the ground, in metres.</summary>
    public double ContinentWavelength { get; init; } = 5_000_000;

    /// <summary>Continent octaves.</summary>
    public int ContinentOctaves { get; init; } = 4;

    /// <summary>The first continent octave's amplitude, in metres.</summary>
    public double ContinentHeight { get; init; } = 3_000;

    /// <summary>The first detail octave's lattice cell on the ground, in metres.</summary>
    public double DetailWavelength { get; init; } = 100_000;

    /// <summary>Detail octaves.</summary>
    public int DetailOctaves { get; init; } = 16;

    /// <summary>The first detail octave's amplitude, in metres.</summary>
    public double DetailHeight { get; init; } = 1_500;

    /// <inheritdoc />
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Radius);
        writer.Write(BaseHeight);
        writer.Write(ContinentWavelength);
        writer.Write(ContinentOctaves);
        writer.Write(ContinentHeight);
        writer.Write(DetailWavelength);
        writer.Write(DetailOctaves);
        writer.Write(DetailHeight);
    }
}
