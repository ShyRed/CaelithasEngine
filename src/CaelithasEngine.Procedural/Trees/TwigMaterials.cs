using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>Baked Leaf Cluster atlases as material Recipes, for a tree's Leaf Cluster cards.</summary>
public static class TwigMaterials
{
    /// <summary>
    /// The atlas of <paramref name="twigs"/> as a <see cref="MaterialRecipe"/> with coverage alpha: the same twigs the
    /// <see cref="TwigGenerator"/> bakes for that Recipe, as albedo, normal, height, occlusion and roughness maps. It is a
    /// leaf-cluster atlas, so a <see cref="TreeRecipe"/> with a <see cref="TreeRecipe.LeafCluster"/> card side takes it
    /// for its <see cref="TreeRecipe.Leaves"/>; give the card side as the twigs' <see cref="TwigRecipe.Side"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// var birch = TreeSpecies.Birch(seed) with { Leaves = TwigMaterials.Atlas(TwigSpecies.Birch(Seed.From(22))) };
    /// </code>
    /// </example>
    public static MaterialRecipe Atlas(in TwigRecipe twigs) => new(twigs.Seed, MaterialTemplates.Twigs(twigs), twigs.Size);
}
