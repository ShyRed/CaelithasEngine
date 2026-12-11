using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Settings;

/// <summary>The app's settings: records with defaults in code, and one JSON file that holds only what differs.</summary>
/// <remarks>
/// <para>
/// A Feature takes its <see cref="SettingsSection{T}"/> in <c>Start</c> and keeps it. Loading never throws: a missing,
/// unreadable or invalid file gives the defaults, and a section whose JSON doesn't fit its record gives that section's
/// defaults. Each failure logs one message. Saving writes only the differences from the defaults and deletes the
/// file when there are none, so a new default in a later version reaches every player who never changed that value.
/// </para>
/// <para>
/// Sections of the file that no code asked for are kept as they were, so one file can serve a client and a server.
/// Properties a record doesn't know are dropped when that section is saved. Not thread safe: the thread that builds
/// the app owns the settings, and others get immutable values.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var audio = game.Settings.Section(GameJson.Default.AudioSettings);
/// audio.Value = audio.Value with { MasterVolume = 0.5f };
/// game.Settings.Save();
/// </code>
/// </example>
public sealed partial class AppSettings
{
    private static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private readonly ISettingsStore? _store;
    private readonly ILogger _logger;
    private readonly Dictionary<string, ISettingsSection> _sections = [];
    private readonly JsonObject _root;

    /// <summary>Loads the settings file from <paramref name="store"/>.</summary>
    /// <param name="store">Where the file lives, or <see langword="null"/> to keep settings in memory only.</param>
    /// <param name="logger">Receives one message for each problem with the file.</param>
    public AppSettings(ISettingsStore? store, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        _logger = logger;
        _root = store is null ? [] : Load(store);
    }

    /// <summary>Gets the settings record that has <paramref name="name"/> in the file, loaded over its defaults.</summary>
    /// <typeparam name="T">A record with a parameterless constructor and its defaults in property initialisers.</typeparam>
    /// <param name="typeInfo">From the game's source-generated <see cref="JsonSerializerContext"/>. It must not skip default values.</param>
    /// <param name="name">The key in the file. Defaults to the type's name; changing it renames the section for every player.</param>
    /// <returns>The same section on every call with the same name.</returns>
    /// <exception cref="ArgumentException">The context skips default or null values, or the name belongs to another type.</exception>
    public SettingsSection<T> Section<T>(JsonTypeInfo<T> typeInfo, string? name = null)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        name ??= typeof(T).Name;
        if (typeInfo.Options.DefaultIgnoreCondition != JsonIgnoreCondition.Never)
        {
            throw new ArgumentException(
                $"The JSON context for {typeof(T).Name} sets DefaultIgnoreCondition to {typeInfo.Options.DefaultIgnoreCondition}. " +
                "Settings compare against their defaults themselves, so remove that option from its [JsonSourceGenerationOptions].",
                nameof(typeInfo));
        }

        if (_sections.TryGetValue(name, out var existing))
        {
            return existing as SettingsSection<T> ?? throw new ArgumentException(
                $"The settings section '{name}' belongs to another type. Give {typeof(T).Name} its own name.", nameof(name));
        }

        var section = new SettingsSection<T>(name, typeInfo, ReadSection(name, typeInfo));
        _sections.Add(name, section);
        return section;
    }

    /// <summary>Writes every section's differences from its defaults, or deletes the file when nothing differs.</summary>
    /// <returns><see langword="false"/> when there is no file to write or writing failed, which is logged.</returns>
    public bool Save()
    {
        if (_store is null)
        {
            return false;
        }

        foreach (var (name, section) in _sections)
        {
            if (section.Overrides() is { } overrides)
            {
                _root[name] = overrides;
            }
            else
            {
                _root.Remove(name);
            }
        }

        try
        {
            if (_root.Count == 0)
            {
                _store.Delete();
            }
            else
            {
                _store.Write(ToText(_root));
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(_logger, exception, _store.Description);
            return false;
        }
    }

    private JsonObject Load(ISettingsStore store)
    {
        string? text;
        try
        {
            text = store.Read();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogUnusable(_logger, exception, store.Description, exception.Message);
            return [];
        }

        if (text is null)
        {
            LogMissing(_logger, store.Description);
            return [];
        }

        try
        {
            return JsonNode.Parse(text, nodeOptions: null, ReadOptions) as JsonObject
                ?? Unusable(store, "its top level is not a JSON object");
        }
        catch (JsonException exception)
        {
            LogUnusable(_logger, exception, store.Description, exception.Message);
            return [];
        }
    }

    private JsonObject Unusable(ISettingsStore store, string reason)
    {
        LogUnusable(_logger, null, store.Description, reason);
        return [];
    }

    private T ReadSection<T>(string name, JsonTypeInfo<T> typeInfo)
        where T : class, new()
    {
        if (_root[name] is not { } node)
        {
            return new T();
        }

        try
        {
            return node.Deserialize(typeInfo) ?? new T();
        }
        catch (JsonException exception)
        {
            LogSectionInvalid(_logger, exception, name, _store?.Description ?? string.Empty, exception.Message);
            return new T();
        }
    }

    private static string ToText(JsonObject root)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            root.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    [LoggerMessage(1, LogLevel.Information, "No settings file at {Store}; using defaults")]
    private static partial void LogMissing(ILogger logger, string store);

    [LoggerMessage(2, LogLevel.Warning, "Settings file {Store} can't be used ({Reason}); using defaults")]
    private static partial void LogUnusable(ILogger logger, Exception? exception, string store, string reason);

    [LoggerMessage(3, LogLevel.Warning, "Settings section {Section} in {Store} is invalid ({Reason}); using its defaults")]
    private static partial void LogSectionInvalid(ILogger logger, Exception exception, string section, string store, string reason);

    [LoggerMessage(4, LogLevel.Warning, "Settings could not be saved to {Store}")]
    private static partial void LogSaveFailed(ILogger logger, Exception exception, string store);
}
