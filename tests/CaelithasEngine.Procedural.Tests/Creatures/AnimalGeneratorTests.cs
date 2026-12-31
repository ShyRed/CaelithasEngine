using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Tests.Meshes;

namespace CaelithasEngine.Procedural.Tests.Creatures;

public sealed class AnimalGeneratorTests
{
    // An animal's bones, its gait and what others run into are Gameplay Output, the same bits on every OS (ADR 0029).
    [Theory]
    [InlineData("hind", 1.05f, "1a5a0f27f916e7bab7db8fd25c8760d2")]
    [InlineData("barrel", 0.7f, "ec34bab8539f0f392785113fbd39fbde")]
    public void Bones_and_gait_are_pinned(string kind, float height, string hash) =>
        GoldenTest.Check(new AnimalGenerator(), AnimalRecipe.From(Plan(kind), height, Seed.From(7)), version: 4, hash, static (animal, golden) =>
        {
            foreach (var bone in animal.Skeleton.Bones)
            {
                golden.Add(bone.Parent).Add<Vector3>([bone.Position]);
            }

            foreach (var leg in animal.Skeleton.Legs)
            {
                golden.Add(leg.Upper).Add(leg.Lower).Add(leg.Cannon).Add(leg.Foot).Add<Vector3>([leg.Sole, leg.Pole]).Add<float>([leg.Toe, leg.Blade, leg.Heel, leg.Fold]);
            }

            golden.Add(animal.Skeleton.Head).Add<float>([animal.Physics.Mass, animal.Height]).Add(animal.Faster.Length);
            foreach (var gait in (Gait[])[animal.Gait, .. animal.Faster])
            {
                golden.Add<float>(gait.Phases.AsSpan())
                    .Add<float>([gait.Duty, gait.Stride, gait.Speed, gait.Lift, gait.Bob, gait.Sway, gait.Roll, gait.Strike, gait.Until, gait.Least]).Add<double>([gait.Longest]);
            }

            foreach (var capsule in animal.Physics.Capsules)
            {
                golden.Add<Vector3>([capsule.A, capsule.B]).Add<float>([capsule.Radius]);
            }
        });

    // Two animals from numbers alone, one lean on long legs and one a barrel on short ones. The skin is one closed body in every Detail
    // Level, as high and as heavy as the plan says: a side view that fits can still hold twice the flesh. And each place on it moves with
    // the bones that lie there: a hoof with its own foot alone, nothing on the left with a bone on the right, and no edge of it is torn
    // between two bones. Its coat's zones lie where they say: here a white belly, and legs that are red inside and blue outside.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("hind", 1.05f)]
    [InlineData("barrel", 0.7f)]
    public void An_animal_is_one_closed_body_that_moves_with_its_own_bones(string kind, float height)
    {
        var recipe = AnimalRecipe.From(Plan(kind), height, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var context = new GenContext(new GenScratch(16 << 20));
        var animal = new AnimalGenerator().Generate(recipe, context);
        var skin = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe, kind == "hind" ? Coat with { Zones = Coat.Zones.Add(new("eye", new(0.01f))) } : Coat), context);
        var (names, feet) = (animal.Names.All, animal.Skeleton.Legs.Select(static leg => leg.Foot).ToArray());
        Assert.Equal(animal.Skeleton.Joints, skin.Joints);
        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            var mesh = skin.Levels[level];

            // At the coarsest, both faces of a thin ear may meet in an edge.
            ClosedMesh.Check(mesh, $"{kind}, level {level}", mayTouch: level == MeshBundle.LevelCount - 1);
            Assert.InRange(mesh.Triangles, 1, AnimalMeshGenerator.Budgets.Of(level));

