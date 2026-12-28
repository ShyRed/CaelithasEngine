using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Structures;

namespace CaelithasEngine.Procedural.Tests.Structures;

public sealed class WallGeneratorTests
{
    private const int Scratch = 16 << 20; // the Generation Scheduler's default

    // The colliders are Gameplay Output, pinned on every OS (ADR 0029): they come from the line and the sizes alone. The
    // stones and the meshes are Visual Output: the same twice, held by the properties below.
    [Fact]
    public void Wall_FixedSeed_CollidersArePinnedAndMeshesArePure()
    {
        GoldenTest.Check(new WallGenerator(), Bent(Seed.From(7)), version: 1, "c6172dce016fa2b92d88d53ede896f20", (wall, golden) =>
        {
            foreach (var stretch in wall.Stretches)
            {
                golden.Add<Vector3>([stretch.Origin]).Add(stretch.Mesh.Physics.Boxes);
            }
        }, Scratch);
        GoldenTest.CheckPure(new WallGenerator(), Bent(Seed.From(7)), (wall, golden) =>
        {
            foreach (var stretch in wall.Stretches)
            {
                foreach (var level in stretch.Mesh.Levels)
                {
                    golden.Add(level.Vertices).Add(level.Indices);
                }
            }
        }, Scratch);
    }

