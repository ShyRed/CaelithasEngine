using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>What covers the ground: the default table knows Earth's places by their climates, a developer's table goes where it is
/// asked to, and changing it makes nothing else of a body anew.</summary>
public sealed class SurfaceClassTests
{
    // Means of 1991 to 2020 in °C and mm (docs/research/surface-classes.md, which also has the places that miss their class).
    [Theory]
    [InlineData("Zugspitze", -3.9, -10.9, 3.8, 2075, "ice")]
    [InlineData("Vostok", -54.8, -66.9, -31.6, 22, "ice")]
    [InlineData("Weissfluhjoch", -1.5, -8.5, 6.6, 1439, "snow")]
    [InlineData("Danmarkshavn", -11.0, -22.2, 4.4, 210, "polar desert")]
    [InlineData("Utqiagvik", -10.2, -24.4, 5.4, 137, "tundra")]
    [InlineData("Tasiilaq", -0.3, -6.1, 7.2, 915, "tundra")]
    [InlineData("Cairo", 22.5, 14.4, 29.2, 25, "hot desert")]
    [InlineData("Phoenix", 24.2, 13.2, 35.3, 184, "hot desert")]
    [InlineData("Turpan", 15.7, -6.7, 33.1, 15, "cold desert")]
    [InlineData("Minqin", 9.3, -8.0, 24.1, 121, "cold desert")]
    [InlineData("Niamey", 29.9, 24.6, 34.7, 554, "savanna")]
    [InlineData("Bamako", 28.0, 24.9, 32.3, 947, "savanna")]
    [InlineData("Bangkok", 28.9, 27.3, 30.7, 1702, "tropical seasonal forest")]
    [InlineData("Singapore", 27.8, 26.8, 28.6, 2113, "tropical rain forest")]
    [InlineData("Manaus", 27.4, 26.6, 28.6, 2362, "tropical rain forest")]
    [InlineData("Yakutsk", -8.0, -37.0, 19.9, 233, "boreal forest")]
    [InlineData("Fairbanks", -2.1, -22.4, 17.2, 296, "boreal forest")]
    [InlineData("Sodankylä", 0.3, -12.5, 15.0, 543, "boreal forest")]
    [InlineData("Denver", 10.8, -0.1, 23.8, 390, "steppe")]
    [InlineData("Odesa", 11.3, -0.4, 23.4, 466, "steppe")]
    [InlineData("Rome", 16.0, 8.5, 24.7, 623, "woodland")]
    [InlineData("Bergen", 8.4, 2.3, 15.6, 2496, "temperate rain forest")]
    [InlineData("Hokitika", 11.8, 7.5, 16.0, 2731, "temperate rain forest")]
    [InlineData("Moscow", 6.3, -6.2, 19.7, 712, "temperate forest")]
    [InlineData("New York", 13.7, 1.3, 26.2, 1150, "temperate forest")]
    [InlineData("a wall at Cairo", 22.5, 14.4, 29.2, 25, "dry rock", 50)]
    [InlineData("a wall at Vostok", -54.8, -66.9, -31.6, 22, "dry rock", 50)]
    [InlineData("a wall at Denver", 10.8, -0.1, 23.8, 390, "ochre rock", 50)]
    [InlineData("a wall at Moscow", 6.3, -6.2, 19.7, 712, "rock", 50)]
    [InlineData("a wall at Singapore", 27.8, 26.8, 28.6, 2113, "wet rock", 50)]
    [InlineData("a wall on the Zugspitze", -3.9, -10.9, 3.8, 2075, "cold rock", 50)]
    public void Default_AtAPlaceOnEarth_GivesWhatCoversItThere(string place, double mean, double coldest, double warmest, double rain, string expected, double slope = double.NaN)
    {
        var row = SurfaceClasses.Default.At(new SurfacePlace(mean + 273.15, (warmest - coldest) / 2, rain / 1_000, height: 0, pressure: 1, young: 0, SurfaceLiquid.None, slope));

        Assert.True(SurfaceClasses.Default[row].Name == expected, $"{place}: {SurfaceClasses.Default[row].Name}, not {expected}");
    }

    // Shares of the dry land, or of everything where the table is the developer's own.
    [Theory]
    [InlineData("desert", "hot desert, cold desert", 1)]
    [InlineData("frozen", "water ice, ice, polar desert", 1)]
    [InlineData("frozen without ice", "ice, polar desert, lake", 1)]
    [InlineData("rocky", "regolith", 1)]
    [InlineData("rocky with volcanoes", "lava, old lava", 0.002)]
    [InlineData("lifeless", "sea, lake, ice, regolith", 1)]
    [InlineData("salt", "salt", 1)]
    [InlineData("moss before tundra", "moss", 0.01)]
    [InlineData("none", "", 0)]
    public void Table_OfABody_CoversTheGroundThatItsRowsAskFor(string body, string rows, double atLeast)
    {
        var earth = new BodyRecipe { Seed = 1 };
        var recipe = body switch
        {
            "desert" => BodyRecipe.Desert with { Seed = 1 },
            "frozen" => BodyRecipe.Frozen with { Seed = 1 },
            "frozen without ice" => BodyRecipe.Frozen with { Seed = 1, Ice = new LastingIce() },
            "rocky" => BodyRecipe.Rocky with { Seed = 1 },
            "rocky with volcanoes" => BodyRecipe.Rocky with { Seed = 1, Landforms = new Landforms { VolcanoChains = 3 } },
            "lifeless" => earth with { SurfaceClasses = SurfaceClasses.Lifeless },
            "salt" => earth with { SurfaceClasses = [new SurfaceClass("salt")] },
            "moss before tundra" => earth with { SurfaceClasses = SurfaceClasses.Default.Before("tundra", new SurfaceClass("moss") { Warmest = (275, 281), Wetness = (3, null) }) },
            _ => earth with { SurfaceClasses = SurfaceClasses.None },
        };
        var map = SharedBodies.Bake(recipe);
        if (body == "none")
        {
            Assert.DoesNotContain(map.Layers, layer => layer.Name == "class");
            return;
        }

        var (classes, asked) = (map.Layer<byte>("class"), rows.Split(", "));
        var (found, all) = (0L, 0L);
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            var name = recipe.SurfaceClasses[classes[cell]].Name;
            if (name != "sea" || asked.Contains("sea"))
            {
                all += map.Grid.Area(cell);
                found += asked.Contains(name) ? map.Grid.Area(cell) : 0;
            }
        }

