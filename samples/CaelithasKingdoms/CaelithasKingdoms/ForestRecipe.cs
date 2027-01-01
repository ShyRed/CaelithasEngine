using System.Collections.Immutable;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasKingdoms;

/// <summary>
/// The sample's forest on the home body: three tree species, a shrub, two kinds of rock, and grass with flowers, as
/// Recipes for the Generators and one Scatter Recipe that places them (docs/research/forest-sample.md).
/// </summary>
/// <remarks>
/// <para>
/// The Scatter's masks are height, slope and altitude, so the forest's edge is a contour: trees grow above
/// <see cref="TreeLine"/>, a little above the dawn start, which stands in an open meadow on an east-facing slope with
/// the forested hill rising about 100 m to its west. Shrubs fringe the edge from a few metres lower, rocks lie
/// everywhere, and grass covers the ground, keeping clear of trunks and rocks. A mantle closes the edge down to the
/// meadow: tall shrubs and young beeches, the shrubs' and an edge beech's mesh at other scales, so it adds no variant.
/// </para>
/// <para>
/// Trees are one layer with three species as variants, so Matérn thinning spaces trunks of every species alike: a 2 m
/// hard core with about 550 stems a hectare on open ground, the interior density the research recommends over the
/// exit criterion's 400. Each tree takes a Light Context from the trees within <see cref="ContextRadius"/>
/// (<see cref="ScatterLightContext"/>): each species has <see cref="InteriorIndividuals"/> individuals grown inside a
/// stand and <see cref="EdgeIndividuals"/> grown at an edge, which the Scatter turns to face the gap. An Open tree, rare
/// at this density, draws an edge individual. Seeds 0 upward of the species Recipes the checked-in Preview contact
/// sheets show (samples/CaelithasKingdoms/preview).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var scatter = new ScatterGenerator().Generate(ForestRecipe.Sample.Scatter(ground.Radius, density: 1), context);
/// </code>
/// </example>
public sealed record ForestRecipe
{
    /// <summary>The sample's forest.</summary>
    public static ForestRecipe Sample { get; } = new();

    /// <summary>The Scatter's Seed.</summary>
    public Seed Seed { get; init; } = Seed.From(23);

    /// <summary>Individuals of the shrub and of each rock: Seeds 0 to this less one.</summary>
    public int Individuals { get; init; } = 3;

    /// <summary>Individuals of each tree species grown inside a stand (<see cref="TreeLight.Interior"/>): Seeds 0 upward.</summary>
    public int InteriorIndividuals { get; init; } = 2;

    /// <summary>Individuals of each tree species grown at an edge (<see cref="TreeLight.Edge"/>): Seeds 0 upward.</summary>
    public int EdgeIndividuals { get; init; } = 1;

    /// <summary>The radius in metres within which a tree's neighbours give it its Light Context: about four spacings
    /// at 550 stems a hectare (docs/research/nature-forest-context.md).</summary>
    public double ContextRadius { get; init; } = 15;

    /// <summary>Tree variants per species: <see cref="InteriorIndividuals"/>, then <see cref="EdgeIndividuals"/>.</summary>
    public int TreesPerSpecies => InteriorIndividuals + EdgeIndividuals;

    /// <summary>The lowest ground trees grow on, in metres above the body's radius: the forest's edge.</summary>
    public double TreeLine { get; init; } = 292;

    /// <summary>The highest ground trees grow on, in metres above the body's radius.</summary>
    public double TreeTop { get; init; } = 1_800;

    /// <summary>The steepest ground trees grow on, in degrees from level.</summary>
    public const double TreeMaxSlope = 32;

    /// <summary>How far below <see cref="TreeLine"/> shrubs grow, in metres of altitude: the fringe before the forest.</summary>
    public double ShrubFringe { get; init; } = 4;

    /// <summary>
    /// Where an edge beech's crown starts, as a share of its height: its open side keeps limbs down to the meadow
    /// (docs/research/nature-forest-edge.md). The spruce's starts lower by itself, and the birch keeps its own: a longer
    /// crown leaves too few leaves at its top.
    /// </summary>
    public float EdgeBeechCrownBase { get; init; } = 0.1f;

    /// <summary>How far below <see cref="TreeLine"/> the mantle's tall shrubs start, in metres of altitude: about 5 m
    /// before the first trunks where the sample's hill rises 0.15 m a metre.</summary>
    public double MantleFringe { get; init; } = 0.8;

    /// <summary>How far above <see cref="TreeLine"/> the mantle's tall shrubs end, in metres of altitude.</summary>
    public double MantleDepth { get; init; } = 1;

    /// <summary>How far below <see cref="TreeLine"/> young beeches start, in metres of altitude.</summary>
    public double YoungFringe { get; init; } = 0.6;

    /// <summary>How far above <see cref="TreeLine"/> young beeches end, in metres of altitude.</summary>
    public double YoungDepth { get; init; } = 1.2;

