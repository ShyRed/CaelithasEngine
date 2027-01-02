using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Procedural.Tests.Terrain;
using CaelithasEngine.Universe.Surfaces;
using static CaelithasEngine.Procedural.Tests.Scatter.ScatterTests;

namespace CaelithasEngine.Procedural.Tests.Scatter;

/// <summary>CPU Scatter placed per Node: pinned, spaced and cleared everywhere, independent of order, allocation-free, and lit by
/// its stand.</summary>
public sealed class ScatterTests
{
    // A small hilly body, so a Surface Chunk builds quickly: level 12, 77 m Nodes.
    internal static readonly TerrainSurface Ground = new TerrainGenerator().Generate(
        new TerrainRecipe { Seed = Seed.From(5), Radius = 200_000, BaseHeight = 400, ContinentWavelength = 200_000, DetailWavelength = 3_000, DetailHeight = 200, DetailOctaves = 8 },
        new GenContext(new GenScratch(0)));

    private static readonly ScatterRecipe Forest = new(Seed.From(7), Ground.Radius,
    [
        new ScatterLayer("trees", 3)
        {
            MaxSlope = 35,
            MinAltitude = 0,
            Weights = [5, 3, 2],
            MinScale = 0.8f,
            MaxScale = 1.2f,
            Context = new ScatterLightContext(12) { Open = [1, 0, 0], Edge = [1, 1, 0], Interior = [0, 1, 1] },
        },
        new ScatterLayer("bushes", 1.5) { Density = 0.4, Clearance = 1, MaxSlope = 40, Weights = [1, 1], Sink = 0.1 },
        new ScatterLayer("rocks", 2) { Density = 0.1, Clearance = 1.5, MaxSlope = 35, MinScale = 0.5f, MaxScale = 1.6f, Weights = [2, 1], Sink = 0.08, Footprints = [0.3, 0.5] },
    ]);

    // The forest with grass around it, which the renderer's GPU Scatter places and PlaceMirror mirrors.
    internal static readonly ScatterRecipe Meadow = Forest with
    {
        Layers = [.. Forest.Layers, new ScatterLayer("grass", 1.2) { Clearance = 0.6, MaxSlope = 45, Weights = [3, 1], Gpu = true }],
    };

    // Patches of 3 × 3 Nodes: inside a face, across a face edge, and around a cube corner, where three faces meet.
    public static TheoryData<string> Patches => ["interior", "edge", "corner"];

    // Everything that is placed reads its ground here, so nothing can stand on ground that finer ground will replace.
    [Fact]
    public void Build_GroundForLookingOnly_IsRefused()
    {
        var coarse = CoarseSurfaceTests.Make(new BodyRecipe { Seed = 1 });

        var refusal = Assert.Throws<ArgumentException>(() => new ScatterGround().Build(coarse, new NodeId(0, 12, 0, 0)));

        Assert.Contains("for looking only", refusal.Message, StringComparison.Ordinal);
    }

    // PlaceMirror places the GPU layer too, as the renderer does; Place leaves it empty and the CPU layers the same.
    [Theory]
    [MemberData(nameof(Patches))]
    public void Place_AnyPatch_KeepsSpacingClearanceAndAltitude(string patch)
    {
        var scatter = new ScatterGenerator().Generate(Meadow, new GenContext(new GenScratch(0)));
        var cpu = PlaceAll(scatter, Patch(patch), new ScatterGround());
        var placed = PlaceAll(scatter, Patch(patch), new ScatterGround(), mirror: true);
        var layers = Meadow.Layers;
        Assert.Empty(cpu[^1]);
        for (var a = 0; a < layers.Length - 1; a++)
        {
            Assert.Equal(cpu[a], placed[a]);
        }

        for (var a = 0; a < layers.Length; a++)
        {
            Assert.True(placed[a].Count > 0, $"No {layers[a].Name} in the {patch} patch.");
            foreach (var point in placed[a])
            {
                var altitude = Length(point) - Ground.Radius;
                Assert.True(altitude >= layers[a].MinAltitude - 1e-3, $"{layers[a].Name} at {altitude} m");
            }

            for (var b = 0; b <= a; b++)
            {
                var least = a == b ? layers[a].Spacing : layers[a].Clearance;
                var closest = Closest(placed[a], placed[b], a == b);
                Assert.True(closest >= least - 1e-3, $"{layers[a].Name} within {closest} m of {layers[b].Name}; expected {least} m");
            }
        }

        // A margin keeps the centre Node's own instances, and adds every CPU instance of the Nodes around within it,
        // where those Nodes place them; near a cube corner, which no Node sees past, it may miss some but adds none.
        const double Margin = 8;
        var ground = new ScatterGround();
        ground.Build(Ground, Centre(patch));
        var own = new ScatterChunk(scatter);
        var wide = new ScatterChunk(scatter.WithMargin(Margin));
        scatter.Place(ground, own);
        wide.Scatter.Place(ground, wide);
        Assert.Equal(MemoryMarshal.Cast<ScatterInstance, uint>(own.Instances).ToArray(), MemoryMarshal.Cast<ScatterInstance, uint>(wide.Instances).ToArray());
        Assert.True(ground.TryGetChunk(0, 0, out var centre));
        for (var a = 0; a < scatter.CpuLayers; a++)
        {
            var around = wide.Around(a).ToArray().Select(i => wide.Origin + new double3(i.Position.X, i.Position.Y, i.Position.Z)).ToList();
            var inside = own.Layer(a).ToArray().Select(i => own.Origin + new double3(i.Position.X, i.Position.Y, i.Position.Z)).ToList();
            Assert.All(around, p => Assert.True(Closest([p], placed[a], same: false) < 1e-3, $"{layers[a].Name} around at {p} is no Node's instance."));
            foreach (var point in placed[a])
            {
                if (Closest([point], inside, same: false) > 1e-3 && Edge(centre, point) < Margin - 1 && !NearCubeCorner(ground, point, 40))
                {
                    Assert.True(Closest([point], around, same: false) < 1e-3, $"{layers[a].Name} at {point}, {Edge(centre, point):0.0} m from the Node, is not around it.");
                }
            }
        }
    }

