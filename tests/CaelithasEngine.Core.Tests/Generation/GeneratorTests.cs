using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Core.Tests.Generation;

// Serial: holds an allocation test (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class GeneratorTests
{
    [Fact]
    public void Key_ChangesWithIdVersionLookRevisionAndEveryRecipeField_AndNothingElse()
    {
        var recipe = new CraterRecipe(Seed.From(7), Count: 32, MaxRadius: 40.0, Name: "crater-field");
        var generator = new CraterGenerator();
        var keys = new[]
        {
            generator.Key(recipe),
            generator.Key(recipe with { Seed = Seed.From(8) }),
            generator.Key(recipe with { Count = 33 }),
            generator.Key(recipe with { MaxRadius = Math.BitIncrement(40.0) }),
            generator.Key(recipe with { Name = "crater-fielD" }),
            generator.Key(recipe with { Name = new string('x', 1000) }), // past the 256-byte stack buffer
            new CraterGenerator(version: 2).Key(recipe),
            new CraterGenerator(id: "craters").Key(recipe),
            new CraterGenerator().Key(recipe with { MaxRadius = 0.0 }),
            new CraterGenerator().Key(recipe with { MaxRadius = -0.0 }),
            generator.Key(recipe with { PinnedDepth = 0.0 }), // pinned to 0 is not "not pinned"
            new CraterGenerator(lookRevision: 1).Key(recipe),
            new CraterGenerator(version: 2, lookRevision: 1).Key(recipe),
        };

        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Equal(keys[0], new CraterGenerator().Key(new CraterRecipe(Seed.From(7), 32, 40.0, "crater-field")));
        Assert.Equal("4b56d3601a8089581ebd86e9e1de673b", keys[0].ToString("x32", System.Globalization.CultureInfo.InvariantCulture));
        var invalid = Assert.Throws<InvalidOperationException>(() => new CraterGenerator(id: "Craters").Key(recipe));
        Assert.Contains("lower-case letters", invalid.Message, StringComparison.Ordinal);
        var negative = Assert.Throws<InvalidOperationException>(() => new CraterGenerator(lookRevision: -1).Key(recipe));
        Assert.Contains("0 or more", negative.Message, StringComparison.Ordinal);
    }

    // ADR 0029: a Look Revision bump re-keys the Asset Cache and touches nothing a Session or a Golden Test pins.
    [Fact]
    public void LookRevision_ChangesTheCacheKey_AndNothingElse()
    {
        var keys = new HashSet<UInt128>();
        for (var seed = 0UL; seed < 64; seed++)
        {
            var recipe = new CraterRecipe(Seed.From(seed), Count: 1 + (int)(seed % 9), MaxRadius: 40.0, Name: "crater-field");
            var before = new CraterGenerator(lookRevision: (int)(seed % 3));
            var after = new CraterGenerator(lookRevision: before.LookRevision + 1 + (int)(seed % 5));
            var beforeKey = GenerationScheduler.CacheKey(before, before.Key(recipe));
            var afterKey = GenerationScheduler.CacheKey(after, after.Key(recipe));

            Assert.NotEqual(beforeKey.Hash, afterKey.Hash);
            Assert.Equal((beforeKey.Section, beforeKey.Producer, beforeKey.ProducerVersion), (afterKey.Section, afterKey.Producer, afterKey.ProducerVersion));
            Assert.Equal(before.Version, after.Version);
            Assert.True(keys.Add(afterKey.Hash), $"Seed {seed}: two Recipes or revisions share a key.");
        }
    }

    [Fact]
    public void KeyAndGenerate_AllocateNothingBeyondTheOutput()
    {
        var recipe = new CraterRecipe(Seed.From(7), Count: 32, MaxRadius: 40.0, Name: "crater-field");
        var generator = new CraterGenerator(lookRevision: 3); // the longer key path
        var scratch = new GenScratch(1024);
        UInt128 key = 0;
        double total = 0;

        Allocations.AssertNone(() =>
        {
            key = generator.Key(recipe);
            scratch.Reset();
            total = generator.Sum(recipe, new GenContext(scratch));
        });

        Assert.NotEqual(UInt128.Zero, key);
        Assert.True(total > 0);
    }

    [Fact]
    public void Scratch_HandsOutZeroedAlignedSpaceUntilTheBudgetIsUsed()
    {
        var scratch = new GenScratch(budgetBytes: 256);
        scratch.Take<byte>(3).Fill(0xFF);
        var doubles = scratch.Take<double>(8);
        doubles.Fill(double.NaN);
        scratch.Reset();

        var again = scratch.Take<double>(30);

        Assert.All(again.ToArray(), value => Assert.Equal(0.0, value));
        Assert.Equal(240, scratch.UsedBytes);
        unsafe
        {
            fixed (double* address = again)
            {
                Assert.Equal(0, (nint)address % 16);
            }
        }

        var over = Assert.Throws<InvalidOperationException>(() => scratch.Take<double>(3));
        Assert.Contains("budget of 256 bytes", over.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GenScratch(int.MaxValue - 8));
    }

    // Memory comes as far as it is asked for. Whether takes fit the budget never depends on where its blocks end: these leave a good part of some
    // unused and still fit to the last byte. After a Reset it is there for the same again, and for other sizes.
    [Fact]
    public void Scratch_OfSeveralBlocks_GivesTheWholeBudget_AndAllocatesOnlyUntilItHasGrown()
    {
        int[] sizes = [700_000, 900_000, 2_000_000, 16, 5_000_000, (16 << 20) - 8_600_016];
        var before = GC.GetAllocatedBytesForCurrentThread();
        var scratch = new GenScratch(16 << 20);
        scratch.Take<byte>(10_000).Fill(0xCD);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2 << 20);
        scratch.Reset();

        FillAll(scratch, sizes);
        Assert.Equal(16 << 20, scratch.UsedBytes);
        Assert.Throws<InvalidOperationException>(() => scratch.Take<byte>(1));
        scratch.Reset();
        FillAll(scratch, sizes);
        scratch.Reset();

        before = GC.GetAllocatedBytesForCurrentThread();
        scratch.Take<byte>(12_000_000).Fill(0xCD);
        scratch.Reset();
        scratch.Take<byte>(16 << 20).Fill(0xCD);
        scratch.Reset();
        // Less than any block. Not 0: a collection meanwhile counts the rest of the thread's allocation buffer, up to 8 KB, as allocated.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64 << 10);

        // Each clean and where no other is: what one holds is still there when the last is full.
        static void FillAll(GenScratch scratch, int[] sizes)
        {
            var a = scratch.Take<byte>(sizes[0]);
            var b = scratch.Take<byte>(sizes[1]);
            var c = scratch.Take<byte>(sizes[2]);
            var d = scratch.Take<byte>(sizes[3]);
            var e = scratch.Take<byte>(sizes[4]);
            var f = scratch.Take<byte>(sizes[5]);
            Fill(a, 1);
            Fill(b, 2);
            Fill(c, 3);
            Fill(d, 4);
            Fill(e, 5);
            Fill(f, 6);
            Assert.False(a.ContainsAnyExcept((byte)1) || b.ContainsAnyExcept((byte)2) || c.ContainsAnyExcept((byte)3) || d.ContainsAnyExcept((byte)4) || e.ContainsAnyExcept((byte)5) || f.ContainsAnyExcept((byte)6));
        }

        static void Fill(Span<byte> span, byte value)
        {
            Assert.False(span.ContainsAnyExcept((byte)0), "It wasn't clean.");
            span.Fill(value);
        }
    }

    private readonly record struct CraterRecipe(Seed Seed, int Count, double MaxRadius, string Name, double? PinnedDepth = null) : IRecipe
    {
        public void Write(ref RecipeWriter writer)
        {
            writer.Write(Seed);
            writer.Write(Count);
            writer.Write(MaxRadius);
            writer.Write(Name);
            writer.Write(PinnedDepth);
        }
    }

    [Deterministic]
    private sealed class CraterGenerator(string id = "crater", int version = 1, int lookRevision = 0) : Generator<CraterRecipe, double[]>
    {
        public override string Id => id;

        public override int Version => version;

        public override int LookRevision => lookRevision;

        public override double[] Generate(in CraterRecipe recipe, in GenContext context) => Radii(recipe, context).ToArray();

        // Generate without the output array, for the allocation test.
        public double Sum(in CraterRecipe recipe, in GenContext context)
        {
            double sum = 0;
            foreach (var radius in Radii(recipe, context))
            {
                sum += radius;
            }

            return sum;
        }

        private static Span<double> Radii(in CraterRecipe recipe, in GenContext context)
        {
            context.ThrowIfCancelled();
            var radii = context.Scratch.Take<double>(recipe.Count);
            for (var i = 0; i < radii.Length; i++)
            {
                radii[i] = recipe.MaxRadius * recipe.Seed.At((ulong)i).ToUnitDouble();
            }

            return radii;
        }
    }
}