    /// <summary>The trees' share by species inside the stand, broadleaf, conifer and birch, in hundredths.</summary>
    public ImmutableArray<int> SpeciesShares { get; init; } = [45, 30, 25];

    /// <summary>
    /// The trees' share by species at an edge, in hundredths: birch, a light-demanding pioneer, is commoner there, 0.40
    /// of the stems within 40 m of the edge against 0.25 inside (docs/research/forest-sample.md).
    /// </summary>
    public ImmutableArray<int> EdgeShares { get; init; } = [35, 25, 40];

    /// <summary>The layers' order in <see cref="Scatter"/>.</summary>
    public const int TreeLayer = 0, ShrubLayer = 1, RockLayer = 2, YoungLayer = 3, MantleLayer = 4;

    /// <summary>
    /// The tree variants' Recipes: broadleaf, conifer and birch, each species' <see cref="TreesPerSpecies"/> together,
    /// its interior individuals first, then its edge ones. Set, it keeps that count and order.
    /// </summary>
    public ImmutableArray<TreeRecipe> Trees
    {
        get
        {
            if (!field.IsDefault)
            {
                return field;
            }

            var trees = ImmutableArray.CreateBuilder<TreeRecipe>(3 * TreesPerSpecies);
            for (var species = 0; species < 3; species++)
            {
                for (var i = 0; i < TreesPerSpecies; i++)
                {
                    var seed = Seed.From((ulong)(i < InteriorIndividuals ? i : i - InteriorIndividuals));
                    var tree = species switch
                    {
                        0 => TreeSpecies.Broadleaf(seed),
                        1 => TreeSpecies.Conifer(seed),
                        _ => TreeSpecies.Birch(seed),
                    };
                    trees.Add(tree with { Light = LightOf(i), CrownBase = species == 0 && LightOf(i) == TreeLight.Edge ? EdgeBeechCrownBase : tree.CrownBase });
                }
            }

            return trees.MoveToImmutable();
        }

        init;
    }

    /// <summary>The species of a tree variant, the trees' layer's variant index: 0 broadleaf, 1 conifer, 2 birch.</summary>
    /// <param name="variant">From 0 to three times <see cref="TreesPerSpecies"/>, less one.</param>
    /// <returns>The species.</returns>
    public int SpeciesOf(int variant) => variant / TreesPerSpecies;

    /// <summary>The light a tree variant is grown in: interior for a species' first individuals, edge for the rest.</summary>
    /// <param name="variant">From 0 to three times <see cref="TreesPerSpecies"/>, less one.</param>
    /// <returns><see cref="TreeLight.Interior"/> or <see cref="TreeLight.Edge"/>.</returns>
    public TreeLight LightOf(int variant) => variant % TreesPerSpecies < InteriorIndividuals ? TreeLight.Interior : TreeLight.Edge;

    /// <summary>The tree variant a young beech draws, an index into <see cref="Trees"/>: the first edge beech. A spruce's
    /// mesh at that scale is a bare pole with a tip, so young spruces need a Recipe of their own.</summary>
    public int YoungTree => InteriorIndividuals;

    /// <summary>The shrub's individuals.</summary>
    public ImmutableArray<BushRecipe> Shrubs => [.. Enumerable.Range(0, Individuals).Select(i => BushSpecies.Shrub(Seed.From((ulong)i)))];

    /// <summary>The rocks: boulders, then slabs.</summary>
    public ImmutableArray<RockRecipe> Rocks =>
    [
        .. Enumerable.Range(0, Individuals).Select(i => RockRecipe.From(RockShape.Boulder, Seed.From((ulong)i))),
        .. Enumerable.Range(0, Individuals).Select(i => RockRecipe.From(RockShape.Slab, Seed.From((ulong)i))),
    ];

    /// <summary>
    /// The Grass Field's Recipe: N6a's temperate meadow, bare 0.3 m at trunks with a 0.5 m fade under crowns that stop
    /// 0.65 of the daylight, less at shrubs, and bare at rocks; its drifts of daisy, buttercup, campion and dandelion,
    /// the flower heads' kinds (N6c), buttercups the most (the maintainer: "Do the third batch with yellower drifts and more heads"), and
    /// buttercups scattered between them at 15 %, as the buttercup-drift photograph shows. Grass
    /// grows down to no daylight and its woodland kind stands 0.15 m, so the forest floor keeps a sparse, low herb
    /// layer over the litter, about a fifth of full cover under closed crowns (the maintainer's call, N6c-2).
    /// </summary>
    public GrassFieldRecipe GrassField => new()
    {
        Seed = Seed.Derive("grass-field"),
        Layers = [new(Footprint: 0.3f, Fade: 0.5f, Crown: 4, Opacity: 0.65f), new(0.2f, 0.3f, 1, 0.5f), new(0.6f, 0.4f, 0, 0), new(0.2f, 0.3f, 2, 0.6f), new(0.2f, 0.3f, 1, 0.5f)],
        FlowerKinds = [2, 6, 1, 2],
        ScatteredFlowers = 0.15f,
        ScatteredKind = 1,
        LightFloor = 0,
        Kinds = [GrassFieldRecipe.DefaultKinds[0], GrassFieldRecipe.DefaultKinds[1], GrassFieldRecipe.DefaultKinds[2], GrassFieldRecipe.DefaultKinds[3] with { Height = 0.15f }],
    };

