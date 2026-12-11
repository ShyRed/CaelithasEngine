using Brutal.Numerics;

namespace CaelithasEngine.Core.Actions;

/// <summary>What a <see cref="DeviceEvent"/> reports.</summary>
public enum DeviceEventKind : byte
{
    /// <summary>A key, button, stick or trigger has a new value, or the mouse or wheel moved.</summary>
    InputChanged,

    /// <summary>A gamepad went away: its inputs return to rest.</summary>
    PadDisconnected,

    /// <summary>The game's window lost focus: every held input is released.</summary>
    FocusLost,
}

/// <summary>One change a device reported during a Frame. <c>Platform</c> produces them, <see cref="PlayerInput.Update"/> reads them.</summary>
/// <remarks>
/// A plain value: the fake platform, scripted input and replays make the same ones as the real adapter. Sticks are
/// normalised to x right and y up, each in -1..1; triggers to 0..1. Keys and buttons report 1 down and 0 up, and a
/// repeated "down" from the operating system's key repeat changes nothing. Up to <see cref="PlayerInput.MaxPads"/> pads.
/// </remarks>
/// <example>
/// <code>
/// ReadOnlySpan&lt;DeviceEvent&gt; frame = [DeviceEvent.KeyDown(Key.Space), DeviceEvent.PadStickMoved(0, PadStick.Left, new float2(0, 1))];
/// input.Update(frame, now);
/// </code>
/// </example>
public readonly record struct DeviceEvent
{
    private DeviceEvent(DeviceEventKind kind, DeviceInput input, int pad, float2 value)
    {
        if ((uint)pad >= PlayerInput.MaxPads)
        {
            throw new ArgumentOutOfRangeException(nameof(pad), pad, $"Pads are numbered 0 to {PlayerInput.MaxPads - 1}.");
        }

        Kind = kind;
        Input = input;
        Pad = (byte)pad;
        Value = value;
    }

    /// <summary>What happened.</summary>
    public DeviceEventKind Kind { get; }

    /// <summary>The input that changed, for <see cref="DeviceEventKind.InputChanged"/>.</summary>
    public DeviceInput Input { get; }

    /// <summary>The gamepad's number for gamepad events, otherwise 0.</summary>
    public byte Pad { get; }

    /// <summary>The input's new value; for mouse motion and the wheel, how far it moved. One-dimensional values are in x.</summary>
    public float2 Value { get; }

    /// <summary>A key went down.</summary>
    public static DeviceEvent KeyDown(Key key) => Changed(key, 0, 1);

    /// <summary>A key came up.</summary>
    public static DeviceEvent KeyUp(Key key) => Changed(key, 0, 0);

    /// <summary>A mouse button went down.</summary>
    public static DeviceEvent MouseButtonDown(MouseButton button) => Changed(button, 0, 1);

    /// <summary>A mouse button came up.</summary>
    public static DeviceEvent MouseButtonUp(MouseButton button) => Changed(button, 0, 0);

    /// <summary>The mouse moved by <paramref name="delta"/> pixels, x right and y down.</summary>
    public static DeviceEvent MouseMoved(float2 delta) => new(DeviceEventKind.InputChanged, DeviceInput.MouseMotion, 0, delta);

    /// <summary>The wheel moved by <paramref name="delta"/> notches, y away from the player.</summary>
    public static DeviceEvent WheelScrolled(float2 delta) => new(DeviceEventKind.InputChanged, DeviceInput.MouseWheel, 0, delta);

    /// <summary>A button of gamepad <paramref name="pad"/> went down.</summary>
    public static DeviceEvent PadButtonDown(int pad, PadButton button) => Changed(button, pad, 1);

    /// <summary>A button of gamepad <paramref name="pad"/> came up.</summary>
    public static DeviceEvent PadButtonUp(int pad, PadButton button) => Changed(button, pad, 0);

    /// <summary>A stick of gamepad <paramref name="pad"/> is now at <paramref name="position"/>: x right, y up, each in -1..1.</summary>
    public static DeviceEvent PadStickMoved(int pad, PadStick stick, float2 position) => new(
        DeviceEventKind.InputChanged,
        stick == PadStick.Left ? DeviceInput.LeftStick : DeviceInput.RightStick,
        pad,
        position);

    /// <summary>A trigger of gamepad <paramref name="pad"/> is now at <paramref name="value"/>, from 0 at rest to 1.</summary>
    /// <param name="pad">The gamepad's number.</param>
    /// <param name="trigger"><see cref="PadAxis.LeftTrigger"/> or <see cref="PadAxis.RightTrigger"/>.</param>
    /// <param name="value">How far the trigger is pulled.</param>
    public static DeviceEvent PadTriggerMoved(int pad, PadAxis trigger, float value) =>
        trigger is PadAxis.LeftTrigger or PadAxis.RightTrigger
            ? Changed(trigger, pad, value)
            : throw new ArgumentOutOfRangeException(nameof(trigger), trigger, "Report sticks with PadStickMoved; only triggers move alone.");

    /// <summary>Gamepad <paramref name="pad"/> went away.</summary>
    public static DeviceEvent PadDisconnected(int pad) => new(DeviceEventKind.PadDisconnected, default, pad, default);

    /// <summary>The window lost focus.</summary>
    public static DeviceEvent FocusLost() => new(DeviceEventKind.FocusLost, default, 0, default);

    private static DeviceEvent Changed(DeviceInput input, int pad, float value) =>
        new(DeviceEventKind.InputChanged, input, pad, new float2(value, 0));
}
