using System.Text.Json.Serialization;

namespace CaelithasEngine.UI;

/// <summary>The player's UI settings, read from the settings file's <c>UiSettings</c> section.</summary>
/// <remarks>
/// <c>UseImGui()</c> applies them to <c>game.Ui</c> at start, and the kit writes every change of <see cref="Ui.Skin"/>,
/// <see cref="Ui.Scale"/>, <see cref="Ui.SwapConfirmAndBack"/>, <see cref="Ui.ReducedMotion"/> and
/// <see cref="Ui.PadGlyphs"/> back into the section, so a Settings Screen only sets them and calls
/// <c>game.Settings.Save()</c>. Like every section, only values that differ from these defaults reach the file.
/// </remarks>
public sealed record UiSettings
{
    /// <summary>The <see cref="UI.Skin.Name"/> of the player's Skin, one of <see cref="UiOptions.Skins"/>; empty for the first.</summary>
    public string Skin { get; init; } = "";

    /// <summary>The UI scale, 0.75 to 2. Default: 1.</summary>
    public float Scale { get; init; } = 1f;

    /// <summary>Whether the pad's East button confirms and South goes back.</summary>
    public bool SwapConfirmAndBack { get; init; }

    /// <summary>Whether the player asked for less motion.</summary>
    public bool ReducedMotion { get; init; }

    /// <summary>The pad Glyphs the player chose, or null to follow the pad's type.</summary>
    public GlyphFamily? PadGlyphs { get; init; }
}

// Source-generated JSON, so the settings stay trim and AOT safe.
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(UiSettings))]
internal sealed partial class UiSettingsJson : JsonSerializerContext;
