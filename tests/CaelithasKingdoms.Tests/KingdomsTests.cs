using Arch.Core;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Surfaces;
using CaelithasKingdoms.Game;

namespace CaelithasKingdoms.Tests;

// Serial: a built app routes BRUTAL's process-wide LogSystem.
[Collection(SerialTests.Name)]
public sealed class KingdomsTests
{
    // The settings file, how many Realms and how much gold each holds after one second of Ticks.
    public static TheoryData<string?, int, long> Treasuries() => new()
    {
        { null, 3, 30 * 1000L },
        { """{ "KingdomsSettings": { "RealmCount": 2, "SubjectsPerRealm": 10, "GoldPerSubject": 5 } }""", 2, 30 * 10 * 5L },
        { """{ "KingdomsSettings": { "RealmCount": 0 } }""", 0, 0 },
    };

    [Theory]
    [MemberData(nameof(Treasuries))]
    public void Advance_FillsEachRealmsTreasuryByItsTaxEveryTick(string? settings, int realms, long goldEach)
    {
        using var host = StartHost(settings);

        host.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(Enumerable.Repeat(goldEach, realms), Treasuries(host));
    }

    [Fact]
    public void Tick_SteadyState_AllocatesNothing()
    {
        using var host = StartHost(settings: null);
        host.Advance(TimeSpan.FromSeconds(1));

        Allocations.AssertNone(() => host.Authority.RunTicks(1));

        Assert.Equal(Enumerable.Repeat(host.Authority.TicksRun * 1000, 3), Treasuries(host));
    }

    // The Quality table (N4a, docs/design/sample-game.md): each Graphics Quality, read from the settings file, sets
    // the budget research's Render Scale, the Shadow Quality, grass reach, GTAO and the clouds (the flat layer at Low and
    // Medium, N10b), and leaves the sharpness to the Render Scale's own rule; the file's own values win.
    [Theory]
    [InlineData("""{ "Quality": "Lavapipe" }""", false, 1f, null, ShadowQuality.Minimal, ScatterQuality.Low, OcclusionQuality.Low, CloudQuality.Off)]
    [InlineData("""{ "Quality": "Low" }""", true, 0.5f, null, ShadowQuality.Low, ScatterQuality.Low, OcclusionQuality.Off, CloudQuality.Flat)]
    [InlineData("""{ "Quality": "Medium" }""", true, 0.67f, null, ShadowQuality.Medium, ScatterQuality.Medium, OcclusionQuality.Medium, CloudQuality.Flat)]
    [InlineData("""{ }""", true, 0.67f, null, ShadowQuality.High, ScatterQuality.High, OcclusionQuality.High, CloudQuality.High)]
    [InlineData("""{ "Quality": "Ultra" }""", true, 1f, null, ShadowQuality.High, ScatterQuality.Ultra, OcclusionQuality.High, CloudQuality.High)]
    [InlineData("""{ "Quality": "High", "RenderScale": 0.2, "Sharpness": 0.1, "TemporalAa": false }""", false, 0.5f, 0.1f, ShadowQuality.High, ScatterQuality.High, OcclusionQuality.High, CloudQuality.High)]
    public void Each_Graphics_Quality_sets_its_row_of_the_Quality_table(
        string json, bool taa, float scale, float? sharpness, ShadowQuality shadows, ScatterQuality grass, OcclusionQuality occlusion, CloudQuality clouds)
    {
        var graphics = System.Text.Json.JsonSerializer.Deserialize(json, CaelithasKingdoms.Game.KingdomsGraphicsJson.Default.KingdomsGraphics)!;
        var settings = CaelithasKingdoms.Game.QualityLevel.Of(graphics).Apply(new RenderingSettings());
        Assert.Equal(
            (taa, scale, sharpness, shadows, grass, occlusion, clouds),
            (settings.TemporalAa, settings.RenderScale, settings.Sharpness, settings.Shadows, settings.Scatter, settings.AmbientOcclusion, settings.Clouds));
    }