        Assert.True(found >= atLeast * all, $"{rows}: {(double)found / all:P2} of {body}");
    }

    // Exact ground asks the map's own table, with what only ground knows: how steep it is and how far above a river. Rows of a developer's
    // own ask for that here, as the default ones, steeper and nearer, cover too few places. Elsewhere a place has the class of the map's
    // cell, but where a border runs or a mountain stands higher than its cell.
    [Fact]
    [Trait("Category", "Slow")]
    public void Class_OnExactGround_IsTheMaps_ButWhereARowAsksForSlopeOrWater()
    {
        var table = SurfaceClasses.Default.Before("river bed", new SurfaceClass("steep") { Slope = (10, null) }).Before("river bed", new SurfaceClass("low") { OverWater = (null, 40), FromWater = (null, 2) });
        var recipe = new BodyRecipe { Seed = 1, SurfaceClasses = table };
        var map = SharedBodies.Bake(recipe);
        var (classes, height) = (map.Layer<byte>("class"), map.Layer<float>("height"));
        using var launch = new BodyRegionsTests.Launch(threads: 4);
        var ground = launch.Regions.Of(recipe, map, 1);

        // Where most water comes down from hills. Half of the places lie by that river, if one is found.
        var drained = map.Layer<float>("drained");
        var river = map.Grid.Direction(Enumerable.Range(0, map.Grid.Count).Where(cell => height[cell] > 500).MaxBy(cell => drained[cell]));
        var node = ground.Cut.NodeOf(ground.Cut.RegionOf(CubeSphere.NodeAt(river, 12)));
        launch.UntilExact(ground, node);
        Assert.True(ground.TryGround(node, out var surface));

        var (random, count) = (new Random(1), new Dictionary<string, int>());
        var (same, others) = (0, 0);
        for (var n = 0; n < 5_000; n++)
        {
            var place = CubeSphere.Direction(node.Face, (node.X + random.NextDouble()) / (1 << node.Level), (node.Y + random.NextDouble()) / (1 << node.Level));
            for (var draw = 0; n % 2 == 0 && draw < 50 && !(surface.SampleLiquid(place).Level > 0); draw++)
            {
                // A river's level goes on for some hundred metres to both sides, so few places near one have it.
                var beside = river + (new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5) * (2.0 / map.Grid.Size));
                beside *= 1 / beside.Length();
                place = CubeSphere.NodeAt(beside, node.Level) == node ? beside : place;
            }

            var (here, liquid) = (surface.Sample(place), surface.SampleLiquid(place));
            var water = liquid.Level;
            var name = surface.SampleClass(place)!.Name;
            count[name] = count.GetValueOrDefault(name) + 1;
            var isSteep = double3.Dot(here.Normal, place) < Math.Cos(10 * Math.PI / 180);

            // The edges' noise makes a distance up to half as long or longer again, and it counts for less inside a bend.
            var from = liquid.RiverWidth > 0 ? ((Math.Abs(liquid.Across) / liquid.RiverWidth) - 0.5) * Math.Pow(4, -liquid.Inside) : liquid.RiverWidth < 0 ? 100 : 0;
            var isLow = water > 0 && here.Height < water + 40 && (from is > 1.3 and < 4.1 ? name == "low" : from < 2);
            Assert.True(name is "shallows" or "sea" or "lake" || name == "steep" == isSteep, $"{name} at {place}.");
            Assert.True(name is "shallows" or "sea" or "lake" or "steep" || name == "low" == isLow, $"{name} at {here.Height} m by water at {water} m.");
            if (name is not ("steep" or "low"))
            {
                (same, others) = table[classes[map.Grid.CellAt(place)]].Name == name ? (same + 1, others) : (same, others + 1);
            }
        }

        // A river's level goes on around its spring, and no bank does: level ground there would be bare mud for a hundred metres.
        var rivers = ground.Wear!.BodyWaters.Ends;
        var (above, banks) = (0, 0);
        for (var spring = 0; spring < rivers.Rivers.Nodes; spring++)
        {
            if (rivers.Rivers.AboveOf(spring) >= 0 || rivers.Rivers.DownOf(spring) < 0)
            {
                continue;
            }

            var (begin, next) = (rivers.Reach(spring).At(0), rivers.Reach(spring).At(0.001).Direction);
            for (var k = 1; k <= 20; k++)
            {
                var place = begin.Direction - ((next - begin.Direction) * ((0.6 + (0.1 * k)) * begin.Width / ground.Radius / (next - begin.Direction).Length()));
                place *= 1 / place.Length();
                if (CubeSphere.NodeAt(place, node.Level) == node && surface.SampleLiquid(place) is { RiverWidth: < 0 } past && surface.Sample(place).Height < past.Level + 40)
                {
                    above++;
                    banks += surface.SampleClass(place)!.Name == "low" ? 1 : 0;
                }
            }
        }

        Assert.True(above >= 10 && banks == 0, $"{banks} of {above} places above a spring are its bank.");

        // A whole Node has the same classes at its points, for its look. Only near a row's slope two of them blend, and the stronger one is the
        // one asked for there; the Climate, read at a few points and blended, moves a border by next to nothing.
        var (chunk, right, all, blended, allocated) = (new SurfaceChunk(), 0, 0, 0, 0L);
        for (var n = 0; n < 24; n++)
        {
            var part = CubeSphere.NodeAt(CubeSphere.Direction(node.Face, (node.X + random.NextDouble()) / (1 << node.Level), (node.Y + random.NextDouble()) / (1 << node.Level)), 13 + (n % 5));
            if (ground.TryGround(part, out var own))
            {
                own.Build(part, chunk);
                chunk.BuildLiquid(own);
                allocated += ParallelAllocations.EachTime(() => chunk.BuildClasses(own));
                for (var k = 0; k < 65 * 65; k += 7)
                {
                    var (first, second, share) = SurfaceChunk.UnpackClasses(chunk.Classes[SurfaceChunk.IndexOf(k % 65, k / 65)]);
                    var asked = own.SampleClass(CubeSphere.LatticeDirection(part, k % 65, k / 65, SurfaceChunk.Quads));
                    (all, blended) = (all + 1, blended + (first == second ? 0 : 1));
                    right += chunk.ClassTable[share < 0.5 ? first : second].Equals(asked) ? 1 : 0;
                }
            }
        }

        Assert.True(all > 5_000 && right > 0.97 * all && blended > 50 && allocated == 0, $"{right} of {all} points as asked, {blended} blended, {allocated} bytes.");

        // A game asks for every wheel and every step.
        var toMiddle = CubeSphere.Direction(node.Face, (node.X + 0.5) / (1 << node.Level), (node.Y + 0.5) / (1 << node.Level));
        Assert.Equal(0, ParallelAllocations.EachTime(() => surface.SampleClass(toMiddle)));
        Assert.True(same > 3 * others && count["steep"] > 50 && count["low"] > 50, $"{same} of {same + others} as on the map; {string.Join(", ", count)}");
    }

    // A steep volcano is bare, whatever grows in the land around it: the map's cells are too wide to say so, the ground isn't.
    [Fact]
    public void Volcano_IsAsh_OnItsFlankAlone()
    {
        var pin = new LandformPin("it", LandformKind.SteepVolcano, 48, 11) { Height = 1_500, Width = 30_000 };
        var recipe = new BodyRecipe { Seed = 5, OceanShare = 0.3, MeanTemperature = 292, Landforms = new Landforms { Pins = [pin] } };
        var ground = new CoarseSurface(recipe, SharedBodies.Bake(recipe));
        var middle = SphereWays.PlaceAt(48, 11);
        var east = SphereWays.Unit(double3.Cross(new double3(0, 0, 1), middle));
        string At(double metres) => ground.SampleClass(SphereWays.Unit(middle + (east * (metres / ground.Radius))))!.Name;

        Assert.All((double[])[3_000, 5_000, 7_000], metres => Assert.Contains(At(metres), (string[])["ash", "volcano rock", "volcano scree"]));
        Assert.DoesNotContain(At(40_000), (string[])["ash", "volcano rock", "volcano scree"]);

        // Its dark rock and gravel are its own: where no volcano stands every place keeps the class it has without those rows.
        var plain = recipe with { Landforms = default };
        string[] dark = ["lava scree", "volcano scree", "lava rock", "volcano rock"];
        var without = new CoarseSurface(plain with { SurfaceClasses = SurfaceClasses.Of([.. SurfaceClasses.Default.Where(row => !dark.Contains(row.Name))]) }, SharedBodies.Bake(plain));
        var with = new CoarseSurface(plain, SharedBodies.Bake(plain));
        for (var k = 0; k < 2_000; k++)
        {
            var z = 1 - (((2 * k) + 1) / 2_000.0);
            var up = new double3(Math.Sqrt(1 - (z * z)) * Math.Cos(k * 2.399963), Math.Sqrt(1 - (z * z)) * Math.Sin(k * 2.399963), z);
            Assert.Equal(without.SampleClass(up)?.Name, with.SampleClass(up)?.Name);
        }
    }

    // A class at the foot of steeper ground covers all of it right below and evenly less down to none at the reach, by a search of all places
    // around, whether the ground is seen from near or from far: where the stones lie that follow the same rule.
    [Fact]
    [Trait("Category", "Slow")]
    public void Below_CoversTheFootOfSteeperGround_FromNearAndFar()
    {
        const double Reach = 60;
        var recipe = new BodyRecipe { Seed = 5, OceanShare = 0.3, MeanTemperature = 292, Landforms = new Landforms { Pins = [new LandformPin("it", LandformKind.SteepVolcano, 48, 11) { Height = 1_500, Width = 30_000 }] } };
        var map = SharedBodies.Bake(recipe);
        var middle = SphereWays.PlaceAt(48, 11);
        var flank = SphereWays.Unit(middle + (SphereWays.Unit(double3.Cross(new double3(0, 0, 1), middle)) * (5_000 / recipe.Radius)));

        // Steeper is what one in fifty places there is.
        var (plain, contact) = (new CoarseSurface(recipe, map), CubeSphere.ContactLevel(recipe.Radius));
        var places = Around(CubeSphere.NodeAt(flank, contact - 3), rows: 1).ToArray();
        var steeper = places.Select(place => place.Slope).Order().ElementAt(places.Length * 49 / 50);
        var steep = places.Where(place => place.Slope >= steeper).ToArray();
        var steepest = steep.Where(place => CubeSphere.NodeAt(place.Up, contact - 3) == CubeSphere.NodeAt(flank, contact - 3)).MaxBy(place => place.Slope).Up;
        var ground = new CoarseSurface(recipe with { SurfaceClasses = [new SurfaceClass("foot") { Below = (steeper, Reach) }, new SurfaceClass("rest")] }, map);

        var (chunk, all, right, foot, allocated) = (new SurfaceChunk(), 0, 0, 0, 0L);
        for (var level = contact - 3; level <= contact + 2; level++)
        {
            var node = CubeSphere.NodeAt(steepest, level);
            ground.Build(node, chunk);
            chunk.BuildClasses(ground);
            allocated += ParallelAllocations.EachTime(() => chunk.BuildClasses(ground));
            for (var k = 0; k < 65 * 65; k += 7)
            {
                var (i, j) = (k % 65, k / 65);
                var up = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                var height = plain.Sample(up).Height;
                var expected = steep.Where(place => place.Height > height).Select(place => 1 - (double3.Distance(place.Up, up) * recipe.Radius / Reach)).Append(0).Max();
                var (first, second, share) = SurfaceChunk.UnpackClasses(chunk.Classes[SurfaceChunk.IndexOf(i, j)]);
                var found = first == 1 ? 0 : second == 0 ? 1 : 1 - share;
                (all, foot) = (all + 1, foot + (expected > 0.2 ? 1 : 0));
                right += Math.Abs(found - expected) < 0.2 && (Math.Abs(found - 0.5) < 0.2 || ground.SampleClass(up)!.Name == (found > 0.5 ? "foot" : "rest")) ? 1 : 0;
            }
        }

        Assert.True(right > 0.97 * all && foot > all / 20 && foot < 0.9 * all && allocated == 0, $"{right} of {all} points as searched, {foot} below ground of {steeper} degrees, {allocated} bytes.");

        // Every place the rule reads, in a Node and so many around it.
        IEnumerable<(double3 Up, double Height, double Slope)> Around(NodeId node, int rows)
        {
            var nodes = 1 << (contact - node.Level);
            for (var y = -rows * 16; y <= (nodes + rows) * 16; y++)
            {
                for (var x = -rows * 16; x <= (nodes + rows) * 16; x++)
                {
                    var up = CubeSphere.Direction(node.Face, (((double)node.X * nodes * 16) + x) / ((1L << contact) * 16), (((double)node.Y * nodes * 16) + y) / ((1L << contact) * 16));
                    var sample = plain.Sample(up);
                    yield return (up, sample.Height, Math.Acos(Math.Min(1, double3.Dot(sample.Normal, up))) * 180 / Math.PI);
                }
            }
        }
    }

    // What lies on other ground here and there: as much of it as is asked for, in pieces as wide, drawn out from east to west where that is asked, whatever the
    // ground's shape. A place by itself has what its Node shows, and from afar all points have the share.
    [Theory]
    [InlineData("snow on ice", 0.2, 6, 3)]
    [InlineData("sand on rock", 0.45, 30, 1)]
    public void Patches_CoverTheirShare_AsWideAsAsked(string what, double share, double width, double drawn)
    {
        var recipe = new BodyRecipe { Seed = 5, OceanShare = 0.3 };
        var asked = new SurfacePatches(share, width) { Drawn = drawn };
        var ground = new CoarseSurface(recipe with { SurfaceClasses = SurfaceClasses.Of([new SurfaceClass(what) { Patches = asked }, new SurfaceClass("rest")]) }, SharedBodies.Bake(recipe));
        var (covered, all, pieces, length) = (0, 0, new int[2], new int[2]);
        for (var line = 0; line < 60; line++)
        {
            // By the equator, a line to the east and one to the north, in steps of a tenth of a patch.
            var (turn, lift, step) = (line * 2.399963229728653, 0.15 * Math.Sin(line), width / 10 / recipe.Radius);
            for (var way = 0; way < 2; way++)
            {
                var wasIn = false;
                for (var k = 0; k < 700; k++)
                {
                    var (east, north) = (turn + (way == 0 ? k * step / Math.Cos(lift) : 0), lift + (way == 0 ? 0 : k * step));
                    var isIn = ground.SampleClass(new double3(Math.Cos(north) * Math.Cos(east), Math.Cos(north) * Math.Sin(east), Math.Sin(north)))!.Name == what;
                    (all, covered, length[way]) = (all + 1, covered + (isIn ? 1 : 0), length[way] + (isIn ? 1 : 0));
                    pieces[way] += isIn && !wasIn ? 1 : 0;
                    wasIn = isIn;
                }
            }
        }

        var (wide, across) = (length[1] * 0.1 / pieces[1], length[0] / (double)pieces[0] / (length[1] / (double)pieces[1]));
        Assert.True(Math.Abs((covered / (double)all) - share) < 0.06 && wide is > 0.6 and < 1.5 && Math.Abs((across / drawn) - 1) < 0.3,
            $"{covered / (double)all:P0} of the ground is {what}, in pieces {wide:F2} times as wide as asked for and {across:F2} times as long.");

        var (chunk, contact, same, points, shown, allocated) = (new SurfaceChunk(), CubeSphere.ContactLevel(recipe.Radius), 0, 0, 0.0, 0L);
        covered = 0;
        for (var place = 0; place < 24; place++)
        {
            ground.Build(new NodeId(place % 6, contact, 1_000 * (place + 1), 1_700 * (place + 1)), chunk);
            chunk.BuildClasses(ground);
            allocated += ParallelAllocations.EachTime(() => chunk.BuildClasses(ground));
            for (var k = 0; k < 65 * 65; k += 7)
            {
                var at = SurfaceChunk.IndexOf(k % 65, k / 65);
                var (first, second, part) = SurfaceChunk.UnpackClasses(chunk.Classes[at]);
                var much = first == 0 ? second == 0 ? 1 : 1 - part : second == 0 ? part : 0;
                var isIn = ground.SampleClass(SphereWays.Unit(chunk.Points[at]))!.Name == what;
                (points, covered, shown, same) = (points + 1, covered + (isIn ? 1 : 0), shown + much, same + (Math.Abs(much - 0.5) < 0.05 || isIn == much > 0.5 ? 1 : 0));
            }
        }

        ground.Build(new NodeId(1, contact - 9, 9, 5), chunk);
        chunk.BuildClasses(ground);
        for (var k = 0; k < 65; k++)
        {
            var (first, second, part) = SurfaceChunk.UnpackClasses(chunk.Classes[SurfaceChunk.IndexOf(k, k)]);
            Assert.True(first == 0 && second == 1 && Math.Abs(1 - part - share) < 0.04, $"Far off a point is of {first} and {part:P0} of {second}.");
        }

        Assert.True(same == points && Math.Abs(shown - covered) < 0.03 * points && allocated == 0, $"{same} of {points} places are of what their Node shows, {covered} of them {what} and {shown:F0} there; {allocated} bytes.");
    }

    // Hollows and ridges are where the ground lies lower or higher than all around, by a mean of our own over the same reach. A point has the same classes in
    // every Node that shows it, large or small, on either side of an edge or a corner of the cube, so that sand neither comes nor goes for who walks up to it.
    [Fact]
    [Trait("Category", "Slow")]
    public void Hollow_LiesBelowTheGroundAround_AndIsTheSameFromNearAndFar()
    {
        const double Reach = 150;
        var recipe = new BodyRecipe { Seed = 5, OceanShare = 0.3, Relief = 2 };
        var map = SharedBodies.Bake(recipe);
        var table = SurfaceClasses.Of([new SurfaceClass("hollow") { Hollow = new SurfaceHollow(0.8, Reach) }, new SurfaceClass("ridge") { Hollow = new SurfaceHollow(-0.8, Reach) }, new SurfaceClass("rest")]);
        var ground = new CoarseSurface(recipe with { SurfaceClasses = table.With(ClassEdges.None) }, map);
        var contact = CubeSphere.ContactLevel(recipe.Radius);
        var (chunk, random, all, right, twice, allocated) = (new SurfaceChunk(), new Random(1), 0, 0, 0, 0L);
        var (seen, counts) = (new Dictionary<(long, long, long), ushort>(), new int[3]);
        var last = (1 << (contact + 1)) - 1;
        NodeId[] places =
        [
            .. Enumerable.Range(0, 12).Select(k => new NodeId(k % 6, contact + 1, random.Next(last), random.Next(last))),
            .. Enumerable.Range(0, 6).Select(face => new NodeId(face, contact + 1, last, last / 3)), .. Enumerable.Range(0, 6).Select(face => new NodeId(face, contact + 1, last / 3, 0)),
            .. Enumerable.Range(0, 6).SelectMany(face => (NodeId[])[new(face, contact + 1, 0, 0), new(face, contact + 1, last, 0), new(face, contact + 1, 0, last), new(face, contact + 1, last, last)]),
        ];
        foreach (var place in places)
        {
            for (var level = contact - 3; level <= contact + 1; level++)
            {
                var up = place.Level - level;
                ground.Build(new NodeId(place.Face, level, place.X >> up, place.Y >> up), chunk);
                chunk.BuildClasses(ground);
                allocated += ParallelAllocations.EachTime(() => chunk.BuildClasses(ground));
                for (var k = 0; k < 65 * 65; k++)
                {
                    var at = SurfaceChunk.IndexOf(k % 65, k / 65);
                    var way = SphereWays.Unit(chunk.Points[at]);
                    var packed = chunk.Classes[at];
                    var key = ((long)Math.Round(way.X * 1e9), (long)Math.Round(way.Y * 1e9), (long)Math.Round(way.Z * 1e9));
                    if (seen.TryGetValue(key, out var other))
                    {
                        twice++;
                        Assert.True(other == packed, $"{SurfaceChunk.UnpackClasses(packed)} at level {level} near {place}, {SurfaceChunk.UnpackClasses(other)} before.");
                    }

                    seen[key] = packed;
                    if (k % 97 == 0)
                    {
                        Compare(way, packed);
                    }
                }
            }
        }

        // Whose points lie too far apart to show any has the usual share of the hollows all over.
        ground.Build(new NodeId(1, contact - 7, 9, 5), chunk);
        chunk.BuildClasses(ground);
        for (var k = 0; k < 65; k++)
        {
            var (first, second, share) = SurfaceChunk.UnpackClasses(chunk.Classes[SurfaceChunk.IndexOf(k, k)]);
            Assert.True(first == 0 && second == 2 && Math.Abs(share - 0.8) < 0.04, $"Far off a point is of {first} and {share:P0} of {second}.");
        }

        Assert.True(twice > 20_000 && right > 0.95 * all && counts.All(count => count > all / 20) && allocated == 0,
            $"{twice} points seen twice; {right} of {all} as worked out here, {string.Join(", ", counts)} of each; {allocated} bytes.");

        void Compare(double3 up, ushort packed)
        {
            var east = SphereWays.Unit(double3.Cross(Math.Abs(up.Z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0), up));
            var north = double3.Cross(up, east);
            var (sum, weights) = (0.0, 0.0);
            for (var k = 0; k < 150; k++)
            {
                var (away, turn) = (Math.Sqrt((k + 0.5) / 150), k * 2.399963229728653);
                var weight = (1 - (away * away)) * (1 - (away * away));
                sum += weight * ground.Sample(SphereWays.Unit(up + (((east * Math.Cos(turn)) + (north * Math.Sin(turn))) * (away * Reach / recipe.Radius)))).Height;
                weights += weight;
            }

            var under = (sum / weights) - ground.Sample(up).Height;
            var name = ground.SampleClass(up)!.Name;
            counts[name == "hollow" ? 0 : name == "ridge" ? 1 : 2]++;
            var (first, second, share) = SurfaceChunk.UnpackClasses(packed);
            var strongest = share > 0.5 ? second : first;
            all++;
            right += Math.Abs(Math.Abs(under) - 0.8) < 0.25 || (name == (under > 0.8 ? "hollow" : under < -0.8 ? "ridge" : "rest") && ground.SampleClass(up) == table[strongest]) ? 1 : 0;
        }
    }

    // At a Bake Region's edge each side has its own exact ground. Both see the same steeper ground beyond it, so their classes agree at the edge, and so do
    // they with the stones there, which ask each Node's own region.
    [Fact]
    [Trait("Category", "Slow")]
    public void Below_AcrossARegionsEdge_IsTheSameFromBothSides_AndForStones()
    {
        const double Reach = 200;
        var recipe = new BodyRecipe { Seed = 7, OceanShare = 0.4, Relief = 2.5 };
        var map = SharedBodies.Bake(recipe);
        var (plain, contact) = (new CoarseSurface(recipe, map), CubeSphere.ContactLevel(recipe.Radius));
        using var launch = new BodyRegionsTests.Launch(threads: 4);

        // The steepest places along the edges that regions share within a face.
        var cut = launch.Regions.Of(recipe, map, 1).Cut;
        var across = cut.NodeOf(0).Level;
        var random = new Random(1);
        var places = Enumerable.Range(0, 20_000)
            .Select(_ => new NodeId(random.Next(6), contact, ((1 + random.Next((1 << across) - 1)) << (contact - across)) - 1, random.Next(1 << contact)))
            .Select(node => (Left: node, Slope: SlopeAt(CubeSphere.LatticeDirection(node, 16, 8, 16)))).OrderByDescending(place => place.Slope).Take(4).ToArray();
        var steeper = places[^1].Slope * 0.9;
        var asked = recipe with { SurfaceClasses = [new SurfaceClass("foot") { Below = (steeper, Reach) }, new SurfaceClass("rest")] };
        var ground = launch.Regions.Of(asked, map, 1);
        var (left, right, own, stones, some) = (new SurfaceChunk(), new SurfaceChunk(), new UphillGround(), new UphillGround(), 0);
        foreach (var (node, _) in places)
        {
            var beside = new NodeId(node.Face, contact, node.X + 1, node.Y);
            var rings = UphillGround.Rings(recipe.Radius, contact, Reach);
            var around = new UphillGround.Around(node, rings + 1);
            launch.UntilExact(ground, [.. Enumerable.Range(0, around.Count).Select(k => around.TryNode(k, out var near) ? near : node).Distinct()]);
            Assert.NotEqual(ground.Cut.RegionOf(node), ground.Cut.RegionOf(beside));
            Assert.True(ground.TryGround(node, out var here));
            Assert.True(ground.TryGround(beside, out var there));
            Build(left, here, node);
            Build(right, there, beside);
            Assert.True(stones.TryUse(ground, node, rings + 1));
            var cosine = Math.Cos(steeper * Math.PI / 180);
            for (var j = 0; j < SurfaceChunk.Samples; j++)
            {
                var packed = left.Classes[SurfaceChunk.IndexOf(SurfaceChunk.Quads, j)];
                Assert.Equal(packed, right.Classes[SurfaceChunk.IndexOf(0, j)]);
                some += SurfaceChunk.UnpackClasses(packed).First == 0 ? 1 : 0;
            }

            own.Use(here);
            for (var k = 0; k < 81; k++)
            {
                var (x, y) = (k % 9 / 8.0, k / 9 / 8.0);
                Assert.Equal(stones.Share(node, x, y, cosine, Reach, rings), own.Share(node, x, y, cosine, Reach, rings));
            }
        }

        Assert.True(some > 50, $"Only {some} points of {4 * SurfaceChunk.Samples} lie below ground of {steeper} degrees.");

        double SlopeAt(double3 up) => Math.Acos(Math.Min(1, double3.Dot(plain.Sample(up).Normal, up))) * 180 / Math.PI;

        static void Build(SurfaceChunk chunk, ISurface surface, NodeId node)
        {
            surface.Build(node, chunk);
            chunk.BuildLiquid(surface);
            chunk.BuildClasses(surface);
        }
    }

    // A beach follows the water: it lies low and by the sea, and flat land behind it is none, however low. Where all of that is well
    // within its numbers there is one. Its end runs through
    // points that are of both, by height as by the sea, or it would go in steps along the grid.
    [Fact]
    [Trait("Category", "Slow")]
    public void Beach_LiesByTheSea_AndEndsOnFlatGround()
    {
        var recipe = new BodyRecipe { Seed = 3, OceanShare = 0.6, MeanTemperature = 292, Relief = 0.5 };
        var ground = new CoarseSurface(recipe, SharedBodies.Bake(recipe));
        var (random, beaches, behind) = (new Random(1), 0, 0);
        var byTheSea = new CoarseSurface(recipe with { SurfaceClasses = [new SurfaceClass("sea") { Liquid = SurfaceLiquid.Sea }, new SurfaceClass("shore") { OverSea = (0, 4), Beside = 150 }, new SurfaceClass("land")] }, SharedBodies.Bake(recipe));
        var (chunk, ends, steps) = (new SurfaceChunk(), 0, 0);
        for (var n = 0; beaches < 400 && n < 400_000; n++)
        {
            // Down from low land to the sea, a step at a time, along the ground's slope.
            var up = SphereWays.Unit(new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5));
            if (ground.Sample(up).Height is < 0 or > 40)
            {
                continue;
            }

            for (var step = 0; step < 40; step++)
            {
                var here = ground.Sample(up);
                if (here.Height < 0)
                {
                    break;
                }

                if (step % 8 == 0 && ends < 3_000 && here.Height is > 1 and < 6 && ToSea(up) < 100)
                {
                    byTheSea.Build(CubeSphere.NodeAt(up, 17), chunk);
                    chunk.BuildLiquid(byTheSea);
                    chunk.BuildClasses(byTheSea);
                    for (var k = 0; k < 64 * 65; k++)
                    {
                        var (one, next) = (Shore(k % 64, k / 64), Shore((k % 64) + 1, k / 64));
                        ends += one < 0.5 != next < 0.5 ? 1 : 0;
                        steps += Math.Abs(one - next) > 0.99 ? 1 : 0;
                    }
                }

                var name = ground.SampleClass(up)!.Name;
                var (slope, toSea) = (Math.Acos(Math.Min(1, double3.Dot(here.Normal, up))) * 180 / Math.PI, ToSea(up));
                if (name == "beach")
                {
                    beaches++;
                    Assert.True(here.Height < 5.7 && toSea < 95, $"A beach at {here.Height:F1} m on {slope:F1} degrees, {toSea:F0} m from the sea.");
                }
                else if (here.Height < 3 && toSea < 35)
                {
                    Assert.True(name is "ice" or "snow" or "river bed" || name.EndsWith("scree", StringComparison.Ordinal) || name.EndsWith("rock", StringComparison.Ordinal), $"{name} at {here.Height:F1} m on {slope:F1} degrees, {toSea:F0} m from the sea.");
                }

                behind += name != "beach" && here.Height < 3.5 && toSea > 95 ? 1 : 0;
                var down = here.Normal - (up * double3.Dot(here.Normal, up));
                up = SphereWays.Unit(up + (down * (12 / (Math.Max(1e-9, down.Length()) * ground.Radius))));
            }
        }

        Assert.True(beaches >= 400 && behind > 20, $"{beaches} places on a beach, {behind} on low, flat land behind one.");
        Assert.True(ends > 1_000 && steps < 0.05 * ends, $"{steps} of {ends} times the shore ends between two points of one class each.");

        // How much of a point is shore. The sea's own edge is a class's too, and counts as shore.
        double Shore(int i, int j)
        {
            var (first, second, share) = SurfaceChunk.UnpackClasses(chunk.Classes[SurfaceChunk.IndexOf(i, j)]);
            return (first != 2 ? 1 - share : 0) + (second != 2 ? share : 0);
        }

        double ToSea(double3 up)
        {
            var east = SphereWays.Unit(double3.Cross(new double3(0, 0, 1), up));
            var north = double3.Cross(up, east);
            for (var far = 4.0; far <= 120; far += 4)
            {
                for (var way = 0; way < 24; way++)
                {
                    var (cosine, sine) = (Math.Cos(way * Math.Tau / 24), Math.Sin(way * Math.Tau / 24));
                    if (ground.Sample(SphereWays.Unit(up + (((east * cosine) + (north * sine)) * (far / ground.Radius)))).Height < 0)
                    {
                        return far;
                    }
                }
            }

            return 1_000;
        }
    }

    // A class's border winds about where its number is and never farther off than the edges say; without them it runs just there. What a Node shows is
    // what a single place is asked for, and from one class to the other it goes by points that are of both, or the border would run in steps along the grid.
    [Fact]
    [Trait("Category", "Slow")]
    public void Edges_WindAboutTheNumber_AndNoFartherThanTheySay()
    {
        SurfaceClasses table = [new SurfaceClass("cold") { Mean = (null, 283) }, new SurfaceClass("warm")];
        var recipe = new BodyRecipe { Seed = 3, OceanShare = 0.3, MeanTemperature = 288, Relief = 2, SurfaceClasses = table.With(new ClassEdges { Degrees = 2, Rain = 0 }) };
        var map = SharedBodies.Bake(recipe);
        var (ragged, straight, climate) = (new CoarseSurface(recipe, map), new CoarseSurface(recipe with { SurfaceClasses = table.With(ClassEdges.None) }, map), new BodyClimate(map, recipe));
        var (random, over, inside, right, all, borders, steps) = (new Random(1), 0, 0, 0, 0, 0, 0);
        for (var n = 0; n < 20_000; n++)
        {
            var up = SphereWays.Unit(new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5));
            var mean = climate.MeanAt(up, Math.Max(0, ragged.Sample(up).Height));
            Assert.Equal(mean < 283 ? "cold" : "warm", straight.SampleClass(up)!.Name);
            var isCold = ragged.SampleClass(up)!.Name == "cold";
            Assert.True(Math.Abs(mean - 283) < 2.001 || isCold == mean < 283, $"{(isCold ? "Cold" : "Warm")} at {mean} K.");
            inside += Math.Abs(mean - 283) < 1 ? 1 : 0;
            over += Math.Abs(mean - 283) < 1 && isCold != mean < 283 ? 1 : 0;
            if (Math.Abs(mean - 283) < 1.5 && all < 40_000)
            {
                var (chunk, node) = (new SurfaceChunk(), CubeSphere.NodeAt(up, 17));
                ragged.Build(node, chunk);
                chunk.BuildLiquid(ragged);
                chunk.BuildClasses(ragged);
                for (var k = 0; k < 65 * 65; k += 11)
                {
                    var (first, second, share) = SurfaceChunk.UnpackClasses(chunk.Classes[SurfaceChunk.IndexOf(k % 65, k / 65)]);
                    all++;
                    right += table[share < 0.5 ? first : second].Equals(ragged.SampleClass(CubeSphere.LatticeDirection(node, k % 65, k / 65, SurfaceChunk.Quads))) ? 1 : 0;
                }

                for (var k = 0; k < 64 * 65; k++)
                {
                    var (one, next) = (Warm(chunk.Classes[SurfaceChunk.IndexOf(k % 64, k / 64)]), Warm(chunk.Classes[SurfaceChunk.IndexOf((k % 64) + 1, k / 64)]));
                    borders += one < 0.5 != next < 0.5 ? 1 : 0;
                    steps += Math.Abs(one - next) > 0.99 ? 1 : 0;
                }
            }
        }

        Assert.True(over > inside / 8 && over < inside / 2 && right > 0.97 * all, $"{over} of {inside} places near the border lie over it; {right} of {all} points as asked.");
        Assert.True(borders > 100 && steps < 0.05 * borders, $"{steps} of {borders} times a border lies between two points of one class each.");

        static double Warm(ushort packed) => SurfaceChunk.UnpackClasses(packed) is var (first, second, share) ? (first == 1 ? 1 - share : 0) + (second == 1 ? share : 0) : 0;
    }

    // Two Nodes side by side have the same classes at the points they share, or a border would jump there. And level ground is of one class alone,
    // also where a row ends at a slope of a few degrees.
    [Fact]
    public void Classes_OfNodesSideBySide_AgreeAtTheirEdge()
    {
        var recipe = new BodyRecipe { Seed = 5, OceanShare = 0.3, Relief = 2, SurfaceClasses = [new SurfaceClass("flat") { Slope = (null, 3) }, new SurfaceClass("foot") { Below = (12, 200) }, new SurfaceClass("hill") { Slope = (null, 12) }, new SurfaceClass("rock")] };
        var ground = new CoarseSurface(recipe, SharedBodies.Bake(recipe));
        var (left, right, random, seen) = (new SurfaceChunk(), new SurfaceChunk(), new Random(1), new int[4]);
        for (var n = 0; n < 40; n++)
        {
            var level = 9 + (n % 5);
            var node = new NodeId(n % 6, level, random.Next((1 << level) - 1), random.Next(1 << level));
            Build(left, node);
            Build(right, new NodeId(node.Face, level, node.X + 1, node.Y));
            for (var j = 0; j < SurfaceChunk.Samples; j++)
            {
                Assert.Equal(left.Classes[SurfaceChunk.IndexOf(SurfaceChunk.Quads, j)], right.Classes[SurfaceChunk.IndexOf(0, j)]);
                var at = SurfaceChunk.IndexOf(j, j);
                var (first, second, share) = SurfaceChunk.UnpackClasses(left.Classes[at]);
                seen[share < 0.5 ? first : second]++;
                if (level > 11 && double3.Dot(SurfaceChunk.DecodeNormal(left.Normals[at]), SphereWays.Unit(left.Points[at])) > Math.Cos(0.2 * Math.PI / 180))
                {
                    Assert.True(first == 0 && share < 0.1, $"Level ground is {first} and {share:P0} of {second}.");
                }
            }
        }

        Assert.All(seen, count => Assert.True(count > 0, string.Join(", ", seen)));

        // Beside rivers too: at these edges the climate leaves no class open on one side, and the height over the water does.
        var wet = new BodyRecipe { Seed = 3, OceanShare = 0.55, RainFactor = 1.5, Valleys = 1, SurfaceClasses = SurfaceClasses.Default.Before("river bed", new SurfaceClass("low") { OverWater = (null, 40), FromWater = (null, 2) }) };
        using var launch = new BodyRegionsTests.Launch(isDrawn: true);
        var body = launch.Regions.Of(wet, SharedBodies.Bake(wet), 1);
        launch.Until(() => body.TryStep(out _) && body.Drawn is DrawnGround { HasItsRivers: true }, "the rivers are drawn", body);
        foreach (var node in (NodeId[])[new(1, 5, 15, 30), new(1, 6, 38, 43), new(2, 7, 16, 123), new(2, 8, 31, 247), new(2, 9, 60, 493), new(3, 8, 23, 94)])
        {
            Build(left, node, body.Drawn);
            Build(right, new NodeId(node.Face, node.Level, node.X + 1, node.Y), body.Drawn);
            for (var j = 0; j < SurfaceChunk.Samples; j++)
            {
                var (here, there) = (left.Classes[SurfaceChunk.IndexOf(SurfaceChunk.Quads, j)], right.Classes[SurfaceChunk.IndexOf(0, j)]);
                Assert.True(here == there, $"{node}, {j}: {SurfaceChunk.UnpackClasses(here)} and {SurfaceChunk.UnpackClasses(there)}.");
            }
        }

        void Build(SurfaceChunk chunk, NodeId node, ISurface? of = null)
        {
            (of ?? ground).Build(node, chunk);
            chunk.BuildLiquid(of ?? ground);
            chunk.BuildClasses(of ?? ground);
        }
    }

    // Two kinds of rock that fade are mixed little by little where the rain changes. The mix is the same from both sides of an edge, and at a point that Nodes of
    // several levels share it differs by no more than the noise the coarser one can't show. Where the rows don't fade most points are of one kind alone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fading_MixesTwoKindsLittleByLittle_AlikeFromBothSidesAndAtEveryLevel(bool fades)
    {
        var recipe = new BodyRecipe { Seed = 5, OceanShare = 0.3, Relief = 2, SurfaceClasses = [new SurfaceClass("brown") { Rain = (null, 0.6), Fades = fades }, new SurfaceClass("grey") { Fades = fades }] };
        var map = SharedBodies.Bake(recipe);
        var (ground, climate) = (new CoarseSurface(recipe, map), new BodyClimate(map, recipe));
        var (fine, chunk, next, random) = (new SurfaceChunk(), new SurfaceChunk(), new SurfaceChunk(), new Random(1));
        var (points, mixed, places, off) = (0, 0, 0, 0.0);
        while (places < 25)
        {
            var node = new NodeId(random.Next(6), 10, random.Next((1 << 10) - 1), random.Next(1 << 10));
            var rain = climate.RainAt(CubeSphere.LatticeDirection(node, 32, 32, SurfaceChunk.Quads));
            if (Math.Abs(rain - 0.6) > 0.05)
            {
                continue;
            }

            places++;
            Build(chunk, node);
            Build(next, new NodeId(node.Face, node.Level, node.X + 1, node.Y));
            for (var j = 0; j < SurfaceChunk.Samples; j++)
            {
                Assert.Equal(chunk.Classes[SurfaceChunk.IndexOf(SurfaceChunk.Quads, j)], next.Classes[SurfaceChunk.IndexOf(0, j)]);
            }

            // Its first corner is the first corner of a Node at each finer level.
            for (var finer = 1; finer <= 6; finer++)
            {
                Build(fine, new NodeId(node.Face, node.Level + finer, node.X << finer, node.Y << finer));
                off = Math.Max(off, Math.Abs(Brown(fine, 0, 0) - Brown(chunk, 0, 0)));
            }

            for (var j = 0; j < SurfaceChunk.Samples; j++)
            {
                points++;
                mixed += Brown(fine, j, j) is > 0.1 and < 0.9 ? 1 : 0;
            }
        }

        Assert.True(fades ? mixed > points / 2 : mixed < points / 4, $"{mixed} of {points} points are of both, at another level by {off:P0} more or less.");
        Assert.True(!fades || off < 0.35, $"At another level a point is of another mix by {off:P0}.");

        void Build(SurfaceChunk into, NodeId node)
        {
            ground.Build(node, into);
            into.BuildLiquid(ground);
            into.BuildClasses(ground);
        }

        static double Brown(SurfaceChunk of, int i, int j) =>
            SurfaceChunk.UnpackClasses(of.Classes[SurfaceChunk.IndexOf(i, j)]) is var (first, second, share) ? (first == 0 ? 1 - share : 0) + (second == 0 ? share : 0) : 0;
    }

    // Near a corner where three kinds meet a point holds two of them all the same. Which two changes only where the second is gone, so from one point to the next,
    // 6 m on, the mix doesn't jump, or an outline would show there. Only where all three weigh the same it must: 98 times here, all in one corner on level ground,
    // where they stay alike over hundreds of metres. With the shortest simply left out it was 1,054 times.
    [Fact]
    public void Fading_WhereThreeKindsMeet_ChangesWithoutAJump()
    {
        SurfaceClasses table = [new SurfaceClass("cold") { Mean = (null, 283), Fades = true }, new SurfaceClass("brown") { Rain = (null, 0.6), Fades = true }, new SurfaceClass("grey") { Fades = true }];
        var recipe = new BodyRecipe { Seed = 5, OceanShare = 0.3, Relief = 2, SurfaceClasses = table };
        var map = SharedBodies.Bake(recipe);
        var (ground, climate, chunk, random) = (new CoarseSurface(recipe, map), new BodyClimate(map, recipe), new SurfaceChunk(), new Random(1));
        var (corners, pairs, jumps, most) = (0, 0, 0, 0.0);
        for (var n = 0; n < 2_000_000 && corners < 25; n++)
        {
            var up = SphereWays.Unit(new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5));
            if (Math.Abs(climate.RainAt(up) - 0.6) > 0.05 || Math.Abs(climate.MeanAt(up, Math.Max(0, ground.Sample(up).Height)) - 283) > 0.6)
            {
                continue;
            }

            corners++;
            ground.Build(CubeSphere.NodeAt(up, 15), chunk);
            chunk.BuildLiquid(ground);
            chunk.BuildClasses(ground);
            for (var k = 0; k < 64 * 65; k++)
            {
                var (one, next) = (Mix(chunk.Classes[SurfaceChunk.IndexOf(k % 64, k / 64)]), Mix(chunk.Classes[SurfaceChunk.IndexOf((k % 64) + 1, k / 64)]));
                var change = (Math.Abs(one.X - next.X) + Math.Abs(one.Y - next.Y) + Math.Abs(one.Z - next.Z)) / 2;
                (pairs, jumps, most) = (pairs + 1, jumps + (change > 0.25 ? 1 : 0), Math.Max(most, change));
            }
        }

        Assert.True(corners == 25 && jumps < 0.002 * pairs, $"{corners} corners: {jumps} of {pairs} neighbours differ by over a quarter, at most by {most:P0}.");

        static double3 Mix(ushort packed)
        {
            var (first, second, share) = SurfaceChunk.UnpackClasses(packed);
            return Of(first) * (1 - share) + (Of(second) * share);

            static double3 Of(int row) => new(row == 0 ? 1 : 0, row == 1 ? 1 : 0, row == 2 ? 1 : 0);
        }
    }

    // A developer tries one table after another: no stage before it runs again, and no Bake Region is solved again.
    [Fact]
    public void AnotherTable_ChangesTheKeyOfItsOwnStage_AndOfNoRegion()
    {
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });
        using var bakes = new BodyBakes(pool, null, null, null, BodyBakes.DefaultStages(), shapeSize: 16, coarseSize: 32);
        using var regions = new BodyRegions(pool);
        var recipe = new BodyRecipe { Seed = 1 };
        BodyBake[] bodies = [bakes.Request(recipe), bakes.Request(recipe with { SurfaceClasses = SurfaceClasses.Lifeless })];
        Eventually.Until(
            () =>
            {
                bakes.Integrate();
                return bodies.All(body => body.State == BodyBakeState.Done);
            },
            "both bodies are made");

        Assert.Equal(["body-surface-classes", "body-surface-classes"], bodies[0].Steps.Zip(bodies[1].Steps).Where(pair => pair.First.Key != pair.Second.Key).Select(pair => pair.First.Stage.Id));
        Assert.Equal(regions.Of(bodies[0]).CoarseKey, regions.Of(bodies[1]).CoarseKey);
    }

    [Theory]
    [InlineData("twice", "called 'ice'")]
    [InlineData("nameless", "needs a name")]
    [InlineData("backwards", "fits no place: its Rain")]
    [InlineData("not a number", "fits no place: its Mean")]
    [InlineData("shallower than nothing", "lies 0 m below")]
    [InlineData("wider than its patch", "an edge of 9 m")]
    [InlineData("before nothing", "No Surface Class is called 'mud'")]
    public void Table_ThatCantWork_SaysWhy(string table, string reason)
    {
        var error = Assert.Throws<ArgumentException>(() => table switch
        {
            "twice" => SurfaceClasses.Of([new("ice"), new("ice")]),
            "nameless" => SurfaceClasses.Of([new("")]),
            "backwards" => SurfaceClasses.Of([new("dry") { Rain = (2, 1) }]),
            "not a number" => SurfaceClasses.Of([new("odd") { Mean = (double.NaN, null) }]),
            "shallower than nothing" => SurfaceClasses.Of([new("sand") { Hollow = new SurfaceHollow(0, 100) }]),
            "wider than its patch" => SurfaceClasses.Of([new("drift") { Patches = new SurfacePatches(0.2, 6) { Edge = 9 } }]),
            _ => SurfaceClasses.Default.Before("mud", new("bog")),
        });
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }
}
