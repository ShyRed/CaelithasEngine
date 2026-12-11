using System.Text.Json.Nodes;
using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Core.Tests.Actions;

public sealed class RebindingTests
{
    public static TheoryData<string, DeviceFamily, DeviceEvent[][], ListenState, string> Listens() => new()
    {
        {
            "the key that opened the prompt is held: ignored until released",
            DeviceFamily.KeyboardMouse,
            [[DeviceEvent.KeyDown(Key.Q)], [DeviceEvent.KeyUp(Key.Q)], [DeviceEvent.KeyDown(Key.Q)]],
            ListenState.Heard, "Key/Q"
        },
        {
            "a stick past 0.5 is heard as its direction; a nudge and the other family are not",
            DeviceFamily.Gamepad,
            [[DeviceEvent.PadStickMoved(0, PadStick.Right, new float2(0.4f, 0)), DeviceEvent.KeyDown(Key.A)], [DeviceEvent.PadStickMoved(2, PadStick.Right, new float2(-0.7f, 0.2f))]],
            ListenState.Heard, "PadAxis/RightStickLeft"
        },
        {
            "of several inputs in one Frame the largest wins",
            DeviceFamily.Gamepad,
            [[DeviceEvent.PadTriggerMoved(0, PadAxis.LeftTrigger, 0.6f), DeviceEvent.PadButtonDown(0, PadButton.North)]],
            ListenState.Heard, "PadButton/North"
        },
        {
            "Escape cancels",
            DeviceFamily.Gamepad,
            [[DeviceEvent.KeyDown(Key.Escape)]],
            ListenState.Cancelled, "None"
        },
        {
            "reserved inputs and mouse motion are never heard; it gives up after the timeout",
            DeviceFamily.KeyboardMouse,
            [[DeviceEvent.KeyDown(Key.MetaLeft), DeviceEvent.MouseMoved(new float2(50, 0))], .. Enumerable.Repeat<DeviceEvent[]>([], 1000)],
            ListenState.TimedOut, "None"
        },
    };

    [Theory]
    [MemberData(nameof(Listens))]
    public void Listen_FramesOfInput_HearsOrCancelsByTheListenRules(string rule, DeviceFamily family, DeviceEvent[][] frames, ListenState expected, string heard)
    {
        var driver = Frames.Start(Menu.Map);
        driver.Next(DeviceEvent.KeyDown(Key.Q));
        driver.Input.Listen(family);

        foreach (var frame in frames)
        {
            driver.Next(frame);
            Assert.False(driver.Input.Pressed(Menu.Confirm) || driver.Input.Pressed(Menu.Back), rule);
        }

        Assert.Equal((expected, heard), (driver.Input.ListenState, driver.Input.Heard.ToString()));
    }

    [Fact]
    public void Rebind_HeardInput_TakesTheSlotAndFiresOnlyAfterItsNextPress()
    {
        var frames = Frames.Start(OnFoot.Map);
        var slot = new BindingSlot(OnFoot.Jump, DeviceFamily.KeyboardMouse, 0);
        frames.Input.Listen(DeviceFamily.KeyboardMouse);
        frames.Next(DeviceEvent.KeyDown(Key.J));

        frames.Input.Rebind(slot, frames.Input.Heard);
        frames.Input.StopListening();
        var stillHeld = frames.Next().Read(OnFoot.Jump);
        var oldKey = frames.Next(DeviceEvent.KeyDown(Key.Space)).Read(OnFoot.Jump);
        var newKey = frames.Next(DeviceEvent.KeyUp(Key.J)).Next(DeviceEvent.KeyDown(Key.J)).Read(OnFoot.Jump);

        Assert.Equal((Binding)Key.J, frames.Input.BindingAt(slot));
        Assert.Equal(("---", "---", "PH-"), (stillHeld, oldKey, newKey));
    }

    [Theory]
    [InlineData("Key/E", "OnFoot/Interact")]
    [InlineData("Key/F", "")]
    [InlineData("PadAxis/LeftStickDown", "OnFoot/Move")]
    public void FindConflict_InputUsedInTheSameMap_NamesThatSlotButNotOtherMaps(string input, string expected)
    {
        var player = new PlayerInput(OnFoot.Map, Vehicle.Map);
        Assert.True(Binding.TryParse(input, out var binding));

        var conflict = player.FindConflict(new BindingSlot(OnFoot.Jump, binding.Family, 0), binding);

        Assert.Equal(expected, conflict?.Action.ToString() ?? string.Empty);
    }