            // Her eyes are a few dark places on a smooth head: they stay down to the level that Low draws from 15 m.
            Assert.True(kind != "hind" || level > 2 || new[] { 1, -1 }.All(side => mesh.Vertices.ToArray().Any(vertex => (vertex.Color & 255) < 20 && vertex.Position.X * side > 0)), $"{kind}, level {level}: an eye is gone");
        }

        var fine = skin.Levels[0];
        var hock = recipe.Plan.Parts.Single(static part => part.Name == "hind leg").Joints[^1].Side;
        var (volume, area) = (0.0, 0.0);
        for (var i = 0; i < fine.Indices.Length; i += 3)
        {
            var (a, b, c) = (fine.Vertices[(int)fine.Indices[i]].Position, fine.Vertices[(int)fine.Indices[i + 1]].Position, fine.Vertices[(int)fine.Indices[i + 2]].Position);
            volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6;
            area += Vector3.Cross(b - a, c - a).Length() / 2;
        }

        // Flesh and bone are as heavy as water; the coat, 2 cm of air, weighs nothing.
        var flesh = (volume - (area * 0.02)) * 1000;
        Assert.InRange(flesh, animal.Physics.Mass * 0.85, animal.Physics.Mass * 1.1);
        Assert.InRange(fine.BoundsMin.Y, -0.01f * height, 0.01f * height);
        var jump = (Share: 0, At: Vector3.Zero);
        for (var i = 0; i < fine.Indices.Length; i++)
        {
            var (from, to) = ((int)fine.Indices[i], (int)fine.Indices[(i % 3) == 2 ? i - 2 : i + 1]);
            var held = Shared(fine.Weights[from], fine.Weights[to]);
            var far = Vector3.Distance(fine.Vertices[from].Position, fine.Vertices[to].Position);
            jump = far < 0.02f * height && BoneWeights.Whole - held > jump.Share ? (BoneWeights.Whole - held, fine.Vertices[from].Position) : jump;
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{kind}: {flesh:F0} litres for {animal.Physics.Mass:F0} kg, at most {jump.Share} of 255 change hands along a short edge, at {jump.At}");
        Assert.InRange(jump.Share, 0, BoneWeights.Whole / 2);
        for (var v = 0; v < fine.Vertices.Length; v++)
        {
            var (at, weights) = (fine.Vertices[v].Position, fine.Weights[v]);
            for (var i = 0; i < BoneWeights.MaxBones; i++)
            {
                var (bone, share) = weights[i];
                Assert.False(share > 12 && Math.Abs(at.X) > 0.03f * height && names[bone].StartsWith(at.X > 0 ? "right" : "left", StringComparison.Ordinal), $"{at} moves with {names[bone]} by {share} of 255");
            }

            // The belly's middle, into which the legs' colour still mixes a little, the back above it, and either side of a hind leg below the knee.
            var colour = fine.Vertices[v].Color;
            var (red, green, blue) = (colour & 255, (colour >> 8) & 255, (colour >> 16) & 255);
            var isMiddle = Math.Abs(at.X) < 0.03f * height && Math.Abs(at.Z) < 0.1f * height;
            Assert.True(!isMiddle || (at.Y > 0.8f * height ? red < 60 : red > 180), $"The coat at {at} is {red}, {green}, {blue}");
            var shank = Math.Abs(at.X) - (hock * height);
            var isShank = at.Z < 0 && at.Y > 0.12f * height && at.Y < 0.25f * height && Math.Abs(shank) > 0.012f * height;
            Assert.True(!isShank || (shank < 0 ? red > 2 * blue : blue > 2 * red), $"The coat of a leg at {at} is {red}, {green}, {blue}");
            Assert.True(at.Y > 0.03f * height || (weights[0].Share == BoneWeights.Whole && feet.Contains(weights[0].Bone)), $"The hoof at {at} moves with {names[weights[0].Bone]} by {weights[0].Share} of 255 only");
        }
    }

    // A coat's texture runs along each part, so hair lies down the shanks and along the back, at the size the coat says: over nearly all of the
    // skin no more than twice as large or small. The tangents lie the way the texture does, on both sides alike, or its relief is lit wrongly.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("hind", 1.05f)]
    [InlineData("barrel", 0.7f)]
    public void Hair_lies_along_every_part(string kind, float height)
    {
        var recipe = AnimalRecipe.From(Plan(kind), height, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var coat = Coat with { MetresPerTile = 0.5f };
        var context = new GenContext(new GenScratch(16 << 20));
        var plain = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe, Coat), context);
        var haired = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe, coat), context);
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            var level = haired.Levels[n];
            Assert.Equal(plain.Levels[n].Triangles, level.Triangles);
            var (all, sized, aligned, down, shank, along, back) = (0f, 0f, 0f, 0f, 0f, 0f, 0f);
            for (var i = 0; i < level.Indices.Length; i += 3)
            {
                var (a, b, c) = (level.Vertices[(int)level.Indices[i]], level.Vertices[(int)level.Indices[i + 1]], level.Vertices[(int)level.Indices[i + 2]]);
                var (e, f) = (b.Position - a.Position, c.Position - a.Position);
                var (p, q) = (b.TexCoord0 - a.TexCoord0, c.TexCoord0 - a.TexCoord0);
                var (area, turn) = (Vector3.Cross(e, f).Length() / 2, (p.X * q.Y) - (p.Y * q.X));
                if (Math.Abs(turn) < 1e-9f)
                {
                    all += area;
                    continue;
                }

                // Which way u and v grow on the triangle.
                var (u, v) = (((e * q.Y) - (f * p.Y)) / turn, ((f * p.X) - (e * q.X)) / turn);
                var way = Vector3.Normalize(u);
                var tangent = new Vector3(a.Tangent.X, a.Tangent.Y, a.Tangent.Z);
                var bitangent = Vector3.Cross(a.Normal, tangent) * a.Tangent.W;
                all += area;
                sized += u.Length() is > 0.25f and < 1 && v.Length() is > 0.25f and < 1 ? area : 0;
                aligned += Vector3.Dot(way, tangent) > 0.7f && Vector3.Dot(Vector3.Normalize(v), bitangent) < -0.7f ? area : 0;
                var middle = (a.Position + b.Position + c.Position) / (3 * height);
                if (middle.Y is > 0.13f and < 0.3f)
                {
                    (shank, down) = (shank + area, down + (Math.Abs(way.Y) > 0.8f ? area : 0));
                }
                else if (middle.Y > 0.7f && Math.Abs(middle.Z) < 0.1f)
                {
                    (back, along) = (back + area, along + (Math.Abs(way.Z) > 0.9f ? area : 0));
                }
            }

            // The coarsest level is a few flat faces a limb.
            var least = n < 2 ? 0.9f : 0.75f;
            TestContext.Current.TestOutputHelper?.WriteLine($"{kind}, level {n}: of the skin {sized / all:P0} true to size, {aligned / all:P0} with fitting tangents; down {down / shank:P0} of the shanks, along {along / back:P0} of the back");
            Assert.True(sized / all > least && aligned / all > least && down / shank > least && along / back > least, $"{kind}, level {n}: {sized / all:P0} true to size, {aligned / all:P0} with fitting tangents, {down / shank:P0} down the shanks, {along / back:P0} along the back");
        }
    }

    // 300 hinds weigh as unlike as measured ones do, 12 to 14% about their mean (docs/design/creatures.md), and the coats of a few lie between a redder and a greyer one.
    [Fact]
    public void Hinds_of_a_herd_differ_as_real_ones_do()
    {
        var context = new GenContext(new GenScratch(64 << 20));
        var masses = Enumerable.Range(0, 300).Select(i => (double)new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From((ulong)i)), context).Physics.Mass).ToArray();
        var mean = masses.Average();
        Assert.InRange(Math.Sqrt(masses.Average(mass => (mass - mean) * (mass - mean))) / mean, 0.11, 0.15);

        // Red against blue, over all of the coat.
        var hues = Enumerable.Range(0, 6).Select(i => new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From((ulong)i)), AnimalCoat.RedDeerSummer), context))
            .Select(static mesh => mesh.Levels[1].Vertices.ToArray().Average(static vertex => (vertex.Color & 0xFF) / (1.0 + ((vertex.Color >> 16) & 0xFF)))).ToArray();
        Assert.True(hues.Max() > 1.15 * hues.Min(), $"All are alike: {string.Join(", ", hues.Select(static hue => hue.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)))}");
    }

    // A plan with more bones than a body has room for is refused for that, and at once: the mesh is never begun.
    [Fact]
    public void A_plan_with_too_many_bones_is_refused_before_its_mesh_is_made()
    {
        var hind = AnimalPlan.RedDeerHind;
        var tail = hind.Parts.Single(static part => part.Name == "tail");
        var plan = hind with { Parts = [.. hind.Parts, .. Enumerable.Repeat(tail, Skeleton.MaxBones)] };
        var fault = Assert.Throws<ArgumentException>(() => new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(AnimalRecipe.From(plan, 1, Seed.From(1))), new GenContext(new GenScratch(0))));
        Assert.Contains($"1 to {Skeleton.MaxBones} bones", fault.Message, StringComparison.Ordinal);
    }

    private static AnimalCoat Coat { get; } = new()
    {
        Colour = new(0.2f),
        Mottle = 0,
        Variety = 0,
        MetresPerTile = 0,
        Zones =
        [
            new("trunk", new(1)) { Around = 1, Width = 0.3f },
            new("hind leg", new(1, 0, 0)) { From = 3, Around = 0.5f, Width = 0.5f },
            new("hind leg", new(0, 0, 1)) { From = 3, Around = -0.5f, Width = 0.5f },
        ],
    };

    private static AnimalPlan Plan(string kind) => kind == "hind" ? AnimalPlan.RedDeerHind : TestAnimals.Barrel;

    // How much of two places the same bones hold.
    private static int Shared(BoneWeights a, BoneWeights b)
    {
        var held = 0;
        for (var i = 0; i < BoneWeights.MaxBones; i++)
        {
            for (var k = 0; k < BoneWeights.MaxBones; k++)
            {
                held += a[i].Share > 0 && a[i].Bone == b[k].Bone ? Math.Min(a[i].Share, b[k].Share) : 0;
            }
        }

        return held;
    }
}
