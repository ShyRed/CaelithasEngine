using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Core.Tests.Generation;

public sealed class SeedTests
{
    [Fact]
    public void DeriveAndAt_GiveThePinnedSeeds_SoEveryGeneratorKeepsItsOutput()
    {
        using var hash = new GoldenHash();
        foreach (ulong parent in (ulong[])[0, 1, 42, ulong.MaxValue])
        {
            var seed = Seed.From(parent);
            foreach (var key in (string[])["", "trunk", "trunk2", "Ü", "a longer key with spaces and ünïcödé"])
            {
                hash.Add((long)seed.Derive(key).Value);
            }

            for (ulong i = 0; i < 1000; i++)
            {
                hash.Add((long)seed.At(i).Value).Add(seed.At(i).ToUnitDouble()).Add(seed.At(i).ToUnitSingle());
            }
        }

        Assert.Equal("0f7e4ab4fa2855324d050e0a15cd10e2", hash.ToString());
    }

    [Fact]
    public void ChildSeeds_AreDistinctAndEvenlySpread()
    {
        var root = Seed.From(7);
        var byIndex = new HashSet<ulong>();
        var byKey = new HashSet<ulong>();
        var byParent = new HashSet<ulong>();
        double sum = 0;
        const int Count = 100_000;
        for (var i = 0; i < Count; i++)
        {
            var child = root.At((ulong)i);
            byIndex.Add(child.Value);
            byKey.Add(root.Derive("part" + i).Value);
            byParent.Add(Seed.From((ulong)i).Derive("trunk").Value);

            var unit = child.ToUnitDouble();
            Assert.InRange(unit, 0.0, Math.BitDecrement(1.0));
            Assert.InRange(child.ToUnitSingle(), 0f, MathF.BitDecrement(1f));
            sum += unit;
        }

        Assert.Equal(Count, byIndex.Count);
        Assert.Equal(Count, byKey.Count);
        Assert.Equal(Count, byParent.Count);
        Assert.InRange(sum / Count, 0.497, 0.503); // the mean of 1e5 uniform draws is 0.5 +- 0.003 at 3 sigma
        Assert.NotEqual(root.Derive("trunk"), root.Derive("trunk2"));
        Assert.NotEqual(root.At(0), root.Derive(""));
    }
}
