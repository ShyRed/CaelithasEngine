using System.Text.Json.Serialization;

namespace CaelithasEngine.Core.Actions;

/// <summary>A player's rebinds and Toggles: only what differs from the defaults in code. Store it as an <c>AppSettings</c> section.</summary>
/// <remarks>
/// Each entry names a slot and the whole Binding it holds, so a later change of a default never changes a player's
/// rebind. An entry with Binding <c>None</c> unbinds the slot, which differs from having no entry.
/// </remarks>
/// <example>
/// <code>
/// var section = game.Settings.Section(ActionsJson.Default.ActionSettings);
/// input.ApplySettings(section.Value);
/// </code>
/// </example>
public sealed record ActionSettings
{
    /// <summary>The format version this engine writes. Settings with a higher one, from a newer build, are ignored.</summary>
    public const int CurrentVersion = 1;

    /// <summary>The format version of these settings.</summary>
    public int Version { get; init; } = CurrentVersion;

    /// <summary>The slots whose Binding differs from the default.</summary>
    public IReadOnlyList<BindingOverride> Bindings { get; init; } = [];

    /// <summary>The <c>Map/Action</c> names of button Actions with Toggle on.</summary>
    public IReadOnlyList<string> Toggles { get; init; } = [];
}

/// <summary>One rebound slot in <see cref="ActionSettings"/>.</summary>
public sealed record BindingOverride
{
    /// <summary>The Action as <c>Map/Action</c>.</summary>
    public string Action { get; init; } = string.Empty;

    /// <summary>The device family of the slot.</summary>
    public DeviceFamily Family { get; init; }

    /// <summary>The slot within the family.</summary>
    public int Slot { get; init; }

    /// <summary>The Binding as text, such as <c>Key/Q</c>, <c>Key/W Key/S Key/A Key/D</c> or <c>None</c>.</summary>
    public string Binding { get; init; } = "None";

    /// <summary>The Binding's own axis chain, or <see langword="null"/> for the default.</summary>
    public AxisChain? Chain { get; init; }
}

/// <summary>Source-generated JSON for <see cref="ActionSettings"/>, for <c>AppSettings.Section</c>.</summary>
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(ActionSettings))]
public sealed partial class ActionsJson : JsonSerializerContext;
