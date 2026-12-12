namespace CaelithasEngine.Core.Settings;

/// <summary>An <see cref="ISettingsStore"/> that keeps the settings in one file on disk.</summary>
/// <remarks>A save writes a temporary file beside it and moves it over the old one, so a crash never leaves half a file.</remarks>
/// <example>
/// <code>
/// var store = new FileSettingsStore("settings.json"); // relative paths start in the working directory
/// </code>
/// </example>
/// <param name="path">The file's path. Missing folders are created on the first save.</param>
public sealed class FileSettingsStore(string path) : ISettingsStore
{
    private readonly string _path = Path.GetFullPath(path);

    /// <inheritdoc/>
    public string Description => _path;

    /// <summary>The usual settings file for a game: <c>%APPDATA%\Game\settings.json</c> on Windows, <c>$XDG_CONFIG_HOME/game/settings.json</c> on Linux.</summary>
    /// <param name="gameName">The game's folder name, such as its product name.</param>
    /// <example>
    /// <code>
    /// builder.SettingsFile(FileSettingsStore.DefaultPath("Caelithas Kingdoms"));
    /// </code>
    /// </example>
    public static string DefaultPath(string gameName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameName);
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), gameName, "settings.json");
        }

        // XDG Base Directory: a relative $XDG_CONFIG_HOME is invalid and must be ignored.
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrEmpty(configHome) || !Path.IsPathRooted(configHome))
        {
            configHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }

        return Path.Combine(configHome, gameName.ToLowerInvariant(), "settings.json");
    }

    /// <inheritdoc/>
    public string? Read()
    {
        try
        {
            return File.ReadAllText(_path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public void Write(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var folder = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, _path, overwrite: true);
    }

    /// <inheritdoc/>
    public void Delete() => File.Delete(_path);
}
