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
    [InlineData(1, 90_000, Traits = ["Category", "Slow"])]
    [InlineData(1, 1_200_000, Traits = ["Category", "Slow"])]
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

        Assert.True(count.Length > 20 * height / 1_000 && count.Lost < 0.06, $"Of {count.Length / 1_000:F0} km of river {count.Lost:P1} aren't drawn, in {count.Gaps} gaps: {string.Join(", ", Enum.GetValues<RiverSight.Cause>().Select(cause => $"{cause} {count.Missing[(int)cause] / 1_000:F0} km"))}.");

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
        Assert.Equal(0, ParallelAllocations.EachTime(() =>
        {
            sight.Ground.Build(chunk.Node, chunk);
            chunk.BuildLiquid(sight.Ground);
        }));

        // A game may turn them off (BodyList.LeastFarRiver).
        var none = new RiverLines(sight.Field, sight.Field.Large!, recipe.Radius, double.PositiveInfinity).Lay(chunk.Node, 1, null, showsSmall: false);
        for (var k = 0; k < SurfaceChunk.TileLength; k++)
        {
            var water = RiverWater.None;
            none.Tell(k, 0, ref water);
            Assert.Equal(RiverWater.None, water);
        }

        // A body whose rivers are all small, those of its regions, has them from afar too. Here its own stand in for a region's.
        var fine = sight.Field.FineSize;
        var nothing = new RiverEnds(new RiverNetwork(BodyGrid.Whole(fine), new RiverShape(1, recipe.Radius, fine, 1, new BodyField(SharedBodies.Bake(recipe), HeightStage.Layer)), 0, []), recipe.Radius);
        nothing.Go(int.MaxValue);
        var small = new RiverLines(sight.Field, new RiverCells(nothing, _ => -1, fine), recipe.Radius, RiverLines.UsualLeast)
            .Lay(CubeSphere.NodeAt(sight.Places(random).First(), 6), 1, sight.Field.Large, showsSmall: true);
        Assert.Contains(Enumerable.Range(0, SurfaceChunk.TileLength), k =>
        {
            var water = RiverWater.None;
            small.Tell(k, 0, ref water);
            return water.Width > 0;
        });
    }

    // On the way down finer Nodes take over, whose samples find a river by themselves. On the first grid that is told of them instead, a river wide enough for its
    // bends to show lies where it is, and is as wide: nothing jumps to the side, and the line lies in its bed.
    [Theory]
    [InlineData(1, Traits = ["Category", "Slow"])]
    [InlineData(0.0625, Traits = ["Category", "Slow"])]
    public void Rivers_LieInTheirBeds_WhereFinerNodesTakeOver(double size)
    {
        var recipe = new BodyRecipe { Seed = 1, Radius = size * 6_371_000 };
        var sight = RiverSight.Of(recipe, SharedBodies.Bake(recipe), Nowhere, 0, threads: 1);
        var level = 0;
        while (sight.FarLines.AreFor(Math.PI / 2 / ((long)SurfaceChunk.Quads << (level + 1))))
        {
            level++;
        }

        var (spacing, samples) = (DetailView.Spacing(recipe.Radius, level), new LiquidSample[SurfaceChunk.TileLength]);
        var (beside, off, wide) = (0, new List<double>(), new List<double>());
        foreach (var place in sight.Places(new Random(5)).Take(12))
        {
            var node = CubeSphere.NodeAt(place, level);
            sight.Ground.BuildLiquid(node, samples);
            for (var k = 0; k < SurfaceChunk.Samples * SurfaceChunk.Samples; k += 3)
            {
                var (i, j) = (k % SurfaceChunk.Samples, k / SurfaceChunk.Samples);
                var own = sight.Ground.SampleLiquid(CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads));
                var told = samples[SurfaceChunk.IndexOf(i, j)];
                if (own.RiverWidth > 0.75 * spacing && !own.IsJoining && Math.Abs(own.Across) < own.RiverWidth)
                {
                    beside++;
                    // A bed's own pieces are up to two and a half widths long, so it lies off the river's curve by some per cent of its width.
                    off.Add(Math.Abs(told.Across - own.Across) / own.RiverWidth);
                    wide.Add(Math.Abs((told.RiverWidth / own.RiverWidth) - 1));
                }
            }
        }

        off.Sort();
        wide.Sort();
        Assert.True(beside > 200 && off[beside * 9 / 10] < 0.1 && wide[beside * 9 / 10] < 0.1, $"Of {beside} places beside rivers a tenth are told of one over {off[beside * 9 / 10]:P0} of its width beside its own place, and over {wide[beside * 9 / 10]:P0} wider or narrower.");
    }
}
