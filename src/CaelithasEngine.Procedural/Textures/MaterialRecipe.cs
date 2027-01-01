using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>The built-in material templates, each a <see cref="TextureGraph"/> that <see cref="MaterialRecipe.From"/> builds.</summary>
public enum MaterialTemplate
{
    /// <summary>Tree bark: ridged fibres along the trunk, warped, broken by plates.</summary>
    Bark,

    /// <summary>Leaves with coverage alpha: a 2 × 2 atlas of leaves with veins, for cut-out leaf cards.</summary>
    Leaf,

    /// <summary>Rock: fBm cracked by Worley edges, with lighter worn edges.</summary>
    Rock,

    /// <summary>Moss: fine fBm in clumps.</summary>
    Moss,

    /// <summary>Soil: fBm with scattered pebbles.</summary>
    Soil,

    /// <summary>Ground grass: dense blades over dark soil.</summary>
    Grass,

    /// <summary>
    /// Leaf clusters with coverage alpha, for a broadleaf's cards: a 2 × 2 atlas whose cells 0 to 2 each hold a twig of
    /// 6 to 12 leaves and cell 3 a dense fan of three twigs, for cards that stand for many.
    /// </summary>
    Twig,

    /// <summary>
    /// Needle sprays with coverage alpha, for a conifer's cards: a 2 × 2 atlas whose cells 0 to 2 each hold a spray of
    /// side shoots and cell 3 a dense fan of three sprays.
    /// </summary>
    Needles,

    /// <summary>
    /// The weathered face of a loose stone a hand to an arm long, such as in a field wall: fine grain, shallow hollows and
    /// pale lichen, without the cracks of <see cref="Rock"/>, which are a cliff's. One repeat is about a metre.
    /// </summary>
    FieldStone,

    /// <summary>Wood split along its grain: pale fibres that run down the tile, greyer in places, with a few long cracks.</summary>
    SplitWood,

    /// <summary>A trunk's sawn end, its middle in the tile's: year rings, cracks from the middle outwards, torn fibres and faint marks of the saw.</summary>
    SawnWood,

    /// <summary>Charcoal: black, cracked into small blocks, with grey ash along the cracks.</summary>
    Charcoal,

    /// <summary>Coarse woven cloth, such as linen or sacking: threads both ways, uneven, with a few stains. One repeat is 6 cm.</summary>
    Cloth,

    /// <summary>
    /// A short coat's hair lying along the tile from left to right, in tufts: a grey of about 0.7 on average that a coat's colours, such as
    /// an animal's vertex colours, are multiplied by. One repeat is about half a metre.
    /// </summary>
    Fur,

    /// <summary>
    /// Fired clay from a potter's wheel: fine lines from left to right, pores, flakes where its skin has come off. A grey of about 0.8 on
    /// average that the clay's own colour, such as a vessel's vertex colours, is multiplied by. One repeat is 30 cm.
    /// </summary>
    Clay,

    /// <summary>
    /// Wood gone grey outdoors: fine fibres along v, some washed out and pale, and a few short dark cracks. One repeat is 40 cm.
    /// </summary>
    GreyWood,

    /// <summary>
    /// Woven and fulled wool, such as a tunic's or a cloak's: a twill of threads 2.5 mm wide with dark gaps between them, some thicker and some thinner, and worn
    /// and felted patches a few centimetres wide, which show from farther off. A grey of about 0.45 on average that the cloth's own colour, such as a mesh's vertex
    /// colours, is multiplied by. One repeat is half a metre.
    /// </summary>
    Wool,

    /// <summary>
    /// Tanned leather, such as a boot's or a belt's: a grain of 3 mm, fine creases, and worn places that are paler and rougher. A grey of about 0.6 on average that
    /// the leather's own colour is multiplied by. One repeat is half a metre.
    /// </summary>
    Leather,

    /// <summary>Wood ash: pale grey flakes and crumbs with dark gaps between them, and bits of coal. One repeat is about 30 cm.</summary>
    Ash,

    /// <summary><see cref="Charcoal"/> of the same Seed under a coat of grey ash: black in its cracks and where the coat fell off.</summary>
    AshenCoal,

    /// <summary>What glows on <see cref="Charcoal"/> of the same Seed, in the albedo: orange cracks, dull red around them, nothing where it cooled.</summary>
    Embers,

    /// <summary>
    /// Beaten and worn metal, such as a helm's: bare patches and dull ones under oxide, a few centimetres wide, fine scratches, and pits of a millimetre in clusters where it once rusted. A grey of
    /// about 0.85 on average that the metal's own colour, what it reflects, is multiplied by. One repeat is 30 cm.
    /// </summary>
    Metal,

    /// <summary>
    /// Linen quilted over wool, such as what is worn under armour: stuffed tubes 3 cm wide that run along v, puckered where the seams between them hold them down. A grey of about 0.6 on
    /// average that the linen's own colour is multiplied by. One repeat is half a metre.
    /// </summary>
    Quilted,

    /// <summary>
    /// The sleek summer coat of a horse, a cow or a short-haired dog: hair as in <see cref="Fur"/>, but finer, close to the skin and shining, with hardly a tuft in it. A grey of about 0.7 on average
    /// that the coat's own colours are multiplied by. One repeat is about half a metre.
    /// </summary>
    SleekFur,

    /// <summary>
    /// Planed wood that hands have worn smooth, such as a spear's or a tool's shaft: faint fibres along v, broader bands of early and late wood, and short dark pores as ash has. No cracks, and a dull sheen. A grey
    /// of about 0.7 on average that the wood's own colour is multiplied by. One repeat is 30 cm.
    /// </summary>
    WornWood,

    /// <summary>
    /// Long hair as a cut-out, for strips such as a mane's: strands from the root at the tile's top edge down to its middle, thinning out to single tips there. A grey of about 0.8 on average that the hair's own
    /// colours, such as a <c>HairTuft</c>'s, multiply. Its lower half isn't for use: a tile repeats, so what thins out over all of it would come back to the root. 0.2 m across, 512² to 1024².
    /// </summary>
    Hair,
}

/// <summary>The input of a material Generator: its Seed, a texture graph and the maps' size.</summary>
/// <param name="Seed">Picks every noise field and stamp in the graph, through its children.</param>
/// <param name="Graph">The ops and which of them become the maps.</param>
/// <param name="Size">Texels along each side: a resolution Detail Level, a power of two from 4 to 4096, such as 1024,
/// 512, 256 or 64. The graph's pattern is the same at every size.</param>
/// <example>
/// <code>
/// var bark = MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(42), 1024);
/// MaterialBundle maps = new MaterialGenerator().Generate(bark, context);
/// </code>
/// </example>
public readonly record struct MaterialRecipe(Seed Seed, TextureGraph Graph, int Size) : IRecipe
{
    /// <summary>A built-in template's Recipe.</summary>
    public static MaterialRecipe From(MaterialTemplate template, Seed seed, int size) => new(seed, MaterialTemplates.Graph(template), size);

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Size);
        Graph.Write(ref writer);
    }
}
