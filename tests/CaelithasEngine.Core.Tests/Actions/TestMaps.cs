using CaelithasEngine.Core.Actions;

namespace CaelithasEngine.Core.Tests.Actions;

// A game's Actions, declared the way a game declares them.
public static class OnFoot
{
    public static readonly ActionMap Map = new("OnFoot");
    public static readonly ButtonAction Jump = new(Map, "Jump", Key.Space, PadButton.South);
    public static readonly ButtonAction Sprint = new(Map, "Sprint", Key.ShiftLeft, PadAxis.LeftTrigger);
    public static readonly ButtonAction Pause = new(Map, "Pause", Key.Escape, PadButton.Start);
    public static readonly ButtonAction Interact = new(Map, "Interact", Key.E, PadButton.West);
    public static readonly Axis2DAction Move = new(Map, "Move", Binding.Wasd, Binding.Arrows, DeviceInput.LeftStick);
    public static readonly Axis2DAction Look = new(Map, "Look", DeviceInput.MouseMotion, DeviceInput.RightStick);
}

public static class Vehicle
{
    public static readonly ActionMap Map = new("Vehicle");
    public static readonly ButtonAction Exit = new(Map, "Exit", Key.E, PadButton.West);
    public static readonly AxisAction Throttle = new(Map, "Throttle", Binding.Composite(Key.S, Key.W), Binding.Composite(PadAxis.LeftTrigger, PadAxis.RightTrigger));
}

public static class Menu
{
    public static readonly ActionMap Map = new("Menu", MapBlocking.All);
    public static readonly ButtonAction Confirm = new(Map, "Confirm", Key.Enter, Key.Space, PadButton.South);
    public static readonly ButtonAction Back = new(Map, "Back", Key.Escape, PadButton.East);
    public static readonly ButtonAction Up = new(Map, "Up", Key.Up, Key.W, PadButton.DPadUp, PadAxis.LeftStickUp) { Repeats = true };
    public static readonly ButtonAction Down = new(Map, "Down", Key.Down, Key.S, PadButton.DPadDown, PadAxis.LeftStickDown) { Repeats = true };
}

/// <summary>Drives a <see cref="PlayerInput"/> Frame by Frame with fake time, as the Frame loop would.</summary>
internal sealed class Frames(PlayerInput input)
{
    public static readonly TimeSpan Length = TimeSpan.FromMilliseconds(10);

    public PlayerInput Input { get; } = input;

    public TimeSpan Now { get; private set; }

    public static Frames Start(params ActionMap[] stack)
    {
        var input = new PlayerInput(OnFoot.Map, Vehicle.Map, Menu.Map);
        foreach (var map in stack)
        {
            input.Push(map);
        }

        return new Frames(input);
    }

    public Frames Next(params DeviceEvent[] events)
    {
        Now += Length;
        Input.Update(events, Now);
        return this;
    }

    public Frames Wait(TimeSpan time)
    {
        var end = Now + time;
        while (Now + Length <= end)
        {
            Next();
        }

        return this;
    }

    // Pressed, Held, Released as one string, such as "P H -", so a theory row reads as a timeline.
    public string Read(ButtonAction action) =>
        $"{(Input.Pressed(action) ? "P" : "-")}{(Input.Held(action) ? "H" : "-")}{(Input.Released(action) ? "R" : "-")}";
}
