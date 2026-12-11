using CaelithasEngine.Core.Hosting;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Testing.Tests;

// Serial: a built app routes BRUTAL's process-wide LogSystem.
[Collection(SerialTests.Name)]
public sealed class TestHostTests
{
    // The settings file, the time moved by each Advance in milliseconds, and the Tick rate, Ticks and warnings expected.
    public static TheoryData<string?, int[], int, int, int> Advances() => new()
    {
        { null, [1000], 30, 30, 0 },
        { null, [500, 500], 30, 30, 0 },
        { null, [33], 30, 0, 0 },
        { null, [34, 0], 30, 1, 0 },
        { """{ "AuthoritySettings": { "TicksPerSecond": 60 } }""", [250, 750], 60, 60, 0 },
        { """{ "AuthoritySettings": { "TicksPerSecond": 0, "MaxCatchUpTicks": -1 } }""", [1000], 30, 30, 2 },
    };

    [Theory]
    [MemberData(nameof(Advances))]
    public void Advance_RunsTickSystemsInOrderAsEachTickFallsDue(string? settings, int[] advances, int ticksPerSecond, int ticks, int warnings)
    {
        var recorded = new List<(string System, long Tick, TimeSpan Duration)>();
        var logged = new RecordingLoggerProvider();
        using var host = TestHost.Start(builder =>
        {
            builder.SettingsStore = new InMemorySettingsStore { Text = settings };
            builder.ConfigureLogging(logging => logging.AddProvider(logged));
            builder.Use(new RecordingFeature(recorded));
        });

        foreach (var milliseconds in advances)
        {
            host.Advance(TimeSpan.FromMilliseconds(milliseconds));
        }

        var duration = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / ticksPerSecond);
        Assert.Equal(Enumerable.Range(0, ticks).SelectMany(tick => new[] { ("A", (long)tick, duration), ("B", tick, duration) }), recorded);
        Assert.Equal((long)ticks, host.Authority.TicksRun);
        Assert.Equal(warnings, logged.Entries.Count(entry => entry.Level == LogLevel.Warning));
    }

    private sealed class RecordingFeature(List<(string System, long Tick, TimeSpan Duration)> recorded) : Feature
    {
        public override string UseCall => "UseRecording()";

        protected override void Start(GameContext game)
        {
            game.Authority.Add(new RecordingSystem(recorded, "A"));
            game.Authority.Add(new RecordingSystem(recorded, "B"));
        }
    }

    private sealed class RecordingSystem(List<(string System, long Tick, TimeSpan Duration)> recorded, string name) : ITickSystem
    {
        public void Tick(in TickContext tick) => recorded.Add((name, tick.Tick, tick.Duration));
    }
}
