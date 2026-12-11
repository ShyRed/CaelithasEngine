namespace CaelithasEngine.Core.Actions;

/// <summary>A gamepad button, named by position in the Xbox layout that SDL and GLFW map every pad to.</summary>
/// <remarks>Face buttons are positional: <see cref="South"/> is A on Xbox, Cross on PlayStation and B on Switch.</remarks>
public enum PadButton : byte
{
    /// <summary>The bottom face button.</summary>
    South,

    /// <summary>The right face button.</summary>
    East,

    /// <summary>The left face button.</summary>
    West,

    /// <summary>The top face button.</summary>
    North,

    /// <summary>The left bumper.</summary>
    LeftShoulder,

    /// <summary>The right bumper.</summary>
    RightShoulder,

    /// <summary>The left centre button (View, Share, Minus).</summary>
    Back,

    /// <summary>The right centre button (Menu, Options, Plus).</summary>
    Start,

    /// <summary>The logo button. The system usually owns it, so rebinding never takes it.</summary>
    Guide,

    /// <summary>Pressing the left stick.</summary>
    LeftStick,

    /// <summary>Pressing the right stick.</summary>
    RightStick,

    /// <summary>D-pad up.</summary>
    DPadUp,

    /// <summary>D-pad right.</summary>
    DPadRight,

    /// <summary>D-pad down.</summary>
    DPadDown,

    /// <summary>D-pad left.</summary>
    DPadLeft,
}

/// <summary>One direction of a stick, or a trigger: a gamepad input that reads from 0 at rest to 1 at full travel.</summary>
/// <remarks>Bind two directions with <see cref="Binding.Composite(DeviceInput, DeviceInput)"/> for a signed axis.</remarks>
public enum PadAxis : byte
{
    /// <summary>The left stick pushed up.</summary>
    LeftStickUp,

    /// <summary>The left stick pushed down.</summary>
    LeftStickDown,

    /// <summary>The left stick pushed left.</summary>
    LeftStickLeft,

    /// <summary>The left stick pushed right.</summary>
    LeftStickRight,

    /// <summary>The right stick pushed up.</summary>
    RightStickUp,

    /// <summary>The right stick pushed down.</summary>
    RightStickDown,

    /// <summary>The right stick pushed left.</summary>
    RightStickLeft,

    /// <summary>The right stick pushed right.</summary>
    RightStickRight,

    /// <summary>The left trigger.</summary>
    LeftTrigger,

    /// <summary>The right trigger.</summary>
    RightTrigger,
}

/// <summary>A gamepad stick as a whole: a 2D input with x to the right and y up.</summary>
public enum PadStick : byte
{
    /// <summary>The left stick.</summary>
    Left,

    /// <summary>The right stick.</summary>
    Right,
}

/// <summary>A mouse button.</summary>
public enum MouseButton : byte
{
    /// <summary>The primary button.</summary>
    Left,

    /// <summary>The secondary button.</summary>
    Right,

    /// <summary>The wheel button.</summary>
    Middle,

    /// <summary>The first side button, usually "back".</summary>
    Back,

    /// <summary>The second side button, usually "forward".</summary>
    Forward,
}

/// <summary>A kind of device that Bindings are kept for. Each Action has its own Bindings per family.</summary>
public enum DeviceFamily : byte
{
    /// <summary>A keyboard and mouse, used together.</summary>
    KeyboardMouse,

    /// <summary>Any gamepad.</summary>
    Gamepad,
}