    // Nodes placed side by side on several threads build the ground between them once, and place what each places alone, to the bit. So do they with room for
    // far fewer chunks than they need, building some again. Given back and with no room left, nothing of it is held.
    [Theory]
    [InlineData("interior", 512)]
    [InlineData("edge", 512)]
    [InlineData("corner", 512)]
    [InlineData("interior", 4)]
    [InlineData("interior", 512, true)]
    public void Place_NodesThatShareTheirGround_AsEachAlone_BuildingItOnce(string patch, int chunks, bool looksUphill = false)
    {
        // A layer that looks uphill reads ground farther off, which each Node still builds for itself.
        var scatter = looksUphill
            ? new ScatterGenerator().Generate(Forest with { Layers = [new ScatterLayer("scree", 1.5) { PerSquareMetre = 0.05, Below = new ScatterBelow(12, 60) }] }, new GenContext(new GenScratch(0)))
            : Generate();
        var nodes = Patch(patch);
        foreach (var node in nodes.ToArray())
        {
            // And the Nodes around those, for more that is shared.
            nodes.AddRange(Enumerable.Range(0, 9).Where(k => ScatterGround.TryGetNeighbour(node, (k % 3) - 1, (k / 3) - 1, out _)).Select(k => ScatterGround.TryGetNeighbour(node, (k % 3) - 1, (k / 3) - 1, out var next) ? next : node));
        }

        nodes = [.. nodes.Distinct()];
        var (own, output) = (new ScatterGround(), new ScatterChunk(scatter));
        var alone = nodes.ToDictionary(static node => node, node => Bits(own, output, Ground, node));

        var ground = new CountingSurface(Ground);
        var shared = new SharedGround(chunks);
        var together = new uint[nodes.Count][];
        Parallel.For(0, nodes.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, () => (Around: new ScatterGround(shared), Output: new ScatterChunk(scatter)), (i, _, mine) =>
        {
            together[i] = Bits(mine.Around, mine.Output, ground, nodes[i]);
            mine.Around.Release();
            return mine;
        }, static _ => { });

        Assert.All(nodes.Zip(together), pair => Assert.Equal(alone[pair.First], pair.Second));
        Assert.Contains(together, static bits => bits.Length > 0);
        if (chunks > 4 && !looksUphill)
        {
            Assert.All(ground.Builds, static built => Assert.Equal(1, built.Value));
            Assert.Equal(ground.Builds.Count, shared.Held);
        }

        Assert.InRange(shared.Held, 1, chunks);
        shared.Chunks = 0;
        Assert.Equal(0, shared.Held);

        uint[] Bits(ScatterGround around, ScatterChunk output, ISurface surface, NodeId node)
        {
            around.Build(surface, node);
            scatter.Place(around, output);
            return MemoryMarshal.Cast<ScatterInstance, uint>(output.Instances).ToArray();
        }
    }

    // A chunk whose build throws is nobody's: the next who asks builds it, and what was taken before is given back.
    [Fact]
    public void Build_SharedGroundWhoseSurfaceThrows_CanBeBuiltAgain()
    {
        var ground = new CountingSurface(Ground) { ThrowsAt = 5 };
        var shared = new SharedGround(chunks: 9);
        var around = new ScatterGround(shared);

        Assert.Throws<InvalidOperationException>(() => around.Build(ground, Centre("interior")));
        Assert.Throws<InvalidOperationException>(() => around.TryGetChunk(0, 0, out _));
        around.Build(ground, Centre("interior"));
        around.Release();

        Assert.Equal(9, shared.Held);
        Assert.Equal(10, ground.Builds.Values.Sum());
        shared.Chunks = 0;
        Assert.Equal(0, shared.Held);
    }

    // Counts how often each Node's chunk is built, and throws once, at the build with this number.
    private sealed class CountingSurface(ISurface ground) : ISurface
    {
        private int _all;

        public ConcurrentDictionary<NodeId, int> Builds { get; } = [];

        public int ThrowsAt { get; init; }

        public double Radius => ground.Radius;

        public bool IsForLookingOnly => false;

        public HeightRange Bounds(NodeId node) => ground.Bounds(node);

        public double LevelError(int level) => ground.LevelError(level);

        public SurfaceEstimate Estimate(NodeId node) => ground.Estimate(node);

        public SurfaceSample Sample(double3 direction) => ground.Sample(direction);

        public void Build(NodeId node, SurfaceChunk chunk)
        {
            Builds.AddOrUpdate(node, 1, static (_, before) => before + 1);
            if (Interlocked.Increment(ref _all) == ThrowsAt)
            {
                throw new InvalidOperationException("A broken Surface.");
            }

            ground.Build(node, chunk);
        }
    }

