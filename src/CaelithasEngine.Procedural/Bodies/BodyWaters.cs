using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A body's waters that come from the coarse map alone: its large rivers as curves, and where a river, a lake or a shore
/// lies.</summary>
/// <remarks>Made once for a body and then only read, from any thread.</remarks>
[Deterministic]
[GameplayOutput]
internal sealed class BodyWaters
{
    private readonly HeldWaters _held;
    private readonly BodyGrid _grid;
    private readonly MapShape _shape;
    private readonly (Fbm Broad, Fbm Fine) _noise;

    /// <param name="recipe">What the body is made from.</param>
    /// <param name="grid">The whole body's fine cells.</param>
    /// <param name="shape">What its coarse map gives to all ground.</param>
    /// <param name="held">Its waters on fine cells.</param>
    public BodyWaters(in BodyRecipe recipe, BodyGrid grid, MapShape shape, HeldWaters held)
    {
        (_held, _grid, _shape, _noise) = (held, grid, shape, shape.Noise(0, RegionHeightStage.Held));
        Rivers = LargeRivers.Of(held, new FineGround(shape, _grid), _grid, new RiverShape(recipe.Seed, recipe.Radius, _grid.Size, HeightLimits.Of(new BodyInput(recipe)).Scale), recipe.SmallestRiver);
    }

    /// <summary>The large rivers, those of them that are as wide as the Recipe's smallest.</summary>
    public RiverNetwork Rivers { get; }

    /// <summary>Whether a large river, a lake or the sea is in a place's fine cell or in one beside it, so that on dry ground a shore is
    /// near. What would change the ground there has to stay away or let the water through.</summary>
    /// <remarks>Some microseconds. It knows no smaller rivers and lakes: those are each Bake Region's. A river the ground holds counts, even one
    /// narrower than the Recipe's smallest.</remarks>
    /// <param name="direction">A unit direction.</param>
    /// <returns>The first of river, lake and sea that is there, <see cref="Water.None"/> where all is land.</returns>
    public Water Near(double3 direction)
    {
        var cell = _grid.CellAt(direction);
        var nearest = At(cell);
        for (var slot = 0; slot < BodyGrid.Slots && nearest != Water.River; slot++)
        {
            if (_grid.Neighbour(cell, slot) is >= 0 and var beside && At(beside) is not Water.None and var water)
            {
                nearest = nearest == Water.None || water < nearest ? water : nearest;
            }
        }

        return nearest;
    }

    // Ponds on a river's way count as lakes: it runs through them.
    private Water At(int cell)
    {
        var height = FineGround.At(_shape, _grid.Direction(cell), _noise.Broad, _noise.Fine);
        return _held.At(cell, height, out _) is not Water.None and var water ? water : height < 0 ? Water.Lake : Water.None;
    }
}
