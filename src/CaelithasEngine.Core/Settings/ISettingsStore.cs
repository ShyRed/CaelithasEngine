namespace CaelithasEngine.Core.Settings;

/// <summary>Where the settings file lives: the seam between <see cref="AppSettings"/> and the filesystem.</summary>
/// <remarks>
/// <see cref="FileSettingsStore"/> is the real adapter, and <c>InMemorySettingsStore</c> in <c>CaelithasEngine.Testing</c>
/// stands in for tests. An implementation throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>
/// when it can't read or write; <see cref="AppSettings"/> logs that and carries on with defaults.
/// </remarks>
public interface ISettingsStore
{
    /// <summary>Names the file in log messages, such as its path.</summary>
    string Description { get; }

    /// <summary>Reads the whole settings file, or returns <see langword="null"/> when there is none.</summary>
    string? Read();

    /// <summary>Replaces the settings file with <paramref name="json"/>, creating it if needed.</summary>
    void Write(string json);

    /// <summary>Removes the settings file. Does nothing when there is none.</summary>
    void Delete();
}
