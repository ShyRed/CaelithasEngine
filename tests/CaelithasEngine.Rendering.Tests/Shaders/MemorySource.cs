using System.Diagnostics.CodeAnalysis;
using System.Text;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Rendering.Tests.Shaders;

// Shader sources in memory, so a test can edit an include between runs. Thread safe: the compiler reads on workers.
internal sealed class MemorySource : IAssetSource
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public string Description => "memory";

    public int Reads { get; private set; }

    public string this[string name]
    {
        set
        {
            lock (_files)
            {
                _files[name] = Encoding.UTF8.GetBytes(value);
            }
        }
    }

    public bool TryRead(AssetName name, [NotNullWhen(true)] out byte[]? bytes)
    {
        lock (_files)
        {
            Reads++;
            return _files.TryGetValue(name.Value, out bytes);
        }
    }

    public IEnumerable<AssetName> List()
    {
        lock (_files)
        {
            return [.. _files.Keys.Select(AssetName.Parse)];
        }
    }
}
