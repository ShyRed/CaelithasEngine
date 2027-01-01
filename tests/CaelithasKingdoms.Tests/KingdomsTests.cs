using Arch.Core;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Settings;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Procedural.Trees;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Surfaces;
using CaelithasKingdoms.Game;
using Microsoft.Extensions.Logging.Abstractions;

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

    // The player's window opens at the display's scale, or as large as fits the display in the same shape; at 100 %, and in
    // a run that measures, captures or ends by itself, it is 1280 x 720 pixels.
    [Theory]
    [InlineData("", 1f, 2560, 1440, 1280, 720)]
    [InlineData("", 1f, 1024, 768, 1280, 720)]
    [InlineData("", 1.5f, 2560, 1600, 1920, 1080)]
    [InlineData("--settings Quality=Low", 1.25f, 1920, 1080, 1600, 900)]
    [InlineData("", 1.5f, 1600, 1200, 1600, 900)]
    [InlineData("", 2f, 1920, 1000, 1778, 1000)]
    [InlineData("--output-size 1920x1080", 1.5f, 2560, 1600, 1280, 720)]
    [InlineData("--measure 60:out/walk.json", 1.5f, 2560, 1600, 1280, 720)]
    [InlineData("--screenshot out/menu.png", 1.5f, 2560, 1600, 1280, 720)]
    [InlineData("--record 20:out/walk.mp4", 1.5f, 2560, 1600, 1280, 720)]
    [InlineData("--wait 3 --quit", 1.5f, 2560, 1600, 1280, 720)]
    public void The_window_keeps_its_apparent_size_on_a_scaled_display_except_in_runs_that_need_exact_pixels(
        string commandLine, float scale, int displayWidth, int displayHeight, int width, int height)
    {
        using var platform = new FakePlatform();
        platform.NewWindowDisplay = FakePlatform.DefaultDisplay with { ContentScale = scale, Size = new int2(displayWidth, displayHeight) };

        using var window = platform.CreateWindow(KingdomsGame.MainWindow(commandLine.Split(' ')));

        Assert.Equal((new int2(width, height), new int2(width, height), scale), (window.Size, window.PixelSize, window.DisplayScale));
    }

    // The Quality table (N4a, docs/design/sample-game.md): each Graphics Quality, read from the settings file, sets
    // the budget research's Render Scale, the Shadow Quality, grass reach, GTAO and the clouds, and leaves the sharpness to the
    // Render Scale's own rule; the file's own values win.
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
        var low = graphics.Quality == CaelithasKingdoms.Game.GraphicsQuality.Low;
        Assert.Equal((low ? TerrainGrid.Half : TerrainGrid.Full, low, low ? 1f : 0f), (settings.TerrainGrid, settings.PlainImpostors, settings.FarDetailBias));
        Assert.Equal(!low && graphics.Quality != CaelithasKingdoms.Game.GraphicsQuality.Lavapipe, settings.HexTiling);
        Assert.Equal(graphics.Quality is null or CaelithasKingdoms.Game.GraphicsQuality.High or CaelithasKingdoms.Game.GraphicsQuality.Ultra ? 4 : 1, settings.OrbitReach);

        // The mist, and with it the glow of fires in it, at Ultra alone: no other Quality makes its passes or grids.
        Assert.Equal(graphics.Quality == CaelithasKingdoms.Game.GraphicsQuality.Ultra ? MistQuality.High : MistQuality.Off, settings.Mist);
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
        var (graphics, settings) = SegmentSettings.Over(new KingdomsGraphics { Quality = GraphicsQuality.High }, new RenderingSettings(), segment.Settings);
        Assert.Equal(
            (quality, taa, scale, upscaler, shadows),
            (graphics.Quality, settings.TemporalAa, settings.RenderScale, settings.Upscaler, settings.Shadows));
    }

    // A segment the settings file would not take fails as the command line is read, not at the end of a long run.
    [Theory]
    [InlineData("high:Qualty=High")]
    [InlineData("high:Quality=Hihg")]
    [InlineData("high:Quality=7")]
    [InlineData("a b:Quality=High")]
    [InlineData("high:Length=0")]
    [InlineData("still:Feet=no")]
    [InlineData("alone:Walkers=no")]
    [InlineData("high:Quality")]
    public void A_measuring_segment_the_settings_file_would_not_take_fails_when_read(string value) =>
        Assert.Throws<ArgumentException>(() => MeasureSegment.Parse(value));

    // The first start (#400, docs/design/sample-game.md): with no Quality in the settings file the GPU picks it, the lower
    // one when unsure, and a Scripted Run draws at High on every GPU. The memory is what the RTX 5090 and the AMD
    // integrated GPU report; the others are by their size.
    [Theory]
    [InlineData(DeviceKind.Discrete, 33_750_515_712, GraphicsQuality.Ultra)]
    [InlineData(DeviceKind.Discrete, 24L << 30, GraphicsQuality.Ultra)]
    [InlineData(DeviceKind.Discrete, 16L << 30, GraphicsQuality.High)]
    [InlineData(DeviceKind.Discrete, 8_000L << 20, GraphicsQuality.High)]
    [InlineData(DeviceKind.Discrete, 6L << 30, GraphicsQuality.Medium)]
    [InlineData(DeviceKind.Integrated, 55_153_393_664, GraphicsQuality.Low)]
    [InlineData(DeviceKind.Virtual, 32L << 30, GraphicsQuality.Low)]
    [InlineData(DeviceKind.Other, 32L << 30, GraphicsQuality.Low)]
    [InlineData(DeviceKind.Cpu, 32L << 30, GraphicsQuality.Lavapipe)]
    public void Without_a_chosen_Quality_the_GPU_picks_it(DeviceKind kind, long memory, GraphicsQuality expected)
    {
        var gpu = new DeviceInfo("A GPU nobody tested", kind, new Version(1, 4), (ulong)memory, DeviceFeatures.None, CanPresent: true);
        Assert.Equal(expected, AutomaticQuality.For(gpu, scriptedRun: false));
        Assert.Equal(GraphicsQuality.High, AutomaticQuality.For(gpu, scriptedRun: true));
    }

    // A choice is saved and read back, High among them, which was the default and left nothing in the file; without one
    // the file holds no Quality, so the next start picks again.
    [Theory]
    [InlineData(null)]
    [InlineData(GraphicsQuality.Low)]
    [InlineData(GraphicsQuality.High)]
    public void Only_a_Quality_the_player_chose_reaches_the_settings_file(GraphicsQuality? chosen)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings(store, NullLogger.Instance);
        var graphics = settings.Section(KingdomsGraphicsJson.Default.KingdomsGraphics);
        graphics.Value = graphics.Value with { Shading = Shading.Anime, Quality = chosen };
        settings.Save();

        Assert.Equal(chosen is not null, store.Text!.Contains("Quality", StringComparison.Ordinal));
        Assert.Equal(chosen, new AppSettings(store, NullLogger.Instance).Section(KingdomsGraphicsJson.Default.KingdomsGraphics).Value.Quality);
    }

    // --settings names settings for the whole run (#403), as a segment does: over the settings file's, and a renderer
    // setting it names holds over the Quality's, a later segment's Quality included.
    [Theory]
    [InlineData("Quality=Low", GraphicsQuality.Low, ShadowQuality.Low, ShadowQuality.Medium, "")]
    [InlineData("Shadows=Low,Upscaler=fsr,Rendering.RenderScale=0.5", GraphicsQuality.Ultra, ShadowQuality.Low, ShadowQuality.Low, "fsr")]
    public void Settings_named_for_a_run_win_over_the_settings_file(
        string value, GraphicsQuality quality, ShadowQuality shadows, ShadowQuality segmentShadows, string upscaler)
    {
        var settings = new AppSettings(
            new InMemorySettingsStore { Text = """{ "KingdomsGraphics": { "Quality": "Ultra", "Shading": "Anime" } }""" }, NullLogger.Instance);
        var run = RunSettings.Parse(["--wait", "3", "--settings", value, "--quit"]);

        run.Apply(settings);

        var graphics = settings.Section(KingdomsGraphicsJson.Default.KingdomsGraphics).Value;
        var rendering = settings.Section(MeasureJson.Default.RenderingSettings).Value;
        var drawn = run.Over(QualityLevel.Of(graphics).Apply(rendering));
        var segment = SegmentSettings.Over(graphics, rendering, MeasureSegment.Parse("medium:Quality=Medium,RenderScale=0.8").Settings, run).Rendering;
        Assert.Equal((quality, Shading.Anime, shadows, upscaler), (graphics.Quality, graphics.Shading, drawn.Shadows, drawn.Upscaler));
        Assert.Equal((segmentShadows, upscaler, 0.8f), (segment.Shadows, segment.Upscaler, segment.RenderScale));
    }

    // Read before anything starts, and the message names the flag and what was wrong with it.
    [Theory]
    [InlineData("Qualty", "--settings", "Qualty=Low")]
    [InlineData("Quality=Lwo", "--settings", "Quality=Lwo")]
    [InlineData("'Low'", "--settings", "Low")]
    [InlineData("needs settings", "--settings", "--quit")]
    [InlineData("needs settings", "--settings")]
    [InlineData("twice", "--settings", "Quality=Low", "--settings", "Shadows=Low")]
    [InlineData("twice", "--settings", "Quality=Low,Quality=High")]
    public void Settings_for_a_run_the_settings_file_would_not_take_fail_when_read(string names, params string[] args)
    {
        var message = Assert.Throws<ArgumentException>(() => RunSettings.Parse(args)).Message;
        Assert.Contains("--settings", message, StringComparison.Ordinal);
        Assert.Contains(names, message, StringComparison.Ordinal);
    }

    // A generated body has camera stops of its own, and the home's names mean nothing there.
    [Theory]
    [InlineData("47", false, "belt", null)]
    [InlineData("47:shape", true, "globe", null)]
    [InlineData("47:fresh", false, "coast", null)]
    [InlineData("47", false, "belt:360", null)]
    [InlineData("47", false, "belt:noon", "minutes after sunrise")]
    [InlineData("47:noise", false, "at:-12.5,40,270", null)]
    [InlineData("giant-mountains:noise", false, "at:-12.5,40,270,1.7,0,60", null, 8)]
    [InlineData("47:lakes", false, "at:-12.5,40,270", null)]
    [InlineData("47:erosion", false, "orbit", "exact ground made anew")]
    [InlineData("47", false, "edge", "coast, inland, belt, volcano, river")]
    [InlineData("47", false, "at:12,north", "latitude, longitude and azimuth")]
    [InlineData(null, false, "belt", "needs --body")]
    [InlineData(null, false, "at:12,north", "latitude, longitude and azimuth")]
    [InlineData("home", false, "coast", "a body's Seed")]
    [InlineData("--quit", false, "coast", "a body's Seed")]
    public void A_run_on_a_generated_body_names_its_Seed_and_that_body_s_stops(string? body, bool isShape, string stop, string? wrong, ulong seed = 47)
    {
        string[] args = body is null ? ["--quit"] : ["--body", body, "--quit"];
        CameraStop Read(out BodyOption? option) => CameraStop.Parse(stop, isOnBody: (option = BodyOption.Parse(args)) is not null);

        if (wrong is not null)
        {
            Assert.Contains(wrong, Assert.Throws<ArgumentException>(() => Read(out _)).Message, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(stop.Split(':')[0], Read(out var read).Name);
        Assert.Equal(new BodyOption(seed, isShape, body!.EndsWith(":fresh", StringComparison.Ordinal), body.EndsWith(":noise", StringComparison.Ordinal), seed == 47 ? null : body.Split(':')[0], body.EndsWith(":lakes", StringComparison.Ordinal)), read);
    }

    // Any Seed has every stop, on dry land where the sun rises each day, the coast with the sea ahead. A world without a sea has the first two all the same.
    [Theory]
    [InlineData(47)]
    [InlineData(2)]
    [InlineData(5, false)]
    public void A_generated_body_s_stops_stand_on_dry_land_at_the_sea_inland_and_before_mountains(ulong seed, bool hasSea = true)
    {
        var recipe = new BodyRecipe { Seed = seed, OceanShare = hasSea ? null : 0 };
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });
        using var bakes = new BodyBakes(pool);
        var bake = bakes.Request(recipe);
        Eventually.Until(
            () =>
            {
                bakes.Integrate();
                return bake.Shape is not null;
            },
            "the shape is made");
        var ground = new CoarseSurface(recipe, bake.Shape!);
        var places = new BodyPlaces(bake.Shape!, ground);

        foreach (var stop in (ReadOnlySpan<CameraStop>)[CameraStop.Coast, CameraStop.Inland, .. hasSea ? [CameraStop.Belt] : (CameraStop[])[]])
        {
            var (place, heading) = places.Find(stop, new double3(1, 0, 0));
            Assert.InRange(ground.Sample(place).Height, 0.1, 9_000);
            Assert.InRange(Math.Abs(place.Z), 0, 0.78);
            Assert.Equal(0, double3.Dot(place, heading), 1e-9);

            // The mountains stand one or two of this map's cells of 156 km away, and a valley may lie before them.
            var ahead = stop.Name == "belt"
                ? Enumerable.Range(1, 32).Max(k => ground.Sample(Ahead(place, heading, k * 10_000)).Height)
                : ground.Sample(Ahead(place, heading, 10_000)).Height;
            Assert.True(stop.Name switch { "coast" => ahead < 0 == hasSea, "belt" => ahead > ground.Sample(place).Height + 1_000, _ => ahead > 0 }, $"{stop.Name}: {ahead} m ahead");
        }

        double3 Ahead(double3 place, double3 heading, double metres)
        {
            var at = place + (heading * (metres / ground.Radius));
            return at / at.Length();
        }
    }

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

    // The first morning keeps the approved breeze to the bit that matters, then the weather takes over within the Recipe's two hours: slowly enough for the trees, whose
    // one wind for the whole picture may not jerk.
    [Fact]
    public void The_first_morning_keeps_its_breeze_and_then_goes_over_into_the_weather()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var (recipe, up, body) = (world.Recipe, world.Point / world.Point.Length(), default(FrameId));
        var weather = world.MakeWeather()!;
        var free = weather.With();
        var morning = DawnScene.MorningWind(recipe, world.Point, body, null);
        var steady = new SteadyWind(world.Atmosphere) { Mean = world.MorningWind, Seed = BodyWeather.GustSeedOf(recipe.WeatherSeed) };
        var holds = world.Plan.Sunrise + recipe.FirstMorningHolds;
        for (var time = world.Start; time <= holds; time += 600_000_000)
        {
            var wind = DawnScene.WeatherWind(recipe, weather, up, body, time);
            Assert.True(Math.Abs(wind.Speed - 7) < 1e-4 && Math.Abs(wind.Gusts - 0.35) < 1e-6 && (wind.Direction - (morning.Direction * 7)).Length() < 1e-6, $"{wind} in place of {morning}.");

            // And the grass has the very gusts that it had before the weather was made, until the gusts of a minute that ends in the change.
            var now = new WindTime(time, new(time.Microseconds / 20), 20);
            Assert.True(holds - time < 1_200_000_000 || (weather.Air(up, 5, now).Wind - steady.Wind(up, 5, now)).Length() < 1e-6, $"Other gusts {(holds - time) / 3.6e9:F2} h before the end.");
        }

        var ends = holds + recipe.FirstMorningFades;
        Assert.True((weather.At(up, 0, holds + (recipe.FirstMorningFades / 2)).Wind - world.MorningWind).Length() > 0.1);
        Assert.Equal(free.At(up, 0, ends).Wind, weather.At(up, 0, ends).Wind);

        // Two days, second by second for who plays: the trees' wind follows, and its speed never changes by more than a gust does.
        var (last, most, gap) = (morning, 0.0, 0.0);
        for (var time = holds; time < holds + (48 * 3_600_000_000L); time += 20_000_000)
        {
            var goal = DawnScene.WeatherWind(recipe, weather, up, body, time);
            var next = last.Towards(goal, seconds: 1);
            most = Math.Max(most, Math.Abs(next.Speed - last.Speed));
            gap = Math.Max(gap, Math.Abs(goal.Speed - next.Speed));
            last = next;
        }

        Assert.True(most < 0.5 && gap < 2, $"The trees' wind changes by {most:F2} m/s in a second and stays {gap:F2} m/s behind the grass's.");

        Assert.Null(DawnWorld.Generate(recipe with { Weather = null }).MakeWeather());
    }

    // Without weather, and before it is made, the morning blows a breeze along the ground: towards the recipe's azimuth at the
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
    // rises in the east as a waning crescent at least 3 hours before the sun, and the morning starts 30 minutes before. Its
    // coast stop (W1b) stands on the beach, dry and under 5 m above the sea, with open water ahead to its horizon.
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

        var coast = CameraStop.Coast;
        var centre = new UniversePosition(new ReferenceFrames().Root, default);
        var start = world.Point / world.Point.Length();
        var beach = new GroundCamera(world.Ground, centre, start, new double3(0, 0, 1));
        beach.Turn(-coast.Azimuth!.Value * Math.PI / 180);
        beach.Walk(coast.Metres, 0);
        Assert.InRange(beach.GroundHeight, 0.01, 5);
        foreach (var metres in (double[])[50, 200, 1_000, 5_000])
        {
            var ahead = new GroundCamera(world.Ground, centre, beach.Direction, new double3(0, 0, 1));
            ahead.Turn(-coast.Look!.Value * Math.PI / 180);
            ahead.Walk(metres, 0);
            Assert.True(ahead.GroundHeight < 0 && ahead.StandHeight == 0, $"{metres} m ahead of the coast stop the ground stands at {ahead.GroundHeight:F1} m.");
        }
    }

    // The sample's forest (slice 23): the morning starts on a treeless meadow, and 150 m uphill to the west-south-west,
    // where Play walks, the forest stands at over 400 trees a hectare (M3's exit criterion) of all three species, most
    // of them grown inside a stand; the trees nearest the meadow are grown at an edge and face it (N7c), and a mantle of
    // young beeches, 5 to 9 m, and tall shrubs stands before and between them, none inside the forest or on the meadow
    // (#274). Slow: generating the world and the Nodes' ground takes about 2 s.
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

        var stand = Trees(world.Ground, scatter, inside, Radius);
        var meadow = Trees(world.Ground, scatter, start, Radius);

        Assert.InRange(stand.Count / (Math.PI * Radius * Radius / 10_000), 400, 1_000);
        Assert.Equal(3, stand.Select(t => ForestRecipe.Sample.SpeciesOf(t.Variant)).Distinct().Count());
        Assert.True(stand.Count(t => ForestRecipe.Sample.LightOf(t.Variant) == TreeLight.Interior) >= 0.8 * stand.Count, "Most trees inside the stand are grown inside one.");
        Assert.Empty(meadow);

        // The ten trees nearest the start, along the walk's line from the meadow uphill, stand at the forest's edge.
        var walk = start + (along * (110 / world.Ground.Radius));
        walk /= walk.Length();
        var startPoint = start * (world.Ground.Radius + world.Ground.Sample(start).Height);
        var edge = Trees(world.Ground, scatter, walk, 60).OrderBy(t => (t.Point - startPoint).Length()).Take(10).ToList();
        Assert.Equal(10, edge.Count);
        Assert.True(edge.Count(t => ForestRecipe.Sample.LightOf(t.Variant) == TreeLight.Edge) >= 8, "The trees nearest the meadow are grown at an edge.");
        Assert.True(edge.Count(t => ForestRecipe.Sample.LightOf(t.Variant) == TreeLight.Edge && Dot(t.Facing, (startPoint - t.Point) / (startPoint - t.Point).Length()) > Math.Cos(Math.PI / 3)) >= 7, "Edge trees face the meadow.");

        // The mantle, in a disc on the edge, 90 m along that line, which crosses about 60 m of it.
        var line = start + (along * (90 / world.Ground.Radius));
        line /= line.Length();
        var young = Trees(world.Ground, scatter, line, Radius, ForestRecipe.YoungLayer);
        var mantle = Trees(world.Ground, scatter, line, Radius, ForestRecipe.MantleLayer);
        var beech = ForestRecipe.Sample.Trees[ForestRecipe.Sample.YoungTree].Height;
        Assert.InRange(young.Count, 6, 25);
        Assert.InRange(mantle.Count, 40, 120);
        Assert.All(young, t => Assert.InRange(t.Scale * beech, 5, 9));
        foreach (var layer in (int[])[ForestRecipe.YoungLayer, ForestRecipe.MantleLayer])
        {
            Assert.Empty(Trees(world.Ground, scatter, start, Radius, layer));
            Assert.Empty(Trees(world.Ground, scatter, inside, Radius, layer));
        }
    }

    // Whichever way a rock is turned, its underside, the lowest 15% of its mesh, is in the ground (N8b): a boulder's on the
    // steepest ground its layer allows, a slab's up to 20 degrees. Rocks stand upright, so a slab deep enough for every
    // slope is all but buried at 25; until slabs lie along the slope (#315), a corner may stand up to 5 cm clear at scale 1
    // at 27 degrees, the steepest a rock stands on within 5 km of the start.
    // A vertex x metres downhill of the rock's point has ground x · tan below that point, so the worst turn puts its whole
    // horizontal distance downhill. The sink, the base and the mesh scale alike, so a gap at scale 1 scales with the rock,
    // and the bound is linear in the tangent, so level ground and a slope hold for every slope between.
    [Fact]
    [Trait("Category", "Slow")]
    public void The_sample_s_rocks_and_shrubs_stand_in_the_ground_on_slopes()
    {
        var recipe = ForestRecipe.Sample;
        var layer = recipe.Scatter(6_371_000).Layers[ForestRecipe.RockLayer];
        var context = new GenContext(new GenScratch(64 << 20));
        for (var variant = 0; variant < recipe.Rocks.Length; variant++)
        {
            var vertices = new RockGenerator().Generate(recipe.Rocks[variant], context).Levels[0].Vertices;
            float bottom = float.MaxValue, top = float.MinValue;
            foreach (var vertex in vertices)
            {
                bottom = Math.Min(bottom, vertex.Position.Y);
                top = Math.Max(top, vertex.Position.Y);
            }

            (double Slope, double Gap)[] allowed = recipe.Rocks[variant].Shape == RockShape.Slab ? [(20, 0), (27, 0.05)] : [(layer.MaxSlope, 0)];
            foreach (var (slope, gap) in allowed)
            {
                var clear = double.MinValue;
                foreach (var vertex in vertices)
                {
                    var p = vertex.Position;
                    if (p.Y <= bottom + (0.15f * (top - bottom)))
                    {
                        var downhill = Math.Sqrt((p.X * p.X) + (p.Z * p.Z)) - layer.Footprints[variant];
                        clear = Math.Max(clear, p.Y - layer.Sink + Math.Max(0, downhill * Math.Tan(slope * Math.PI / 180)));
                    }
                }

                Assert.True(clear <= gap, $"Rock {variant}'s underside stands {clear:0.000} m above a {slope} degree slope at scale 1; {gap} m is allowed.");
            }
        }

        // A shrub's stems rise from one root at its point, so the root's rim is all it stands on.
        var layers = recipe.Scatter(6_371_000).Layers;
        for (var variant = 0; variant < recipe.Shrubs.Length; variant++)
        {
            var root = new BushGenerator().Generate(recipe.Shrubs[variant], context).Skeleton.Nodes[0];
            var footprint = Math.Min(layers[ForestRecipe.ShrubLayer].Footprints[variant], layers[ForestRecipe.MantleLayer].Footprints[variant]);
            Assert.True(root.Position.Length() + root.Radius <= footprint, $"Shrub {variant}'s root is {root.Radius:0.000} m wide, past its footprint.");
        }
    }

    // The forest's streaming (slice 23): Nodes still building without grass when the player walks up to them get their
    // grass once settled. A build planned for a far Node kept its plan when the player came near, so the Node stood
    // without grass until the player walked on. Where more Nodes lie within the grass's reach than the renderer has field
    // slots, the nearest get them, and a Node refused a slot once, as while dropped Nodes' slots are not free yet, gets one
    // later: the forest settles either way (#296). Slow, as the test above.
    [Theory]
    [InlineData(60, 40, false)]
    [InlineData(170, 8, true)]
    [Trait("Category", "Slow")]
    public void The_forest_grows_grass_on_every_Node_the_player_walks_near(double grassReach, int slots, bool refusesFirst)
    {
        const double Reach = 180, Walk = 80;
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var scatter = new ScatterGenerator().Generate(ForestRecipe.Sample.Scatter(world.Ground.Radius, density: 0.05), new GenContext(new GenScratch(0)));
        var start = world.Point / world.Point.Length();
        var east = new double3(-start.Y, start.X, 0) / Math.Sqrt((start.X * start.X) + (start.Y * start.Y));
        var ahead = start + (east * (Walk / world.Ground.Radius));
        ahead /= ahead.Length();
        var grass = new HashSet<NodeId>();
        var placed = new HashSet<NodeId>();
        var refused = new HashSet<NodeId>();

        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 2, Priority = ThreadPriority.Normal });
        using (var streamer = new CaelithasKingdoms.Game.ForestStreamer(world.Ground, scatter, Reach, grassReach, pool, slots))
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
                            Assert.True(placed.Add(item.Node), "A Node's CPU layers were placed twice.");
                        }

                        if (item.Grass && refusesFirst && refused.Add(item.Node))
                        {
                            return false;
                        }

                        if (item.Grass)
                        {
                            grass.Add(item.Node);
                        }

                        return true;
                    });
                    return streamer.IsSettled;
                },
                "the forest settles");
        }

        var near = placed.Select(node =>
        {
            var side = 1 << node.Level;
            var centre = CubeSphere.Direction(node.Face, (node.X + 0.5) / side, (node.Y + 0.5) / side);
            return (Node: node, Distance: Math.Acos(Math.Clamp(double3.Dot(centre / centre.Length(), ahead), -1, 1)) * world.Ground.Radius);
        }).Where(near => near.Distance <= grassReach).OrderBy(near => near.Distance).Select(near => near.Node).ToList();
        Assert.NotEmpty(near);
        Assert.Equal(refusesFirst, near.Count > slots);
        Assert.Equal(near.Take(slots).ToHashSet(), grass);
    }

    // The disc the forest test counts trees in, in metres.
    private const double Radius = 30;

    // A layer's instances, trees unless named, within a radius of a direction's ground point, placed as the game places them: every Node of the
    // Scatter's level around it, each with its own ground. Each with its variant and the way its +X faces, which the
    // renderer turns towards East · cos(turn) + North · sin(turn).
    private static List<(double3 Point, int Variant, double3 Facing, float Scale)> Trees(
        TerrainSurface ground, SurfaceScatter scatter, double3 direction, double radius, int layer = ForestRecipe.TreeLayer)
    {
        var centre = direction * (ground.Radius + ground.Sample(direction).Height);
        var node = CubeSphere.NodeAt(direction, scatter.Level);
        var chunk = new ScatterChunk(scatter);
        var heights = new ScatterGround();
        var trees = new List<(double3, int, double3, float)>();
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
                var up = chunk.Up;
                var east = chunk.East;
                var north = new double3((up.Y * east.Z) - (up.Z * east.Y), (up.Z * east.X) - (up.X * east.Z), (up.X * east.Y) - (up.Y * east.X));
                foreach (var tree in chunk.Layer(layer))
                {
                    var point = chunk.Origin + new double3(tree.Position.X, tree.Position.Y, tree.Position.Z);
                    if ((point - centre).Length() <= radius)
                    {
                        var angle = tree.Turn * 2 * Math.PI;
                        trees.Add((point, tree.Variant, (east * Math.Cos(angle)) + (north * Math.Sin(angle)), tree.Scale));
                    }
                }
            }
        }

        return trees;
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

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
