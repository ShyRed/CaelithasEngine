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
/// everywhere, and grass covers the ground, keeping clear of trunks and rocks.
/// </para>
/// <para>
/// Trees are one layer with three species as variants, so Matérn thinning spaces trunks of every species alike: a 2 m
/// hard core with about 550 stems a hectare on open ground, the interior density the research recommends over the
/// exit criterion's 400. Each species has <see cref="Individuals"/> individuals, Seeds 0 upward of the species
/// Recipes the checked-in Preview contact sheets show (samples/CaelithasKingdoms/preview).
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

    /// <summary>Individuals of each tree species, and of the shrub and each rock: Seeds 0 to this less one.</summary>
    public int Individuals { get; init; } = 3;

    /// <summary>The lowest ground trees grow on, in metres above the body's radius: the forest's edge.</summary>
    public double TreeLine { get; init; } = 292;

    /// <summary>The highest ground trees grow on, in metres above the body's radius.</summary>
    public double TreeTop { get; init; } = 1_800;

    /// <summary>How far below <see cref="TreeLine"/> shrubs grow, in metres of altitude: the fringe before the forest.</summary>
    public double ShrubFringe { get; init; } = 4;

    /// <summary>The trees' share by species, broadleaf, conifer and birch, in hundredths.</summary>
    public ImmutableArray<int> SpeciesShares { get; init; } = [45, 30, 25];

    /// <summary>The layers' order in <see cref="Scatter"/>.</summary>
    public const int TreeLayer = 0, ShrubLayer = 1, RockLayer = 2, GrassLayer = 3;

    /// <summary>The tree species' Recipes, broadleaf, conifer and birch, each species' individuals together.</summary>
    public ImmutableArray<TreeRecipe> Trees
    {
        get
        {
            var trees = ImmutableArray.CreateBuilder<TreeRecipe>(3 * Individuals);
            for (var i = 0; i < Individuals; i++)
            {
                trees.Add(TreeSpecies.Broadleaf(Seed.From((ulong)i)));
            }

            for (var i = 0; i < Individuals; i++)
            {
                trees.Add(TreeSpecies.Conifer(Seed.From((ulong)i)));
            }

            for (var i = 0; i < Individuals; i++)
            {
                trees.Add(TreeSpecies.Birch(Seed.From((ulong)i)));
            }

            return trees.MoveToImmutable();
        }
    }

    /// <summary>The shrub's individuals.</summary>
    public ImmutableArray<BushRecipe> Shrubs => [.. Enumerable.Range(0, Individuals).Select(i => BushSpecies.Shrub(Seed.From((ulong)i)))];

    /// <summary>The rocks: boulders, then slabs.</summary>
    public ImmutableArray<RockRecipe> Rocks =>
    [
        .. Enumerable.Range(0, Individuals).Select(i => RockRecipe.From(RockShape.Boulder, Seed.From((ulong)i))),
        .. Enumerable.Range(0, Individuals).Select(i => RockRecipe.From(RockShape.Slab, Seed.From((ulong)i))),
    ];

    /// <summary>The ground's Clumps: meadow grass, then flowering grass.</summary>
    public ImmutableArray<GrassRecipe> Grass => [GrassSpecies.Meadow(Seed.From(0)), GrassSpecies.Flowers(Seed.From(0))];

    /// <summary>The Scatter Recipe for a body of <paramref name="radius"/>.</summary>
    /// <param name="radius">The home body's radius in metres.</param>
    /// <param name="density">The share of trees, shrubs and rocks to keep, from 0 to 1: lower for a Quality that draws fewer.</param>
    /// <returns>Trees, shrubs and rocks on the CPU, then grass and flowers on the GPU.</returns>
    public ScatterRecipe Scatter(double radius, double density = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(density);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(density, 1);
        var species = ImmutableArray.CreateBuilder<int>(3 * Individuals);
        foreach (var share in SpeciesShares)
        {
            for (var i = 0; i < Individuals; i++)
            {
                species.Add(share);
            }
        }

        return new ScatterRecipe(Seed, radius,
        [
            new ScatterLayer("trees", 2.0)
            {
                Density = 0.7 * density,
                MinAltitude = TreeLine,
                MaxAltitude = TreeTop,
                MaxSlope = 32,
                Weights = species.MoveToImmutable(),
                MinScale = 0.85f,
                MaxScale = 1.25f,
            },
            new ScatterLayer("shrubs", 1.5)
            {
                Density = 0.03 * density,
                MinAltitude = TreeLine - ShrubFringe,
                MaxAltitude = TreeTop,
                MaxSlope = 35,
                Clearance = 1.2,
                Weights = [.. Enumerable.Repeat(1, Individuals)],
                MinScale = 0.7f,
                MaxScale = 1.4f,
            },
            new ScatterLayer("rocks", 4.0)
            {
                Density = 0.02 * density,
                Clearance = 1.5,
                Weights = [.. Enumerable.Repeat(2, Individuals), .. Enumerable.Repeat(1, Individuals)],
                MinScale = 0.5f,
                MaxScale = 1.6f,
            },
            new ScatterLayer("grass", 0.2)
            {
                MaxSlope = 40,
                Clearance = 0.8,
                Weights = [4, 1],
                MinScale = 0.8f,
                MaxScale = 1.3f,
                Gpu = true,
            },
        ]);
    }
}
