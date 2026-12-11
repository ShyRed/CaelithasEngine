using CaelithasEngine.Core.Settings;

namespace CaelithasEngine.Testing;

/// <summary>An <see cref="ISettingsStore"/> that keeps the settings file in memory, so tests touch no filesystem.</summary>
/// <example>
/// <code>
/// var store = new InMemorySettingsStore { Text = """{ "AudioSettings": { "MasterVolume": 0.5 } }""" };
/// var builder = EngineApp.CreateBuilder([]);
/// builder.SettingsStore = store;
/// </code>
/// </example>
public sealed class InMemorySettingsStore : ISettingsStore
{
    /// <summary>The file's content, or <see langword="null"/> when there is no file. Tests set it to stage a file and read it to check a save.</summary>
    public string? Text { get; set; }

    /// <summary>When set, every read, write and delete throws it, as a locked or read-only file would.</summary>
    public IOException? Failure { get; set; }

    /// <inheritdoc/>
    public string Description => "in-memory settings";

    /// <inheritdoc/>
    public string? Read() => Failure is null ? Text : throw Failure;

    /// <inheritdoc/>
    public void Write(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        Text = Failure is null ? json : throw Failure;
    }

    /// <inheritdoc/>
    public void Delete() => Text = Failure is null ? null : throw Failure;
}