    // A measuring segment (--measure-segment) sets what the settings file would, by the file's names: KingdomsGraphics'
    // first, then the renderer's, and a renderer setting the segment names wins over the Quality's. Over High.
    [Theory]
    [InlineData("medium:Quality=Medium", GraphicsQuality.Medium, true, 0.67f, "", ShadowQuality.Medium)]
    [InlineData("fsr:Upscaler=fsr,RenderScale=0.5,Length=3000f", GraphicsQuality.High, true, 0.5f, "fsr", ShadowQuality.High)]
    [InlineData("off:TemporalAa=false,Shadows=Low", GraphicsQuality.High, false, 0.67f, "", ShadowQuality.Low)]
    [InlineData("renderer:Rendering.TemporalAa=false", GraphicsQuality.High, false, 0.67f, "", ShadowQuality.High)]
    [InlineData("high", GraphicsQuality.High, true, 0.67f, "", ShadowQuality.High)]
    public void A_measuring_segment_sets_what_the_settings_file_would(
        string value, GraphicsQuality quality, bool taa, float scale, string upscaler, ShadowQuality shadows)
    {
        var segment = MeasureSegment.Parse(value);
        var (graphics, settings) = SegmentSettings.Over(new KingdomsGraphics(), new RenderingSettings(), segment.Settings);
        Assert.Equal(
            (quality, taa, scale, upscaler, shadows),
            (graphics.Quality, settings.TemporalAa, settings.RenderScale, settings.Upscaler, settings.Shadows));
    }

    // A segment the settings file would not take fails as the command line is read, not at the end of a long run.
    [Theory]
    [InlineData("high:Qualty=High")]
    [InlineData("high:Quality=Hihg")]
    [InlineData("a b:Quality=High")]
    [InlineData("high:Length=0")]
    [InlineData("high:Quality")]
    public void A_measuring_segment_the_settings_file_would_not_take_fails_when_read(string value) =>
        Assert.Throws<ArgumentException>(() => MeasureSegment.Parse(value));

    // --settle and a measuring segment's settle wait for the exposure by the game's clock: adapting (1.5 s time constant)
    // or noisy as under a windy canopy, it holds still within 1% of its target at any Frame rate, the integrated GPU's
    // 64 ms Frames among them, where a per-Frame bound never held and the run hung; a meter that never holds still
    // gives up after 30 s instead.
    [Theory]
    [InlineData(0.25, 2.0, 0.0, true, 15)]
    [InlineData(0.004, 2.0, 0.0, true, 15)]
    [InlineData(0.064, 0.0, 0.01, true, 5)]
    [InlineData(0.064, 2.0, 0.01, true, 15)]
    [InlineData(0.064, 0.0, 0.5, false, 31)]
    public void The_exposure_settles_by_the_clock_at_any_Frame_rate_or_gives_up(double frame, double offset, double noise, bool still, double within)
    {
        var settle = default(ExposureSettle);
        var stillness = Stillness.Moving;
        double ev = 0, seconds = 0;
        for (var i = 0; stillness == Stillness.Moving && seconds < 120; i++)
        {
            seconds += frame;
            var hash = (Math.Sin(i * 12.9898) * 43758.5453) % 1;
            ev = (offset * Math.Exp(-seconds / 1.5)) + (noise * hash);
            stillness = settle.Step(ev, frame);
        }

        Assert.Equal(still ? Stillness.Still : Stillness.GaveUp, stillness);
        Assert.InRange(seconds, 0, within);
        if (still)
        {
            Assert.InRange(Math.Abs(ev), 0, 0.02 + noise);
        }
    }

    // A measurement without GPU sensors, as on the AMD integrated GPU or lavapipe, or with no nvidia-smi, still writes:
    // it says why and leaves "gpuSensors" out.
    [Theory]
    [InlineData("AMD Radeon(TM) Graphics", "nvidia-smi")]
    [InlineData("llvmpipe (LLVM 20.1.8, 256 bits)", "nvidia-smi")]
    [InlineData("NVIDIA GeForce RTX 5090", "no-such-query-tool-caelithas")]
    public void A_measurement_without_GPU_sensors_writes_none_and_says_why(string gpu, string tool)
    {
        var sensors = new GpuSensors(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, tool);
        var from = GpuSensors.Now;
        sensors.Start(gpu);
        Eventually.Until(() => sensors.Unavailable is not null, "the sensors to say why they have no samples");
        sensors.Stop();

        using var stream = new MemoryStream();
        using (var json = new System.Text.Json.Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            sensors.Write(json, gpu, from, GpuSensors.Now);
            json.WriteEndObject();
        }

        using var written = System.Text.Json.JsonDocument.Parse(stream.ToArray());
        Assert.False(written.RootElement.TryGetProperty("gpuSensors"u8, out _));
    }

