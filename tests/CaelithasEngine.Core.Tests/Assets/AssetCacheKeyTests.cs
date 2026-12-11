using CaelithasEngine.Core.Assets;
using CsCheck;

namespace CaelithasEngine.Core.Tests.Assets;

public sealed class AssetCacheKeyTests
{
    // Golden: a key names a file on players' disks, so a change here orphans every cache. Change it only on purpose,
    // with a new key format version in AssetCacheKeyBuilder. The expected hash was computed apart, in Python, from the
    // documented layout: each input is a kind byte, a little-endian int64 length or value, then its bytes.
    [Fact]
    public void Build_KnownInputs_GivesTheGoldenKey()
    {
        using var builder = new AssetCacheKeyBuilder(AssetCacheSection.Shaders, "slang-spirv", producerVersion: 3);
        builder.Add("slang-2026.7").AddBytes("main"u8).Add(42L);

        var key = builder.Build();

        Assert.Equal("shaders/slang-spirv@3/2a133700c7ccb14bc674a0b49387a868", key.ToString());
    }

    // Inputs are length-prefixed and typed, so no two different input lists can share a key by concatenation.
    [Fact]
    public void Build_AnyTwoDifferentInputLists_GiveDifferentKeys()
    {
        var input = Gen.OneOf(
            Gen.String.Select(text => (object)text),
            Gen.Byte.Array[0, 8].Select(bytes => (object)bytes),
            Gen.Long.Select(number => (object)number));
        var inputs = input.List[0, 4];

        Gen.Select(inputs, inputs).Where(pair => !Same(pair.Item1, pair.Item2)).Sample(pair =>
            Assert.NotEqual(Key(pair.Item1), Key(pair.Item2)));
    }

    private static AssetCacheKey Key(List<object> inputs)
    {
        using var builder = new AssetCacheKeyBuilder(AssetCacheSection.Generated, "test", producerVersion: 1);
        foreach (var input in inputs)
        {
            _ = input switch
            {
                string text => builder.Add(text),
                byte[] bytes => builder.AddBytes(bytes),
                _ => builder.Add((long)input),
            };
        }

        return builder.Build();
    }

    private static bool Same(List<object> a, List<object> b) =>
        a.Count == b.Count && a.Zip(b).All(pair => pair.First is byte[] x && pair.Second is byte[] y ? x.AsSpan().SequenceEqual(y) : Equals(pair.First, pair.Second));
}