    // Measured on the Surface itself, not on the triangle the sink came from: all round its base's rim each instance is in
    // the ground, and none is deeper than the steepest slope asks. That holds for upright ones and for those that lean with the ground:
    // flat on it, or by a third as a post that gave way, each variant by its own share of the slope.
    [Theory]
    [MemberData(nameof(Patches))]
    public void Place_SunkLayer_KeepsEachBaseInTheGroundAndNoDeeperThanItsSlopeAsks(string patch)
    {
        double[] upright = [0, 0], leaning = [1, 1 / 3.0];
        AssertBasesInTheGround(patch, upright);
        AssertBasesInTheGround(patch, leaning);
    }

    private static void AssertBasesInTheGround(string patch, double[] leans)
    {
        const double Sink = 0.08, Limit = 14;
        double[] footprints = [0.3, 0.5];
        var rocks = new ScatterLayer("rocks", 1.2) { MaxSlope = Limit, MinScale = 0.5f, MaxScale = 1.6f, Weights = [2, 1], Sink = Sink, Footprints = [.. footprints], Lean = [.. leans] };
        var scatter = new ScatterGenerator().Generate(new ScatterRecipe(Seed.From(7), Ground.Radius, [rocks]), new GenContext(new GenScratch(0)));
        var ground = new ScatterGround();
        var chunk = new ScatterChunk(scatter);
        var (steepest, lean) = (0.0, 0.0);
        foreach (var node in Patch(patch))
        {
            ground.Build(Ground, node);
            scatter.Place(ground, chunk);
            for (var i = 0; i < chunk.Layer(0).Length; i++)
            {
                var instance = chunk.Layer(0)[i];
                var point = chunk.Origin + new double3(instance.Position.X, instance.Position.Y, instance.Position.Z);
                var up = point / Length(point);

                // The axis leans from up towards the ground's normal by the share, and a mesh's own y goes there. The triangle it
                // stands on is a little steeper or less steep than the Surface right there.
                var axis = chunk.AxisOf(0, i);
                var slope = Angle(Ground.Sample(up).Normal, up);
                Assert.Equal(leans[instance.Variant] * slope, Angle(axis, up), 0.05);
                Assert.True(leans[instance.Variant] < 1 || Angle(axis, Ground.Sample(up).Normal) < 0.05, "It doesn't lie along the slope.");
                var turn = chunk.TurnOf(0, i);
                var (v, w) = (new double3(turn.X, turn.Y, turn.Z), turn.W);
                var y = new double3(0, 1, 0);
                Assert.Equal(0, Angle(axis, y + (Cross(v, y) * (2 * w)) + (Cross(v, Cross(v, y)) * 2)), 0.001);
                lean = Math.Max(lean, Angle(axis, up));
                var radius = footprints[instance.Variant];
                var depth = Above(point) / -instance.Scale;
                Assert.True(depth <= Sink + (radius * Math.Tan(Limit * Math.PI / 180)) + 0.02, $"{depth} m deep at scale 1, on {node}");
                steepest = Math.Max(steepest, (depth - Sink) / radius);

                var east = chunk.East - (axis * Dot(chunk.East, axis));
                var north = Cross(axis, east);
                for (var k = 0; k < 16; k++)
                {
                    var (sin, cos) = Math.SinCos(k * Math.PI / 8);
                    var rim = point + (((east * cos) + (north * sin)) * (radius * instance.Scale));
                    Assert.True(Above(rim) <= 0, $"The base's rim is {Above(rim)} m above the ground at scale {instance.Scale}, on {node}.");
                }
            }
        }

        Assert.True(leans[1] > 0 || steepest > 0.2, $"The {patch} patch's steepest rock stands on a tangent of {steepest}; expected a slope that sinks one.");
        Assert.True(leans[0] == 0 ? lean < 0.001 : lean > 0.15, $"The {patch} patch's rocks lean by {lean} at most.");

        static double Angle(double3 a, double3 b) => Math.Acos(Math.Clamp(Dot(a, b) / (Length(a) * Length(b)), -1, 1));

        static double Above(double3 point) => Length(point) - Ground.Radius - Ground.Sample(point / Length(point)).Height;
    }

