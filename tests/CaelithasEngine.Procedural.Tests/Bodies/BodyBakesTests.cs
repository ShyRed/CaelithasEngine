using System.Collections.Concurrent;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe.Systems;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// The Bake as a game sees it: finished stages come back from the Asset Cache, a change remakes only what depends on it,
/// bodies share runs without getting into each other's way, and any Seed gives sound ground with the same bits on any number
/// of threads.
/// </summary>
public sealed class BodyBakesTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly ConcurrentQueue<string> _ran = new();

    public void Dispose() => _folder.Dispose();

    // Two launches share a folder. The first is cancelled while a stage runs, or not at all. In the second a forest arrives
    // meanwhile, without an end: neither the read of the cache nor any stage queues behind it.
    [Theory]
    [InlineData("a", 16, "a16 b16 c16 a32 b32 c32")]
    [InlineData("c", 16, "c16 a32 b32 c32")]
    [InlineData("b", 32, "b32 c32")]
    [InlineData(null, 0, "")]
    public void Request_InALaterLaunch_GoesOnAfterTheLastFinishedStage(string? stopAt, int size, string expected)
    {
        var recipe = new BodyRecipe { Seed = 5 };
        var stages = Plain();
        using (var gate = new ManualResetEventSlim(stopAt is null))
        using (var launch = new Launch(_folder.Path, stages))
        {
            foreach (var stage in stages.Where(stage => stage.Id == stopAt))
            {
                stage.Before = grid =>
                {
                    if (grid.Size == size)
                    {
                        gate.Wait(TestContext.Current.CancellationToken);
                    }
                };
            }

            var first = launch.Bakes.Request(recipe);
            launch.Until(() => first.State == BodyBakeState.Done || _ran.Contains($"{stopAt}{size}"), "the stage runs, or all did");
            first.Cancel();
            gate.Set();
            Assert.Equal(stopAt is null ? BodyBakeState.Done : BodyBakeState.Cancelled, first.State);
        }

        _ran.Clear();
        using var later = new Launch(_folder.Path, Plain()) { HasForest = true };
        var body = later.Bake(recipe);

        Assert.Equal(expected, string.Join(' ', _ran));
        Assert.Equal((6, 6, Readiness.Visible), (body.StagesDone, body.Stages, body.Readiness));
        Assert.Equal(6 - _ran.Count, body.Runs.Count(run => run.Run.IsFromCache));

        using var fresh = new Launch(null, Plain());
        var expectedBody = fresh.Bake(recipe);
        Assert.Equal(Bytes(expectedBody.Shape), Bytes(body.Shape));
        Assert.Equal(Bytes(expectedBody.Coarse), Bytes(body.Coarse));
    }

    // Stage b reads the radius and c the coarser map, so c also depends on everything before it at both sizes.
    [Theory]
    [InlineData("nothing", "")]
    [InlineData("version of a", "a16 b16 c16 a32 b32 c32")]
    [InlineData("version of b", "b16 c16 b32 c32")]
    [InlineData("version of c", "c16 c32")]
    [InlineData("radius", "b16 c16 b32 c32")]
    [InlineData("seed", "a16 b16 c16 a32 b32 c32")]
    public void Request_AfterAChange_RemakesOnlyWhatDependsOnIt(string change, string expected)
    {
        var recipe = new BodyRecipe { Seed = 5 };
        using (var launch = new Launch(_folder.Path, Stages("nothing")))
        {
            launch.Bake(recipe);
        }

        _ran.Clear();
        using var later = new Launch(_folder.Path, Stages(change));
        var body = later.Bake(change switch
        {
            "radius" => recipe with { Radius = 1_737_000 },
            "seed" => recipe with { Seed = 6 },
            _ => recipe,
        });

        Assert.Equal(BodyBakeState.Done, body.State);
        Assert.Equal(expected, string.Join(' ', _ran));

        FakeStage[] Stages(string changed) =>
        [
            new("a", _ran, changed == "version of a" ? 2 : 1),
            new("b", _ran, changed == "version of b" ? 2 : 1) { ReadsRadius = true },
            new("c", _ran, changed == "version of c" ? 2 : 1, readsCoarser: true),
        ];
    }

    // Three bodies, two of them alike. The twins share each run, and one may leave without stopping it. A stage that throws
    // ends only the body it was for, which may then be asked for again.
    [Fact]
    public void Bodies_SharedCancelledAndFailed_DoNotDisturbEachOther()
    {
        using var gate = new ManualResetEventSlim();
        var isBroken = true;
        FakeStage[] stages =
        [
            new("a", _ran) { Before = _ => gate.Wait(TestContext.Current.CancellationToken) },
            new("b", _ran) { ReadsRadius = true, Fails = radius => Volatile.Read(ref isBroken) && radius == 1_737_000 },
        ];
        using var launch = new Launch(null, stages);
        var leaves = launch.Bakes.Request(new BodyRecipe { Seed = 5 }, priority: 1);
        var stays = launch.Bakes.Request(new BodyRecipe { Seed = 5 });
        var breaks = launch.Bakes.Request(new BodyRecipe { Seed = 6, Radius = 1_737_000 });
        launch.Until(() => !_ran.IsEmpty, "the shared stage runs");
        leaves.Cancel();
        gate.Set();
        launch.Until(() => stays.State != BodyBakeState.Baking && breaks.State != BodyBakeState.Baking, "both end");

        Assert.Equal((BodyBakeState.Cancelled, BodyBakeState.Done, BodyBakeState.Failed), (leaves.State, stays.State, breaks.State));
        Assert.Equal(("b", 1, null), (breaks.Stage, breaks.StagesDone, breaks.Shape));
        Assert.Equal(["a16", "a16", "a32", "b16", "b16", "b32"], _ran.Order());

        Volatile.Write(ref isBroken, false);
        Assert.Equal(BodyBakeState.Done, launch.Bake(breaks.Recipe).State);
    }

    // The Seed corpus (planet-runtime.md, "Every Seed works"): what must hold for any body, at the corners of its Recipe too.
    // A stage adds its checks here. A Seed that once failed joins the fixed ones; the others come from the commit, so nobody
    // picks them.
    [Theory]
    [InlineData(16, 32, 3)]
    [InlineData(64, 256, 40, Traits = ["Category", "Slow"])]
    public async Task SeedCorpus_AnyBody_HasSoundGroundWithTheSameBitsOnAnyThreads(int shape, int coarse, int bodies)
    {
        var commit = Seed.From(0).Derive(Environment.GetEnvironmentVariable("GITHUB_SHA") ?? "local");
        Seed[] seeds = [.. ((Seed[])[0, 1, 3, 7, ulong.MaxValue]).Concat(Enumerable.Range(0, bodies).Select(k => commit.At((ulong)k))).Take(bodies)];
        double[] radii = [BodyRecipe.MinRadius, 1_737_000, 6_371_000, BodyRecipe.MaxRadius];
        double?[] oceans = [null, 0, 1, 0.3, 0.95];
        Tectonics[] tectonics =
        [
            new(),
            new() { Style = TectonicStyle.None },
            new() { Plates = 1 },
            new() { Plates = Tectonics.MaxPlates, PlateSpread = 0 },
            new() { Drift = 0, Scatter = 0, PlateSpread = 0.5 },
            new() { Drift = 1, Scatter = 1, CoastRaggedness = 2, ShelfWidth = 4 },
            new() { Strength = 3, CoastRaggedness = 0, ShelfWidth = 0 },
            new() { Strength = 0, Plates = 2 },
        ];
        BodyOrbit?[] orbits = [null, new BodyOrbit(), new BodyOrbit { Light = 0 }, new BodyOrbit { Light = 5_000, Tilt = 1.5, Eccentricity = 0.7, Year = 1e6 }, new BodyOrbit { Light = 600, Day = 20_000, Year = 1e9 }];
        double?[] means = [null, 153, 393, null, 263];
        double?[] pressures = [null, null, 10, 0, null, 0.3];
        double?[] masses = [null, 1e25, null, 1e21];
        double?[] rains = [null, null, 0.4, null, 5, null, 0];
        Landforms[] landforms =
        [
            new(),
            new() { VolcanoChains = Landforms.MostAmount, OldRanges = Landforms.MostAmount, SteepVolcanoes = Landforms.MostAmount, Archipelagos = Landforms.MostAmount, VolcanoHeight = 3, Pins = [new LandformPin("high", LandformKind.Volcano, 90, 0) { Height = 1e9, Width = 1e9 }] },
            new(),
            Landforms.Natural,
            new() { Pins = [new LandformPin("row", LandformKind.VolcanoChain, -20, 200) { Length = 3e6, HeadingDegrees = 300 }, new LandformPin("old", LandformKind.Volcano, 45, 45) { Age = 200, Width = 1 }, new LandformPin("range", LandformKind.OldRange, 0, 0) { Height = 1e9, Length = 1e9 }, new LandformPin("steep", LandformKind.SteepVolcano, -60, 90) { Height = 1e9, Width = 1e9 }, new LandformPin("islands", LandformKind.Archipelago, 10, -90) { Height = 1e9, Width = 1e9 }] },
        ];
        using var four = new Launch(null, BodyBakes.DefaultStages(), 4, shape, coarse);

        // One thread takes several times as long as four, so the next bodies are baked meanwhile; a few at once, as each holds two maps.
        var checks = new Queue<Task>();
        for (var k = 0; k <= seeds.Length; k++)
        {
            // The last one rose above half its radius once, at 256².
            var recipe = k == seeds.Length ? new BodyRecipe { Seed = 561, Radius = BodyRecipe.MinRadius, OceanShare = 0, Tectonics = tectonics[1] } : new BodyRecipe
            {
                Seed = seeds[k],
                Radius = radii[k % radii.Length],
                OceanShare = oceans[k % oceans.Length],
                Orbit = orbits[(k + (k / 5)) % orbits.Length],
                MeanTemperature = means[(k + (k / 25)) % means.Length],
                Pressure = pressures[k % pressures.Length],
                Mass = masses[k % masses.Length],
                Rainfall = rains[k % rains.Length],
                TemperatureContrast = k % 7 == 6 ? 3 : 1,
                SeasonSwing = k % 6 == 5 ? 3 : 1,
                Tectonics = tectonics[(k + (k / 8)) % tectonics.Length],
                Landforms = landforms[(k + (k / 5)) % landforms.Length],
            };
            var body = four.Bake(recipe);
            checks.Enqueue(Task.Run(() => Check(recipe, body), TestContext.Current.CancellationToken));
            if (checks.Count == 3)
            {
                await checks.Dequeue();
            }
        }

        await Task.WhenAll(checks);

        void Check(BodyRecipe recipe, BodyBake body)
        {
            Assert.True(body.State == BodyBakeState.Done, $"{recipe}: {body.State} at {body.Stage}");
            Assert.True(Bytes(BodyBakes.BakeNow(recipe, coarse, new GenScratch(1 << 20))).AsSpan().SequenceEqual(Bytes(body.Coarse)), $"{recipe}: other bits on one thread");
            foreach (var layer in (string[])["temperature", "season-cosine", "season-sine"])
            {
                Assert.True(body.Coarse!.Layer<float>(layer).Values.IndexOfAnyExceptInRange(-2_000f, 3_000f) < 0, $"{recipe}: {layer} out of all bounds");
            }

            foreach (var layer in (string[])["rain", "runoff"])
            {
                Assert.True(body.Coarse!.Layer<float>(layer).Values.IndexOfAnyExceptInRange(0f, 200f) < 0, $"{recipe}: {layer} out of all bounds");
            }

            Assert.True(body.Coarse!.Layer<byte>("class").Values.IndexOfAnyExceptInRange((byte)0, (byte)(SurfaceClasses.Default.Count - 1)) < 0, $"{recipe}: a place without a Surface Class");
            var (heights, uplift, plates) = (body.Coarse!.Layer<float>("height"), body.Coarse.Layer<float>("uplift"), body.Coarse.Layer<byte>("plate"));
            Assert.Equal(1, Arriving(body.Coarse), 0.0001);
            if (recipe.MeanTemperature is { } asked)
            {
                var (temperature, lapse, warmth, all) = (body.Coarse.Layer<float>("temperature"), new BodyInput(recipe).Nature.Lapse, 0.0, 0L);
                for (var cell = 0; cell < heights.Values.Length; cell++)
                {
                    warmth += (temperature[cell] - (lapse * Math.Max(0, heights[cell]))) * body.Coarse.Grid.Area(cell);
                    all += body.Coarse.Grid.Area(cell);
                }

                Assert.True(Math.Abs((warmth / all) - asked) < 0.05, $"{recipe}: a mean of {warmth / all} K on the ground");
            }

            var (low, high) = (float.MaxValue, float.MinValue);
            for (var cell = 0; cell < heights.Values.Length; cell++)
            {
                // The message is put together only on a failure: once a cell it would take most of the test's time.
                if (!float.IsFinite(heights[cell]) || !float.IsFinite(uplift[cell]) || uplift[cell] < 0 || plates[cell] >= (recipe.Tectonics.Plates ?? 30))
                {
                    Assert.Fail($"{recipe}: a height of {heights[cell]}, raised {uplift[cell]}, on plate {plates[cell]}");
                }

                (low, high) = (Math.Min(low, heights[cell]), Math.Max(high, heights[cell]));
            }

            Assert.True(high - low > 500 && Math.Max(-low, high) < recipe.Radius / 2, $"{recipe}: heights from {low} to {high} m");
            var (sea, wanted) = (Share(body.Coarse, height => height < 0), new BodyInput(recipe).Nature.OceanShare);
            Assert.True(wanted is 0 or 1 ? sea == wanted : Math.Abs(sea - wanted) < 0.01, $"{recipe}: a sea over {sea:P2}");
        }
    }

    // What makes a map read as a world, in Earth's numbers (docs/research/real-land.md, "Targets for W3a", without shelves and
    // the raggedness of coasts, which docs/plans/worlds-results-plates.md measured once, and "Slope and cell size"). The Seeds are fixed: the largest land
    // mass meets its target on most bodies, not on all, and how many must not depend on the commit.
    [Fact]
    [Trait("Category", "Slow")]
    public void SeedCorpus_EarthsSettings_GiveContinentsBasinsAndBelts()
    {
        const int Size = 128, Bodies = 100;
        var masses = new double[Bodies];
        var nearBorders = new double[Bodies];
        var slopes = new double[Bodies];
        var lows = new double[Bodies];
        Parallel.For(0, Bodies, seed =>
        {
            var map = SharedBodies.GroundOnce(new BodyRecipe { Seed = Seed.From((ulong)seed) }, Size, new GenScratch(1 << 20));
            var grid = map.Grid;
            Assert.Equal(0.7, Share(map, height => height < 0), 0.001);

            // Two peaks, on low land and on the deep floor, with little between.
            Assert.InRange(Peak(map, 0, 9_000), -100, 300);
            Assert.InRange(Peak(map, -9_000, -2_000), -5_000, -3_500);
            Assert.InRange(Share(map, height => height is < -200 and >= -3_000), 0.08, 0.18);

            var plates = map.Layer<byte>("plate");
            var areas = new long[Tectonics.MaxPlates];
            for (var cell = 0; cell < grid.Count; cell++)
            {
                areas[plates[cell]] += grid.Area(cell);
            }

            // Numbered without a gap, so no plate vanished between the cells.
            var count = Array.FindLastIndex(areas, area => area > 0) + 1;
            Assert.InRange(count, 18, 30);
            Assert.InRange(areas.Take(count).Min(), 1, areas.Max() / 20);
            Assert.True(DeepestPit(map) < 501, $"Seed {seed}: a pit of {DeepestPit(map)} m in the land");
            masses[seed] = LargestLand(map);
            nearBorders[seed] = RaisedNear(map, 700);
            (slopes[seed], lows[seed]) = Inland(map);
        });

        Assert.True(nearBorders.Min() > 0.85, $"Belts away from borders: {nearBorders.Min():P1} within 700 km.");
        Assert.InRange(masses.Count(share => share is >= 0.25 and <= 0.8), 90, Bodies);

        // Earth's land has a mean slope of 0.24% on cells of this size, and a tenth of it inland lies under some 90 m. Without
        // rivers it would be too soft, and with too much of them low country would be a plain at the sea's level.
        Array.Sort(slopes);
        Array.Sort(lows);
        Assert.InRange(slopes[Bodies / 2], 0.0017, 0.0033);
        Assert.InRange(lows[Bodies / 2], 50, 150);
    }

    // The sea's level and the size of the map change nothing about where plates and continents lie, and no face of the cube
    // shows through.
    [Fact]
    public void Bake_OtherSeaOrSize_KeepsItsPlates_AndShowsNoFaces()
    {
        const int Size = 64;
        var recipe = new BodyRecipe { Seed = 1 };
        var map = SharedBodies.Ground(recipe, Size);
        var wet = SharedBodies.Through<HeightStage>(recipe with { OceanShare = 0.9 }, Size);
        var small = SharedBodies.Through<HeightStage>(recipe, Size / 2); // rivers turn no land into sea (ErosionTests)

        Assert.True(map.Layer<byte>("plate").Values.SequenceEqual(wet.Layer<byte>("plate").Values));
        var together = SharedBodies.Through<HeightStage>(recipe with { OceanShare = 0.9, Tectonics = new() { Drift = 0, Scatter = 0 } }, Size);
        Assert.InRange(LargestLand(together), 0.8, 1); // the first continent, unbroken
        var (plates, land) = (0, 0);
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            var other = small.Grid.CellAt(map.Grid.Direction(cell));
            plates += map.Layer<byte>("plate")[cell] == small.Layer<byte>("plate")[other] ? 1 : 0;
            land += map.Layer<float>("height")[cell] >= 0 == small.Layer<float>("height")[other] >= 0 ? 1 : 0;
        }

        Assert.True(Math.Min(plates, land) > 0.92 * map.Grid.Count, $"Of {map.Grid.Count} cells {plates} on the same plate and {land} still land or sea.");

        // The step over a face's edge beside the one before it: alike, and not so when one face lies 500 m higher.
        var height = map.Layer<float>("height");
        Assert.InRange(StepOverFaces(height, 0), 0.8, 1.2);
        Assert.True(StepOverFaces(height, 500) > 1.3);

        // Rain on a body without land, where nothing else hides it. It goes by latitude alone there, and its crests may lie along
        // faces' edges, so what counts are its steps against those of each latitude's mean.
        var rain = SharedBodies.Bake(recipe with { OceanShare = 1 }, Size).Layer<float>("rain");
        var alone = StepOverFaces(MeanOfLatitudes(rain), 0);
        Assert.InRange(StepOverFaces(rain, 0) / alone, 0.8, 1.2);
        Assert.True(StepOverFaces(rain, 0.2f) / alone > 1.3);

        BodyLayer<float> MeanOfLatitudes(BodyLayer<float> layer)
        {
            const int Bands = 120;
            var (sums, places, counts) = (new double[Bands], new double[Bands], new int[Bands]);
            for (var cell = 0; cell < map.Grid.Count; cell++)
            {
                var at = Latitude(cell);
                sums[(int)at] += layer[cell];
                places[(int)at] += at;
                counts[(int)at]++;
            }

            var means = new float[map.Grid.Count];
            for (var cell = 0; cell < means.Length; cell++)
            {
                var at = Latitude(cell);
                var above = 1;
                while (above < Bands - 1 && places[above] / counts[above] < at)
                {
                    above++;
                }

                var (low, high) = (places[above - 1] / counts[above - 1], places[above] / counts[above]);
                means[cell] = (float)double.Lerp(sums[above - 1] / counts[above - 1], sums[above] / counts[above], (at - low) / (high - low));
            }

            return new BodyLayer<float>("mean", means);

            double Latitude(int cell) => Math.Min(Bands - 0.001, (Math.Asin(map.Grid.Direction(cell).Z) + (Math.PI / 2)) * (Bands / Math.PI));
        }

        double StepOverFaces(BodyLayer<float> heights, float raised)
        {
            var (over, inside) = (0.0, 0.0);
            for (var cell = 0; cell < map.Grid.Count; cell++)
            {
                for (var slot = 0; slot < 4; slot++)
                {
                    var next = map.Grid.Neighbour(cell, slot);
                    if (next / (Size * Size) != cell / (Size * Size))
                    {
                        over += Math.Abs(Raised(next) - Raised(cell));
                        inside += Math.Abs(Raised(cell) - Raised(map.Grid.Neighbour(cell, slot ^ 1)));
                    }
                }
            }

            return over / inside;

            float Raised(int cell) => heights[cell] + (cell < Size * Size ? raised : 0);
        }
    }

    // What a game gets, on every machine: the shape from afar, and with the coarse map. One hash for the ground, one for its
    // water, one for its temperatures, one for its rain and one for its Surface Classes, so a change in one shows that the others stand.
    [Theory]
    [InlineData(64, "9905f02d4947d6e5ca724623c91dbe2e", "68fed2ed070acd6fd5a45b4b5c9db8df", "439711bf0e0c47cf000f5c8f15e49884", "dbf943d4e79f48885786e33f63fb6fd1", "a030a0f4adcf19eaad829c256cfa1fcb")]
    [InlineData(256, "86fc7067bc5b0be6a55baaaa3c98f757", "b2145b436bf3265bfc3051235a34b80b", "26609f1eac392a128c24fbb247ddcff4", "208454adeaad87ce3ebc5465f01688cb", "2b51138dbe0fd1e7315e43b03cdb9321", Traits = ["Category", "Slow"])]
    public void Request_OnlyASeed_GivesThePinnedMaps(int size, string ground, string water, string climate, string rain, string classes)
    {
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });
        using var bakes = new BodyBakes(pool);
        var body = bakes.Request(new BodyRecipe { Seed = 1 });
        Eventually.Until(
            () =>
            {
                bakes.Integrate();
                return body.State != BodyBakeState.Baking || (size == 64 && body.Shape is not null);
            },
            "the map arrives");

        Assert.Equal(size, (size == 64 ? body.Shape : body.Coarse)?.Grid.Size);
        Assert.Equal(
            (ground, water, climate, rain, classes),
            (Hash("plate", "height", "uplift", "goal", "hardness"), Hash("downstream", "drained", "lake"), Hash("temperature", "season-cosine", "season-sine"), Hash("rain", "runoff"), Hash("class")));

        string Hash(params string[] layers)
        {
            using var hash = new GoldenHash();
            foreach (var map in (BodyMap?[])(size == 64 ? [body.Shape] : [body.Shape, body.Coarse]))
            {
                hash.Add<byte>(Bytes(new BodyMap(map!.Grid, [.. map.Layers.Where(layer => layers.Contains(layer.Name))])));
            }

            return hash.ToString();
        }
    }

    public static TheoryData<string, string> Unworkable => new()
    {
        { "radius not a number", "Radius is NaN" },
        { "ocean not a number", "OceanShare is NaN" },
        { "drift not a number", "Drift is NaN" },
        { "a style that isn't one", "tectonic styles" },
        { "no mass", "a mass above 0" },
        { "a year of no length", "a year above 0" },
        { "volcanoes not a number", "VolcanoChains is NaN" },
        { "a pin of no kind", "'odd' is of no kind" },
    };

    [Theory]
    [MemberData(nameof(Unworkable))]
    public void Request_ValueWithoutANearestOne_SaysWhy(string value, string reason)
    {
        var recipe = value switch
        {
            "radius not a number" => new BodyRecipe { Radius = double.NaN },
            "ocean not a number" => new BodyRecipe { OceanShare = double.NaN },
            "drift not a number" => new BodyRecipe { Tectonics = new() { Drift = double.NaN } },
            "a style that isn't one" => new BodyRecipe { Tectonics = new() { Style = (TectonicStyle)9 } },
            "no mass" => new BodyRecipe { Mass = 0 },
            "volcanoes not a number" => new BodyRecipe { Landforms = new() { VolcanoChains = double.NaN } },
            "a pin of no kind" => new BodyRecipe { Landforms = new() { Pins = [new LandformPin("odd", (LandformKind)9, 0, 0)] } },
            _ => new BodyRecipe { Orbit = new BodyOrbit { Year = 0 } },
        };
        using var launch = new Launch(null, BodyBakes.DefaultStages());
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => launch.Bakes.Request(recipe));
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    // Nothing is refused for being too much: the nearest body is made, and the report says so.
    [Fact]
    public void Request_ValuesOutsideTheirRange_MakesTheNearestBody_AndTheReportSaysSo()
    {
        var most = new BodyRecipe
        {
            Radius = BodyRecipe.MaxRadius * 2, Relief = 4, OceanShare = 1.01, Pressure = 11, MeanTemperature = 400, Rainfall = double.PositiveInfinity,
            SmallestRiver = 1e6, SmallestValley = 0, Valleys = 2, Orbit = new BodyOrbit { Tilt = 9 }, Tectonics = new() { Plates = 65, Strength = 3.5 },
            Landforms = new() { VolcanoChains = 11, OldRanges = 11, YoungRanges = 11, SteepVolcanoes = 11, Archipelagos = 11, Islands = new() { Land = 2, Height = 9, Spacing = 0, Clumping = -1, SizeSpread = 2, Unevenness = 3, Cliffs = 3 }, VolcanoHeight = 4, Pins = [new LandformPin("wide", LandformKind.Volcano, 91, 0) { Height = 1e9, Width = 1, Age = -1 }] },
        };
        var least = new BodyRecipe { Radius = 1, Relief = -1, OceanShare = -0.2, RainFactor = -1, Tectonics = new() { Plates = 0, Drift = -3 } };
        using var launch = new Launch(null, Plain());
        foreach (var (asked, made) in ((BodyRecipe, BodyRecipe)[])
            [
                (most, new BodyRecipe
                {
                    Radius = BodyRecipe.MaxRadius, Relief = 3, OceanShare = 1, Pressure = 10, MeanTemperature = 393, Rainfall = 5,
                    SmallestRiver = 100_000, SmallestValley = 1, Valleys = 1, Orbit = new BodyOrbit { Tilt = Math.PI }, Tectonics = new() { Plates = 64, Strength = 3 },
                    Landforms = new()
                    {
                        VolcanoChains = Landforms.MostAmount, OldRanges = Landforms.MostAmount, SteepVolcanoes = Landforms.MostAmount, YoungRanges = Landforms.MostYoungRanges, VolcanoHeight = 3,
                        Archipelagos = Landforms.MostAmount, Islands = new() { Land = 0.7, Height = 3, Spacing = 0.3, Clumping = 0, SizeSpread = 1.5, Unevenness = 1, Cliffs = 2 },
                        Pins = [new LandformPin("wide", LandformKind.Volcano, 90, 0) { Height = 30_000, Width = 120.0 / 6_371 * BodyRecipe.MaxRadius }],
                    },
                }),
                (least, new BodyRecipe { Radius = BodyRecipe.MinRadius, Relief = 0, OceanShare = 0, RainFactor = 0, Tectonics = new() { Plates = 1, Drift = 0 } }),
                (new BodyRecipe { OceanShare = 1.01 }, new BodyRecipe { OceanShare = 1 }),
            ])
        {
            var report = asked.Check();
            Assert.Equal((made, CheckOutcome.Unmet), (report.Made, report.Checks[(int)BodyConstraint.InRange].Outcome));
            Assert.Equal(CheckOutcome.Held, made.Check().Checks[(int)BodyConstraint.InRange].Outcome);
            Assert.Equal(made, launch.Bakes.Request(asked).Recipe);
        }
    }

    // Of the whole surface, by area.
    private static double Share(BodyMap map, Func<float, bool> counts)
    {
        var (heights, sum, all) = (map.Layer<float>("height"), 0L, 0L);
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            var area = map.Grid.Area(cell);
            all += area;
            sum += counts(heights[cell]) ? area : 0;
        }

        return (double)sum / all;
    }

    // The outlets' own area and all that arrives there, of the whole surface.
    private static double Arriving(BodyMap map)
    {
        var (downstream, drained) = (map.Layer<byte>("downstream"), map.Layer<float>("drained"));
        var (sum, all) = (0.0, 0L);
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            all += map.Grid.Area(cell);
            sum += downstream[cell] == DrainageStage.Ends ? drained[cell] + (map.Grid.Area(cell) / (double)(1L << 40)) : 0;
        }

        return sum / (all / (double)(1L << 40));
    }

    // Where most of the area between two heights lies, in steps of 100 m.
    private static double Peak(BodyMap map, int low, int high)
    {
        var steps = new long[(high - low) / 100];
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            var step = (int)Math.Floor((map.Layer<float>("height")[cell] - low) / 100);
            if (step >= 0 && step < steps.Length)
            {
                steps[step] += map.Grid.Area(cell);
            }
        }

        return low + (100 * Array.IndexOf(steps, steps.Max()));
    }

    // The largest piece of land's share of all land.
    private static double LargestLand(BodyMap map)
    {
        var (grid, heights) = (map.Grid, map.Layer<float>("height"));
        var isSeen = new bool[grid.Count];
        var open = new Stack<int>();
        var (largest, land) = (0L, 0L);
        for (var start = 0; start < grid.Count; start++)
        {
            var piece = 0L;
            Visit(start);
            while (open.TryPop(out var cell))
            {
                piece += grid.Area(cell);
                for (var slot = 0; slot < 4; slot++)
                {
                    Visit(grid.Neighbour(cell, slot));
                }
            }

            (largest, land) = (Math.Max(largest, piece), land + piece);
        }

        return (double)largest / land;

        void Visit(int cell)
        {
            if (!isSeen[cell] && heights[cell] >= 0)
            {
                isSeen[cell] = true;
                open.Push(cell);
            }
        }
    }

    // Of land without sea beside it: the mean slope, and the height that a tenth of it lies under.
    private static (double Slope, double Low) Inland(BodyMap map)
    {
        var (grid, heights) = (map.Grid, map.Layer<float>("height"));
        var (sum, all, inland) = (0.0, 0.0, new List<float>());
        for (var cell = 0; cell < grid.Count; cell++)
        {
            var around = Array.ConvertAll(Enumerable.Range(0, 4).ToArray(), slot => grid.Neighbour(cell, slot));
            if (heights[cell] < 0 || around.Any(near => heights[near] < 0))
            {
                continue;
            }

            var (one, other) = (Fall(around[0], around[1]), Fall(around[2], around[3]));
            sum += Math.Sqrt((one * one) + (other * other)) * grid.Area(cell);
            all += grid.Area(cell);
            inland.Add(heights[cell]);
        }

        inland.Sort();
        return (sum / all, inland[inland.Count / 10]);

        double Fall(int from, int to) => (heights[from] - heights[to]) / (6_371_000 * (grid.Direction(from) - grid.Direction(to)).Length());
    }

    // How far a cell lies below the lowest of its neighbours, where those are all land.
    private static double DeepestPit(BodyMap map)
    {
        var (heights, deepest) = (map.Layer<float>("height"), 0.0);
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            var lowest = float.MaxValue;
            for (var slot = 0; slot < 4; slot++)
            {
                lowest = Math.Min(lowest, heights[map.Grid.Neighbour(cell, slot)]);
            }

            deepest = lowest >= 0 ? Math.Max(deepest, lowest - heights[cell]) : deepest;
        }

        return deepest;
    }

    // How much of all that belts raised lies this close to a plate's border, going from cell to cell.
    private static double RaisedNear(BodyMap map, double kilometres)
    {
        var (grid, plates, uplift) = (map.Grid, map.Layer<byte>("plate"), map.Layer<float>("uplift"));
        var away = new int[grid.Count];
        var next = new Queue<int>();
        for (var cell = 0; cell < grid.Count; cell++)
        {
            away[cell] = int.MaxValue;
            for (var slot = 0; slot < 4 && away[cell] > 0; slot++)
            {
                if (plates[grid.Neighbour(cell, slot)] != plates[cell])
                {
                    away[cell] = 0;
                    next.Enqueue(cell);
                }
            }
        }

        while (next.TryDequeue(out var cell))
        {
            for (var slot = 0; slot < 4; slot++)
            {
                var other = grid.Neighbour(cell, slot);
                if (away[other] == int.MaxValue)
                {
                    away[other] = away[cell] + 1;
                    next.Enqueue(other);
                }
            }
        }

        var most = kilometres / (6_371 * Math.PI / 2 / grid.Size);
        var (near, all) = (0.0, 0.0);
        for (var cell = 0; cell < grid.Count; cell++)
        {
            all += uplift[cell];
            near += away[cell] <= most ? uplift[cell] : 0;
        }

        return near / all;
    }

    private FakeStage[] Plain() => [new("a", _ran), new("b", _ran), new("c", _ran)];

    private static byte[] Bytes(BodyMap? map) => SharedBodies.Plain(map!);

    /// <summary>One start of a game: its pool, its cache in a folder that outlives it, and its bodies.</summary>
    private sealed class Launch : IDisposable
    {
        private readonly GenerationPool _pool;
        private readonly GenerationLane _placements;
        private readonly SemaphoreSlim _mayEnd = new(0);

        public Launch(string? folder, BodyStage[] stages, int threads = 2, int shape = 16, int coarse = 32)
        {
            _pool = new GenerationPool(new GenerationPoolOptions { Threads = threads, TeamThreads = threads, Priority = ThreadPriority.Normal });
            var cache = folder is null ? null : new AssetCache(new AssetCacheOptions { Directory = folder }, NullLogger.Instance, new FakeTimeProvider());
            _placements = _pool.AddLane(GenerationBand.Placement);
            Bakes = new BodyBakes(_pool, cache, NullLogger.Instance, time: null, stages, shape, coarse);
        }

        public BodyBakes Bakes { get; }

        // Placements fill every thread and always wait; one of them ends for each Integrate.
        public bool HasForest { get; init; }

        public BodyBake Bake(BodyRecipe recipe)
        {
            if (HasForest)
            {
                PlaceTrees();
                Eventually.Until(() => _pool.Stats.Running == _pool.Threads, "placements fill the pool");
            }

            var body = Bakes.Request(recipe);
            Until(() => body.State != BodyBakeState.Baking, "the body ends");
            return body;
        }

        public void Until(Func<bool> condition, string what) => Eventually.Until(
            () =>
            {
                if (HasForest)
                {
                    PlaceTrees();
                }

                Bakes.Integrate();
                return condition();
            },
            what);

        public void Dispose()
        {
            Bakes.Dispose();
            _mayEnd.Release(1_000);
            _pool.Dispose();
            _mayEnd.Dispose();
        }

        private void PlaceTrees()
        {
            while (_placements.TryTakeFinished(out var done, out _))
            {
                _placements.Release(done);
            }

            while (_pool.Stats.Queued < 8)
            {
                _placements.Enqueue(new Tree(_mayEnd), 0);
            }

            if (_mayEnd.CurrentCount == 0)
            {
                _mayEnd.Release();
            }
        }

        private sealed class Tree(SemaphoreSlim mayEnd) : IStreamingWork
        {
            public void Read() => mayEnd.Wait();

            public void Decode()
            {
            }

            public void Cancelled()
            {
            }
        }
    }

    private readonly record struct FakeParameters(Seed Seed, double Radius) : IRecipe
    {
        public void Write(ref RecipeWriter writer)
        {
            writer.Write(Seed);
            writer.Write(Radius);
        }
    }

    /// <summary>Adds up all it reads into a layer of its own, and notes each run.</summary>
    private sealed class FakeStage(string id, ConcurrentQueue<string> ran, int version = 1, bool readsCoarser = false) : BodyStage<FakeParameters>
    {
        public override string Id => id;

        public override int Version => version;

        public override bool ReadsCoarser => readsCoarser;

        public bool ReadsRadius { get; init; }

        // Runs inside the stage, before it makes anything.
        public Action<BodyGrid>? Before { get; set; }

        public Func<double, bool>? Fails { get; init; }

        protected override FakeParameters Read(BodyInput body) => new(body.Recipe.Seed, ReadsRadius ? body.Recipe.Radius : 0);

        protected override BodyMap Run(FakeParameters parameters, BodyStageInput input, GenContext context)
        {
            ran.Enqueue($"{id}{input.Grid.Size}");
            Before?.Invoke(input.Grid);
            context.PausePoint();
            if (Fails?.Invoke(parameters.Radius) == true)
            {
                throw new InvalidOperationException("A broken stage.");
            }

            var sum = new long[input.Grid.Count];
            context.For(sum.Length, 256, (from, to) =>
            {
                for (var cell = from; cell < to; cell++)
                {
                    sum[cell] = (long)parameters.Seed.At((ulong)cell).Value + (long)parameters.Radius + version;
                    foreach (var layer in input.Before.Layers)
                    {
                        sum[cell] = (sum[cell] * 31) + ((BodyLayer<long>)layer)[cell];
                    }

                    if (readsCoarser && input.Coarser is { } coarser)
                    {
                        sum[cell] ^= coarser.Layer<long>(id)[coarser.Grid.CellAt(input.Grid.Direction(cell))];
                    }
                }
            });
            return new BodyMap(input.Grid, [new BodyLayer<long>(id, sum)]);
        }
    }
}
