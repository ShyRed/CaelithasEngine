using CaelithasEngine.Core.Actions;
using CaelithasEngine.Platform;

namespace CaelithasEngine.UI.Tests;

// Credits from the notices folder the build copies beside this test, as beside a game, and the kit's Credits Screen.
[Collection(SerialTests.Name)]
public sealed class CreditsTests
{
    public enum Device
    {
        Gamepad,
        Keyboard,
        Mouse,
    }

    [Fact]
    public void Credits_FromTheBuildOutput_ListEngineCodeAssetsAndUnnamedPackagesWithTheirTexts()
    {
        var credits = Credits.Load();
        var titles = credits.Entries.Select(entry => entry.Title).ToArray();

        // The engine first, BRUTAL's notice and code (License 2.1 and 2.3), third-party code in the packages, an Asset
        // from the Provenance manifest, and a test-only package no manifest names, under its id.
        Assert.Equal("CaelithasEngine", titles[0]);
        Assert.StartsWith("BRUTAL game development framework is Copyright (c) 2024 Ahwoo Limited.", credits.Notice, StringComparison.Ordinal);
        Assert.Subset(titles.ToHashSet(), new HashSet<string> {"BRUTAL", "SDL and the code compiled into it", "Dear ImGui, ImPlot and stb", "AgX tonemapping (Godot Engine, three.js, Allen Pestaluky)", "Noto Sans Regular", "Castle.Core" });
        Assert.All(credits.Entries, entry =>
        {
            Assert.NotEmpty(entry.Files);
            Assert.NotEmpty(entry.ReadTexts());
        });
        Assert.Contains(credits.Entries, entry => entry.Title == "Noto Sans Regular" && entry.Licence == "OFL-1.1"
            && entry.ReadTexts().Contains("SIL OPEN FONT LICENSE Version 1.1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Device.Gamepad)]
    [InlineData(Device.Keyboard)]
    [InlineData(Device.Mouse)]
    public void CreditsScreen_ConfirmOnAnEntry_ShowsItsTextsToScrollToTheEnd(Device device)
    {
        using var host = new UiTestHost();
        host.Platform.ConnectPad(PadType.Xbox360);
        host.Ui.Show(new CreditsScreen(Credits.Load()));
        host.RunFrames(2);
        var opener = host.Ui.FocusedControl;

        if (device == Device.Gamepad)
        {
            host.Tap(PadButton.South);
        }
        else
        {
            host.Tap(Key.Enter);
        }

        var text = host.Control(ControlKind.LongText);
        Assert.Equal(text.Id, host.Ui.FocusedControl);
        Assert.False(host.Ui.LongTextAtEnd, "The engine's licence fits without scrolling; the test needs a longer first entry.");
        if (device == Device.Mouse)
        {
            host.Platform.MoveMouse(host.Window, (text.Min + text.Max) / 2f);
        }

        for (var i = 0; i < host.Ui.LongTextLineCount && !host.Ui.LongTextAtEnd; i++)
        {
            switch (device)
            {
                case Device.Gamepad:
                    host.Tap(PadButton.DPadDown);
                    break;
                case Device.Keyboard:
                    host.Tap(Key.PageDown);
                    break;
                default:
                    host.Platform.Wheel(new(0f, -1f));
                    host.RunFrames(2);
                    break;
            }
        }

        Assert.True(host.Ui.LongTextAtEnd, $"{device} input never scrolled the text to its end.");
        Assert.True(device != Device.Mouse || host.Ui.HoveredControl == text.Id, "The pointer is on the text but it is not hovered.");
        Assert.Equal(text.Id, host.Ui.FocusedControl);
        Allocations.AssertNone(host.RunFrame);

        // A mouse-only player leaves with the Back button.
        switch (device)
        {
            case Device.Gamepad:
                host.Tap(PadButton.East);
                break;
            case Device.Keyboard:
                host.Tap(Key.Escape);
                break;
            default:
                var back = host.Control(ControlKind.Button);
                host.Click((back.Min + back.Max) / 2f);
                break;
        }

        // The mouse's focus follows the pointer, so only pad and keys land back on the opener.
        Assert.IsType<CreditsScreen>(host.Ui.Current);
        Assert.True(device == Device.Mouse || host.Ui.FocusedControl == opener, "Focus did not return to the opener.");
        Assert.Empty(host.Recorder.Problems);
    }
}
