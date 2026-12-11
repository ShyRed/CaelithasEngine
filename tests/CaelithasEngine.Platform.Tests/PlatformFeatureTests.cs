using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Hosting;

namespace CaelithasEngine.Platform.Tests;

// Serial: a built app routes BRUTAL's process-wide LogSystem.
[Collection(SerialTests.Name)]
public sealed class PlatformFeatureTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    [Fact]
    public void UsePlatform_DeviceInputReachesActionsEachFrame_AndClosingTheWindowStopsTheApp()
    {
        var platform = new FakePlatform();
        using var host = TestHost.Start(builder => builder.UseClient(Menu.Map).UsePlatform(platform));
        var window = host.Game.Platform.CreateWindow(new WindowOptions { Title = "test" });
        host.Client.Input.Push(Menu.Map);

        platform.ConnectPad(PadType.PS5);
        platform.PadButton(0, PadButton.South, down: true);
        host.RunFrame(Step);
        var confirmed = host.Client.Input.Pressed(Menu.Confirm);
        platform.RequestClose(window);
        host.RunFrame(Step);

        Assert.True(confirmed);
        Assert.Equal((PadType.PS5, true), (platform.Pad(0).Type, host.Game.Stopping.IsCancellationRequested));
    }

    [Fact]
    public void Build_PlatformWithoutClient_FailsNamingUseClient()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => TestHost.Start(builder => builder.UsePlatform(new FakePlatform())));

        Assert.Contains("UsePlatform() needs UseClient(...)", failure.Message, StringComparison.Ordinal);
    }

    private static class Menu
    {
        public static readonly ActionMap Map = new("Menu", MapBlocking.All);
        public static readonly ButtonAction Confirm = new(Map, "Confirm", Key.Enter, PadButton.South);
    }
}