    // Stones on a slope, in clumps: fewer than on any ground, and their counts from place to place vary far more than even stones' do.
    // A Node's margin finds the same stones the Nodes around place.
    [Theory]
    [MemberData(nameof(Patches))]
    public void Place_StonesInClumps_GatherOnSlopes(string patch)
    {
        const double Least = 4, Margin = 10;
        var stones = new ScatterLayer("stones", 1) { Density = 0.5, MinSlope = Least, Clumps = new ScatterClumps(25, 0.02) };
        var clumped = Generate(stones);
        var placed = PlaceAll(clumped, Patch(patch), new ScatterGround())[0];
        var even = PlaceAll(Generate(stones with { Clumps = null }), Patch(patch), new ScatterGround())[0];
        var ground = new ScatterGround();
        ground.Build(Ground, Centre(patch));
        var wide = new ScatterChunk(clumped.WithMargin(Margin));
        wide.Scatter.Place(ground, wide);
        Assert.True(placed.Count > 200, $"Only {placed.Count} stones.");
        Assert.InRange((double)placed.Count / even.Count, 0.1, 0.6);
        // Without the slope's mask, which leaves gaps of its own.
        var anywhere = PlaceAll(Generate(stones with { MinSlope = 0 }), Patch(patch), new ScatterGround())[0];
        var evenAnywhere = PlaceAll(Generate(stones with { MinSlope = 0, Clumps = null }), Patch(patch), new ScatterGround())[0];
        Assert.True(anywhere.Count > placed.Count, "No stone was left out for its slope.");
        Assert.True(Unevenness(anywhere) > 3 * Unevenness(evenAnywhere), $"Clumps {Unevenness(anywhere):F2}, even {Unevenness(evenAnywhere):F2}.");

        Assert.NotEqual(0, wide.Around(0).Length);
        foreach (var stone in wide.Around(0))
        {
            Assert.True(Closest([wide.Origin + new double3(stone.Position.X, stone.Position.Y, stone.Position.Z)], placed, same: false) < 1e-3, "A stone of the margin is no Node's own.");
        }

        static SurfaceScatter Generate(ScatterLayer layer) =>
            new ScatterGenerator().Generate(new ScatterRecipe(Seed.From(7), Ground.Radius, [layer]), new GenContext(new GenScratch(0)));

        // The variance of the counts in the 8 m squares that hold any, over their mean: 1 for stones strewn at random.
        double Unevenness(List<double3> points)
        {
            var (east, up) = (wide.East, wide.Up);
            var north = Cross(up, east);
            var counts = points.GroupBy(p => (Math.Floor(Dot(p, east) / 8), Math.Floor(Dot(p, north) / 8))).Select(g => (double)g.Count()).ToArray();
            var mean = counts.Average();
            return counts.Average(count => (count - mean) * (count - mean)) / mean;
        }
    }

    // Scree below the steepest ground of a patch: a stone lies only where such ground stands higher within the reach, by a search of
    // every place around, and more lie near it than far off. Each Node's margin, which decides stones that lie in the Nodes around, finds
    // the same ones those place, over face edges and cube corners too. Unset, the rule leaves the Recipe's key as it was.
    [Theory]
    [MemberData(nameof(Patches))]
    public void Place_BelowSteeperGround_LiesAtItsFootAndIsTheSameFromBothSidesOfAnEdge(string patch)
    {
        // Steeper is what one in fifty places of the patch is.
        const double Reach = 60, Margin = 20;
        var layer = new ScatterLayer("scree", 1.5) { PerSquareMetre = 0.05 };
        var slopes = Patch(patch).SelectMany(node => Enumerable.Range(0, 289).Select(k => CubeSphere.LatticeDirection(node, k % 17, k / 17, 16)))
            .Select(up => Math.Acos(Dot(Ground.Sample(up).Normal, up)) * 180 / Math.PI).Order().ToArray();
        var steeper = slopes[^(slopes.Length / 50)];
        layer = layer with { Below = new ScatterBelow(steeper, Reach) };

        // All steeper places of the patch and two Nodes past it. The rule's share is interpolated over an eighth of a Node, so a stone may
        // lie so much farther off, and as much higher as the steepest ground climbs over it.
        var nodes = Patch(patch).ToHashSet();
        for (var ring = 0; ring < 2; ring++)
        {
            nodes.UnionWith(nodes.SelectMany(node => Enumerable.Range(0, 9).Where(k => ScatterGround.TryGetNeighbour(node, (k % 3) - 1, (k / 3) - 1, out _))
                .Select(k => ScatterGround.TryGetNeighbour(node, (k % 3) - 1, (k / 3) - 1, out var next) ? next : node)).ToList());
        }

        var steep = nodes.SelectMany(node => Enumerable.Range(0, 289).Select(k => CubeSphere.LatticeDirection(node, k % 17, k / 17, 16)))
            .Select(up => (Point: up * Ground.Radius, Sample: Ground.Sample(up), Up: up))
            .Where(place => Dot(place.Sample.Normal, place.Up) <= Math.Cos(steeper * Math.PI / 180) + 1e-9)
            .Select(place => (place.Point, place.Sample.Height)).ToArray();
        var cell = Length(CubeSphere.LatticeDirection(Centre(patch), 1, 1, 8) - CubeSphere.LatticeDirection(Centre(patch), 0, 0, 8)) * Ground.Radius * 1.1;
        var climb = cell * Math.Tan(slopes[^1] * Math.PI / 180);
        var scatter = Generate(layer);
        var placed = PlaceAll(scatter, Patch(patch), new ScatterGround())[0];
        var anywhere = PlaceAll(Generate(layer with { Below = null }), Patch(patch), new ScatterGround())[0];
        Assert.InRange((double)placed.Count / anywhere.Count, 0.01, 0.8);

        var (near, far) = (0, 0);
        for (var i = 0; i < placed.Count; i += Math.Max(1, placed.Count / 300))
        {
            var distance = ToSteeper(placed[i]);
            Assert.True(distance <= Reach + cell, $"A stone lies {distance} m from steeper ground above it.");
        }

        var (open, kept) = (new int[2], new int[2]);
        for (var i = 0; i < anywhere.Count; i += Math.Max(1, anywhere.Count / 600))
        {
            var distance = ToSteeper(anywhere[i]);
            if (distance is < Reach / 3 or (> 2 * Reach / 3 and < Reach))
            {
                var part = distance < Reach / 3 ? 0 : 1;
                open[part]++;
                kept[part] += Closest([anywhere[i]], placed, same: false) < 1e-3 ? 1 : 0;
            }
        }

        (near, far) = (kept[0] * Math.Max(1, open[1]), kept[1] * Math.Max(1, open[0]));
        Assert.True(open[0] > 10, $"Only {open[0]} places near steeper ground.");
        Assert.True(near > far, $"Near {kept[0]} of {open[0]}, far {kept[1]} of {open[1]}.");

        var ground = new ScatterGround();
        var wide = new ScatterChunk(scatter.WithMargin(Margin));
        var around = 0;
        foreach (var node in Patch(patch).Take(2).Append(Centre(patch)))
        {
            // Every other time by the way that takes a body's exact ground, on buffers used for another Node before.
            Assert.True(around++ % 2 == 0 ? ground.TryBuild(new Everywhere(Ground), node, wide.Scatter) : Built(ground, node));
            wide.Scatter.Place(ground, wide);
            if (node == Centre(patch))
            {
                Assert.NotEqual(0, wide.Around(0).Length);
                foreach (var stone in wide.Around(0))
                {
                    Assert.True(Closest([wide.Origin + new double3(stone.Position.X, stone.Position.Y, stone.Position.Z)], placed, same: false) < 1e-3, "A stone of the margin is no Node's own.");
                }
            }
        }

        Assert.True(ground.TryBuild(new Everywhere(Ground), Centre(patch)));
        Assert.Throws<InvalidOperationException>(() => wide.Scatter.Place(ground, wide));

        static bool Built(ScatterGround ground, NodeId node)
        {
            ground.Build(Ground, node);
            return true;
        }

        static SurfaceScatter Generate(ScatterLayer layer) =>
            new ScatterGenerator().Generate(new ScatterRecipe(Seed.From(7), Ground.Radius, [layer]), new GenContext(new GenScratch(0)));

        double ToSteeper(double3 stone)
        {
            var (height, foot) = (Length(stone) - Ground.Radius, stone * (Ground.Radius / Length(stone)));
            return steep.Where(place => place.Height > height - climb).Select(place => Length(place.Point - foot)).DefaultIfEmpty(double.PositiveInfinity).Min();
        }
    }