    // What walling guides measure (docs/research/structure-generators.md, "Dry stone field wall"), on every Seed: the
    // height with the cope, stones no larger than one man lifts, a through stone about every metre, and no joint that
    // runs up through more than two courses.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void WholeWall_HoldsTheMeasuredNumbers(ulong seed)
    {
        const float Length = 24;
        var recipe = new WallRecipe(Seed.From(seed), Straight(Length));
        var stones = new WallGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch))).Stones;

        var cope = stones.Where(s => s.Kind == WallStoneKind.Cope).ToArray();
        Assert.InRange(cope.Max(s => s.Top), 1.0f, 1.4f);
        Assert.Equal(Length, cope.Sum(s => s.To - s.From), 0.1f);
        foreach (var side in (int[])[1, -1])
        {
            var face = stones.Where(s => s.Kind == WallStoneKind.Face && s.Side == side).ToArray();
            Assert.InRange(face.Count(s => s.Through) / Length, 0.7f, 1.3f);
            Assert.All(face, s => Assert.InRange(s.To - s.From, 0.05f, 0.75f));
            Assert.All(face, s => Assert.InRange(s.Top - s.Bottom, 0.03f, 0.5f));

            // The faces are full: the stones' area is the face's, within what the finished ends take.
            var area = face.Sum(s => (s.To - s.From) * (s.Top - s.Bottom));
            Assert.InRange(area, (Length - 1) * (recipe.Height + recipe.Footing), (Length + 0.1f) * (recipe.Height + recipe.Footing));
            Assert.All(face, s => Assert.True(Joint(face, s) <= 2.4f * recipe.StoneHeight, $"A joint at {s.To} m runs up {Joint(face, s)} m."));
        }

        // How far up the joint at a stone's end goes on, stone over stone.
        static float Joint(WallStone[] face, WallStone stone)
        {
            var top = stone.Top;
            while (face.FirstOrDefault(s => MathF.Abs(s.To - stone.To) < 0.015f && s.Bottom >= top - 0.03f && s.Bottom < top + 0.03f) is { Kind: WallStoneKind.Face, Top: > 0 } next && next.Top > top)
            {
                top = next.Top;
            }

            return top - stone.Bottom;
        }
    }

    // A wall that has fallen in part: no stone and no collider higher than what stands, none in the gap, and what fell
    // lies beside it. Every mesh keeps its budgets, its unit normals and its place along the line.
    [Fact]
    public void BrokenWall_StopsWhereItFell()
    {
        var recipe = Bent(Seed.From(5));
        var wall = new WallGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch)));

        Assert.Contains(wall.Stones, s => s.Kind == WallStoneKind.Fallen);
        Assert.DoesNotContain(wall.Stones, s => s is { From: > GapFrom + 0.1f, To: < GapTo - 0.1f });
        foreach (var stretch in wall.Stretches)
        {
            foreach (var box in stretch.Mesh.Physics.Boxes)
            {
                Assert.True(box.HalfExtents.Y * 2 <= recipe.Height + recipe.Cope + recipe.Footing + 1e-4f);
            }

            for (var n = 0; n < MeshBundle.LevelCount; n++)
            {
                var level = stretch.Mesh.Levels[n];
                Assert.InRange(level.Triangles, 1, recipe.Details.Of(n));
                foreach (var vertex in level.Vertices)
                {
                    Assert.Equal(1, vertex.Normal.Length(), 0.001f);
                    Assert.Equal(0, Vector3.Dot(vertex.Normal, new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z)), 0.001f);
                    Assert.InRange(vertex.Position.Length(), 0, recipe.Stretch + 1);
                }
            }
        }
    }

    // The ends of what a Recipe may ask for: the look gets simpler where a stretch holds more stones than its budget
    // shows, and nothing throws. The colliders stay one a metre.
    [Theory]
    [InlineData(6, 2.5f, 0.12f, 8, 1)]
    [InlineData(6, 1, 0.23f, 4, 0.8f)]
    [InlineData(1, 0.4f, 0.4f, 2, 1)]
    public void ExtremeRecipe_KeepsItsBudgets(int length, float height, float stoneHeight, float stretch, float standing)
    {
        var recipe = new WallRecipe(Seed.From(2), [.. Straight(length).Select(p => p with { Standing = standing })]) { Height = height, StoneHeight = stoneHeight, Stretch = stretch };
        var wall = new WallGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch)));

        Assert.Equal(length, wall.Stretches.Sum(s => s.Mesh.Physics.Boxes.Length));
        Assert.All(wall.Stretches, s => Assert.All(Enumerable.Range(0, MeshBundle.LevelCount), n => Assert.InRange(s.Mesh.Levels[n].Triangles, 1, recipe.Details.Of(n))));
    }

    [Theory]
    [InlineData(9, 18, 1)] // points too far apart
    [InlineData(1, 0, 1)] // back on itself
    [InlineData(1, 2, float.NaN)]
    public void BadLine_Throws(float second, float third, float standing) =>
        Assert.Throws<ArgumentException>(() => new WallGenerator().Generate(
            new WallRecipe(Seed.From(1), [new WallPoint(Vector3.Zero), new WallPoint(new Vector3(second, 0, 0), Standing: standing), new WallPoint(new Vector3(third, 0, 0))]),
            new GenContext(new GenScratch(Scratch))));

    private const float GapFrom = 9;
    private const float GapTo = 12;

    private static ImmutableArray<WallPoint> Straight(float length) =>
        [.. Enumerable.Range(0, (int)length + 1).Select(i => new WallPoint(new Vector3(i, 0, 0)))];

    // 20 m uphill round a bend, with a gap in the middle and one end tumbled down.
    private static WallRecipe Bent(Seed seed)
    {
        var line = ImmutableArray.CreateBuilder<WallPoint>();
        var at = Vector3.Zero;
        var forward = new Vector3(0.5f, 0.05f, 0);
        for (var i = 0; i <= 40; i++)
        {
            var along = i * 0.5f;
            var standing = along is > GapFrom and < GapTo ? 0 : along <= GapFrom ? Math.Clamp((GapFrom - along) / 1.5f, 0, 1) : Math.Min(Math.Clamp((along - GapTo) / 1.5f, 0, 1), Math.Clamp((20 - along) / 3, 0, 1));
            line.Add(new WallPoint(at, 0.08f, standing));
            at += forward;
            forward = new Vector3((forward.X * 0.9998f) - (forward.Z * 0.02f), 0.05f, (forward.X * 0.02f) + (forward.Z * 0.9998f));
        }

        return new WallRecipe(seed, line.ToImmutable());
    }
}
