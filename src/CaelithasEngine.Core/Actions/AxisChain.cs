using Brutal.Numerics;

namespace CaelithasEngine.Core.Actions;

/// <summary>How an axis value grows with input past the dead zone.</summary>
public enum ResponseCurve : byte
{
    /// <summary>Output follows input.</summary>
    Linear,

    /// <summary>Output is input squared: finer control near rest.</summary>
    Squared,

    /// <summary>Output is input cubed: finest control near rest.</summary>
    Cubic,
}

/// <summary>The fixed steps a Binding's value goes through: dead zone, response curve, scale, invert.</summary>
/// <remarks>
/// <para>
/// Inputs below <see cref="DeadZone"/> read 0, inputs past <see cref="OuterZone"/> read 1, and the range between is
/// rescaled to 0..1, so there is no jump at the edge. 2D inputs use the length (a radial zone, direction kept);
/// 1D inputs the absolute value. The magnitude never exceeds 1 before <see cref="Scale"/>.
/// </para>
/// <para>
/// An <see cref="OuterZone"/> of 0 means the input has no fixed range (mouse motion, the wheel): no zone, curve or
/// clamp, only scale and invert, and never scaled by frame time.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var look = new Binding(DeviceInput.RightStick) { Chain = AxisChain.Stick with { Curve = ResponseCurve.Squared, InvertY = true } };
/// </code>
/// </example>
/// <param name="DeadZone">Input magnitude that still reads 0, from 0 up to <see cref="OuterZone"/>.</param>
/// <param name="OuterZone">Input magnitude that already reads 1, up to 1; 0 for inputs with no fixed range.</param>
/// <param name="Curve">The response curve.</param>
/// <param name="Scale">Multiplies the output; the sensitivity setting.</param>
public readonly record struct AxisChain(float DeadZone, float OuterZone, ResponseCurve Curve = ResponseCurve.Linear, float Scale = 1f)
{
    /// <summary>Sticks and their directions: dead zone 0.2, outer zone 0.95.</summary>
    public static AxisChain Stick { get; } = new(0.2f, 0.95f);

    /// <summary>Triggers: dead zone 0.1, outer zone 0.95.</summary>
    public static AxisChain Trigger { get; } = new(0.1f, 0.95f);

    /// <summary>Keys and buttons: no dead zone, clamped to 1, so WASD diagonals have length 1.</summary>
    public static AxisChain Digital { get; } = new(0f, 1f);

    /// <summary>Mouse motion and the wheel: the raw value.</summary>
    public static AxisChain Raw { get; } = new(0f, 0f);

    /// <summary>Negates a 1D value, or x of a 2D value.</summary>
    public bool InvertX { get; init; }

    /// <summary>Negates y of a 2D value.</summary>
    public bool InvertY { get; init; }

    /// <summary>Runs the chain on a 1D value: dead zones, curve, scale, then invert.</summary>
    /// <remarks>Bindings run it for Actions; adapters that read raw device input, such as the Dear ImGui backend, reuse it so dead zones live in one place.</remarks>
    public float Apply(float value)
    {
        var magnitude = Magnitude(MathF.Abs(value));
        var output = MathF.CopySign(magnitude, value) * Scale;
        return InvertX ? -output : output;
    }

    /// <summary>Runs the chain on a 2D value, radially: dead zones and curve on its length, then scale and invert.</summary>
    public float2 Apply(float2 value)
    {
        // In double, so tiny values don't square to zero and lose their direction.
        var length = Math.Sqrt(((double)value.X * value.X) + ((double)value.Y * value.Y));
        var factor = length > 0d ? Magnitude((float)length) / length * Scale : 0d;
        var x = (float)(value.X * factor);
        var y = (float)(value.Y * factor);
        return new float2(InvertX ? -x : x, InvertY ? -y : y);
    }

    /// <summary>Throws when the zones or scale make no sense.</summary>
    internal void Validate(string parameterName)
    {
        var ranged = OuterZone > 0f;
        if (!(OuterZone is >= 0f and <= 1f) || !(DeadZone >= 0f) || (ranged ? DeadZone >= OuterZone : DeadZone != 0f))
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                this,
                "An axis chain needs 0 <= DeadZone < OuterZone <= 1, or both 0 for inputs with no fixed range such as mouse motion.");
        }

        if (!float.IsFinite(Scale) || !Enum.IsDefined(Curve))
        {
            throw new ArgumentOutOfRangeException(parameterName, this, "An axis chain needs a finite Scale and a defined Curve.");
        }
    }

    private float Magnitude(float magnitude)
    {
        if (OuterZone <= 0f)
        {
            return magnitude;
        }

        if (magnitude <= DeadZone)
        {
            return 0f;
        }

        var t = MathF.Min(1f, (magnitude - DeadZone) / (OuterZone - DeadZone));
        return Curve switch
        {
            ResponseCurve.Squared => t * t,
            ResponseCurve.Cubic => t * t * t,
            _ => t,
        };
    }
}