    // The same layer has as many instances a square metre wherever on a cube face, placed on the CPU or for the GPU. Sparse enough for
    // its spacing to thin few: a layer as full as its spacing allows is sparser where the lattice is skewed.
    [Fact]
    public void Place_TheSameLayerAnywhereOnAFace_IsAsDense()
    {
        var layers = new[] { new ScatterLayer("stones", 0.5) { Density = 0.02 }, new ScatterLayer("grass", 0.5) { Density = 0.02, Gpu = true } };
        var scatter = new ScatterGenerator().Generate(new ScatterRecipe(Seed.From(7), Ground.Radius, [.. layers]), new GenContext(new GenScratch(0)));
        string[] places = ["middle", "edge middle", "corner", "quarter"];
        var counts = new double[layers.Length, places.Length];
        for (var i = 0; i < places.Length; i++)
        {
            var placed = PlaceAll(scatter, Patch(places[i]), new ScatterGround(), mirror: true);
            var area = Patch(places[i]).Sum(node =>
            {
                var at = CubeSphere.LatticeDirection(node, 0, 0, 1);
                return Length(Cross(CubeSphere.LatticeDirection(node, 1, 0, 1) - at, CubeSphere.LatticeDirection(node, 0, 1, 1) - at)) * Ground.Radius * Ground.Radius;
            });
            (counts[0, i], counts[1, i]) = (placed[0].Count / area, placed[1].Count / area);
        }

        var all = counts.Cast<double>().ToArray();
        Assert.True(all.Max() / all.Min() < 1.1, $"Instances a square metre at {string.Join(", ", places)}: {string.Join(", ", all.Select(count => $"{count:F4}"))}.");
    }

    // A Recipe's stones cover as much of the ground as it says, at each size as was measured on real ground
    // (docs/design/procedural-content.md), whether few or many, small or large, and wherever on a cube face; every one shows a rock the Recipe names.
    [Theory]
    [InlineData("interior", 0.05, 0.1, 1.6)]
    [InlineData("edge", 0.2, 0.2, 3.2)]
    [InlineData("corner", 1, 0.12, 2)]
    public void Place_StoneRecipe_CoversTheGroundAsMeasuredAtEverySize(string patch, double cover, double smallest, double largest)
    {
        var recipe = new StoneRecipe(Seed.From(3)) { Cover = cover, Smallest = smallest, Largest = largest };
        var scatter = new ScatterGenerator().Generate(new ScatterRecipe(recipe.Seed, Ground.Radius, recipe.Layers()), new GenContext(new GenScratch(0)));
        var (ground, chunk) = (new ScatterGround(), new ScatterChunk(scatter));
        var (diameters, area) = (new List<double>(), 0.0);
        foreach (var node in Patch(patch))
        {
            ground.Build(Ground, node);
            scatter.Place(ground, chunk);
            Assert.True(ground.TryGetChunk(0, 0, out var centre));
            var points = centre.Points;
            var (a, b) = (points[SurfaceChunk.IndexOf(SurfaceChunk.Quads, 0)] - points[SurfaceChunk.IndexOf(0, 0)], points[SurfaceChunk.IndexOf(0, SurfaceChunk.Quads)] - points[SurfaceChunk.IndexOf(0, 0)]);
            area += Length(Cross(a, b));
            foreach (var stone in chunk.Instances)
            {
                Assert.InRange(stone.Variant, 0, recipe.Rocks().Length - 1);
                diameters.Add(stone.Scale);
            }
        }

        var falloff = 1.79 + (0.152 / cover);
        for (var from = smallest; from < largest / 3; from *= 2)
        {
            var expected = cover * (Math.Exp(-falloff * from) - Math.Exp(-falloff * largest));
            var covered = diameters.Where(d => d >= from).Sum(d => Math.PI / 4 * d * d) / area;
            Assert.True(covered / expected is > 0.8 and < 1.25, $"Stones from {from} m cover {covered:P2} of the ground, expected {expected:P2}.");
        }
    }

