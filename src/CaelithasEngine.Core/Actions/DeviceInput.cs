using System.Diagnostics.CodeAnalysis;

namespace CaelithasEngine.Core.Actions;

/// <summary>What kind of device input a <see cref="DeviceInput"/> is.</summary>
public enum DeviceInputKind : byte
{
    /// <summary>No input: an empty Binding part.</summary>
    None,

    /// <summary>A <see cref="Actions.Key"/>.</summary>
    Key,

    /// <summary>A <see cref="Actions.MouseButton"/>.</summary>
    MouseButton,

    /// <summary>Mouse movement in pixels this Frame, x right and y down.</summary>
    MouseMotion,

    /// <summary>Wheel movement in notches this Frame, x right and y away from the player.</summary>
    MouseWheel,

    /// <summary>A <see cref="Actions.PadButton"/>.</summary>
    PadButton,

    /// <summary>A <see cref="Actions.PadAxis"/>: a stick direction or a trigger.</summary>
    PadAxis,

    /// <summary>A whole <see cref="Actions.PadStick"/>.</summary>
    PadStick,
}

/// <summary>One physical input of a device: a key, a button, a trigger, a stick, mouse motion or the wheel.</summary>
/// <remarks>
/// Converts implicitly from <see cref="Actions.Key"/>, <see cref="Actions.MouseButton"/>, <see cref="Actions.PadButton"/>
/// and <see cref="Actions.PadAxis"/>. It is stored in settings as text such as <c>Key/W</c> or <c>PadAxis/LeftTrigger</c>.
/// </remarks>
/// <example>
/// <code>
/// DeviceInput jump = Key.Space;
/// var look = DeviceInput.RightStick;
/// </code>
/// </example>
public readonly record struct DeviceInput
{
    private DeviceInput(DeviceInputKind kind, byte code)
    {
        Kind = kind;
        Code = code;
    }

    /// <summary>Mouse movement as a 2D input, in pixels per Frame.</summary>
    public static DeviceInput MouseMotion { get; } = new(DeviceInputKind.MouseMotion, 0);

    /// <summary>The mouse wheel as a 2D input, in notches per Frame.</summary>
    public static DeviceInput MouseWheel { get; } = new(DeviceInputKind.MouseWheel, 0);

    /// <summary>The left stick as a 2D input.</summary>
    public static DeviceInput LeftStick { get; } = new(DeviceInputKind.PadStick, (byte)PadStick.Left);

    /// <summary>The right stick as a 2D input.</summary>
    public static DeviceInput RightStick { get; } = new(DeviceInputKind.PadStick, (byte)PadStick.Right);

    /// <summary>What kind of input this is.</summary>
    public DeviceInputKind Kind { get; }

    /// <summary>The key, button, axis or stick within <see cref="Kind"/>, as its enum value.</summary>
    public byte Code { get; }

    /// <summary>The device family whose Bindings may use this input.</summary>
    public DeviceFamily Family => Kind is DeviceInputKind.PadButton or DeviceInputKind.PadAxis or DeviceInputKind.PadStick
        ? DeviceFamily.Gamepad
        : DeviceFamily.KeyboardMouse;

    /// <summary>Whether this input has two dimensions: a stick, mouse motion or the wheel.</summary>
    public bool Is2D => Kind is DeviceInputKind.PadStick or DeviceInputKind.MouseMotion or DeviceInputKind.MouseWheel;

    /// <summary>Whether the kind and code name a defined input; casts such as <c>(Key)200</c> do not.</summary>
    internal bool IsValid => Kind switch
    {
        DeviceInputKind.Key => Code is > (byte)Actions.Key.None and <= (byte)Actions.Key.MetaRight,
        DeviceInputKind.MouseButton => Code <= (byte)Actions.MouseButton.Forward,
        DeviceInputKind.MouseMotion or DeviceInputKind.MouseWheel => Code == 0,
        DeviceInputKind.PadButton => Code <= (byte)Actions.PadButton.DPadLeft,
        DeviceInputKind.PadAxis => Code <= (byte)Actions.PadAxis.RightTrigger,
        DeviceInputKind.PadStick => Code <= (byte)PadStick.Right,
        _ => false,
    };

    /// <summary>The input for a key.</summary>
    public static implicit operator DeviceInput(Key key) => new(DeviceInputKind.Key, (byte)key);

    /// <summary>The input for a mouse button.</summary>
    public static implicit operator DeviceInput(MouseButton button) => new(DeviceInputKind.MouseButton, (byte)button);

    /// <summary>The input for a gamepad button.</summary>
    public static implicit operator DeviceInput(PadButton button) => new(DeviceInputKind.PadButton, (byte)button);

    /// <summary>The input for a stick direction or trigger.</summary>
    public static implicit operator DeviceInput(PadAxis axis) => new(DeviceInputKind.PadAxis, (byte)axis);

    /// <summary>The input for a key.</summary>
    public static DeviceInput FromKey(Key key) => key;

    /// <summary>The input for a mouse button.</summary>
    public static DeviceInput FromMouseButton(MouseButton button) => button;

    /// <summary>The input for a gamepad button.</summary>
    public static DeviceInput FromPadButton(PadButton button) => button;

    /// <summary>The input for a stick direction or trigger.</summary>
    public static DeviceInput FromPadAxis(PadAxis axis) => axis;

    /// <summary>Reads the text <see cref="ToString"/> writes, such as <c>Key/W</c>.</summary>
    /// <returns><see langword="false"/> for text that names no input, such as one from a newer engine version.</returns>
    public static bool TryParse([NotNullWhen(true)] string? text, out DeviceInput input)
    {
        input = default;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var slash = text.IndexOf('/', StringComparison.Ordinal);
        var kindText = slash < 0 ? text.AsSpan() : text.AsSpan(0, slash);
        var codeText = slash < 0 ? [] : text.AsSpan(slash + 1);
        if (!Enum.TryParse(kindText, out DeviceInputKind kind) || int.TryParse(kindText, out _))
        {
            return false;
        }

        switch (kind)
        {
            case DeviceInputKind.MouseMotion when slash < 0:
                input = MouseMotion;
                return true;
            case DeviceInputKind.MouseWheel when slash < 0:
                input = MouseWheel;
                return true;
            case DeviceInputKind.Key when TryCode(codeText, out Key key) && key != Actions.Key.None:
                input = key;
                return true;
            case DeviceInputKind.MouseButton when TryCode(codeText, out MouseButton button):
                input = button;
                return true;
            case DeviceInputKind.PadButton when TryCode(codeText, out PadButton button):
                input = button;
                return true;
            case DeviceInputKind.PadAxis when TryCode(codeText, out PadAxis axis):
                input = axis;
                return true;
            case DeviceInputKind.PadStick when TryCode(codeText, out PadStick stick):
                input = new DeviceInput(DeviceInputKind.PadStick, (byte)stick);
                return true;
            default:
                return false;
        }
    }

    /// <summary>The input as settings text: <c>Key/W</c>, <c>PadStick/Left</c>, <c>MouseMotion</c>.</summary>
    public override string ToString() => Kind switch
    {
        DeviceInputKind.Key => "Key/" + ((Key)Code).ToString(),
        DeviceInputKind.MouseButton => "MouseButton/" + ((MouseButton)Code).ToString(),
        DeviceInputKind.PadButton => "PadButton/" + ((PadButton)Code).ToString(),
        DeviceInputKind.PadAxis => "PadAxis/" + ((PadAxis)Code).ToString(),
        DeviceInputKind.PadStick => "PadStick/" + ((PadStick)Code).ToString(),
        DeviceInputKind.MouseMotion => "MouseMotion",
        DeviceInputKind.MouseWheel => "MouseWheel",
        _ => "None",
    };

    // Enum.TryParse also accepts numbers and undefined values; settings text must name a defined member.
    private static bool TryCode<TEnum>(ReadOnlySpan<char> text, out TEnum value)
        where TEnum : struct, Enum =>
        Enum.TryParse(text, out value) && !int.TryParse(text, out _) && Enum.IsDefined(value);
}
