using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>A body's large rivers as curves: each runs to water without rising, carries what the coarse map says and what its branches
/// bring, and is one line without gaps, whoever asks for a piece of it.</summary>
public sealed class RiverNetworkTests
{
    // A river comes to the sea. Beside one the ground is no lower than the river, and in the sea that once made a tongue of land in whose tip it ended, two
    // kilometres and more from any water (#678). There it has the sea's level, give or take half a metre where another river is near, and no bank.
    [Theory]
    [InlineData(1, 0.7, false)]
    [InlineData(3, 0.4, true)]
    public void River_ThatEndsInTheSea_ReachesIt(ulong seed, double ocean, bool hasLakes)
    {
        var recipe = new BodyRecipe { Seed = seed, OceanShare = ocean, Lakes = hasLakes ? Lakes.Natural : new Lakes() };
        var map = SharedBodies.Bake(recipe);
        var shape = new MapShape(recipe, map);
        var wear = CoarseWear.Of(recipe, map, shape)!;
        Assert.True(wear.Lay(int.MaxValue) && wear.BodyWaters.Ends.Go(int.MaxValue));
        var waters = wear.BodyWaters;
        var ground = new MapGround(shape, new RiverField(recipe.Seed, recipe.Radius, BakeRegions.Fineness * map.Grid.Size, waters, RiverField.ShareOf(recipe, map), waters.Lakes), shape.LevelErrors(octaves: MapGround.SmoothOctaves));
        var (ends, onLand, places) = (0, 0, new double3[1]);
        foreach (var (mouth, node) in waters.Rivers.Mouths.Span)
        {
            if (waters.IsSea(mouth))
            {
                ends++;
                waters.Rivers.Reach(node).Lay([1.0], places);
                var end = places[0] * (1 / places[0].Length());
                if (waters.LandAt(end) >= RiverNetwork.InTheSea)
                {
                    onLand++;
                    continue;
                }

                var height = ground.Height(end, 0, null, null, isSparse: true, grid: 0, out var water);
                Assert.True(height < 0 && Math.Abs(water.Highest(0)) < 0.01, $"The river into cell {mouth} ends on ground of {height:F0} m, with water at {water.Highest(0):F3} m.");
            }
        }

        // A few have no sea within a cell's width.
        Assert.True(ends > 50 && onLand == waters.OnLand && onLand <= 0.05 * ends, $"{ends} rivers end in the sea, {onLand} on land, {waters.OnLand} by their own count.");
    }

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

    // Earth's rivers of 90 to 300 m wind 1.3 to 1.4 times in the middle and those over a kilometre 1.04 times. With even banks they have the bits they had
    // when there was no choice.
    [Theory]
    [InlineData(0, 0, "8a3a5832d7c12d8d3660ec0a450b1991")]
    [InlineData(1, 0, "827b1e1e52f4c8f5e88309c1d4789376")]
    [InlineData(1, 1, "b5f93354802483839b9c263a58a99b30")]
    public void Reaches_MeetWithoutAGapOrACorner_WindAsOnEarth_AndHaveThePinnedBits(double unevenness, double arms, string pinned)
    {
        // Again as for a body whose maps rested: from the map the Asset Cache gives back.
        var (recipe, map) = (new BodyRecipe { Seed = 1, Rivers = new Rivers { Unevenness = unevenness, Arms = arms } }, SharedBodies.Bake(new BodyRecipe { Seed = 1 }));
        var (rivers, again) = (Lay(recipe, map).Body(10).Rivers, Lay(recipe, BodyMap.Codec.Read(BodyMapTests.Write(map))).Body(10).Rivers);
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

            // A branch ends on the river it joins, to half a millimetre; a river goes on the way it came.
            var next = rivers.Reach(down);
            var start = next.At(down == node - 1 ? 0 : rivers.PlaceOfJoint(down, node));
            Assert.True((start.Direction - end.Direction).Length() < 1e-10 && Math.Abs(start.Level - end.Level) < 1e-6, $"A gap below node {node}.");
            if (down == node - 1)
            {
                Assert.Equal(end.Direction, start.Direction);

                // A corner shows over any length. Over some decimetres places round to one as well, over some metres a tight bend looks like one.
                var turns = Enumerable.Range(0, 2).Select(k => k == 0 ? 1e-5 : 5e-5).Min(way =>
                {
                    var (before, after) = (end.Direction - reach.At(1 - way).Direction, next.At(way).Direction - start.Direction);
                    return (before - after).Length() / before.Length();
                });
                // Only what joins there comes in, on the way to the next node so that the banks have no step, and at the few places where a river isn't its own.
                var brought = Enumerable.Range(0, rivers.Rivers.Length).Where(k => rivers.Rivers[k].Joins == down && rivers.Rivers[k].Adds).Sum(k => rivers.DischargeOf(rivers.Rivers[k].First));
                jumps += Math.Abs(end.Discharge + brought - rivers.DischargeOf(down)) > 1e-6 * rivers.DischargeOf(down) ? 1 : 0;
                Assert.True(start.Width <= end.Width && start.Width > 0.999 * end.Width, $"A step below node {node}: {end.Width} m wide it comes, {start.Width} m wide it goes on.");
                Assert.True(turns < 0.01, $"A corner below node {node}: the way turns by {turns:P1}.");
                joints++;
            }
        }