    // A dense layer clearing a sparse one by many of its cells: the squared distance once overflowed 64 bits, and the
    // clearance grew to a square.
    [Fact]
    public void Place_DenseLayerBesideTrees_KeepsInstancesPastTheClearance()
    {
        // Moss clears trees by 24 m: past 2^63 when squared in the units Clear compares in.
        const double Clearance = 24;
        var trees = new ScatterLayer("trees", 3) { Density = 0.02 };
        var moss = new ScatterLayer("moss", 0.3) { Clearance = Clearance };
        var around = PlaceAll(Generate(trees), Patch("interior"), new ScatterGround())[0];
        var forested = PlaceAll(Generate(trees, moss), [Centre("interior")], new ScatterGround());
        var bare = PlaceAll(Generate(trees with { Density = 0 }, moss), [Centre("interior")], new ScatterGround())[1];
        Assert.NotEmpty(forested[0]);
        Assert.Subset(around.ToHashSet(), forested[0].ToHashSet());

        // Every moss instance well past the clearance of every tree is kept, not only those outside a square.
        var kept = forested[1].ToHashSet();
        var dropped = 0;
        foreach (var instance in bare)
        {
            if (!kept.Contains(instance) && around.TrueForAll(tree => Length(instance - tree) > Clearance * 1.3))
            {
                dropped++;
            }
        }

        Assert.Equal(0, dropped);

        static SurfaceScatter Generate(params ScatterLayer[] layers) =>
            new ScatterGenerator().Generate(new ScatterRecipe(Seed.From(7), Ground.Radius, [.. layers]), new GenContext(new GenScratch(0)));
    }

    [Theory]
    [InlineData("edge")]
    [InlineData("corner")]
    public void Place_ShuffledNodeOrder_GivesTheSameInstances(string patch)
    {
        var scatter = Generate();
        var nodes = Patch(patch);
        var inOrder = Words(scatter, nodes, new ScatterGround(), new ScatterChunk(scatter));
        var shuffled = nodes.ToArray();
        new Random(3).Shuffle(shuffled);
        var reused = new ScatterGround();
        var chunk = new ScatterChunk(scatter);
        var outOfOrder = Words(scatter, shuffled, reused, chunk);

        foreach (var node in nodes)
        {
            Assert.Equal(inOrder[node], outOfOrder[node]);
        }
    }

    // A forest whose edge is the contour through the interior patch's centre, a stand of about 550 trees a hectare as
    // the sample's, each variant one Light Context. Measured against the ground: trees deep inside the stand are Interior,
    // trees at its edge are Edge and face the open ground around them, and a thinned stand is more open. Rates, not every tree: the
    // neighbours of a tree inside the stand still stand a little unevenly around it.
    [Fact]
    public void Place_LightContext_FollowsTheStandsDensity()
    {
        const double Reach = 15;
        var centre = Centre("interior");
        var ground = new ScatterGround();
        ground.Build(Ground, centre);
        var middle = ground.Chunk(4)!.Points[SurfaceChunk.IndexOf(SurfaceChunk.Quads / 2, SurfaceChunk.Quads / 2)];
        var treeLine = Length(middle) - Ground.Radius;
        var context = new ScatterLightContext(Reach) { Open = [1, 0, 0], Edge = [0, 1, 0], Interior = [0, 0, 1] };
        var stand = new ScatterLayer("trees", 2) { Density = 0.36, MinAltitude = treeLine, Weights = [1, 1, 1], Context = context };

        var dense = Contexts(stand);
        var thinned = Contexts(stand with { Density = 0.01 });

        // Ground below the tree line, on a 1 m grid around the Node: the open side of the edge.
        var chunk = new ScatterChunk(new ScatterGenerator().Generate(new ScatterRecipe(Seed.From(7), Ground.Radius, [stand]), new GenContext(new GenScratch(0))));
        chunk.Scatter.Place(ground, chunk);
        var east = chunk.East;
        var north = Cross(chunk.Up, east);
        var open = new List<double3>();
        for (var y = -60; y <= 60; y++)
        {
            for (var x = -60; x <= 60; x++)
            {
                var point = middle + (east * x) + (north * y);
                var direction = point * (1 / Length(point));
                var height = Ground.Sample(direction).Height;
                if (height < treeLine)
                {
                    open.Add(direction * (Ground.Radius + height));
                }
            }
        }

        Assert.NotEmpty(open);
        int deep = 0, deepInterior = 0, rim = 0, rimEdge = 0, facing = 0;
        foreach (var (point, light, facingOut) in dense)
        {
            var (distance, outward) = Nearest(point, open, Reach);
            if (distance > Reach + 2)
            {
                deep++;
                deepInterior += light == LightContext.Interior ? 1 : 0;
            }
            else if (distance < Reach / 4)
            {
                rim++;
                rimEdge += light == LightContext.Edge ? 1 : 0;
                facing += light == LightContext.Edge && Dot(facingOut, outward) > Math.Cos(Math.PI / 6) ? 1 : 0;
            }
        }

        Assert.True(deep > 20 && rim > 10, $"{deep} trees deep in the stand and {rim} at its edge; expected a stand with an edge.");
        Assert.True(deepInterior >= 0.9 * deep, $"{deepInterior} of {deep} trees deep in the stand are Interior.");
        Assert.True(rimEdge >= 0.8 * rim, $"{rimEdge} of {rim} trees at the edge are Edge.");
        Assert.True(facing >= 0.9 * rimEdge, $"{facing} of {rimEdge} Edge trees face out of the stand within 30°.\n");
        var denseOpen = dense.Count(t => t.Light == LightContext.Open) / (double)dense.Count;
        var thinnedOpen = thinned.Count(t => t.Light == LightContext.Open) / (double)thinned.Count;
        Assert.True(denseOpen < 0.02 && thinnedOpen > 0.3, $"Open: {denseOpen:P0} of the stand, {thinnedOpen:P0} of the thinned one.");

        // Each tree of the centre Node: where it stands, its context and its +X, which the renderer turns towards
        // East · cos(turn) + North · sin(turn).
        List<(double3 Point, LightContext Light, double3 Facing)> Contexts(ScatterLayer layer)
        {
            var scatter = new ScatterGenerator().Generate(new ScatterRecipe(Seed.From(7), Ground.Radius, [layer]), new GenContext(new GenScratch(0)));
            var placed = new ScatterChunk(scatter);
            scatter.Place(ground, placed);
            var up = placed.Up;
            var e = placed.East;
            var n = Cross(up, e);
            var trees = new List<(double3, LightContext, double3)>();
            foreach (var instance in placed.Layer(0))
            {
                var angle = instance.Turn * 2 * Math.PI;
                trees.Add((placed.Origin + new double3(instance.Position.X, instance.Position.Y, instance.Position.Z), (LightContext)instance.Variant, (e * Math.Cos(angle)) + (n * Math.Sin(angle))));
            }

            return trees;
        }

        // The distance to the nearest open ground, and the direction to the open ground within the radius, on average.
        static (double Distance, double3 Outward) Nearest(double3 point, List<double3> points, double radius)
        {
            var best = double.MaxValue;
            var towards = default(double3);
            foreach (var p in points)
            {
                var d = Length(p - point);
                best = Math.Min(best, d);
                if (d < radius)
                {
                    towards += p - point;
                }
            }

            var length = Length(towards);
            return (best, length > 0 ? towards * (1 / length) : towards);
        }
    }