    // The morning blows a breeze along the ground until weather exists (ADR 0030): towards the recipe's azimuth at the
    // start point, fixed to the body, with its gusts; --wind replaces its speed and 0 is still air.
    [Theory]
    [InlineData(null, 7.0)]
    [InlineData("0", 0.0)]
    [InlineData("12.5", 12.5)]
    public void The_morning_has_a_breeze_that_wind_replaces_or_stills(string? argument, double speed)
    {
        var point = new double3(4_000_000, 3_000_000, 2_000_000);
        var frames = new CaelithasEngine.Universe.ReferenceFrames();
        var body = frames.Add(CaelithasEngine.Universe.FrameKind.Galaxy, frames.Root, CaelithasEngine.Universe.FramePlacement.InSector(default, default));

        var wind = DawnScene.MorningWind(DawnRecipe.Sample, point, body, argument is null ? null : DawnFeature.WindSpeed(argument));

        if (speed == 0)
        {
            Assert.Equal(CaelithasEngine.Rendering.Views.Wind.Still, wind);
            return;
        }

        var up = point / point.Length();
        var east = new double3(-up.Y, up.X, 0) / new double3(-up.Y, up.X, 0).Length();
        var north = new double3((up.Y * east.Z) - (up.Z * east.Y), (up.Z * east.X) - (up.X * east.Z), (up.X * east.Y) - (up.Y * east.X));
        var d = wind.Direction / wind.Direction.Length();
        var towards = 75 * Math.PI / 180;
        Assert.Equal((speed, 0.35, body), (Math.Round(wind.Speed, 3), Math.Round(wind.Gusts, 3), wind.Frame));
        Assert.Equal((Math.Round(Math.Sin(towards), 9), Math.Round(Math.Cos(towards), 9), 0.0), (Math.Round(double3.Dot(d, east), 9), Math.Round(double3.Dot(d, north), 9), Math.Round(double3.Dot(d, up), 9)));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("calm")]
    [InlineData("NaN")]
    public void A_wind_speed_it_cannot_take_fails_when_read(string value) =>
        Assert.StartsWith("--wind needs a speed in m/s", Assert.Throws<ArgumentException>(() => DawnFeature.WindSpeed(value)).Message, StringComparison.Ordinal);

    // The sample's Recipe (ADR 0023): a moon pinned at 5 degrees with our moon's 27.3-day month over a 24-hour day, the
    // Star System's checks all holding; the Rise Search's place on open land above the shore's 40 m, where that moon
    // rises in the east as a waning crescent at least 3 hours before the sun, and the morning starts 30 minutes before.
    [Fact]
    public void The_sample_morning_puts_a_five_degree_crescent_moon_in_the_east_three_hours_before_sunrise_over_land()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var system = world.System;
        var moonrise = world.Sky.At(SkyBody.Moon, world.Point, world.Plan.Moonrise);
        var phase = world.Sky.MoonPhaseAngle(world.Plan.Moonrise) * 180 / Math.PI;
        var height = world.Ground.Sample(world.Point / world.Point.Length()).Height;

