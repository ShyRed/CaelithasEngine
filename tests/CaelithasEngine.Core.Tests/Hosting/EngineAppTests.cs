using System.Text.Json.Nodes;
using Brutal.Logging;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Tests.Actions;
using CaelithasEngine.Core.Tests.Settings;
using CaelithasEngine.Core.Settings;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Tests.Hosting;

// Serial: a built app routes BRUTAL's process-wide LogSystem.
[Collection(SerialTests.Name)]
public sealed class EngineAppTests
{
    [Fact]
    public void Build_RequiredFeatureMissing_FailsNamingTheUseCall()
    {
        var builder = Builder().Use(new ConsumerFeature());

        var failure = Assert.Throws<InvalidOperationException>(builder.Build);

        Assert.Contains("UseConsumer() needs UseProvider()", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_FeatureUsedBeforeItsRequirement_StartsAfterItAndGetsItsServices()
    {
        var started = new List<string>();
        var consumer = new ConsumerFeature(started);

        using var app = Builder().Use(consumer).Use(new ProviderFeature(started)).Build();

        Assert.Equal(["UseProvider()", "UseConsumer()"], started);
        Assert.Same(app.Context.Services.Get<Marker>(), consumer.Seen);
    }

    [Fact]
    public void Dispose_DisposesServicesInReverseStartOrder()
    {
        var disposed = new List<string>();
        var app = Builder()
            .Use(new ServiceFeature<First>(new First(disposed)))
            .Use(new ServiceFeature<Second>(new Second(disposed)))
            .Build();

        app.Dispose();

        Assert.Equal([nameof(Second), nameof(First)], disposed);
    }

    [Fact]
    public void Build_SettingsStoreSet_FeaturesReadTheirSettingsInStartAndSaveThem()
    {
        // The client applies the player's saved Bindings to the Local Player before the first Frame.
        const string Rebound = """{ "Bindings": [{ "Action": "OnFoot/Jump", "Family": "KeyboardMouse", "Slot": 0, "Binding": "Key/J", "Chain": null }] }""";
        var store = new InMemorySettingsStore { Text = $$"""{ "VideoSettings": { "Width": 1280 }, "ActionSettings": {{Rebound}} }""" };
        var builder = Builder();
        builder.SettingsStore = store;
        var feature = new SettingsFeature();

        using var app = builder.UseClient(OnFoot.Map).Use(feature).Build();
        feature.Video!.Value = feature.Video.Value with { Height = 720 };
        app.Context.Settings.Save();

        Assert.Equal(new VideoSettings { Width = 1280 }, feature.SeenInStart);
        Assert.Equal((Binding)Key.J, app.Context.Client.Input.BindingAt(new BindingSlot(OnFoot.Jump, DeviceFamily.KeyboardMouse, 0)));
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse($$"""{ "VideoSettings": { "Width": 1280, "Height": 720 }, "ActionSettings": {{Rebound}} }"""),
            JsonNode.Parse(store.Text!)));
    }

    [Theory]
    [InlineData(ProcessRoles.Authority, 8, 7, 0, 6, 7)]
    [InlineData(ProcessRoles.Client, 8, 0, 7, 6, 7)]
    [InlineData(ProcessRoles.Client, 16, 0, 15, 10, 15)]
    [InlineData(ProcessRoles.Authority | ProcessRoles.Client, 8, 3, 3, 5, 6)]
    [InlineData(ProcessRoles.Authority | ProcessRoles.Client, 7, 2, 3, 5, 5)]
    [InlineData(ProcessRoles.Authority | ProcessRoles.Client, 2, 1, 1, 1, 1)]
    [InlineData(ProcessRoles.Authority, 1, 1, 0, 1, 1)]
    public void Build_SplitsCoresBetweenAuthorityAndClient(ProcessRoles roles, int processors, int simulation, int frame, int generation, int boosted)
    {
        var builder = Builder();
        builder.Workers = new WorkerOptions { ProcessorCount = processors, Priority = ThreadPriority.Lowest };
        if (roles.HasFlag(ProcessRoles.Authority))
        {
            builder.UseAuthority();
        }

        if (roles.HasFlag(ProcessRoles.Client))
        {
            builder.Use(new ClientFeature());
        }

        using var app = builder.Build();

        var game = app.Context;
        var simulationRunners = roles.HasFlag(ProcessRoles.Authority) ? game.Simulation.GetRunners().ToArray() : [];
        var frameRunners = roles.HasFlag(ProcessRoles.Client) ? game.Frame.GetRunners().ToArray() : [];
        Assert.Equal((roles, simulation, frame), (game.Roles, simulationRunners.Length, frameRunners.Length));
        Assert.Equal((generation, boosted), (game.Generation.Threads, game.Generation.BoostedThreads));
        Assert.All([.. simulationRunners, .. frameRunners], runner => Assert.Equal(ThreadPriority.Lowest, runner.ThreadPriority));
    }

