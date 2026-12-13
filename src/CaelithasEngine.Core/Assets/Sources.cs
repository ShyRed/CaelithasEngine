using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace CaelithasEngine.Core.Assets;

/// <summary>Where Asset bytes come from: a folder, a Pack or a package's embedded resources.</summary>
/// <remarks>
/// <see cref="AssetLibrary"/> asks its sources in order and takes the first that has the name, so an earlier source
/// overrides a later one. Called on Streaming workers, so an implementation must be thread safe. It may throw
/// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>; the library logs that as a failed load.
/// </remarks>
public interface IAssetSource
{
    /// <summary>Names the source in log messages, such as its folder.</summary>
    string Description { get; }

    /// <summary>Reads the whole Asset, or returns false when this source doesn't have it.</summary>
    bool TryRead(AssetName name, [NotNullWhen(true)] out byte[]? bytes);

    /// <summary>Every Asset this source has, in no particular order.</summary>
    IEnumerable<AssetName> List();

    /// <summary>Opens the Asset for reads a range at a time, or returns false when this source doesn't have it.</summary>
    /// <remarks>By default reads the whole Asset with <see cref="TryRead"/>. A <see cref="PackSource"/> reads a stored entry from its mapped file instead.</remarks>
    bool TryOpen(AssetName name, [NotNullWhen(true)] out AssetReader? reader)
    {
        reader = TryRead(name, out var bytes) ? new MemoryAssetReader(bytes) : null;
        return reader is not null;
    }
}

/// <summary>An <see cref="IAssetSource"/> over a folder of loose files: <c>props/barrel.glb</c> is <c>folder/props/barrel.glb</c>.</summary>
/// <remarks>
/// The development source, and the way a game overrides engine Assets. A missing folder is an empty source. Names match
/// file paths exactly on every OS, so a file that differs only in capitals fails on Windows as it would on Linux.
/// </remarks>
/// <example>
/// <code>
/// var assets = new LooseFileSource(Path.Combine(AppContext.BaseDirectory, "assets"));
/// </code>
/// </example>
/// <param name="folder">The folder; relative paths start in the working directory.</param>
public sealed class LooseFileSource(string folder) : IAssetSource
{
    private readonly string _folder = Path.GetFullPath(folder);

    /// <inheritdoc/>
    public string Description => _folder;

    /// <inheritdoc/>
    /// <exception cref="InvalidDataException">
    /// On Windows, the file exists only under other capitals, such as <c>Props/Barrel.glb</c> for <c>props/barrel.glb</c>.
    /// Linux would not find it, so the load fails on every OS and the warning names the file to rename.
    /// </exception>
    public bool TryRead(AssetName name, [NotNullWhen(true)] out byte[]? bytes)
    {
        try
        {
            var path = Path.Combine(_folder, name.Value);
            bytes = File.ReadAllBytes(path);
            if (!OperatingSystem.IsLinux() && StoredName(name) is { } stored && stored != name.Value)
            {
                throw new InvalidDataException(
                    $"'{name}' matches the file '{stored}' only by ignoring case, which Linux won't. Rename the file to '{name}'.");
            }

            return true;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            bytes = null;
            return false;
        }
    }

    // The path as the folder stores it, segment by segment, on a filesystem that ignores case.
    private string? StoredName(AssetName name)
    {
        var current = new DirectoryInfo(_folder);
        var stored = new List<string>();
        foreach (var segment in name.Value.Split('/'))
        {
            var entry = current.EnumerateFileSystemInfos(segment).FirstOrDefault();
            if (entry is null)
            {
                return null;
            }

            stored.Add(entry.Name);
            current = new DirectoryInfo(entry.FullName);
        }

        return string.Join('/', stored);
    }

    /// <inheritdoc/>
    /// <remarks>Files whose path is not a valid <see cref="AssetName"/>, such as ones with capitals, are left out.</remarks>
    public IEnumerable<AssetName> List()
    {
        if (!Directory.Exists(_folder))
        {
            yield break;
        }

        foreach (var path in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
        {
            if (AssetName.TryParse(Path.GetRelativePath(_folder, path).Replace('\\', '/'), out var name))
            {
                yield return name;
            }
        }
    }
}

/// <summary>An <see cref="IAssetSource"/> over an assembly's embedded resources named <c>assets/</c> plus an Asset name.</summary>
/// <remarks>
/// How engine packages ship their Assets, such as the default font: the bytes travel inside the assembly through
/// build, publish, single file and NativeAOT. Embed them with
/// <c>&lt;EmbeddedResource Include="assets/**" LogicalName="assets/%(RecursiveDir)%(Filename)%(Extension)" /&gt;</c>.
/// </remarks>
/// <example>
/// <code>
/// game.Assets.AddSource(new EmbeddedAssetSource(typeof(UIFeature).Assembly));
/// </code>
/// </example>
public sealed class EmbeddedAssetSource : IAssetSource
{
    private const string Prefix = "assets/";

    private readonly Assembly _assembly;
    private readonly Dictionary<string, string> _resources = new(StringComparer.Ordinal);

    /// <summary>Lists the Assets embedded in <paramref name="assembly"/>.</summary>
    public EmbeddedAssetSource(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        _assembly = assembly;
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            // MSBuild's %(RecursiveDir) uses '\' on Windows.
            var path = resource.Replace('\\', '/');
            if (path.StartsWith(Prefix, StringComparison.Ordinal) && AssetName.TryParse(path[Prefix.Length..], out var name))
            {
                _resources[name.Value] = resource;
            }
        }
    }

    /// <inheritdoc/>
    public string Description => $"resources of {_assembly.GetName().Name}";

    /// <inheritdoc/>
    public bool TryRead(AssetName name, [NotNullWhen(true)] out byte[]? bytes)
    {
        bytes = null;
        if (!_resources.TryGetValue(name.Value, out var resource))
        {
            return false;
        }

        using var stream = _assembly.GetManifestResourceStream(resource);
        if (stream is null)
        {
            return false;
        }

        bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return true;
    }

    /// <inheritdoc/>
    public IEnumerable<AssetName> List()
    {
        foreach (var name in _resources.Keys)
        {
            yield return AssetName.Parse(name);
        }
    }
}
