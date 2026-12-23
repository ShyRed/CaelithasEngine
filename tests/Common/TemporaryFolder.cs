namespace CaelithasEngine.Tests.Common;

/// <summary>A new, empty folder under the system's temporary folder, deleted with everything in it on dispose.</summary>
/// <remarks>Tests of filesystem edges use one each, so parallel tests never share files.</remarks>
public sealed class TemporaryFolder : IDisposable
{
    private readonly List<string> _gpuCaches = [];

    public TemporaryFolder() => Directory.CreateDirectory(Path);

    /// <summary>The folder's full path.</summary>
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "caelithas-tests", Guid.NewGuid().ToString("N"));

    /// <summary>A path inside the folder.</summary>
    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    /// <summary>An Asset Cache folder inside this one for a test that starts a Renderer: empty but for the shaders earlier tests of this process compiled.</summary>
    /// <remarks>
    /// Dispose the host before this folder, which then keeps what the test compiled for the next one. A test of a cold
    /// start, or of the Asset Cache or the pipeline cache itself, uses <see cref="Combine"/> instead.
    /// </remarks>
    public string GpuCache(string name = "cache")
    {
        var cache = Combine(name);
        SharedShaders.CopyTo(cache);
        _gpuCaches.Add(cache);
        return cache;
    }

    public void Dispose()
    {
        try
        {
            foreach (var cache in _gpuCaches)
            {
                SharedShaders.CollectFrom(cache);
            }

            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A file still open elsewhere; the system cleans its temporary folder.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
