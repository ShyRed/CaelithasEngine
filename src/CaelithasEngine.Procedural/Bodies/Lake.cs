using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A lake, or a dry basin's bed, as the Bake finds it on the ground's own height.</summary>
/// <param name="Id">The lowest number of its cells, and their value in layer <c>lake</c>.</param>
/// <param name="Level">Where its water stands, in metres above the sea.</param>
/// <param name="Spill">The first dry cell on the water's way out. It stands exactly at the level. Two lakes may share it. −1 for a basin that
/// doesn't run over.</param>
/// <param name="Outlet">Where the water goes from there; −1 as for <paramref name="Spill"/>.</param>
/// <param name="Cells">How many cells are under water, and in a dry basin how many its bed has.</param>
internal readonly record struct Lake(int Id, float Level, int Spill, int Outlet, int Cells)
{
    /// <summary>Whether no water leaves it but into the air.</summary>
    public bool IsClosed => Spill < 0;

    /// <summary>All lakes of a map, by <see cref="Id"/>.</summary>
    /// <param name="map">With the layers <c>height</c>, <c>downstream</c> and <c>lake</c>, and <c>lake-level</c> where basins may be dry; one made
    /// without drainage has no lakes.</param>
    [Deterministic]
    public static Lake[] Of(BodyMap map)
    {
        if (!map.Layers.Any(layer => layer.Name == DrainageStage.Lake))
        {
            return [];
        }

        var (grid, height) = (map.Grid, map.Layer<float>(HeightStage.Layer));
        var (downstream, lake) = (map.Layer<byte>(DrainageStage.Downstream), map.Layer<int>(DrainageStage.Lake));
        var level = map.Find<float>(LakeStage.Level);
        var (cells, isEnd) = (new int[grid.Count], new bool[grid.Count]);
        var count = 0;
        for (var cell = 0; cell < cells.Length; cell++)
        {
            if (lake[cell] >= 0)
            {
                count += cells[lake[cell]]++ == 0 ? 1 : 0;
                isEnd[lake[cell]] |= downstream[cell] == DrainageStage.Ends;
            }
        }

        var lakes = new Lake[count];
        count = 0;
        for (var id = 0; id < cells.Length; id++)
        {
            if (cells[id] > 0)
            {
                // By where its water ends and not by one cell's way: a dry basin's bed may lie around a full lake, and lead into that first.
                if (isEnd[id])
                {
                    lakes[count++] = new Lake(id, level![id], -1, -1, cells[id]);
                    continue;
                }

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