        Assert.True(joints > 500 && jumps <= 0.002 * joints, $"At {jumps} of {joints} nodes more or less water goes on than came.");
        Assert.InRange(narrow.Winding, 1.2, 1.7);
        Assert.InRange(wide.Winding, 1, 1.1);
        Assert.Equal(pinned, hash.ToString());
    }

    // Rivers wind, so a side river's bends come to the other's water before its course does. That is where it ends: at the edge of the
    // water, at its height, and not once before. Then hardly any two rivers lie across each other.
    [Fact]
    public void SideRivers_EndWhereTheyFirstTouch_AtThatRiversHeight_AndHardlyAnyRiversCross()
    {
        var body = Lay(new BodyRecipe { Seed = 1 }).Body(0);
        var (rivers, reaches) = (body.Rivers, body.Ends);
        while (!reaches.Go(20))
        {
            // As a game does it.
        }

        // Two of the body's faces are enough, and what lies across their edges is laid out when it is asked for.
        var laid = new Dictionary<int, Piece>();
        Piece Of(int node) => laid.TryGetValue(node, out var piece) ? piece : laid[node] = new Piece(reaches, node);
        var nodes = Enumerable.Range(0, rivers.Nodes).Where(node => rivers.DownOf(node) >= 0 && rivers.CellOf(node) < 2 * 256 * 256).ToArray();
        var (sides, ends, early, lower) = (0, 0, 0, 0);
        foreach (var node in nodes)
        {
            var down = rivers.DownOf(node);
            if (down == node - 1)
            {
                Assert.True(reaches.Reach(node).End == 1 || down == rivers.Rivers[rivers.RiverOf(node)].First, $"The river from node {node} to node {down} ends on its way.");
                continue;
            }

            sides++;
            var piece = Of(node);
            var beside = Beside(down).Concat(rivers.Rivers.ToArray().Where(side => side.Joins == down && side.First != node && rivers.WaterOf(side.First) >= rivers.WaterOf(node)).Select(side => Of(side.First))).ToArray();

            // Straight steps miss a wide river's edge by a few hundredths of its width.
            var miss = 2 + (0.03 * beside.Max(water => RiverShape.WidthOf(water.Reach.DischargeAt(1))));
            foreach (var place in piece.Places[1..^1])
            {
                Assert.True(beside.All(water => water.Beyond(place, out _) > -miss), $"The side river from node {node} flows on in the other's water.");
            }

            if (piece.Reach.End < 1)
            {
                var (metres, level) = beside.Select(water => (Metres: water.Beyond(piece.Places[^1], out var there), Level: there)).MinBy(water => water.Metres);
                Assert.True(Math.Abs(metres) < miss, $"The side river from node {node} ends {metres:F1} m from the other's water.");
                var own = piece.Reach.LevelAt(1);
                Assert.True(Math.Abs(own - level) < 0.1 || (own < level && own == piece.Reach.LevelAt(0)), $"The side river from node {node} comes in at {own:F2} m, where the other stands at {level:F2} m.");
                (ends, early, lower) = (ends + 1, early + (piece.Reach.End < 0.8 ? 1 : 0), lower + (own < level - 0.1 ? 1 : 0));
            }
        }

        // What it may touch besides larger side rivers there: the other river around the joint with its side arms, and where that ends itself, the one after it.
        IEnumerable<Piece> Beside(int joined)
        {
            var other = rivers.Rivers[rivers.RiverOf(joined)];
            var own = Enumerable.Range(joined - 1, 3).Where(near => near >= other.First && near < other.First + other.Count && rivers.DownOf(near) >= 0).SelectMany(near => ArmsOf(near).Prepend(Of(near)));
            return joined - 1 <= other.First && other.Joins >= 0 ? own.Concat(Beside(other.Joins)) : own;
        }

        IEnumerable<Piece> ArmsOf(int node, double fineness = 2.7) => Enumerable.Range(0, rivers.ArmsOf(node)).Select(arm => new Piece(reaches, node, fineness, arm));

        // A side arm lies across nothing either.
        Assert.InRange(nodes.Sum(rivers.ArmsOf), 10, int.MaxValue);
        var across = Crossings([.. nodes.SelectMany(node => ArmsOf(node, 0.4).Prepend(new Piece(reaches, node, 0.4)))]);
        Assert.True(sides > 40 && ends > 0.7 * sides && early > 0 && lower <= 0.05 * sides, $"{ends} of {sides} side rivers end where they touch, {early} long before their joint, {lower} below the other's water.");
        Assert.True(across <= 0.001 * nodes.Length, $"{across} of {nodes.Length} reaches lie across another river.");
    }

    // All rivers are taken along as space is bent, so they can only stay apart if it nowhere turns over: what lies left of a way does so
    // afterwards.
    [Fact]
    public void BentSpace_NowhereTurnsOver()
    {
        const double Radius = 6_371_000;
        const double Near = 15 / Radius;
        var (bending, random) = (new SpaceBending(new Seed(1), Radius, 9_773), new Random(1));
        var least = double.PositiveInfinity;
        for (var k = 0; k < 20_000; k++)
        {
            // Two places and what lies a few metres east and north of each.
            var places = new double3[8];
            for (var place = 0; place < 8; place += 4)
            {
                var at = new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                at *= 1 / at.Length();
                var east = double3.Cross(at, new double3(0.3, 0.5, 0.8));
                east *= 1 / east.Length();
                (places[place], places[place + 1], places[place + 2], places[place + 3]) = (at, at + (east * Near), at + (double3.Cross(at, east) * Near), at);
            }

            var (x, y, z) = (Row(place => place.X), Row(place => place.Y), Row(place => place.Z));
            bending.Bend(ref x, ref y, ref z, Vector256<float>.One);
            for (var place = 0; place < 8; place += 4)
            {
                var (at, east, north) = (To(place), To(place + 1), To(place + 2));
                least = Math.Min(least, double3.Dot(double3.Cross(east - at, north - at), at) / (Near * Near));
                Assert.True((at - places[place]).Length() * Radius < 2_000 && at == To(place + 3), "A place was led too far, or its lane mattered.");
            }

            Vector512<double> Row(Func<double3, double> axis) => Vector512.Create<double>(Array.ConvertAll(places, place => axis(place)));
            double3 To(int lane) => new(x[lane], y[lane], z[lane]);
        }

        Assert.True(least > 0, $"An area of 1 became {least}.");
    }

    // Reaches that cut through one another, of all that share a cell or lie in cells side by side.
    private static int Crossings(Piece[] pieces)
    {
        var grid = BodyGrid.Whole(256);
        var near = new Dictionary<int, List<int>>();
        for (var k = 0; k < pieces.Length; k++)
        {
            foreach (var cell in pieces[k].Places.Select(grid.CellAt).Distinct())
            {
                (near.TryGetValue(cell, out var there) ? there : near[cell] = []).Add(k);
            }
        }

        var (seen, crossings) = (new HashSet<(int, int)>(), 0);
        foreach (var all in near.Values)
        {
            foreach (var one in all)
            {
                foreach (var two in all)
                {
                    crossings += one < two && seen.Add((one, two)) && !pieces[one].Follows(pieces[two]) && pieces[one].Crosses(pieces[two]) ? 1 : 0;
                }
            }
        }

        return crossings;
    }

    // One reach as far as it has water, in short steps.
    private sealed class Piece
    {
        private const double Radius = 6_371_000;
        private readonly int _node;
        private readonly int _down;
        private readonly double[] _edges;
        private readonly (double3 Middle, double Radius)[] _balls;
        private const int Block = 8;

        // So fine that a bank which widens fast is off by centimetres: at half as many steps it was by 4 m beside a river of 340 m.
        public Piece(RiverEnds ends, int node, double fineness = 2.7, int arm = -1)
        {
            (_node, _down, Reach) = (node, ends.Rivers.DownOf(node), arm < 0 ? ends.Reach(node) : ends.Rivers.Arm(node, arm));
            var steps = (int)(fineness * Reach.Steps);
            Places = new double3[steps + 1];
            _edges = new double[steps + 1];
            for (var step = 0; step <= steps; step++)
            {
                var point = Reach.At(Reach.End * step / steps);
                (Places[step], _edges[step]) = (point.Direction, point.Width / 2);
            }

            // Balls around every eight steps, to tell at once what lies far apart.
            _balls = new (double3 Middle, double Radius)[(steps + Block - 1) / Block];
            for (var ball = 0; ball < _balls.Length; ball++)
            {
                var (first, last) = (ball * Block, Math.Min(steps, (ball + 1) * Block));
                var middle = (Places[first] + Places[last]) * 0.5;
                _balls[ball] = (middle, Places[first..(last + 1)].Max(place => (place - middle).Length()));
            }
        }

        public RiverReach Reach { get; }

        public double3[] Places { get; }

        public bool Follows(Piece other) => _down == other._node || other._down == _node || _node == other._node;

        // Metres beyond the water's edge, and how high it stands at the nearest place.
        public double Beyond(double3 place, out double level)
        {
            var (nearest, at) = (double.PositiveInfinity, 0.0);
            for (var step = 0; step < Places.Length - 1; step++)
            {
                var (way, off) = (Places[step + 1] - Places[step], place - Places[step]);
                var along = Math.Clamp(double3.Dot(off, way) / double3.Dot(way, way), 0, 1);
                var metres = ((off - (way * along)).Length() * Radius) - _edges[step];
                (nearest, at) = metres < nearest ? (metres, step + along) : (nearest, at);
            }

            level = Reach.LevelAt(Reach.End * at / (Places.Length - 1));
            return nearest;
        }

        public bool Crosses(Piece other)
        {
            for (var one = 0; one < _balls.Length; one++)
            {
                for (var two = 0; two < other._balls.Length; two++)
                {
                    if ((_balls[one].Middle - other._balls[two].Middle).Length() > _balls[one].Radius + other._balls[two].Radius)
                    {
                        continue;
                    }

                    for (var k = one * Block; k < Math.Min(Places.Length - 1, (one + 1) * Block); k++)
                    {
                        for (var j = two * Block; j < Math.Min(other.Places.Length - 1, (two + 1) * Block); j++)
                        {
                            var (a, b, c, d) = (Places[k], Places[k + 1], other.Places[j], other.Places[j + 1]);
                            if (Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0)
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            return false;

            static double Side(double3 from, double3 to, double3 place) => double3.Dot(double3.Cross(from, to), place);
        }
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

    // The body's waters, and its rivers from some width up, without dry valleys.
    private static (HeldWaters Waters, Func<double, BodyWaters> Body) Lay(BodyRecipe recipe, BodyMap? rested = null)
    {
        var map = rested ?? SharedBodies.Bake(recipe);
        var shape = new MapShape(recipe, map);
        var wear = CoarseWear.Of(recipe, map, shape)!;
        Assert.True(wear.Lay(int.MaxValue));
        return (wear.Waters, least => new BodyWaters(recipe with { SmallestRiver = least, SmallestValley = least }, BodyGrid.Whole(BakeRegions.Fineness * map.Grid.Size), shape, wear.Waters, RiverField.ShareOf(recipe, map)));
    }
}
