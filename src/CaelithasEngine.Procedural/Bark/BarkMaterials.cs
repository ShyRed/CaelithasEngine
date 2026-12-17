using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Bark;

/// <summary>Bark tiles as material Recipes, for a tree's or bush's bark.</summary>
public static class BarkMaterials
{
    /// <summary>
    /// The tile of <paramref name="bark"/> as a <see cref="MaterialRecipe"/>: the same bark the <see cref="BarkGenerator"/>
    /// draws for that Recipe, as albedo, normal, height and occlusion-roughness maps. Set the tree's bark tile to
    /// <see cref="BarkRecipe.TileMetres"/>, so its texels are square on the trunk.
    /// </summary>
    /// <example>
    /// <code>
    /// var bark = BarkSpecies.Conifer(Seed.From(11)) with { Size = 1024 };
    /// var tree = TreeRecipe.Conifer(Seed.From(4)) with { Bark = BarkMaterials.Tile(bark), BarkTileMetres = (float)bark.TileMetres };
    /// </code>
    /// </example>
    public static MaterialRecipe Tile(in BarkRecipe bark) => new(bark.Seed, MaterialTemplates.Bark(bark), bark.Size);

    /// <summary>
    /// The relief from height 0 to height 1 of <paramref name="bark"/>'s tile, in metres, as <see cref="BarkBundle.DepthMetres"/>:
    /// a material's parallax reaches <c>DepthMetres / TileMetres</c> tile widths.
    /// </summary>
    public static double DepthMetres(in BarkRecipe bark)
    {
        BarkGenerator.Check(bark);
        var (top, bottom) = BarkRaster.Relief(bark);
        return top - bottom;
    }
}
