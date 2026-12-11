using Arch.Core;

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
