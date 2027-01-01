using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>The materials of cut wood: which Submesh of a <see cref="WoodGenerator"/>'s mesh is which, and the tiles for all but the bark.</summary>
/// <remarks>The bark is a Tree Species' own, such as <c>BarkMaterials.Tile(BarkSpecies.Conifer(seed))</c>.</remarks>
/// <example>
/// <code>
/// Material[] materials = new Material[WoodMaterials.Count];
/// materials[WoodMaterials.Bark] = bark;
/// materials[WoodMaterials.Charcoal] = renderer.CreateMaterial(generator.Generate(WoodMaterials.Charred(seed, 512), context));
/// </code>
/// </example>
public static class WoodMaterials
{
    /// <summary>The bark's place among the materials.</summary>
    public const int Bark = 0;

    /// <summary>Split wood's: faces along the grain, an axe's cuts and splinters.</summary>
    public const int Split = 1;

    /// <summary>Sawn ends'.</summary>
    public const int Sawn = 2;

    /// <summary>What has burnt.</summary>
    public const int Charcoal = 3;

    /// <summary>How many there are.</summary>
    public const int Count = 4;

    /// <summary>The size of one tile of each, in metres, and of the bark where it was made for this: 0.4. On a piece thinner than 10 cm it is four times as wide as that.</summary>
    public const float TileMetres = 0.4f;

    /// <summary>Wood split along its grain: pale fibres, greyer where it lay out for long.</summary>
    /// <param name="seed">Picks its pattern.</param>
    /// <param name="size">Texels along a side, a power of two.</param>
    public static MaterialRecipe SplitWood(Seed seed, int size) => MaterialRecipe.From(MaterialTemplate.SplitWood, seed, size);

    /// <summary>Wood gone grey outdoors, its grain along v: for boards, and for a debarked log in place of its bark.</summary>
    /// <param name="seed">Picks its pattern.</param>
    /// <param name="size">Texels along a side, a power of two.</param>
    public static MaterialRecipe Weathered(Seed seed, int size) => MaterialRecipe.From(MaterialTemplate.GreyWood, seed, size);

    /// <summary>A trunk's sawn end: year rings about the tile's middle, a few cracks, and what the saw tore. It fills the tile and doesn't repeat.</summary>
    /// <param name="seed">Picks its pattern.</param>
    /// <param name="size">Texels along a side, a power of two.</param>
    public static MaterialRecipe SawnWood(Seed seed, int size) => MaterialRecipe.From(MaterialTemplate.SawnWood, seed, size);

    /// <summary>The size of one tile of <see cref="Cloth"/>, in metres.</summary>
    public const float ClothMetres = 0.06f;

    /// <summary>Coarse cloth, for what a <see cref="WrapGenerator"/> winds: not among the four of a piece of wood.</summary>
    /// <param name="seed">Picks its pattern.</param>
    /// <param name="size">Texels along a side, a power of two.</param>
    public static MaterialRecipe Cloth(Seed seed, int size) => MaterialRecipe.From(MaterialTemplate.Cloth, seed, size);

    /// <summary>Charcoal: black, cracked into small blocks, with grey ash along the cracks.</summary>
    /// <param name="seed">Picks its pattern.</param>
    /// <param name="size">Texels along a side, a power of two.</param>
    public static MaterialRecipe Charred(Seed seed, int size) => MaterialRecipe.From(MaterialTemplate.Charcoal, seed, size);
}
