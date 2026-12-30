using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Banners;
using CaelithasEngine.Procedural.Meshes;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Banners;

/// <summary>Banners, flags and pennants of any kind: their cloth, their bones and their colours.</summary>
public sealed class BannerGeneratorTests
{
    private static readonly Vector3 Blue = new(0.05f, 0.15f, 0.6f);

    // Fixed at the top or at a side, tapering, with points and with bands: as large as asked at every Detail Level, one piece wherever a
    // band begins, every vertex on bones near it, a band's colour between its edges alone, and the same twice.
    [Fact]
    public void Any_banner_is_as_large_as_asked_and_hangs_together()
    {
        Gen.Select(Gen.ULong, Gen.Bool, Gen.Double[0.2, 3], Gen.Double[0.3, 6], Gen.Double[0.1, 1.2], Gen.Int[0, BannerRecipe.MaxTails], Gen.Select(Gen.Double[0, 0.4], Gen.Double[0, 0.05], Gen.Int[2, 8], Gen.Int[2, 7]))
            .Sample((seed, isSide, width, length, taper, tails, more) =>
            {
                var (tail, folds, strips, bones) = more;
                var recipe = new BannerRecipe(Seed.From(seed))
                {
                    Edge = isSide ? BannerEdge.Side : BannerEdge.Top, Width = width, Length = length, Taper = taper, Tails = tails, TailLength = tail, Folds = folds, Wear = 0,
                    Strips = strips, Bones = bones, Bands = [new BannerBand(0.1, 0.2, Blue), new BannerBand(0.3, 0.5, Blue, Wave: 0.03)],
                };
                GoldenTest.CheckPure(new BannerGenerator(), recipe, (banner, golden) =>
                {
                    var joints = banner.Skeleton.Joints;
                    Assert.Equal(1 + (strips * bones), joints.Length);
                    Assert.Equal(strips, banner.Strips.Length);
                    for (var n = 0; n < MeshBundle.LevelCount; n++)
                    {
                        var level = banner.Mesh.Levels[n];
                        golden.Add(level.Vertices).Add(level.Indices);
                        var farthest = 0f;
                        for (var v = 0; v < level.Vertices.Length; v++)
                        {
                            var place = level.Vertices[v].Position;
                            var (along, across) = isSide ? (place.X, place.Y) : (-place.Y, place.X);
                            Assert.InRange(MathF.Abs(across), 0, (float)(width * Math.Max(1, taper) * 0.5) + 1e-3f);
                            farthest = MathF.Max(farthest, along);
                            var share = along / length;
                            Assert.True(!IsLike(level.Vertices[v].Color, Blue) || share is (> 0.0999 and < 0.2001) or (> 0.2699 and < 0.5301), $"{recipe}: blue at {share:F3}.");
                            for (var i = 0; i < BoneWeights.MaxBones; i++)
                            {
                                var (bone, part) = level.Weights[v][i];
                                Assert.True(part == 0 || Vector3.Distance(joints[bone], place) < (1.6 * length / bones) + (width * 1.3 / (strips - 1)) + (0.1 * width), $"{recipe}, level {n}: a vertex at {place} hangs on a bone at {joints[bone]}.");
                            }
                        }

                        Assert.Equal((float)length, farthest, 1e-3f * (float)length);
                        AssertOnePiece(level, recipe, columnsMeet: 4);
                    }
                }, 8 << 20);
            }, iter: 60);
    }

    // The most a Recipe may ask for keeps to the budgets too.
    [Fact]
    public void The_busiest_banner_keeps_to_its_budgets()
    {
        var recipe = new BannerRecipe(Seed.From(1)) { Tails = BannerRecipe.MaxTails, Strips = 8, Bones = 7, Bands = [.. Enumerable.Range(0, BannerRecipe.MaxBands).Select(static i => new BannerBand(0.05 + (0.12 * i), 0.1 + (0.12 * i), Blue))] };
        var banner = new BannerGenerator().Generate(recipe, new GenContext(new GenScratch(8 << 20)));
        Assert.Equal(4, banner.Mesh.Levels.Length);
    }

    // The starting patterns can be made, and a last band that goes on to the hem colours the points.
    [Fact]
    public void Starting_patterns_can_be_made_and_a_foot_reaches_its_points()
    {
        foreach (var recipe in (BannerRecipe[])[Procedural.Banners.Banners.Lined(Seed.From(1)), Procedural.Banners.Banners.Footed(Seed.From(1)), Procedural.Banners.Banners.Pointed(Seed.From(1)), Procedural.Banners.Banners.Pennant(Seed.From(1))])
        {
            var level = new BannerGenerator().Generate(recipe, new GenContext(new GenScratch(8 << 20))).Mesh.Levels[0];
            var farthest = level.Vertices.ToArray().MaxBy(v => recipe.Edge == BannerEdge.Top ? -v.Position.Y : v.Position.X);
            Assert.True(IsLike(farthest.Color, recipe.Bands is [.., { To: 1 } foot] ? foot.Colour : recipe.Colour), $"{recipe} ends in {farthest.Color:X8}.");
        }
    }

    // The colour of cloth and of its bands meets along four lines: there every vertex of one side has one of the other's at its place.
    private static void AssertOnePiece(DetailLevel level, BannerRecipe recipe, int columnsMeet)
    {
        var places = level.Vertices.ToArray().GroupBy(static v => v.Position).ToArray();
        var columns = places.Count(static at => at.Count() == 2) / (double)columnsMeet;
        Assert.True(columns >= 3 && columns == Math.Floor(columns), $"{recipe}: its bands meet the cloth at {columns * columnsMeet} places.");
    }

    // The same colour, lighter or darker, but for rounding.
    private static bool IsLike(uint packed, Vector3 colour)
    {
        var drawn = new Vector3(packed & 0xFF, (packed >> 8) & 0xFF, (packed >> 16) & 0xFF);
        return Vector3.Distance(drawn, colour * (drawn.Length() / colour.Length())) < 2;
    }
}
