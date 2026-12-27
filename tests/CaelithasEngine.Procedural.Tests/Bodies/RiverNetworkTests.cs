using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>A body's large rivers as curves: each runs to water without rising, carries what the coarse map says and what its branches
/// bring, and is one line without gaps, whoever asks for a piece of it.</summary>
public sealed class RiverNetworkTests
{
    [Theory]
    [InlineData("Earth's size")]
    [InlineData("no sea")]
    [InlineData("the smallest")]
    public void LargeRivers_OfAnyBody_RunToWater_WithAllTheirWater(string world)
    {
        var recipe = world switch
        {
            "no sea" => new BodyRecipe { OceanShare = 0, Rainfall = 1 },
            "the smallest" => new BodyRecipe { Radius = BodyRecipe.MinRadius },
            _ => new BodyRecipe(),
        } with { Seed = 1 };
        var (waters, rivers) = Lay(recipe);
        var body = rivers(0);
        var all = body.Rivers;
        Assert.True(all.Rivers.Length > 50 && all.Nodes >= waters.RiverCells, $"{all.Rivers.Length} rivers over {all.Nodes} nodes for {waters.RiverCells} cells.");

        var (brought, dry) = (new long[all.Nodes], 0);
        foreach (var river in all.Rivers)
        {
            dry += river.End == RiverEnd.DryGround ? 1 : 0;
            for (var node = river.First; node < river.First + river.Count; node++)
            {
                if (all.DownOf(node) is >= 0 and var down)
                {
                    Assert.True(all.LevelOf(down) <= all.LevelOf(node), $"The water rises from {all.LevelOf(node)} m to {all.LevelOf(down)} m after node {node}.");
                    brought[down] += node > river.First || river.Adds ? all.WaterOf(node) : 0;
                }
            }
        }

        Assert.True(dry <= (recipe.OceanShare == 0 ? 1 : 0), $"{dry} rivers end on dry ground.");
        var (steps, others, lacking, looks, misses) = (0, 0, 0, 0, 0);
        for (var node = 0; node < all.Nodes; node++)
        {
            lacking += all.WaterOf(node) < brought[node] ? 1 : 0;
            if (node % 16 == 0 && all.DownOf(node) >= 0)
            {
                (looks, misses) = (looks + 1, misses + (body.Near(all.Reach(node).At(0).Direction) == Water.None ? 1 : 0));
            }

            // Where a river leaves a coarse cell.
            if (waters.IndexOf(all.CellOf(node)) is >= 0 and var here && all.DownOf(node) is >= 0 and var next && waters.IndexOf(all.CellOf(next)) is >= 0 and var there
                && waters.RiverAt(here).Block is var block && waters.RiverAt(there).Block != block)
            {
                Assert.True(all.WaterOf(node) >= waters.WaterOf(block), $"Node {node} carries less than the coarse map says.");
                (steps, others) = (steps + 1, others + (all.WaterOf(node) > waters.WaterOf(block) ? 1 : 0));
            }
        }

        // Everywhere the coarse map's water, and at a confluence what the branches bring, but where one runs into a river not its own.
        Assert.True(steps > 50 && others <= 0.02 * steps && lacking <= 0.002 * all.Nodes, $"{others} of {steps} steps carry more than the coarse map says, {lacking} of {all.Nodes} nodes less than comes in.");

        // Bends and curves may lead past a cell's corner.
        Assert.True(misses < 0.02 * looks, $"{misses} of {looks} places on rivers have no water near them.");

        // A Recipe's smallest river, and one no body has.
        var wide = rivers(10).Rivers;
        var narrow = Enumerable.Range(0, wide.Nodes).Count(node => RiverShape.WidthOf(wide.DischargeOf(node)) < 9.99);
        var enough = Enumerable.Range(0, all.Nodes).Count(node => RiverShape.WidthOf(all.DischargeOf(node)) >= 10);
        Assert.True(narrow == 0 && Math.Abs(enough - wide.Nodes) <= 1, $"{narrow} of {wide.Nodes} nodes are too narrow, and {enough} are wide enough.");
        Assert.Equal(0, rivers(100_000).Rivers.Nodes);
    }

