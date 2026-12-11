namespace CaelithasEngine.Core.Actions;

/// <summary>The link from a device input, or a composite of up to four, to an Action, with its <see cref="AxisChain"/>.</summary>
/// <remarks>
/// <para>
/// A Binding is one input (<c>Key.Space</c>, <c>DeviceInput.LeftStick</c>), two opposite 1D inputs for a signed axis,
/// or four for a 2D axis such as WASD. All parts belong to one <see cref="DeviceFamily"/>. Keys are physical positions.
/// </para>
/// <para>
/// Without a <see cref="Chain"/> the default for its inputs applies: <see cref="AxisChain.Stick"/> for anything on a
/// stick, <see cref="AxisChain.Trigger"/> for triggers, <see cref="AxisChain.Raw"/> for mouse motion and the wheel,
/// otherwise <see cref="AxisChain.Digital"/>. <c>default(Binding)</c> is <see cref="None"/>: an empty slot.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// Binding jump = Key.Space;
/// var move = Binding.Wasd;
/// var throttle = Binding.Composite(PadAxis.LeftTrigger, PadAxis.RightTrigger);
/// </code>
/// </example>
public readonly record struct Binding
{
    /// <summary>Binds one input.</summary>
    /// <exception cref="ArgumentException"><paramref name="input"/> is empty.</exception>
    public Binding(DeviceInput input)
    {
        if (input.Kind == DeviceInputKind.None || (input.Kind == DeviceInputKind.Key && input.Code == (byte)Key.None))
        {
            throw new ArgumentException("A Binding needs an input. Use Binding.None for an empty slot.", nameof(input));
        }

        First = input;
        Parts = 1;
    }

    private Binding(DeviceInput first, DeviceInput second, DeviceInput third, DeviceInput fourth, int parts)
    {
        First = first;
        Second = second;
        Third = third;
        Fourth = fourth;
        Parts = (byte)parts;
    }

    /// <summary>No input: an unbound slot.</summary>
    public static Binding None => default;

    /// <summary>W, S, A, D as a 2D axis.</summary>
    public static Binding Wasd { get; } = Composite(Key.W, Key.S, Key.A, Key.D);

    /// <summary>The arrow keys as a 2D axis.</summary>
    public static Binding Arrows { get; } = Composite(Key.Up, Key.Down, Key.Left, Key.Right);

    /// <summary>How many inputs this Binding has: 0 (none), 1, 2 (a signed axis) or 4 (a 2D axis).</summary>
    public byte Parts { get; }

    /// <summary>The single input, or the negative half of a pair, or "up" of a 2D composite.</summary>
    public DeviceInput First { get; }

    /// <summary>The positive half of a pair, or "down" of a 2D composite.</summary>
    public DeviceInput Second { get; }

    /// <summary>"Left" of a 2D composite.</summary>
    public DeviceInput Third { get; }

    /// <summary>"Right" of a 2D composite.</summary>
    public DeviceInput Fourth { get; }

    /// <summary>The axis chain, or <see langword="null"/> for the default of its inputs.</summary>
    public AxisChain? Chain { get; init; }

    /// <summary>Whether this is an unbound slot.</summary>
    public bool IsEmpty => Parts == 0;

    /// <summary>The device family of its inputs.</summary>
    public DeviceFamily Family => First.Family;

    /// <summary>The axis chain in effect: <see cref="Chain"/>, or the default for its inputs.</summary>
    public AxisChain EffectiveChain => Chain ?? DefaultChain();

    /// <summary>Binds a key.</summary>
    public static implicit operator Binding(Key key) => new(key);

    /// <summary>Binds a mouse button.</summary>
    public static implicit operator Binding(MouseButton button) => new(button);

    /// <summary>Binds a gamepad button.</summary>
    public static implicit operator Binding(PadButton button) => new(button);

    /// <summary>Binds a stick direction or trigger.</summary>
    public static implicit operator Binding(PadAxis axis) => new(axis);

    /// <summary>Binds any input.</summary>
    public static implicit operator Binding(DeviceInput input) => new(input);

    /// <summary>Binds a key.</summary>
    public static Binding FromKey(Key key) => key;

    /// <summary>Binds a mouse button.</summary>
    public static Binding FromMouseButton(MouseButton button) => button;

    /// <summary>Binds a gamepad button.</summary>
    public static Binding FromPadButton(PadButton button) => button;

    /// <summary>Binds a stick direction or trigger.</summary>
    public static Binding FromPadAxis(PadAxis axis) => axis;

    /// <summary>Binds any input.</summary>
    public static Binding FromDeviceInput(DeviceInput input) => input;

    /// <summary>A signed 1D axis: <paramref name="positive"/> minus <paramref name="negative"/>.</summary>
    /// <exception cref="ArgumentException">A part is empty or 2D, or the parts mix device families.</exception>
    public static Binding Composite(DeviceInput negative, DeviceInput positive)
    {
        CheckPart(negative, negative, nameof(negative));
        CheckPart(positive, negative, nameof(positive));
        return new Binding(negative, positive, default, default, 2);
    }

    /// <summary>A 2D axis from four 1D inputs, y up and x right.</summary>
    /// <exception cref="ArgumentException">A part is empty or 2D, or the parts mix device families.</exception>
    public static Binding Composite(DeviceInput up, DeviceInput down, DeviceInput left, DeviceInput right)
    {
        CheckPart(up, up, nameof(up));
        CheckPart(down, up, nameof(down));
        CheckPart(left, up, nameof(left));
        CheckPart(right, up, nameof(right));
        return new Binding(up, down, left, right, 4);
    }

    /// <summary>The input of part <paramref name="index"/>, from 0 to <see cref="Parts"/> - 1.</summary>
    public DeviceInput Part(int index) => index switch
    {
        0 when Parts > 0 => First,
        1 when Parts > 1 => Second,
        2 when Parts > 2 => Third,
        3 when Parts > 3 => Fourth,
        _ => throw new ArgumentOutOfRangeException(nameof(index), index, $"This Binding has {Parts} parts."),
    };

    /// <summary>Whether any input of this Binding is, or is part of, an input of <paramref name="other"/>.</summary>
    public bool Overlaps(Binding other)
    {
        for (var i = 0; i < Parts; i++)
        {
            for (var j = 0; j < other.Parts; j++)
            {
                if (Overlap(Part(i), other.Part(j)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Reads the text <see cref="ToString"/> writes: <c>None</c>, or one, two or four inputs separated by spaces.</summary>
    /// <returns><see langword="false"/> for text that names no valid Binding. The chain is not part of the text.</returns>
    public static bool TryParse(string? text, out Binding binding)
    {
        binding = default;
        if (text is null)
        {
            return false;
        }

        if (text == "None")
        {
            return true;
        }

        var parts = text.Split(' ');
        Span<DeviceInput> inputs = stackalloc DeviceInput[4];
        if (parts.Length is not (1 or 2 or 4))
        {
            return false;
        }

        for (var i = 0; i < parts.Length; i++)
        {
            if (!DeviceInput.TryParse(parts[i], out inputs[i]))
            {
                return false;
            }
        }

        try
        {
            binding = parts.Length switch
            {
                1 => new Binding(inputs[0]),
                2 => Composite(inputs[0], inputs[1]),
                _ => Composite(inputs[0], inputs[1], inputs[2], inputs[3]),
            };
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The Binding as settings text, such as <c>Key/W Key/S Key/A Key/D</c>.</summary>
    public override string ToString() => Parts switch
    {
        0 => "None",
        1 => First.ToString(),
        2 => First + " " + Second,
        _ => First + " " + Second + " " + Third + " " + Fourth,
    };

    private static bool Overlap(DeviceInput a, DeviceInput b)
    {
        if (a == b)
        {
            return true;
        }

        return StickOf(a) is { } stickA && StickOf(b) == stickA;
    }

    // The stick a stick input or stick direction belongs to.
    internal static PadStick? StickOf(DeviceInput input) => input.Kind switch
    {
        DeviceInputKind.PadStick => (PadStick)input.Code,
        DeviceInputKind.PadAxis when input.Code <= (byte)PadAxis.LeftStickRight => PadStick.Left,
        DeviceInputKind.PadAxis when input.Code <= (byte)PadAxis.RightStickRight => PadStick.Right,
        _ => null,
    };

    private static void CheckPart(DeviceInput part, DeviceInput first, string parameterName)
    {
        if (part.Kind == DeviceInputKind.None || (part.Kind == DeviceInputKind.Key && part.Code == (byte)Key.None) || part.Is2D)
        {
            throw new ArgumentException($"A composite takes 1D inputs such as keys, buttons, stick directions or triggers, not {part}.", parameterName);
        }

        if (part.Family != first.Family)
        {
            throw new ArgumentException($"A composite's inputs share one device family; {part} is not {first.Family}.", parameterName);
        }
    }

    private AxisChain DefaultChain()
    {
        var chain = AxisChain.Digital;
        for (var i = 0; i < Parts; i++)
        {
            var part = Part(i);
            if (StickOf(part) is not null)
            {
                return AxisChain.Stick;
            }

            if (part.Kind == DeviceInputKind.PadAxis)
            {
                chain = AxisChain.Trigger;
            }
            else if (part.Kind is DeviceInputKind.MouseMotion or DeviceInputKind.MouseWheel)
            {
                return AxisChain.Raw;
            }
        }

        return chain;
    }
}
