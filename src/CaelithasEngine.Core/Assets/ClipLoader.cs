using System.Numerics;

namespace CaelithasEngine.Core.Assets;

// Loads cooked movements. Until one is there, and for good where there is none, a handle has a body that stands still at rest: ask IsReady before fitting it to a body.
internal sealed class ClipLoader : IAssetLoader<ClipFile>
{
    public ClipFile Fallback { get; } = new(["hips"], [Quaternion.Identity, Quaternion.Identity], [default, default], seconds: 1, isLoop: true, hipHeight: 1, [], []);

    public ClipFile Load(AssetName name, ReadOnlySpan<byte> bytes) => ClipFile.TryRead(bytes, out var clip, out var problem) ? clip : throw new InvalidDataException(problem);
}