        Assert.True(system.ConstraintsHold);
        Assert.Equal(5, system.MoonAngularSize * 180 / Math.PI, 6);
        Assert.Equal(2_360_591_500_000, world.Sky.MoonOrbit.PeriodMicroseconds);
        Assert.True(world.Plan.Sunrise.Microseconds - world.Plan.Moonrise.Microseconds >= 3 * 3_600_000_000L);
        Assert.Equal(world.Plan.Moonrise.Microseconds - 1_800_000_000L, world.Start.Microseconds);
        Assert.InRange(moonrise.Azimuth * 180 / Math.PI, 45, 135);
        Assert.InRange(phase, 90, 160);
        Assert.InRange(height, 40, 2_000);
        Assert.Equal(world.Sky.Radius, world.Atmosphere.GroundRadius);
        Assert.Equal(world.Sky.Radius, world.Ground.Radius);
    }

    // The sample's forest (slice 23): the morning starts on a treeless meadow, and 150 m uphill to the west-south-west,
    // where Play walks, the forest stands at over 400 trees a hectare (M3's exit criterion) of all three species. Slow:
    // generating the world and the Nodes' ground takes about 2 s.
    [Fact]
    [Trait("Category", "Slow")]
    public void The_sample_forest_stands_over_400_trees_a_hectare_uphill_of_a_treeless_start()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var scatter = new ScatterGenerator().Generate(ForestRecipe.Sample.Scatter(world.Ground.Radius), new GenContext(new GenScratch(0)));
        var start = world.Point / world.Point.Length();
        var up = start;
        var east = new double3(-up.Y, up.X, 0) / Math.Sqrt((up.X * up.X) + (up.Y * up.Y));
        var north = new double3((up.Y * east.Z) - (up.Z * east.Y), (up.Z * east.X) - (up.X * east.Z), (up.X * east.Y) - (up.Y * east.X));
        var azimuth = 255 * Math.PI / 180;
        var along = (east * Math.Sin(azimuth)) + (north * Math.Cos(azimuth));
        var inside = up + (along * (150 / world.Ground.Radius));
        inside /= inside.Length();

        var (forest, species) = Trees(world.Ground, scatter, inside, Radius);
        var (meadow, _) = Trees(world.Ground, scatter, start, Radius);

        Assert.InRange(forest / (Math.PI * Radius * Radius / 10_000), 400, 1_000);
        Assert.Equal(3, species);
        Assert.Equal(0, meadow);
    }

    // The forest's streaming (slice 23): Nodes still building without grass when the player walks up to them get their
    // grass once settled. A build planned for a far Node kept its plan when the player came near, so the Node stood
    // without grass until the player walked on. Slow, as the test above.
    [Fact]
    [Trait("Category", "Slow")]
    public void The_forest_grows_grass_on_every_Node_the_player_walks_near()
    {
        const double Reach = 180, GrassReach = 60, Walk = 80;
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var scatter = new ScatterGenerator().Generate(ForestRecipe.Sample.Scatter(world.Ground.Radius, density: 0.05), new GenContext(new GenScratch(0)));
        var start = world.Point / world.Point.Length();
        var east = new double3(-start.Y, start.X, 0) / Math.Sqrt((start.X * start.X) + (start.Y * start.Y));
        var ahead = start + (east * (Walk / world.Ground.Radius));
        ahead /= ahead.Length();
        var grass = new HashSet<NodeId>();
        var placed = new HashSet<NodeId>();

        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 2, Priority = ThreadPriority.Normal });
        using (var streamer = new CaelithasKingdoms.Game.ForestStreamer(world.Ground, scatter, Reach, GrassReach, pool))
        {
            // Planned around the start, then the player walks 80 m east before anything is taken.
            streamer.Start(start);
            Eventually.Until(() => streamer.Wanted > 0, "the first plan");
            streamer.Look(ahead);
            Eventually.Until(
                () =>
                {
                    streamer.Take(64, drop =>
                    {
                        if (drop.Cpu)
                        {
                            placed.Remove(drop.Node);
                        }

                        if (drop.Grass)
                        {
                            grass.Remove(drop.Node);
                        }
                    }, item =>
                    {
                        if (item.Cpu)
                        {
                            placed.Add(item.Node);
                        }

                        if (item.Grass)
                        {
                            grass.Add(item.Node);
                        }
                    });
                    return streamer.IsSettled;
                },
                "the forest settles");
        }

        var near = placed.Where(node =>
        {
            var side = 1 << node.Level;
            var centre = CubeSphere.Direction(node.Face, (node.X + 0.5) / side, (node.Y + 0.5) / side);
            return Math.Acos(Math.Clamp(double3.Dot(centre / centre.Length(), ahead), -1, 1)) * world.Ground.Radius <= GrassReach;
        }).ToList();
        Assert.NotEmpty(near);
        Assert.All(near, node => Assert.Contains(node, grass));
    }

    // The disc the forest test counts trees in, in metres.
    private const double Radius = 30;

    // The trees within a radius of a direction's ground point, and how many species they are, placed as the game
    // places them: every Node of the Scatter's level around it, each with its own ground.
    private static (int Trees, int Species) Trees(TerrainSurface ground, SurfaceScatter scatter, double3 direction, double radius)
    {
        var centre = direction * (ground.Radius + ground.Sample(direction).Height);
        var node = CubeSphere.NodeAt(direction, scatter.Level);
        var chunk = new ScatterChunk(scatter);
        var heights = new ScatterGround();
        var trees = 0;
        Span<bool> species = stackalloc bool[3];
        species.Clear();
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var at = node;
                if ((dx | dy) != 0 && !ScatterGround.TryGetNeighbour(node, dx, dy, out at))
                {
                    continue;
                }

                heights.Build(ground, at);
                scatter.Place(heights, chunk);
                foreach (var tree in chunk.Layer(ForestRecipe.TreeLayer))
                {
                    var offset = chunk.Origin + new double3(tree.Position.X, tree.Position.Y, tree.Position.Z) - centre;
                    if (offset.Length() <= radius)
                    {
                        trees++;
                        species[tree.Variant / ForestRecipe.Sample.Individuals] = true;
                    }
                }
            }
        }

        return (trees, species.Count(true));
    }

    private static TestHost StartHost(string? settings) => TestHost.Start(builder =>
    {
        builder.SettingsStore = new InMemorySettingsStore { Text = settings };
        builder.UseKingdoms();
    });

    private static List<long> Treasuries(TestHost host)
    {
        var gold = new List<long>();
        host.Authority.World.Query(new QueryDescription().WithAll<Treasury>(), (ref Treasury treasury) => gold.Add(treasury.Gold));
        return gold;
    }
}
