using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Testing.Tests;

public sealed class GoldenTestTests
{
    private const string Pinned = "9522c1009c1f951529f2724aff4ff49f";

    // Each row: the Generator's Version, the golden's Version and hash, whether the Generator is pure, and a fragment of
    // the expected failure, or null for a pass. A null hash is a Visual Output stage, which CheckPure holds to purity
    // alone: any output and Version pass.
    public static TheoryData<int, int, string?, bool, string?> Cases() => new()
    {
        { 1, 1, Pinned, true, null },
        { 1, 1, "00000000000000000000000000000000", true, "output changed but its Version is still 1 (CE0004)" },
        { 2, 1, Pinned, true, "is at Version 2, but this golden pins Version 1" },
        { 1, 1, Pinned, false, "gave two outputs for one Recipe" },
        { 2, 1, null, true, null },
        { 1, 1, null, false, "gave two outputs for one Recipe" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Check_FailsWithAFixHint_UnlessVersionAndHashMatch(int generatorVersion, int goldenVersion, string? hash, bool pure, string? failure)
    {
        var generator = new SquaresGenerator(generatorVersion, pure);
        var recipe = new SquaresRecipe(Seed.From(3), 16);
        void Check()
        {
            if (hash is null)
            {
                GoldenTest.CheckPure(generator, recipe, (squares, h) => h.Add<double>(squares));
            }
            else
            {
                GoldenTest.Check(generator, recipe, goldenVersion, hash, (squares, h) => h.Add<double>(squares));
            }
        }

        if (failure is null)
        {
            Check();
        }
        else
        {
            var thrown = Assert.Throws<InvalidOperationException>(Check);
            Assert.Contains(failure, thrown.Message, StringComparison.Ordinal);
        }
    }

    private readonly record struct SquaresRecipe(Seed Seed, int Count) : IRecipe
    {
        public void Write(ref RecipeWriter writer)
        {
            writer.Write(Seed);
            writer.Write(Count);
        }
    }

    private sealed class SquaresGenerator(int version, bool pure) : Generator<SquaresRecipe, double[]>
    {
        private int _calls;

        public override string Id => "squares";

        public override int Version => version;

        public override double[] Generate(in SquaresRecipe recipe, in GenContext context)
        {
            var squares = new double[recipe.Count];
            for (var i = 0; i < squares.Length; i++)
            {
                var x = recipe.Seed.At((ulong)i).ToUnitDouble();
                squares[i] = (x * x) + (pure ? 0 : _calls);
            }

            _calls++;
            return squares;
        }
    }
}
