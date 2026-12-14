using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Grass;

/// <summary>The input of a <see cref="GrassGenerator"/>: a Seed, the clump's blades, any flowers, budgets and materials.</summary>
/// <remarks>
/// Lengths are in metres, angles in radians. The defaults make a meadow clump of 16 blades about 0.4 m tall;
/// <see cref="GrassSpecies"/> holds the sample's grass, flowers and ground cover.
/// </remarks>
/// <example>
/// <code>
/// var tall = GrassSpecies.Meadow(Seed.From(2)) with { BladeHeight = 0.7f };
/// MeshBundle clump = new GrassGenerator().Generate(tall, context);
/// </code>
/// </example>
public readonly record struct GrassRecipe : IRecipe
{
    /// <summary>Creates the default Recipe: a meadow clump of 16 blades.</summary>
    public GrassRecipe()
    {
    }

    /// <summary>Picks every blade's place, height, lean and heading.</summary>
    public Seed Seed { get; init; }

    /// <summary>Blades in the clump, flower stems included, 1 to 64.</summary>
    public int Blades { get; init; } = 16;

    /// <summary>The radius of the disc the blades grow from, in metres.</summary>
    public float ClumpRadius { get; init; } = 0.1f;

    /// <summary>The tallest blade's length, in metres.</summary>
    public float BladeHeight { get; init; } = 0.4f;

    /// <summary>How much shorter a blade may be, as a share of <see cref="BladeHeight"/>, 0 to 0.9.</summary>
    public float HeightJitter { get; init; } = 0.4f;

    /// <summary>A blade's width at its root, in metres.</summary>
    public float BladeWidth { get; init; } = 0.01f;

    /// <summary>The mean angle from upright of a blade's root-to-tip line, 0 to 1.4: half to one and a half times this.</summary>
    public float Lean { get; init; } = 0.5f;

    /// <summary>How far a blade arcs over between root and tip, 0 for straight to 1.</summary>
    public float Bend { get; init; } = 0.7f;

    /// <summary>How many of the blades are flower stems with a head, 0 to 16: taller, thinner and straighter.</summary>
    public int Flowers { get; init; }

    /// <summary>A flower head's radius, in metres.</summary>
    public float HeadRadius { get; init; } = 0.03f;

    /// <summary>The triangle budget of each Detail Level; the clump must fit them.</summary>
    public DetailBudgets Details { get; init; } = DetailBudgets.Grass;

    /// <summary>The blades' material, drawn two-sided on slot <see cref="GrassGenerator.BladeSlot"/>.</summary>
    public MaterialRecipe BladeMaterial { get; init; } = GrassMaterials.Blade(Seed.From(41));

    /// <summary>The flower heads' material, drawn two-sided on slot <see cref="GrassGenerator.HeadSlot"/>.</summary>
    public MaterialRecipe HeadMaterial { get; init; } = GrassMaterials.Petals(Seed.From(42), 240, 210, 60);

    /// <inheritdoc />
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Blades);
        writer.Write(ClumpRadius);
        writer.Write(BladeHeight);
        writer.Write(HeightJitter);
        writer.Write(BladeWidth);
        writer.Write(Lean);
        writer.Write(Bend);
        writer.Write(Flowers);
        writer.Write(HeadRadius);
        writer.Write(Details);
        writer.Write(BladeMaterial);
        writer.Write(HeadMaterial);
    }
}

/// <summary>The sample's grass, flowers and ground cover, each a <see cref="GrassRecipe"/> written in C#.</summary>
public static class GrassSpecies
{
    /// <summary>A meadow clump: 16 blades about 0.4 m tall, arching outwards.</summary>
    /// <param name="seed">Picks the clump.</param>
    /// <returns>The Recipe.</returns>
    public static GrassRecipe Meadow(Seed seed) => new() { Seed = seed };

    /// <summary>Wild flowers: four stems with yellow heads among six blades of grass.</summary>
    /// <param name="seed">Picks the clump.</param>
    /// <returns>The Recipe.</returns>
    public static GrassRecipe Flowers(Seed seed) => new()
    {
        Seed = seed,
        Blades = 10,
        Flowers = 4,
        BladeHeight = 0.35f,
        HeadRadius = 0.028f,
    };

    /// <summary>Low ground cover: twelve short, wide leaves lying close to the ground in a rosette.</summary>
    /// <param name="seed">Picks the clump.</param>
    /// <returns>The Recipe.</returns>
    public static GrassRecipe GroundCover(Seed seed) => new()
    {
        Seed = seed,
        Blades = 12,
        ClumpRadius = 0.04f,
        BladeHeight = 0.12f,
        HeightJitter = 0.3f,
        BladeWidth = 0.035f,
        Lean = 1.1f,
        Bend = 0.2f,
        BladeMaterial = GrassMaterials.Blade(Seed.From(43)),
    };
}

/// <summary>Material Recipes for grass: blades and flower petals, built on the texture graph.</summary>
public static class GrassMaterials
{
    /// <summary>A blade: green, varied by fine noise, matte.</summary>
    /// <param name="seed">Picks the noise.</param>
    /// <returns>The Recipe, at 64 texels: blades are thin.</returns>
    public static MaterialRecipe Blade(Seed seed)
    {
        var g = new TextureGraphBuilder();
        var tint = g.Noise(NoiseKind.Fbm, cells: 4, octaves: 3, seed: 0);
        var colour = g.Map(tint, [ColourStop.FromSrgb(0.25, 52, 86, 26), ColourStop.FromSrgb(0.75, 98, 128, 44)]);
        var height = g.Constant(0.5);
        return new MaterialRecipe(seed, g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.01), height, g.Constant(0.75), g.Constant(1), g.Constant(0))), 64);
    }

    /// <summary>Petals of one sRGB colour, varied a little by noise.</summary>
    /// <param name="seed">Picks the noise.</param>
    /// <param name="red">Red, 0 to 255, sRGB.</param>
    /// <param name="green">Green, 0 to 255, sRGB.</param>
    /// <param name="blue">Blue, 0 to 255, sRGB.</param>
    /// <returns>The Recipe, at 64 texels.</returns>
    public static MaterialRecipe Petals(Seed seed, byte red, byte green, byte blue)
    {
        var g = new TextureGraphBuilder();
        var tint = g.Noise(NoiseKind.Fbm, cells: 4, octaves: 2, seed: 0);
        var colour = g.Map(tint, [ColourStop.FromSrgb(0, (byte)(red * 0.85), (byte)(green * 0.85), (byte)(blue * 0.85)), ColourStop.FromSrgb(1, red, green, blue)]);
        var height = g.Constant(0.5);
        return new MaterialRecipe(seed, g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.01), height, g.Constant(0.6), g.Constant(1), g.Constant(0))), 64);
    }
}
