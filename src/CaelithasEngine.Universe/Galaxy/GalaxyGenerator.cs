using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Stars;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Universe.Galaxy;

/// <summary>A star of a Galaxy: its Star Id, where it is in its Sector, and what kind of star it is.</summary>
/// <param name="Id">Its Sector and index; <see cref="StarSystemRecipe"/> takes it to build its Star System.</param>
/// <param name="Offset">Its position from the Sector's centre, in metres along the Galaxy's axes, within half an edge.</param>
/// <param name="Star">The star, the same one its Star System has.</param>
public readonly record struct GalaxyStar(StarId Id, double3 Offset, Star Star);

/// <summary>The input of <see cref="GalaxyGenerator"/>: a Galaxy and one of its Sectors.</summary>
/// <param name="Galaxy">The Galaxy.</param>
/// <param name="Sector">The Sector, in the Galaxy's frame.</param>
[Deterministic]
public readonly record struct SectorRecipe(GalaxyRecipe Galaxy, long3 Sector) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Galaxy);
        writer.Write(Sector.X);
        writer.Write(Sector.Y);
        writer.Write(Sector.Z);
    }
}

/// <summary>Every star in one Sector of a Galaxy.</summary>
[GameplayOutput]
public sealed class GalaxySector
{
    private readonly GalaxyStar[] _stars;

    internal GalaxySector(long3 sector, GalaxyStar[] stars)
    {
        Sector = sector;
        _stars = stars;
    }

    /// <summary>The Sector.</summary>
    public long3 Sector { get; }

    /// <summary>Its stars, brightest Tier first and in candidate order within each.</summary>
    public ReadOnlySpan<GalaxyStar> Stars => _stars;
}

/// <summary>Generates a Galaxy's stars, Sector by Sector: the stars a sky shows and a player can visit.</summary>
/// <remarks>
/// <para>
/// Stars are drawn per Star Tier (<see cref="StarTiers"/>) over Sector Blocks: Tier <c>t</c>'s count in a Block is
/// Poisson from the highest density in it (<see cref="GalaxyShape"/>) times the Tier's share, and each candidate,
/// placed uniformly in the Block, is kept with probability density over that highest density. So the stars in any
/// Sector are a Poisson draw from the density, while a bright Tier's Blocks are large enough that a sky query visits a
/// few thousand of them, not millions of Sectors. Seeds: a Block's is its Tier and coordinates under the Galaxy's Seed;
/// candidate <c>j</c>'s position is that Seed's <c>At(j)</c>; a star's kind comes from its Star Id
/// (<see cref="StarId.SeedIn"/>), so the Star System generated from that Id has the same star.
/// </para>
/// <para>
/// A Star Id's index is <c>tier · 2^24 + j</c>. A Sector's stars come from every Tier's Block around it; a Block of a
/// bright Tier spans thousands of light-years, so this takes a few microseconds per Sector (Bench
/// <c>Universe.GalaxySector</c>). Not a hot path: it allocates the output.
/// </para>
/// </remarks>
[Deterministic]
public sealed class GalaxyGenerator : Generator<SectorRecipe, GalaxySector>
{
    /// <inheritdoc/>
    public override string Id => "galaxy-sector";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <summary>The Star Tier a Star Id's index names.</summary>
    public static int TierOf(StarId id) => id.Index >> StarTiers.IndexBits;

    /// <summary>The kind of star a Star Id names in the Galaxy of <paramref name="galaxy"/>, whether or not the Galaxy's density put one there.</summary>
    /// <remarks>Depends only on the Seed and the Id, not on the Galaxy's shape: what <see cref="StarSystemGenerator"/> builds around.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The index is negative or names no Tier.</exception>
    public static Star StarOf(Seed galaxy, StarId id)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(id.Index);
        return StarTiers.Sample(id.SeedIn(galaxy), TierOf(id));
    }

    /// <summary>Finds the star a Star Id names, if the Galaxy has one there.</summary>
    /// <returns><see langword="false"/> when the index names no candidate of its Block, a candidate in another Sector, or one the density thinned out.</returns>
    public static bool TryGetStar(in GalaxyRecipe galaxy, StarId id, out GalaxyStar star)
    {
        star = default;
        var tier = TierOf(id);
        if (id.Index < 0 || tier >= StarTiers.Count)
        {
            return false;
        }

        var model = new GalaxyModel(galaxy.Shape);
        var block = new Block(model, SectorBlocks.Root(galaxy.Seed), tier, id.Sector);
        var j = id.Index & (StarTiers.MaxStarsPerBlock - 1);
        if (j >= block.Count || !block.TryCandidate(model, j, id.Sector, out var offset))
        {
            return false;
        }

        star = new GalaxyStar(id, offset * UniversePosition.SectorEdge, StarTiers.Sample(id.SeedIn(galaxy.Seed), tier));
        return true;
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">A value of the Galaxy's shape is out of range.</exception>
    public override GalaxySector Generate(in SectorRecipe recipe, in GenContext context)
    {
        var model = new GalaxyModel(recipe.Galaxy.Shape);
        var root = SectorBlocks.Root(recipe.Galaxy.Seed);
        var stars = new List<GalaxyStar>();
        for (var tier = StarTiers.Count - 1; tier >= 0; tier--)
        {
            context.ThrowIfCancelled();
            var block = new Block(model, root, tier, recipe.Sector);
            for (var j = 0; j < block.Count; j++)
            {
                if (block.TryCandidate(model, j, recipe.Sector, out var offset))
                {
                    var id = new StarId(recipe.Sector, (tier << StarTiers.IndexBits) | j);
                    stars.Add(new GalaxyStar(id, offset * UniversePosition.SectorEdge, StarTiers.Sample(id.SeedIn(recipe.Galaxy.Seed), tier)));
                }
            }
        }

        return new GalaxySector(recipe.Sector, [.. stars]);
    }

    // One Tier's Block around a Sector: its Seed, density bounds and candidate count.
    private readonly struct Block
    {
        private readonly Seed _seed;
        private readonly long3 _origin;
        private readonly int _size;
        private readonly double _upper;
        private readonly double _lower;

        public Block(GalaxyModel model, Seed root, int tier, long3 sector)
        {
            var level = StarTiers.BlockLevel(tier);
            _size = 1 << level;
            var block = new long3(sector.X >> level, sector.Y >> level, sector.Z >> level);
            _origin = new long3(block.X << level, block.Y << level, block.Z << level);
            _seed = SectorBlocks.Of(root, tier, block.X, block.Y, block.Z);
            model.Bounds(_origin.X - 0.5, _origin.Y - 0.5, _origin.Z - 0.5, _origin.X + _size - 0.5, _origin.Y + _size - 0.5, _origin.Z + _size - 0.5, out _upper, out _lower);
            var volume = (double)_size * _size * _size;
            Count = SectorBlocks.Count(_seed, _upper * volume * StarTiers.Share(tier));
        }

        public int Count { get; }

        // Candidate j, if it lies in the Sector and survives thinning: its offset from the Sector's centre, in Sectors.
        public bool TryCandidate(GalaxyModel model, int j, long3 sector, out double3 offset)
        {
            var candidate = SectorBlocks.Candidate(_seed, j);
            SectorBlocks.Place(candidate, _origin, _size, out var at, out offset);
            return at == sector && SectorBlocks.Keep(model, candidate, at, offset, _upper, _lower);
        }
    }
}
