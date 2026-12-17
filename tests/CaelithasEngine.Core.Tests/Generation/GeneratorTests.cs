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
            Assert.Equal(Generate(before, recipe), Generate(after, recipe));
            Assert.True(keys.Add(afterKey.Hash), $"Seed {seed}: two Recipes or revisions share a key.");
        }

        static double[] Generate(CraterGenerator generator, in CraterRecipe recipe) =>
            generator.Generate(recipe, new GenContext(new GenScratch(1024)));
    }

    [Fact]
    public void KeyAndGenerate_AllocateNothingBeyondTheOutput()
    {
        var recipe = new CraterRecipe(Seed.From(7), Count: 32, MaxRadius: 40.0, Name: "crater-field");
        var generator = new CraterGenerator();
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
