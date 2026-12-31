using System.Text.Json.Serialization;
using CaelithasEngine.Rendering.Views;

namespace CaelithasKingdoms.Game;

/// <summary>How the player looks around, read from the <c>KingdomsControls</c> section of the settings file.</summary>
public sealed record KingdomsControls
{
    /// <summary>The narrowest and widest field of view, in degrees from bottom to top.</summary>
    public const float LeastFieldOfView = 50, MostFieldOfView = 90;

    /// <summary>The field of view until the player sets one, and that of every Scripted Run, in degrees from bottom to top.</summary>
    public const float DefaultFieldOfView = 65;

    /// <summary>How fast the mouse turns, against <see cref="LookSettings.MouseDegreesPerPixel"/>'s default.</summary>
    public float MouseSpeed { get; init; } = 1;

    /// <summary>How fast a stick or the arrow keys turn, against a quarter turn a second.</summary>
    public float StickSpeed { get; init; } = 1;

    /// <summary>Whether moving the mouse away looks down.</summary>
    public bool IsMouseInverted { get; init; }

    /// <summary>Whether pushing the stick up looks down.</summary>
    public bool IsStickInverted { get; init; }

    /// <summary>The field of view in degrees, from bottom to top.</summary>
    public float FieldOfViewDegrees { get; init; } = DefaultFieldOfView;

    /// <summary>Whether the camera stands behind the player instead of at their eyes. Off until the player's figure walks and runs as a person does.</summary>
    public bool IsCameraBehind { get; init; }

    /// <summary>How far behind the player the camera stands, in metres.</summary>
    public float CameraDistance { get; init; } = 3.5f;

    /// <summary>These settings as an Eye Camera takes them. Allocates.</summary>
    public LookSettings ToLook() => new()
    {
        MouseDegreesPerPixel = new LookSettings().MouseDegreesPerPixel * Within(MouseSpeed, 0.1f, 10, 1),
        TurnDegreesPerSecond = 90 * Within(StickSpeed, 0.1f, 10, 1),
        PitchDegreesPerSecond = 60 * Within(StickSpeed, 0.1f, 10, 1),
        IsMouseInverted = IsMouseInverted,
        IsStickInverted = IsStickInverted,
    };

    // The settings file is the player's to edit. fallback: for what is no number.
    internal static float Within(float value, float least, float most, float fallback) => float.IsNaN(value) ? fallback : Math.Clamp(value, least, most);
}

// Source-generated JSON, so the settings stay trim and AOT safe.
[JsonSerializable(typeof(KingdomsControls))]
internal sealed partial class KingdomsControlsJson : JsonSerializerContext;