    // Earth's rivers of 90 to 300 m wind 1.3 to 1.4 times in the middle and those over a kilometre 1.04 times.
    [Fact]
    public void Reaches_MeetWithoutAGapOrACorner_WindAsOnEarth_AndHaveThePinnedBits()
    {
        // Again as for a body whose maps rested: from the map the Asset Cache gives back.
        var recipe = new BodyRecipe { Seed = 1 };
        var (rivers, again) = (Lay(recipe).Body(10).Rivers, Lay(recipe, BodyMap.Codec.Read(BodyMapTests.Write(SharedBodies.Bake(recipe)))).Body(10).Rivers);
        Assert.Equal(rivers.Nodes, again.Nodes);
        using var hash = new GoldenHash();
        Span<double> bits = stackalloc double[4];
        var (joints, jumps) = (0, 0);
        var (narrow, wide) = (new Way(), new Way());
        for (var node = rivers.Nodes - 1; node >= 0; node--)
        {
            if (rivers.DownOf(node) is not (>= 0 and var down))
            {
                continue;
            }

            var reach = rivers.Reach(node);
            var (end, level) = (reach.At(1), (double)rivers.LevelOf(node));
            for (var step = 0; step <= 8; step++)
            {
                var point = reach.At(step / 8.0);
                Assert.True(point.Level <= level && point.Bed < point.Level, $"On the way down from node {node}, which stands at {level} m, the water stands at {point.Level} m over its bed at {point.Bed} m.");
                Assert.Equal(point, again.Reach(node).At(step / 8.0));
                (bits[0], bits[1], bits[2], bits[3], level) = (point.Direction.X, point.Direction.Y, point.Direction.Z, point.Width, point.Level);
                hash.Add<double>(bits);
            }

            if (reach.At(0.5).Width is > 90 and < 300 && node % 8 == 0)
            {
                narrow.Add(reach);
            }
            else if (reach.At(0.5).Width > 1_000)
            {
                wide.Add(reach);
            }

            if (rivers.DownOf(down) < 0)
            {
                continue;
            }

            // A branch ends on the river it joins; a river goes on the way it came.
            var next = rivers.Reach(down);
            var start = next.At(down == node - 1 ? 0 : rivers.PlaceOfJoint(down, rivers.CellOf(node), rivers.DischargeOf(node)));
            Assert.True((start.Direction - end.Direction).Length() < 1e-12 && Math.Abs(start.Level - end.Level) < 1e-6, $"A gap below node {node}.");
            if (down == node - 1)
            {
                var (before, after) = (end.Direction - reach.At(1 - 1e-6).Direction, next.At(1e-6).Direction - start.Direction);
                // Only what joins there comes in at once, and at the few places where a river isn't its own.
                var brought = Enumerable.Range(0, rivers.Rivers.Length).Where(k => rivers.Rivers[k].Joins == down && rivers.Rivers[k].Adds).Sum(k => rivers.DischargeOf(rivers.Rivers[k].First));
                jumps += Math.Abs(end.Discharge + brought - start.Discharge) > 1e-6 * start.Discharge ? 1 : 0;
                Assert.True((before - after).Length() < 0.01 * before.Length(), $"A corner below node {node}: {before} and then {after}.");
                joints++;
            }
        }

        Assert.True(joints > 500 && jumps <= 0.002 * joints, $"At {jumps} of {joints} nodes more or less water goes on than came.");
        Assert.InRange(narrow.Winding, 1.2, 1.7);
        Assert.InRange(wide.Winding, 1, 1.1);
        Assert.Equal("df33a38a54f4ccccf68a785cef71822c", hash.ToString());
    }

    // How long rivers are over the straight way of their reaches.
    private sealed class Way
    {
        private double _length;
        private double _straight;

        public double Winding => _length / _straight;

        public void Add(RiverReach reach)
        {
            var (start, steps) = (reach.At(0).Direction, 16 * reach.Bends);
            var last = start;
            for (var step = 1; step <= steps; step++)
            {
                var next = reach.At((double)step / steps).Direction;
                (_length, last) = (_length + (next - last).Length(), next);
            }

            _straight += (last - start).Length();
        }
    }

    // The body's waters, and its rivers from some width up.
    private static (HeldWaters Waters, Func<double, BodyWaters> Body) Lay(BodyRecipe recipe, BodyMap? rested = null)
    {
        var map = rested ?? SharedBodies.Bake(recipe);
        var shape = new MapShape(recipe, map);
        var wear = CoarseWear.Of(recipe, map, shape)!;
        Assert.True(wear.Lay(int.MaxValue));
        return (wear.Waters, least => new BodyWaters(recipe with { SmallestRiver = least }, BodyGrid.Whole(BakeRegions.Fineness * map.Grid.Size), shape, wear.Waters));
    }
}
