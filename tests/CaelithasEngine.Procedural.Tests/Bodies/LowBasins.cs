using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>The ground about a body's basins under the sea's level, looked at point by point, with the rivers and lakes that all regions share.</summary>
internal sealed record LowBasins(int Dry, int Taken, int Points, IReadOnlyList<string> Walls)
{
    public override string ToString() => $"{Dry} pieces dry, {Taken} coarse cells taken, {Points} points, {Walls.Count} walls";

    public static LowBasins Of(BodyRecipe recipe, BodyMap map, int perCell = 12)
    {
        var shape = new MapShape(recipe, map);
        var wear = CoarseWear.Of(recipe, map, shape)!;
        wear.Lay(int.MaxValue);
        wear.BodyWaters.Ends.Go(int.MaxValue);
        var (held, fine) = (wear.Waters, BodyGrid.Whole(BakeRegions.Fineness * map.Grid.Size));
        var ground = new MapGround(shape, new RiverField(recipe.Seed, recipe.Radius, fine.Size, wear.BodyWaters, RiverField.ShareOf(recipe, map), wear.BodyWaters.Lakes), shape.LevelErrors(octaves: MapGround.SmoothOctaves));

        // The cells of all of them and three around, as squares of points on the cube's face.
        var cells = held.DryPieces.SelectMany(piece => piece.Cells).Concat(held.Taken.SelectMany(block => Enumerable.Range(0, 16).Select(k => held.FirstCellOf(block) + (k % 4) + (k / 4 * fine.Size)))).ToHashSet();
        foreach (var cell in cells.ToArray())
        {
            var (face, x, y) = fine.Place(cell);
            cells.UnionWith(Enumerable.Range(0, 49).Select(k => (X: x + (k % 7) - 3, Y: y + (k / 7) - 3)).Where(at => at.X >= 0 && at.Y >= 0 && at.X < fine.Size && at.Y < fine.Size).Select(at => BodyGrid.Number(face, at.X, at.Y, fine.Size)));
        }

        var (points, walls) = (0, new List<string>());
        Parallel.ForEach(cells, new ParallelOptions { MaxDegreeOfParallelism = 4 }, cell =>
        {
            // One row and column more than the cell has, so that its edges are looked over too.
            var (heights, levels, ways) = (new double[(perCell + 1) * (perCell + 1)], new double[(perCell + 1) * (perCell + 1)], new double3[(perCell + 1) * (perCell + 1)]);
            var (face, x, y) = fine.Place(cell);
            for (var k = 0; k < heights.Length; k++)
            {
                var at = CubeSphere.Direction(face, (x + ((double)(k % (perCell + 1)) / perCell)) / fine.Size, (y + ((double)(k / (perCell + 1)) / perCell)) / fine.Size);
                (ways[k], (heights[k], levels[k])) = (at, Look(at));
            }

            Interlocked.Add(ref points, heights.Length);
            for (var k = 0; k < heights.Length; k++)
            {
                foreach (var next in (ReadOnlySpan<int>)[k % (perCell + 1) < perCell ? k + 1 : k, k + perCell + 1 < heights.Length ? k + perCell + 1 : k])
                {
                    if (heights[k] < 0 && heights[next] < 0 && (levels[k] == 0) != (levels[next] == 0) && Math.Min(levels[k], levels[next]) < 0 && IsWall(Look, ways[k], ways[next], recipe.Radius))
                    {
                        lock (walls)
                        {
                            walls.Add($"cell {cell}: {heights[k]:F0} m with water at {levels[k]:F0} m beside {heights[next]:F0} m with water at {levels[next]:F0} m");
                        }
                    }
                }
            }
        });
        return new LowBasins(held.DryPieces.Count, held.Taken.Count, points, walls);

        (double Height, double Level) Look(double3 at)
        {
            var height = ground.Height(at, 0, null, null, true, 0, out var water);
            return (height, water.Highest(0));
        }
    }

    /// <summary>Whether the water's level jumps somewhere between two places, over ground that lies under the higher of the two: looked for by halves until
    /// they are a metre apart.</summary>
    public static bool IsWall(Func<double3, (double Height, double Level)> look, double3 from, double3 to, double radius)
    {
        var (one, other) = (look(from), look(to));
        while ((to - from).Length() * radius > 1)
        {
            var middle = SphereWays.Unit(from + to);
            var here = look(middle);
            (from, one, to, other) = Math.Abs(one.Level - here.Level) >= Math.Abs(here.Level - other.Level) ? (from, one, middle, here) : (middle, here, to, other);
        }

        return Math.Abs(one.Level - other.Level) > 3 && Math.Max(one.Height, other.Height) < Math.Max(one.Level, other.Level) - 0.5;
    }
}