    /// <summary>The grass's flower heads and fallen leaves: the default heads, and the forest's broadleaf and birch leaves.</summary>
    public FlowerHeadRecipe FlowerHeads => new() { Seed = Seed.Derive("flower-heads") };

    /// <summary>The Scatter Recipe for a body of <paramref name="radius"/>.</summary>
    /// <param name="radius">The home body's radius in metres.</param>
    /// <param name="density">The share of trees, shrubs and rocks to keep, from 0 to 1: lower for a Quality that draws fewer.</param>
    /// <param name="mantle">Whether the edge's tall shrubs and young beeches stand. Their layers exist either way, empty without.</param>
    /// <returns>Trees, shrubs and rocks on the CPU; grass and flowers grow on the GPU from the Grass Field.</returns>
    public ScatterRecipe Scatter(double radius, double density = 1, bool mantle = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(density);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(density, 1);
        // Each variant takes its species' share in its own context and none in the other; an Open tree draws an edge one.
        var interior = ImmutableArray.CreateBuilder<int>(3 * TreesPerSpecies);
        var edge = ImmutableArray.CreateBuilder<int>(3 * TreesPerSpecies);
        for (var variant = 0; variant < 3 * TreesPerSpecies; variant++)
        {
            var inside = LightOf(variant) == TreeLight.Interior;
            interior.Add(inside ? SpeciesShares[SpeciesOf(variant)] : 0);
            edge.Add(inside ? 0 : EdgeShares[SpeciesOf(variant)]);
        }

        var interiorWeights = interior.MoveToImmutable();
        var edgeWeights = edge.MoveToImmutable();

        return new ScatterRecipe(Seed, radius,
        [
            new ScatterLayer("trees", 2.0)
            {
                Density = 0.74406 * density,
                MinAltitude = TreeLine,
                MaxAltitude = TreeTop,
                MaxSlope = TreeMaxSlope,
                Weights = interiorWeights,
                MinScale = 0.85f,
                MaxScale = 1.25f,
                Context = new ScatterLightContext(ContextRadius) { Open = edgeWeights, Edge = edgeWeights, Interior = interiorWeights },
            },
            new ScatterLayer("shrubs", 1.5)
            {
                Density = 0.03189 * density,
                MinAltitude = TreeLine - ShrubFringe,
                MaxAltitude = TreeTop,
                MaxSlope = 35,
                Clearance = 1.2,
                Weights = [.. Enumerable.Repeat(1, Individuals)],
                MinScale = 0.7f,
                MaxScale = 1.4f,
                Sink = 0.1,
                Footprints = [.. Enumerable.Repeat(0.15, Individuals)],
            },
            new ScatterLayer("rocks", 4.0)
            {
                Density = 0.02126 * density,
                Clearance = 1.5,
                MaxSlope = 35,
                Weights = [.. Enumerable.Repeat(2, Individuals), .. Enumerable.Repeat(1, Individuals)],
                MinScale = 0.5f,
                MaxScale = 1.6f,
                // The radius a rock stands on: a boulder's flanks curve clear of the ground. A slab's base is nearly as wide
                // as the slab, about 0.52 m, but an upright slab sunk by that is all but buried at 25 degrees, so it takes
                // less and a corner may stand a few centimetres clear past 20 (#315). A test holds both against the meshes.
                Sink = 0.08,
                Footprints = [.. Enumerable.Repeat(0.3, Individuals), .. Enumerable.Repeat(0.3, Individuals)],
            },
            // The edge's mantle, after the rocks so that the layers before it stand where they did. So dense a layer's
            // count follows its spacing, not its density, so a lower density spaces it wider too.
            new ScatterLayer("young-trees", 3.2 / Math.Sqrt(density))
            {
                Density = mantle ? density : 0,
                MinAltitude = TreeLine - YoungFringe,
                MaxAltitude = TreeLine + YoungDepth,
                MaxSlope = TreeMaxSlope,
                Clearance = 1.2,
                Weights = [1],
                MinScale = 0.45f,
                MaxScale = 0.7f,
            },
            new ScatterLayer("mantle", 1.4 / Math.Sqrt(density))
            {
                Density = mantle ? 0.9566 * density : 0,
                MinAltitude = TreeLine - MantleFringe,
                MaxAltitude = TreeLine + MantleDepth,
                MaxSlope = 35,
                Clearance = 0.8,
                Weights = [.. Enumerable.Repeat(1, Individuals)],
                MinScale = 1.3f,
                MaxScale = 2.4f,
                Sink = 0.1,
                Footprints = [.. Enumerable.Repeat(0.15, Individuals)],
            },
        ]);
    }
}
