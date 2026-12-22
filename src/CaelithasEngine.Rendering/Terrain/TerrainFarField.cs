using Brutal.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Rendering.Terrain;

/// <summary>
/// How a <see cref="TerrainMaterial"/>'s ground looks from far away, past the drawn grass and trees: a meadow whose kind
/// and brightness vary in large patches, and forest where the game's trees no longer draw.
/// </summary>
/// <remarks>
/// <para>
/// The patches vary <see cref="TerrainMaterial.Sward"/>, fading in from the edge of the Ground Cover map, 128 m from the
/// camera, to 450 m; without a sward there are none. They are noise in the body's own axes, so they stand still on the
/// ground, show no seam at any Node or cube-face edge, and do not repeat for a thousand patches. Opposite patches cancel,
/// so the meadow keeps the sward's colour on average, and a patch smaller than a pixel fades into it.
/// </para>
/// <para>A pure function of the ground and this record: Visual Output, which no gameplay may read.</para>
/// </remarks>
/// <example>
/// <code>
/// terrain.Material = material with
/// {
///     FarField = new TerrainFarField { Seed = Seed.From(1), Forest = new TerrainForest { MinHeight = 300, Reach = 2_000 } },
/// };
/// </code>
/// </example>
public sealed record TerrainFarField
{
    /// <summary>Picks the patches.</summary>
    public Seed Seed { get; init; }

    /// <summary>About how many metres a patch and its neighbour span together: 220 by default, for patches of 100 to
    /// 200 m, broken up by some half as large.</summary>
    public double PatchSize { get; init; } = 220;

    /// <summary>The colour of dry grass, linear, each part above 0 and at most 1. Only its ratio to <see cref="Wet"/>
    /// counts: the sward turns by half of it each way.</summary>
    public float3 Dry { get; init; } = new(0.190f, 0.180f, 0.065f);

    /// <summary>The colour of wet grass, as <see cref="Dry"/>.</summary>
    public float3 Wet { get; init; } = new(0.076f, 0.170f, 0.045f);

    /// <summary>How much brighter and darker the patches get, as a share, from 0 to 1.</summary>
    public float Brightness { get; init; } = 0.2f;

    /// <summary>The forest past the drawn trees; null for none.</summary>
    public TerrainForest? Forest { get; init; }

    // Throws if a value is out of range.
    internal void Validate()
    {
        if (!(PatchSize >= 1 && double.IsFinite(PatchSize)))
        {
            throw new ArgumentOutOfRangeException(nameof(PatchSize), PatchSize, "A patch is a finite number of metres, at least 1.");
        }

        ValidateColour(nameof(Dry), Dry);
        ValidateColour(nameof(Wet), Wet);
        if (!(Brightness >= 0 && Brightness <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(Brightness), Brightness, "The patches' brightness varies by a share from 0 to 1.");
        }

        Forest?.Validate();
    }

    // Throws unless each part is above 0 and at most 1.
    internal static void ValidateColour(string name, float3 colour)
    {
        if (!(colour.X > 0 && colour.X <= 1 && colour.Y > 0 && colour.Y <= 1 && colour.Z > 0 && colour.Z <= 1))
        {
            throw new ArgumentOutOfRangeException(name, colour, "The colour is linear, each part above 0 and at most 1.");
        }
    }
}

/// <summary>Where a game's trees grow, and their canopy's colour, for the ground of a <see cref="TerrainFarField"/> past the trees it draws.</summary>
/// <remarks>Give it the masks of the Scatter layer that places the trees, so the far forest ends where the near one does.</remarks>
public sealed record TerrainForest
{
    /// <summary>The canopy's colour seen from far, its own shade included, linear, each part above 0 and at most 1.</summary>
    public float3 Colour { get; init; } = new(0.030f, 0.052f, 0.018f);

    /// <summary>The lowest ground trees grow on, in metres above the Surface's radius.</summary>
    public double MinHeight { get; init; }

    /// <summary>The highest ground trees grow on, in metres above the Surface's radius.</summary>
    public double MaxHeight { get; init; } = 1_800;

    /// <summary>The steepest ground trees grow on, in radians from level, above 0 and below a right angle: about 32 degrees by default.</summary>
    public double MaxSlope { get; init; } = 32 * Math.PI / 180;

    /// <summary>How far from the camera the trees draw, in metres: the canopy's colour fades in from 0.75 to 0.95 of it,
    /// beneath the last of them.</summary>
    public required double Reach { get; init; }

    // Throws if a value is out of range.
    internal void Validate()
    {
        TerrainFarField.ValidateColour(nameof(Colour), Colour);
        if (!(double.IsFinite(MinHeight) && double.IsFinite(MaxHeight) && MaxHeight > MinHeight))
        {
            throw new ArgumentOutOfRangeException(nameof(MaxHeight), MaxHeight, $"The highest ground trees grow on lies above the lowest, {MinHeight} m.");
        }

        if (!(MaxSlope > 0 && MaxSlope < Math.PI / 2))
        {
            throw new ArgumentOutOfRangeException(nameof(MaxSlope), MaxSlope, "The steepest slope is an angle in radians between level and vertical.");
        }

        if (!(Reach > 0 && double.IsFinite(Reach)))
        {
            throw new ArgumentOutOfRangeException(nameof(Reach), Reach, "The trees' reach is a positive number of metres.");
        }
    }
}
