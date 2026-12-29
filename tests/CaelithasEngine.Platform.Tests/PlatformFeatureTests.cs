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

    // A Scripted Run hears its own steps alone: while somebody types, clicks and takes the focus away, its held key stays
    // down and its window counts as focused. --input live brings the machine's devices back, a lost focus included, and
    // --input scripted keeps them out of an app without steps. An app started plainly reads them as ever. The platform knows
    // it as soon as it has started, before a later Feature opens the window, which must not take the focus then.
    [Theory]
    [InlineData("--hold Key/W --wait 5 --quit", true, false, true)]
    [InlineData("--input live --hold Key/W --wait 5 --quit", false, true, false)]
    [InlineData("--input scripted", false, false, true)]
    [InlineData("", false, true, false)]
    public void UsePlatform_ScriptedRun_HearsOnlyItsOwnSteps(string commandLine, bool walks, bool confirmed, bool focused)
    {
        var platform = new FakePlatform();
        using var host = TestHost.Start(builder => builder.UseClient(Menu.Map).UsePlatform(platform), commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var isDeafAtStart = platform.IsDeaf;
        var window = host.Game.Platform.CreateWindow(new WindowOptions { Title = "test" });
        host.Client.Input.Push(Menu.Map);
        host.RunFrame(Step);

        platform.Focus(window, focused: false);
        platform.KeyDown(Key.Enter);
        host.RunFrame(Step);

        Assert.Equal((!confirmed, !confirmed), (isDeafAtStart, platform.IsDeaf));
        Assert.Equal((walks, confirmed, focused), (host.Client.Input.Held(Menu.Walk), host.Client.Input.Held(Menu.Confirm), window.IsFocused));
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
        public static readonly ButtonAction Walk = new(Map, "Walk", Key.W);
    }
}