    [Fact]
    public void Generate_FixedRecipe_PlacesPinnedInstances()
    {
        GoldenTest.Check(new ScatterGenerator(), Forest, version: 4, "a5647f39d531537f78d43c5f6ece0768", (scatter, golden) =>
        {
            var ground = new ScatterGround();
            var chunk = new ScatterChunk(scatter);
            foreach (var node in new[] { Centre("interior"), Centre("edge"), Centre("corner") })
            {
                ground.Build(Ground, node);
                scatter.Place(ground, chunk);
                golden.Add(chunk.Origin.X).Add(chunk.Origin.Y).Add(chunk.Origin.Z);
                for (var layer = 0; layer < Forest.Layers.Length; layer++)
                {
                    golden.Add(chunk.Layer(layer).Length).Add<uint>(MemoryMarshal.Cast<ScatterInstance, uint>(chunk.Layer(layer)));
                }
            }
        });
    }

    // Crowns for the forest's trees, a beech stand's, and bushes; rocks and grass cast no canopy.
    internal static readonly CanopyShape[] Canopy = [new(3.5f, 18, 0.013f), new(1, 1.5f)];

    private static SurfaceScatter Generate() => new ScatterGenerator().Generate(Forest, new GenContext(new GenScratch(0)));

    internal static NodeId Centre(string patch)
    {
        var last = (1 << 12) - 1;
        return patch switch
        {
            "interior" => new NodeId(2, 12, 3_000, 1_000),
            "edge" => new NodeId(1, 12, last, 1_500),
            "middle" => new NodeId(0, 12, last / 2, last / 2),
            "edge middle" => new NodeId(0, 12, last, last / 2),
            "quarter" => new NodeId(0, 12, 1_252, 1_252),
            _ => new NodeId(4, 12, 0, last),
        };
    }

