using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Scatter;

namespace CaelithasEngine.Rendering.Terrain;

/// <summary>
/// How a <see cref="TerrainMaterial"/>'s ground looks from far away, past the drawn grass and trees: a meadow whose kind
/// and brightness vary in large patches, and forest where the game's trees no longer draw.
/// </summary>
/// <remarks>
/// <para>
/// The patches vary <see cref="TerrainMaterial.Sward"/>, fading in from the edge of the Ground Cover map, 128 m from the
/// camera, to 280 m, and with <see cref="VariesBareGround"/> all other ground as well. They are noise in the body's own axes, so they stand still on the
/// ground, show no seam at any Node or cube-face edge, and do not repeat for a thousand patches. Opposite patches cancel,
/// so the meadow keeps the sward's colour on average, and a patch smaller than a rendered pixel fades into it.
/// </para>
/// <para>It depends only on the ground, the eye and this record: Visual Output, which no gameplay may read.</para>
/// </remarks>
/// <example>
/// <code>
/// terrain.Material = material with
/// {
///     FarField = new TerrainFarField { Seed = Seed.From(1), Forest = new TerrainForest { MinAltitude = 300, Reach = 2_000 } },
/// };
/// </code>
/// </example>
public sealed record TerrainFarField
{
    /// <summary>Picks the patches.</summary>
    public Seed Seed { get; init; }

    /// <summary>About how many metres a patch and its neighbour span together: 220 by default, for patches of 100 to
    /// 200 m, broken up by some half as large. The forest's texture scales with it: stands of trees a quarter of it across
    /// and groups of crowns a tenth, 22 m at the default, which is also how tall the crowns stand at any size.</summary>
    public double PatchSize { get; init; } = 220;

    /// <summary>How far from the camera, in metres, the patches begin: 128 by default, where the Ground Cover map ends. They are full at
    /// 2.2 times that. Ground no grass is drawn on shows its textures' repeat much nearer, so give it some 20.</summary>
    public double PatchesFrom { get; init; } = 128;

    /// <summary>Whether they vary the brightness of ground without a sward too: bare rock and soil, a shore, and ground of one colour
    /// (<see cref="TerrainMaterial.Tint"/>), which takes <see cref="Dry"/> and <see cref="Wet"/> as well. There they take the place of the
    /// layers' broad tint, and the textures' normals fade out where their colours do: either comes back every few metres and draws
    /// rays towards the horizon. False by default.</summary>
    public bool VariesBareGround { get; init; }

    /// <summary>The colour of dry grass, linear, each part above 0 and at most 1. Only its ratio to <see cref="Wet"/>
    /// counts: the sward turns by half of it each way.</summary>
    public float3 Dry { get; init; } = new(0.180f, 0.178f, 0.055f);

    /// <summary>The colour of wet grass, as <see cref="Dry"/>.</summary>
    public float3 Wet { get; init; } = new(0.096f, 0.180f, 0.040f);

    /// <summary>How much brighter the brightest patches get, as a share from 0 to 1; the darkest are as many times darker,
    /// so 0.3 is 30% brighter and 23% darker.</summary>
    public float Brightness { get; init; } = 0.3f;

    /// <summary>The forest past the drawn trees; null for none.</summary>
    public TerrainForest? Forest { get; init; }

    // Throws if a value is out of range.
    internal void Validate()
    {
        if (!(PatchSize >= 1 && double.IsFinite(PatchSize)))
        {
            throw new ArgumentOutOfRangeException(nameof(PatchSize), PatchSize, "A patch is a finite number of metres, at least 1.");
        }

        if (!(PatchesFrom >= 0 && PatchesFrom <= 1e6))
        {
            throw new ArgumentOutOfRangeException(nameof(PatchesFrom), PatchesFrom, "The patches begin 0 to 1,000,000 m from the camera.");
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

/// <summary>Where a game's trees grow, and their crowns' colour, for the ground of a <see cref="TerrainFarField"/> past the trees it draws.</summary>
/// <remarks>
/// <para>
/// Give it the masks of the <see cref="ScatterLayer"/> that places the trees, so the far forest ends where the near one
/// does. The altitudes are the layer's own, infinite ones included; <see cref="ScatterLayer.MaxSlope"/> is in degrees
/// and <see cref="MaxSlope"/> in radians.
/// </para>
/// <para>It is always a closed forest, however few of the trees a lower Quality draws in front of it.</para>
/// </remarks>
public sealed record TerrainForest
{
    /// <summary>The crowns' colour seen from far, their own shade included, linear, each part above 0 and at most 1.</summary>
    public float3 Colour { get; init; } = new(0.064f, 0.085f, 0.034f);

    /// <summary>The lowest ground trees grow on, in metres above the Surface's radius; no limit by default. None grow on the sea floor, below the radius.</summary>
    public double MinAltitude { get; init; } = double.NegativeInfinity;

    /// <summary>The highest ground trees grow on, in metres above the Surface's radius; no limit by default.</summary>
    public double MaxAltitude { get; init; } = double.PositiveInfinity;

    /// <summary>The steepest ground trees grow on, in radians from level, above 0 and below a right angle: about 32 degrees by default.</summary>
    public double MaxSlope { get; init; } = 32 * Math.PI / 180;

    /// <summary>How far from the camera the trees draw, in metres: the forest's colour fades in from 0.75 to 0.95 of it,
    /// beneath the last of them.</summary>
    public required double Reach { get; init; }

    // Throws if a value is out of range.
    internal void Validate()
    {
        TerrainFarField.ValidateColour(nameof(Colour), Colour);
        if (!(MaxAltitude > MinAltitude))
        {
            throw new ArgumentOutOfRangeException(nameof(MaxAltitude), MaxAltitude, $"The highest ground trees grow on lies above the lowest, {MinAltitude} m.");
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
