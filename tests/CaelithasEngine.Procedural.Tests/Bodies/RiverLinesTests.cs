using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>Rivers as they are drawn from far above, on grids too coarse to find them by themselves.</summary>
public sealed class RiverLinesTests
{
    private static readonly double3[] Nowhere = [];

    // A sample heard of a river only as far as its banks reach, 260 m at most, and from 90 km up samples lie over a kilometre apart: of ten kilometres of river
    // wide enough to be seen, six to nine and a half weren't drawn (#635). Nodes beside each other say the same where they meet, or lines would break there.
    [Theory]
    [InlineData(1, 90_000)]
    [InlineData(1, 1_200_000)]
    [InlineData(0.0625, 30_000)]
    public void Rivers_SeenFromSpace_AreWholeLines(double size, double height)
    {
        var recipe = new BodyRecipe { Seed = 1, Radius = size * 6_371_000 };
        var sight = RiverSight.Of(recipe, SharedBodies.Bake(recipe), Nowhere, 0, threads: 1);
        var (count, random) = (new RiverSight.Count(), new Random(3));
        foreach (var place in sight.Places(random).Take(3))
        {
            count.Add(sight.Look(place, height));
        }

        Assert.True(count.Length > 20 * height / 1_000 && count.Lost < 0.03, $"Of {count.Length / 1_000:F0} km of river {count.Lost:P1} aren't drawn, in {count.Gaps} gaps: {string.Join(", ", Enum.GetValues<RiverSight.Cause>().Select(cause => $"{cause} {count.Missing[(int)cause] / 1_000:F0} km"))}.");

        var (seen, shared, near) = (new Dictionary<(int, double3), uint>(), 0, 0);
        var chunk = new SurfaceChunk();
        foreach (var place in sight.Places(random).Take(6))
        {
            var node = CubeSphere.NodeAt(place, 5 + (near % 3));
            foreach (var one in (NodeId[])[node, node.Neighbour(NodeEdges.MinX), node.Neighbour(NodeEdges.MaxY)])
            {
                sight.Ground.Build(one, chunk);
                chunk.BuildLiquid(sight.Ground);
                for (var k = 0; k < 4 * SurfaceChunk.Quads && !chunk.RiverLines.IsEmpty; k++)
                {
                    var (along, side) = (k % SurfaceChunk.Quads, k / SurfaceChunk.Quads);
                    var (i, j) = side switch { 0 => (along, 0), 1 => (SurfaceChunk.Quads, along), 2 => (SurfaceChunk.Quads - along, SurfaceChunk.Quads), _ => (0, SurfaceChunk.Quads - along) };
                    var (key, line) = ((one.Level, CubeSphere.LatticeDirection(one, i, j, SurfaceChunk.Quads)), chunk.RiverLines[SurfaceChunk.IndexOf(i, j)] & ~SurfaceChunk.HasThird);
                    if (!seen.TryAdd(key, line))
                    {
                        shared += (line & 0x3FFFFFFF) != 0 ? 1 : 0;
                        Assert.Equal(seen[key], line);
                    }
                }
            }

            near++;
        }

        Assert.True(shared > 50, $"{shared} places two Nodes share have a river near.");
    }
}
