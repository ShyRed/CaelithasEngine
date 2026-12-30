using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The small rivers and dry valleys of a body's regions (<see cref="RegionRivers"/>), as far as the solves are there that say where they
/// run.</summary>
/// <remarks>What it gives follows from the solves alone. Any thread may ask; two that ask for the same at once both make it.</remarks>
[Deterministic]
internal sealed class SmallRivers
{
    private readonly BakeRegions _cut;
    private readonly MapShape _shape;
    private readonly BodyWaters _waters;
    private readonly double _wet;
    private readonly double _least;
    private readonly Made?[] _made;

    /// <param name="cut">How the body is cut.</param>
    /// <param name="shape">What its coarse map gives to all ground.</param>
    /// <param name="waters">Its large rivers and other waters, with all ends found.</param>
    /// <param name="recipe">What the body is made from: how wide the narrowest river and the narrowest dry valley's are.</param>
    public SmallRivers(BakeRegions cut, MapShape shape, BodyWaters waters, in BodyRecipe recipe)
    {
        (_cut, _shape, _waters, _made) = (cut, shape, waters, new Made?[cut.Count]);
        (_least, _wet) = recipe.Narrowest;
    }

    /// <summary>Whether a body has any: not where its Recipe asks for no valley narrower than its large rivers are. Then nothing of its ground waits for
    /// solves farther off than its own.</summary>
    /// <param name="recipe">What the body is made from.</param>
    /// <param name="cells">Its coarse cells.</param>
    public static bool AreOn(in BodyRecipe recipe, int cells) => recipe.Narrowest.Valley < RiverShape.LargeFrom(recipe.Radius, cells);

    /// <summary>What it keeps in memory.</summary>
    public long Bytes
    {
        get
        {
            var bytes = 0L;
            foreach (ref var made in _made.AsSpan())
            {
                bytes += Volatile.Read(ref made) is { } held ? held.Rivers.Bytes + held.Cells.Bytes : 0;
            }

            return bytes;
        }
    }

    /// <summary>A region's small rivers.</summary>
    /// <param name="region">The region.</param>
    /// <param name="solves">Its solves, as for <see cref="BakeRegions.Finish"/>.</param>
    /// <param name="finished">Its ground from them, NaN where one is missing; null to make it when it is needed.</param>
    /// <param name="orMore">Whether rivers from more solves will do: what was final stays as it is.</param>
    /// <returns>Null while none can be known.</returns>
    public RiverCells? Of(int region, ReadOnlySpan<BodyMap?> solves, BakedRegion? finished = null, bool orMore = false)
    {
        var there = 0;
        for (var k = 0; k < solves.Length; k++)
        {
            there |= solves[k] is null ? 0 : 1 << k;
        }

        if (there == 0)
        {
            Forget(region);
            return null;
        }

        var before = Volatile.Read(ref _made[region]);
        if (before is not null && (before.There == there || (orMore && (before.There & there) == there)))
        {
            return before.Cells;
        }

        finished ??= _cut.Finish(region, RegionSolveGenerator.Layer, solves);
        var known = before is not null && (before.There & ~there) == 0 ? before.Rivers : null;
        var rivers = RegionRivers.Of(_cut, region, finished.Cells, solves, _shape, _waters, _least, _wet, known);
        rivers.RiverEnds.Go(int.MaxValue);
        var made = new Made(there, rivers, rivers.ByCell());

        // Another thread may have made more meanwhile.
        for (var held = before; !ReferenceEquals(held, made) && (held is null || (held.There & there) != there);)
        {
            var found = Interlocked.CompareExchange(ref _made[region], made, held);
            held = ReferenceEquals(found, held) ? made : found;
        }

        return made.Cells;
    }

    /// <summary>Lets go of a region's. Whoever holds them may go on using them.</summary>
    public void Forget(int region) => Volatile.Write(ref _made[region], null);

    private sealed record Made(int There, RegionRivers Rivers, RiverCells Cells);
}