    [Fact]
    public void UseServerDefaults_BuildsAnAuthorityThatLogsStartStopAndBrutalMessages()
    {
        var recorded = new RecordingLoggerProvider();
        var category = LogCategory.Make("HostTests");
        var builder = EngineApp.CreateBuilder(["--ticks", "300"]).UseServerDefaults();
        builder.ConfigureLogging(logging => logging.ClearProviders().AddProvider(recorded));
        builder.Workers = new WorkerOptions { ProcessorCount = 4 };

        using (var app = builder.Build())
        {
            Assert.Equal((ProcessRoles.Authority, "--ticks"), (app.Context.Roles, app.Context.Args[0]));
            category.Log(LogLevel.Warning, $"from BRUTAL {1}");
        }

        category.Log(LogLevel.Warning, $"after dispose {2}");
        Assert.Equal(
            [
                ("CaelithasEngine.Host", LogLevel.Information, "Started with UseAuthority(); roles Authority; 3 Simulation and 0 Frame workers; 3 Generation threads, 1 of them kept for Surface Chunks, 3 in menus"),
                ("Brutal.HostTests", LogLevel.Warning, "from BRUTAL 1"),
                ("CaelithasEngine.Host", LogLevel.Information, "Stopped"),
            ],
            recorded.Entries);
    }

    // Without the console provider and with workers at normal priority, as TestHost will build apps.
    private static EngineAppBuilder Builder()
    {
        var builder = EngineApp.CreateBuilder([]);
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.Workers = new WorkerOptions { ProcessorCount = 4, Priority = ThreadPriority.Normal };
        return builder;
    }

    private sealed class Marker;

    private sealed class SettingsFeature : Feature
    {
        public override string UseCall => "UseSettingsTest()";

        public SettingsSection<VideoSettings>? Video { get; private set; }

        public VideoSettings? SeenInStart { get; private set; }

        protected internal override void Start(GameContext game)
        {
            Video = game.Settings.Section(TestSettingsJson.Default.VideoSettings);
            SeenInStart = Video.Value;
        }
    }

    private sealed class ProviderFeature(List<string> started) : Feature
    {
        public override string UseCall => "UseProvider()";

        protected internal override void Start(GameContext game)
        {
            started.Add(UseCall);
            game.Services.Add(new Marker());
        }
    }

    private sealed class ConsumerFeature(List<string>? started = null) : Feature
    {
        public override string UseCall => "UseConsumer()";

        public Marker? Seen { get; private set; }

        protected internal override void Validate(FeatureCheck check) => check.Require<ProviderFeature>("UseProvider()");

        protected internal override void Start(GameContext game)
        {
            started?.Add(UseCall);
            Seen = game.Services.Get<Marker>();
        }
    }

    // Stands in for a client package's Feature, such as rendering.
    private sealed class ClientFeature : Feature
    {
        public override string UseCall => "UseTestClient()";

        public override ProcessRoles Roles => ProcessRoles.Client;

        protected internal override void Start(GameContext game)
        {
        }
    }

    private sealed class ServiceFeature<T>(T service) : Feature
        where T : class
    {
        public override string UseCall => $"Use{typeof(T).Name}()";

        protected internal override void Start(GameContext game) => game.Services.Add(service);
    }

    private sealed class First(List<string> disposed) : IDisposable
    {
        public void Dispose() => disposed.Add(nameof(First));
    }

    private sealed class Second(List<string> disposed) : IDisposable
    {
        public void Dispose() => disposed.Add(nameof(Second));
    }
}
