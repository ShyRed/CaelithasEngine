using Arch.Core;
using CaelithasEngine.Universe.Rails;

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
