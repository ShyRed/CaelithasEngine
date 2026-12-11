using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Rendering.Shaders;

// Reads shader files from the Asset sources, first match wins, the way Slang and the cache key both see them: paths
// with '/' and no '.' or '..' segments, and "\r\n" read as "\n", so a checkout's line endings never change a key or the
// SPIR-V. A source that throws (a locked file, a name that matches only by ignoring case) fails the read with a problem
// instead, so one bad file fails one shader and never a start. Thread safe, as IAssetSource is.
internal sealed class ShaderSources(IAssetSource[] sources)
{
    // False with a null problem when no source has the file; false with a problem when a source failed to read it.
    public bool TryRead(AssetName name, [NotNullWhen(true)] out byte[]? content, out string? problem)
    {
        content = null;
        problem = null;
        foreach (var source in sources)
        {
            try
            {
                if (source.TryRead(name, out var bytes))
                {
                    content = WithLineFeeds(bytes);
                    return true;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problem = $"{source.Description} could not read {name}: {exception.Message}";
                return false;
            }
        }

        return false;
    }

    // A path as Slang asks for it, such as "shaders/lib/../common.slang", as an Asset name; false if it has none.
    public static bool TryName(string path, out AssetName name)
    {
        var segments = new List<string>();
        foreach (var segment in path.Replace('\\', '/').Split('/'))
        {
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    name = default;
                    return false;
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(segment);
        }

        return AssetName.TryParse(string.Join('/', segments), out name);
    }

    private static byte[] WithLineFeeds(byte[] bytes)
    {
        var first = bytes.AsSpan().IndexOf((byte)'\r');
        if (first < 0)
        {
            return bytes;
        }

        var result = new byte[bytes.Length];
        bytes.AsSpan(0, first).CopyTo(result);
        var length = first;
        for (var i = first; i < bytes.Length; i++)
        {
            if (bytes[i] == '\r' && i + 1 < bytes.Length && bytes[i + 1] == '\n')
            {
                continue;
            }

            result[length++] = bytes[i];
        }

        return result[..length];
    }
}