    private static List<NodeId> Patch(string patch)
    {
        var nodes = new List<NodeId>();
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (ScatterGround.TryGetNeighbour(Centre(patch), dx, dy, out var node))
                {
                    nodes.Add(node);
                }
            }
        }

        // Around a cube corner, also the third face's Node there.
        if (patch == "corner")
        {
            ScatterGround.TryGetNeighbour(nodes[0], 1, 0, out var across);
            ScatterGround.TryGetNeighbour(across, 0, 1, out var third);
            nodes.Add(third);
            nodes = nodes.Distinct().ToList();
        }

        return nodes;
    }

    private static List<double3>[] PlaceAll(SurfaceScatter scatter, List<NodeId> nodes, ScatterGround ground, bool mirror = false)
    {
        var chunk = new ScatterChunk(scatter);
        var placed = new List<double3>[scatter.Recipe.Layers.Length];
        for (var layer = 0; layer < placed.Length; layer++)
        {
            placed[layer] = [];
        }

        foreach (var node in nodes)
        {
            ground.Build(Ground, node);
            if (mirror)
            {
                scatter.PlaceMirror(ground, chunk);
            }
            else
            {
                scatter.Place(ground, chunk);
            }

            for (var layer = 0; layer < placed.Length; layer++)
            {
                foreach (var instance in chunk.Layer(layer))
                {
                    placed[layer].Add(chunk.Origin + new double3(instance.Position.X, instance.Position.Y, instance.Position.Z));
                }
            }
        }

        return placed;
    }

    private static Dictionary<NodeId, uint[]> Words(SurfaceScatter scatter, IEnumerable<NodeId> nodes, ScatterGround ground, ScatterChunk chunk)
    {
        var words = new Dictionary<NodeId, uint[]>();
        foreach (var node in nodes)
        {
            ground.Build(Ground, node);
            scatter.Place(ground, chunk);
            words[node] = MemoryMarshal.Cast<ScatterInstance, uint>(chunk.Instances).ToArray();
        }

        return words;
    }

    // Whether a point lies within some metres of a cube corner at one of the centre Node's corners.
    internal static bool NearCubeCorner(ScatterGround ground, double3 point, double metres)
    {
        Assert.True(ground.TryGetChunk(0, 0, out var centre));
        for (var corner = 0; corner < 4; corner++)
        {
            var (dx, dy) = (((corner & 1) * 2) - 1, ((corner >> 1) * 2) - 1);
            var at = centre.Points[SurfaceChunk.IndexOf(dx < 0 ? 0 : SurfaceChunk.Quads, dy < 0 ? 0 : SurfaceChunk.Quads)];
            if (!ground.TryGetChunk(dx, dy, out _) && Length(at - point) < metres)
            {
                return true;
            }
        }

        return false;
    }

    // The least distance from a point to a chunk's edge samples, 1.2 m apart: within 0.6 m of its distance to the Node.
    private static double Edge(SurfaceChunk chunk, double3 point)
    {
        var least = double.MaxValue;
        for (var k = 0; k <= SurfaceChunk.Quads; k++)
        {
            foreach (var (i, j) in new[] { (0, k), (SurfaceChunk.Quads, k), (k, 0), (k, SurfaceChunk.Quads) })
            {
                least = Math.Min(least, Length(chunk.Points[SurfaceChunk.IndexOf(i, j)] - point));
            }
        }

        return least;
    }

    // The least chord between two sets' directions on the reference sphere, where spacing is measured.
    private static double Closest(List<double3> a, List<double3> b, bool same)
    {
        var closest = double.MaxValue;
        for (var i = 0; i < a.Count; i++)
        {
            var da = a[i] / Length(a[i]);
            for (var j = same ? i + 1 : 0; j < b.Count; j++)
            {
                var difference = da - (b[j] / Length(b[j]));
                closest = Math.Min(closest, Length(difference) * Ground.Radius);
            }
        }

        return closest;
    }

    // A Surface that is exact everywhere.
    private sealed class Everywhere(ISurface surface) : IExactGround
    {
        public double Radius => surface.Radius;

        public int CoarsestLevel => 0;

        public GroundState StateOf(NodeId node) => GroundState.Exact;

        public bool TryGround(NodeId node, [NotNullWhen(true)] out ISurface? ground) => (ground = surface) is not null;
    }

    private static double Length(double3 v) => Math.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));
}

/// <summary>A Node's Scatter is placed without allocating, measured alone so other tests' allocations do not count.</summary>
[Collection(SerialTests.Name)]
public sealed class ScatterAllocationTests
{
    // Also the GPU layer's mirror and its input for the renderer, written for every Node a camera passes.
    [Fact]
    public void Place_BuiltGround_AllocatesNothing()
    {
        var scatter = new ScatterGenerator().Generate(Meadow, new GenContext(new GenScratch(0)));
        var ground = new ScatterGround();
        ground.Build(Ground, Centre("corner"));
        var chunk = new ScatterChunk(scatter);
        var mirror = new ScatterChunk(scatter);
        var wide = new ScatterChunk(scatter.WithMargin(8));
        var input = new ScatterGpuInput();
        var crowns = new CanopyCrown[4_096];
        var count = 0;
        var grass = 0;
        var crowned = 0;

        Allocations.AssertNone(() =>
        {
            scatter.Place(ground, chunk);
            scatter.WriteGpuInput(ground, chunk, 3, input);
            scatter.PlaceMirror(ground, mirror);
            wide.Scatter.Place(ground, wide);
            crowned = ScatterCanopy.Crowns(chunk, Canopy, crowns);
            count += chunk.Instances.Length;
            grass += mirror.Layer(3).Length;
        }, runs: 20);

        Assert.True(count > 0);
        Assert.True(grass > 0);
        Assert.True(wide.Around(0).Length > 0);
        Assert.True(input.Capacity >= mirror.Layer(3).Length);

        // The canopy: a crown per tree and bush, none for rocks, each its shape scaled with the instance and raised along Up,
        // with its layer's transmittance, reaching down half its height.
        Assert.Equal(chunk.Layer(0).Length + chunk.Layer(1).Length, crowned);
        var tree = chunk.Layer(0)[0];
        var rise = Canopy[0].Height * tree.Scale;
        var up = new float3((float)chunk.Up.X, (float)chunk.Up.Y, (float)chunk.Up.Z);
        Assert.Equal(new CanopyCrown(tree.Position + (up * rise), Canopy[0].Radius * tree.Scale, Canopy[0].Transmittance, rise * CanopyShape.CrownRatio), crowns[0]);
    }
}
