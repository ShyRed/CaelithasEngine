using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>The materials of an <see cref="EmberBedGenerator"/>'s bed: which Submesh is which, their tiles, and how bright they glow.</summary>
/// <remarks>
/// The black coals and what glows between them are both <see cref="WoodMaterials.Charred"/>. What glows has <see cref="Glowing"/>'s albedo of
/// the same Seed as what it emits, so that it is brightest in its cracks. Without a glow all of it is cold.
/// </remarks>
/// <example>
/// <code>
/// var glow = renderer.CreateTexture(maps.Generate(EmberBedMaterials.Glowing(seed, 512), context).Albedo);
/// var hot = new Material { BaseColorTexture = charred.BaseColorTexture, EmissiveTexture = glow };
/// hot.Emissive = EmberBedMaterials.GlowOf(heat);      // each Frame it changes
/// </code>
/// </example>
public static class EmberBedMaterials
{
    /// <summary>Ash's place among the materials.</summary>
    public const int Ash = 0;

    /// <summary>The coals' where the air cools them: black.</summary>
    public const int Coal = 1;

    /// <summary>Those of the coals that burnt long and have a coat of ash.</summary>
    public const int Ashen = 2;

    /// <summary>What glows: deep between the coals, where they keep one another hot.</summary>
    public const int Glow = 3;

    /// <summary>How many there are.</summary>
    public const int Count = 4;

    /// <summary>The size of one tile of ash, in metres.</summary>
    public const float AshMetres = 0.3f;

    // What the glow's map sends out where it is brightest.
    private const double Brightest = 0.29;

    /// <summary>Wood ash: pale grey flakes and crumbs with dark gaps, and bits of coal in it.</summary>
    /// <param name="seed">Picks its pattern.</param>
    /// <param name="size">Texels along a side, a power of two.</param>
    public static MaterialRecipe AshOf(Seed seed, int size) => MaterialRecipe.From(MaterialTemplate.Ash, seed, size);

    /// <summary>Charcoal of the same Seed under a coat of grey ash, black in its cracks and where the coat fell off.</summary>
    /// <param name="seed">The Seed of its <see cref="WoodMaterials.Charred"/>.</param>
    /// <param name="size">Texels along a side, a power of two.</param>
    public static MaterialRecipe AshenOf(Seed seed, int size) => MaterialRecipe.From(MaterialTemplate.AshenCoal, seed, size);

    /// <summary>What charcoal of the same Seed emits, in the albedo map: orange in its cracks, dull red around them, and nothing where it cooled.</summary>
    /// <param name="seed">The Seed of its <see cref="WoodMaterials.Charred"/>.</param>
    /// <param name="size">Texels along a side, a power of two.</param>
    public static MaterialRecipe Glowing(Seed seed, int size) => MaterialRecipe.From(MaterialTemplate.Embers, seed, size);

    /// <summary>What to multiply the glow's map by, in cd/m², for coals this hot: 0 is cold, 1 a fresh bed at 930 °C, which shows 140 cd/m² at its brightest.</summary>
    /// <remarks>
    /// By the light a black body gives, so it falls fast: at 0.5, some 780 °C, a seventeenth of it is left, and below 0.2 it is hardly
    /// seen by night. Wood embers have 750 to 950 °C.
    /// </remarks>
    /// <param name="heat">How hot, from 0 to 1.</param>
    /// <exception cref="ArgumentOutOfRangeException">The heat is not from 0 to 1.</exception>
    [VisualOutput]
    public static float GlowOf(double heat)
    {
        if (heat is not (>= 0 and <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(heat), heat, "How hot a bed is goes from 0, cold, to 1.");
        }

        // The luminance of a black body between 900 and 1,203 K, within a fortieth: ln L = 24.57 - 23,556 / T.
        const double Fresh = 1_203;
        const double Coldest = 900;
        var kelvin = Coldest + ((Fresh - Coldest) * heat);
        var fade = Math.Min(1, 5 * heat);
        return (float)(140 / Brightest * Math.Exp(23_556 * ((1 / Fresh) - (1 / kelvin))) * fade);
    }
}
