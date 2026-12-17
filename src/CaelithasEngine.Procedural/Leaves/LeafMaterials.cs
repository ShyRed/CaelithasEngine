using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Leaves;

/// <summary>Leaf atlases as material Recipes, for a tree's or bush's single-leaf cards.</summary>
public static class LeafMaterials
{
    /// <summary>
    /// The atlas of <paramref name="leaves"/> as a <see cref="MaterialRecipe"/> with coverage alpha: the same leaves the
    /// <see cref="LeafGenerator"/> draws for that Recipe, as albedo, normal, height and occlusion-roughness maps. Give it
    /// <see cref="LeafRecipe.Cells"/> 2 for the 2 × 2 atlas the tree mesher's single-leaf cards read.
    /// </summary>
    /// <example>
    /// <code>
    /// var bush = new BushRecipe { Leaves = LeafMaterials.Atlas(LeafSpecies.Broadleaf(Seed.From(32)) with { Cells = 2, Size = 1024 }) };
    /// </code>
    /// </example>
    public static MaterialRecipe Atlas(in LeafRecipe leaves) => new(leaves.Seed, MaterialTemplates.Leaves(leaves), leaves.Size);
}
