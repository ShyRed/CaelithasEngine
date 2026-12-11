using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace CaelithasEngine.Core.Settings;

/// <summary>One settings record and the key it has in the file. Get it from <see cref="AppSettings.Section{T}"/>.</summary>
/// <typeparam name="T">The settings record, with defaults in code.</typeparam>
public sealed class SettingsSection<T> : ISettingsSection
    where T : class, new()
{
    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly JsonObject _defaults;
    private T _value;

    internal SettingsSection(string name, JsonTypeInfo<T> typeInfo, T value)
    {
        Name = name;
        _typeInfo = typeInfo;
        _value = value;
        _defaults = Serialize(new T());
    }

    /// <summary>The key of this section in the settings file.</summary>
    public string Name { get; }

    /// <summary>The current settings. Change them with <c>section.Value = section.Value with { … }</c>, then call <see cref="AppSettings.Save"/>.</summary>
    public T Value
    {
        get => _value;
        set => _value = value ?? throw new ArgumentNullException(nameof(value));
    }

    // Only what differs from the defaults, as JSON; null when nothing does.
    JsonObject? ISettingsSection.Overrides() => Difference(Serialize(_value), _defaults);

    private JsonObject Serialize(T value) =>
        System.Text.Json.JsonSerializer.SerializeToNode(value, _typeInfo) as JsonObject
        ?? throw new InvalidOperationException(
            $"{typeof(T).Name} doesn't serialise to a JSON object. A settings section is a record with properties.");

    // The properties of `current` that differ from `baseline`, recursing into nested objects. A property `current` leaves
    // out (a null the context skips) but the baseline has is written as null, so loading it restores the absence.
    private static JsonObject? Difference(JsonObject current, JsonObject baseline)
    {
        var changes = new JsonObject();
        foreach (var (key, value) in current)
        {
            if (baseline.TryGetPropertyValue(key, out var original) && value is JsonObject nested && original is JsonObject nestedBaseline)
            {
                if (Difference(nested, nestedBaseline) is { } nestedChanges)
                {
                    changes[key] = nestedChanges;
                }
            }
            else if (!baseline.TryGetPropertyValue(key, out original) || !JsonNode.DeepEquals(value, original))
            {
                changes[key] = value?.DeepClone();
            }
        }

        foreach (var (key, _) in baseline)
        {
            if (!current.ContainsKey(key))
            {
                changes[key] = null;
            }
        }

        return changes.Count == 0 ? null : changes;
    }
}

/// <summary>What <see cref="AppSettings"/> needs from a section, without knowing its type.</summary>
internal interface ISettingsSection
{
    string Name { get; }

    JsonObject? Overrides();
}