    [Fact]
    public void ToSettings_RebindsAndTogglesSavedThroughAppSettings_LoadBackAndDefaultsWriteNothing()
    {
        var store = new InMemorySettingsStore();
        var player = new PlayerInput(OnFoot.Map, Vehicle.Map);
        var jump = new BindingSlot(OnFoot.Jump, DeviceFamily.KeyboardMouse, 0);
        var interact = new BindingSlot(OnFoot.Interact, DeviceFamily.Gamepad, 0);
        var look = new BindingSlot(OnFoot.Look, DeviceFamily.Gamepad, 0);
        var lookInverted = new Binding(DeviceInput.RightStick) { Chain = AxisChain.Stick with { InvertY = true, Curve = ResponseCurve.Squared } };
        player.Rebind(jump, Key.J);
        player.Rebind(interact, Binding.None);
        player.Rebind(look, lookInverted);
        player.SetToggle(OnFoot.Sprint, true);

        Save(store, player.ToSettings());
        var saved = JsonNode.Parse(store.Text!)!["ActionSettings"]!;
        var loaded = new PlayerInput(OnFoot.Map, Vehicle.Map);
        loaded.ApplySettings(Load(store));
        var restored = (loaded.BindingAt(jump), loaded.BindingAt(interact), loaded.BindingAt(look), loaded.IsToggle(OnFoot.Sprint));
        loaded.ResetBindings();
        loaded.SetToggle(OnFoot.Sprint, false);
        Save(store, loaded.ToSettings());

        Assert.Equal(((Binding)Key.J, Binding.None, lookInverted, true), restored);
        Assert.Equal((3, 1), (saved["Bindings"]!.AsArray().Count, saved["Toggles"]!.AsArray().Count));
        Assert.Null(store.Text);
    }

    [Theory]
    [InlineData("""{ "Bindings": [{ "Action": "OnFoot/Fly", "Family": "KeyboardMouse", "Slot": 0, "Binding": "Key/F" }] }""")]
    [InlineData("""{ "Bindings": [{ "Action": "OnFoot/Jump", "Family": "KeyboardMouse", "Slot": 4, "Binding": "Key/F" }] }""")]
    [InlineData("""{ "Bindings": [{ "Action": "OnFoot/Jump", "Family": "KeyboardMouse", "Slot": 0, "Binding": "PadButton/North" }] }""")]
    [InlineData("""{ "Bindings": [{ "Action": "OnFoot/Jump", "Family": "KeyboardMouse", "Slot": 0, "Binding": "Key/Hyper" }] }""")]
    [InlineData("""{ "Bindings": [{ "Action": "OnFoot/Jump", "Family": "KeyboardMouse", "Slot": 0, "Binding": "MouseMotion" }] }""")]
    [InlineData("""{ "Bindings": null, "Toggles": null }""")]
    [InlineData("""{ "Bindings": [null, { "Action": null, "Binding": null }], "Toggles": [null] }""")]
    [InlineData("""{ "Version": 2, "Bindings": [{ "Action": "OnFoot/Jump", "Family": "KeyboardMouse", "Slot": 0, "Binding": "Key/F" }] }""")]
    public void ApplySettings_EntryForAnActionOrVersionThatNoLongerFits_IsDroppedAndDefaultsStay(string section)
    {
        var player = new PlayerInput(OnFoot.Map, Vehicle.Map);

        player.ApplySettings(Load(new InMemorySettingsStore { Text = $$"""{ "ActionSettings": {{section}} }""" }));

        Assert.Equal((Binding)Key.Space, player.BindingAt(new BindingSlot(OnFoot.Jump, DeviceFamily.KeyboardMouse, 0)));
        Assert.Empty(player.ToSettings().Bindings);
    }

    private static void Save(InMemorySettingsStore store, ActionSettings value)
    {
        var settings = new AppSettings(store, NullLogger.Instance);
        settings.Section(ActionsJson.Default.ActionSettings).Value = value;
        Assert.True(settings.Save());
    }

    private static ActionSettings Load(InMemorySettingsStore store) =>
        new AppSettings(store, NullLogger.Instance).Section(ActionsJson.Default.ActionSettings).Value;
}
