using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A hollow full to its lowest sill, as the Bake finds it on the ground's own height.</summary>
/// <param name="Id">The lowest number of its cells, and their value in layer <c>lake</c>.</param>
/// <param name="Level">Metres above the sea.</param>
/// <param name="Spill">The first dry cell on the water's way out. It stands exactly at the level. Two lakes may share it.</param>
/// <param name="Outlet">Where the water goes from there.</param>
/// <param name="Cells">How many cells are under water.</param>
internal readonly record struct Lake(int Id, float Level, int Spill, int Outlet, int Cells)
{
    /// <summary>All lakes of a map, by <see cref="Id"/>.</summary>
    /// <param name="map">With the layers <c>height</c>, <c>downstream</c> and <c>lake</c>; one made without drainage has no
    /// lakes.</param>
    [Deterministic]
    public static Lake[] Of(BodyMap map)
    {
        if (!map.Layers.Any(layer => layer.Name == DrainageStage.Lake))
        {
            return [];
        }

        var (grid, height) = (map.Grid, map.Layer<float>(HeightStage.Layer));
        var (downstream, lake) = (map.Layer<byte>(DrainageStage.Downstream), map.Layer<int>(DrainageStage.Lake));
        var cells = new int[grid.Count];
        var count = 0;
        for (var cell = 0; cell < cells.Length; cell++)
        {
            if (lake[cell] >= 0)
            {
                count += cells[lake[cell]]++ == 0 ? 1 : 0;
            }
        }

        var lakes = new Lake[count];
        count = 0;
        for (var id = 0; id < cells.Length; id++)
        {
            if (cells[id] > 0)
            {
                var spill = id;
                while (lake[spill] == id)
                {
                    spill = grid.Neighbour(spill, downstream[spill]);
                }

                lakes[count++] = new Lake(id, height[spill], spill, grid.Neighbour(spill, downstream[spill]), cells[id]);
            }
        }

        return lakes;
    }
}
