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
    [InlineData("horse", 1.5f, "9323f5dfae5d26af06ebccfacb0e6e80")]
    [InlineData("donkey", 1.1f, "a35acadd9a1ad1e35eb644cfd222dbb9")]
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
                if (leg.Hoof >= 0)
                {
                    golden.Add(leg.Hoof).Add<float>([leg.Gives, leg.Tucks]);
                }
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

    // Animals from numbers alone: one lean on long legs, one a barrel on short ones, a horse and a donkey, whose hooves are bones of their own and whose manes lie along their necks. The skin is one closed body in every Detail
    // Level, as high and as heavy as the plan says: a side view that fits can still hold twice the flesh. And each place on it moves with
    // the bones that lie there: a hoof with its own foot alone, nothing on the left with a bone on the right, and no edge of it is torn
    // between two bones. Its coat's zones lie where they say: here a white belly, and legs that are red inside and blue outside.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("hind", 1.05f)]
    [InlineData("barrel", 0.7f)]
    [InlineData("horse", 1.5f)]
    [InlineData("donkey", 1.1f)]
    public void An_animal_is_one_closed_body_that_moves_with_its_own_bones(string kind, float height)
    {
        var recipe = AnimalRecipe.From(Plan(kind), height, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var context = new GenContext(new GenScratch(16 << 20));
        var animal = new AnimalGenerator().Generate(recipe, context);
        var fineness = Fineness(kind);
        var skin = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe, kind == "hind" ? Coat with { Zones = Coat.Zones.Add(new("eye", new(0.01f))) } : Coat) { Fineness = fineness }, context);
        var (names, feet) = (animal.Names.All, animal.Skeleton.Legs.Select(static leg => leg.Hoof < 0 ? leg.Foot : leg.Hoof).ToArray());
        Assert.Equal(animal.Skeleton.Joints, skin.Joints);
        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            var mesh = skin.Levels[level];

            // At the coarsest, both faces of a thin ear may meet in an edge.
            ClosedMesh.Check(mesh, $"{kind}, level {level}", mayTouch: level == MeshBundle.LevelCount - 1);
            Assert.InRange(mesh.Triangles, 1, AnimalMeshGenerator.BudgetsAt(fineness).Of(level));

            // Her eyes are a few dark places on a smooth head: they stay down to the level that Low draws from 15 m.
            Assert.True(kind != "hind" || level > 2 || new[] { 1, -1 }.All(side => mesh.Vertices.ToArray().Any(vertex => (vertex.Color & 255) < 20 && vertex.Position.X * side > 0)), $"{kind}, level {level}: an eye is gone");
        }

        var fine = skin.Levels[0];
        var hock = recipe.Plan.Parts.Single(static part => part.Name == "hind leg").Joints[^1].Side;
        var fur = kind is "horse" or "donkey" ? 0.005 : 0.02;
        var (volume, area) = (0.0, 0.0);
        for (var i = 0; i < fine.Indices.Length; i += 3)
        {
            var (a, b, c) = (fine.Vertices[(int)fine.Indices[i]].Position, fine.Vertices[(int)fine.Indices[i + 1]].Position, fine.Vertices[(int)fine.Indices[i + 2]].Position);
            volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6;
            area += Vector3.Cross(b - a, c - a).Length() / 2;
        }

        // Flesh and bone are as heavy as water; the coat, 2 cm of air on a deer and half of one on a horse, weighs nothing.
        var flesh = (volume - (area * fur)) * 1000;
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
            // Not a tail that hangs as low as that.
            var isShank = names[weights[0].Bone].Contains("leg", StringComparison.Ordinal) && at.Z < 0 && at.Y > 0.12f * height && at.Y < 0.25f * height && Math.Abs(shank) > 0.012f * height;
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
    [InlineData("horse", 1.5f)]
    [InlineData("donkey", 1.1f)]
    public void Hair_lies_along_every_part(string kind, float height)
    {
        var recipe = AnimalRecipe.From(Plan(kind), height, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var coat = Coat with { MetresPerTile = 0.5f };
        var context = new GenContext(new GenScratch(32 << 20));
        var plain = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe, Coat) { Fineness = Fineness(kind) }, context);
        var haired = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe, coat) { Fineness = Fineness(kind) }, context);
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

    // 300 hinds weigh as unlike as measured ones do, 12 to 14% about their mean (docs/design/animals.md), and the coats of a few lie between a redder and a greyer one.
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

    // Where trot and canter fold a horse's legs most, little of the skin is squeezed into a crease: a joint says how much of a limb its bend takes, and on which side it comes later. With one number for every joint it was 141 cm² behind
    // the thigh, a dark crease, and 483 under the breast. The angles are each bone's own, in degrees ahead of how it stands.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("left hind leg", new[] { 3f, -26, 7 }, 40)]
    [InlineData("left foreleg", new[] { 16f, -24, 34, -48 }, 350)]
    public void A_folded_leg_keeps_its_skin(string limb, float[] ahead, double most)
    {
        var recipe = AnimalRecipe.From(AnimalPlan.BlackForestHorse, 1.5f, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var context = new GenContext(new GenScratch(16 << 20));
        var animal = new AnimalGenerator().Generate(recipe, context);
        var fine = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe) { Fineness = 1.6f }, context).Levels[0];
        var bones = animal.Skeleton.Bones;
        var pose = new (Vector3 Place, Quaternion Turn)[bones.Length];
        for (var bone = 0; bone < bones.Length; bone++)
        {
            var parent = bones[bone].Parent;
            var name = animal.Names.All[bone];
            var turn = parent < 0 ? Quaternion.Identity : pose[parent].Turn;
            for (var k = 0; k < ahead.Length; k++)
            {
                turn = name == (k == 0 ? limb : $"{limb} {k + 1}") ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, -ahead[k] * MathF.PI / 180) : turn;
            }

            pose[bone] = (parent < 0 ? bones[bone].Position : pose[parent].Place + Vector3.Transform(bones[bone].Position - bones[parent].Position, pose[parent].Turn), turn);
        }

        var squeezed = 0.0;
        for (var i = 0; i < fine.Indices.Length; i += 3)
        {
            var (rest, bent) = (new Vector3[3], new Vector3[3]);
            for (var k = 0; k < 3; k++)
            {
                rest[k] = fine.Vertices[(int)fine.Indices[i + k]].Position;
            }

            for (var k = 0; k < 3; k++)
            {
                var weights = fine.Weights[(int)fine.Indices[i + k]];
                for (var b = 0; b < BoneWeights.MaxBones; b++)
                {
                    var (bone, share) = weights[b];
                    bent[k] += share / (float)BoneWeights.Whole * (pose[bone].Place + Vector3.Transform(rest[k] - bones[bone].Position, pose[bone].Turn));
                }
            }

            var (before, after) = (Vector3.Cross(rest[1] - rest[0], rest[2] - rest[0]).Length() / 2, Vector3.Cross(bent[1] - bent[0], bent[2] - bent[0]).Length() / 2);
            squeezed += after < 0.35f * before ? before * 10_000 : 0;
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{limb}: {squeezed:F1} cm² of skin squeezed to about a third or less");
        Assert.InRange(squeezed, 0, most);
    }

    // Eyes fit any animal by three numbers: on a horse and on a hind the ball stands a little out of the skin, and the lids end in it all round, so no edge shows. Nothing of them hangs on another bone than the head's.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("horse", 1.5f)]
    [InlineData("hind", 1.05f)]
    public void Eyes_sit_in_the_skin(string kind, float height)
    {
        var eyes = kind == "horse" ? AnimalEyes.Horse : AnimalEyes.RedDeer;
        var recipe = AnimalRecipe.From(Plan(kind), height, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var context = new GenContext(new GenScratch(64 << 20));
        var head = new AnimalGenerator().Generate(recipe, context).Skeleton.Head;
        var body = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe) { Fineness = 1.6f, Eyes = eyes }, context).Levels[0];

        // What the lids lie on: the same head without the socket and without the bump that stands for an eye.
        var blind = recipe with { Plan = recipe.Plan with { Parts = [.. recipe.Plan.Parts.Where(part => part.Name != eyes.Part)] } };
        var skin = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(blind) { Fineness = 1.6f }, context).Levels[0];
        var made = new AnimalEyeGenerator().Generate(new AnimalEyeRecipe(recipe, eyes), context).Levels[0];
        Assert.All(made.Weights.ToArray(), weights => Assert.Equal((head, BoneWeights.Whole), weights[0]));
        var (radius, ball) = (eyes.Radius * height, made.Submeshes[(int)AnimalEyeGenerator.Ball]);
        var highest = 0f;
        for (var i = 0; i < made.Indices.Length; i++)
        {
            var out1 = Off(made.Vertices[(int)made.Indices[i]].Position);
            var isBall = i < ball.IndexCount;
            highest = isBall ? Math.Max(highest, out1) : highest;
            Assert.True(isBall || out1 < 0.6f * radius, $"A lid stands {out1 * 1000:F1} mm out of the skin.");
        }

        Assert.InRange(highest, 0.1f * radius, 0.6f * radius);

        // The skin leaves the ball free: none of it stands before it in the almond where the lids are open, which lies lower ahead.
        var dry = new AnimalEyeGenerator().Generate(new AnimalEyeRecipe(recipe, eyes with { Wet = 0 }), context).Levels[0];
        var top = Enumerable.Range(0, (int)dry.Submeshes[(int)AnimalEyeGenerator.Ball].IndexCount).Select(i => dry.Vertices[(int)dry.Indices[i]]).MaxBy(vertex => Off(vertex.Position));
        var centre = top.Position - (radius * top.Normal);
        var level = Vector3.Normalize(new Vector3(-Math.Sign(centre.X) * MathF.Sin(eyes.Forward), 0, MathF.Cos(eyes.Forward)));
        var along = (level * MathF.Cos(eyes.Tilt)) - (Vector3.UnitY * MathF.Sin(eyes.Tilt));
        var across = (level * MathF.Sin(eyes.Tilt)) + (Vector3.UnitY * MathF.Cos(eyes.Tilt));
        var before = 0;
        for (var t = 0; t < body.Indices.Length; t += 3)
        {
            var (p, q, r) = (body.Vertices[(int)body.Indices[t]].Position, body.Vertices[(int)body.Indices[t + 1]].Position, body.Vertices[(int)body.Indices[t + 2]].Position);
            for (var i = 0; i < 64 && Vector3.Distance(p, centre) < 4 * radius; i++)
            {
                var (u, v) = ((i % 8) / 7f, i / 8 / 7f);
                var at = (Vector3.Lerp(p, Vector3.Lerp(q, r, u), v) - centre) / radius;
                var (a, b) = (Vector3.Dot(at, along) / eyes.Opening, Vector3.Dot(at, across) / (Vector3.Dot(at, across) > 0 ? eyes.Above : eyes.Below));
                before += at.Length() > 1 && Vector3.Dot(at, top.Normal) > 0 && (a * a) + (b * b) < 1 ? 1 : 0;
            }
        }

        Assert.Equal(0, before);
        var ends = made.Vertices.ToArray().Where(static vertex => vertex.TexCoord0.Y > 0.0999f).Skip(1).Select(vertex => Off(vertex.Position)).ToArray();
        TestContext.Current.TestOutputHelper?.WriteLine($"{kind}: the ball stands {highest * 1000:F1} mm out, the lids end {ends.Min() * 1000:F1} to {ends.Max() * 1000:F1} mm off the skin");

        // How far a place is outside the skin, by the nearest of its triangles' corners.
        float Off(Vector3 at)
        {
            var (best, far) = (0, float.MaxValue);
            for (var v = 0; v < skin.Vertices.Length; v++)
            {
                var d = Vector3.DistanceSquared(at, skin.Vertices[v].Position);
                (best, far) = d < far ? (v, d) : (best, far);
            }

            return Vector3.Dot(at - skin.Vertices[best].Position, skin.Vertices[best].Normal);
        }
    }

    // A horse's ears are open and her nostrils are holes, on a mesh fine enough to hold their walls. On a coarser one they are closed, and it is made all the same.
    [Fact]
    [Trait("Category", "Slow")]
    public void Ears_and_nostrils_are_hollow_where_the_mesh_can_hold_them()
    {
        var plan = AnimalPlan.BlackForestHorse;
        var filled = plan with { Parts = [.. plan.Parts.Select(static part => part with { Hollows = [] })] };
        var (fine, coarse) = (Volume(filled, 1.6f) - Volume(plan, 1.6f), Volume(filled, 1) - Volume(plan, 1));
        TestContext.Current.TestOutputHelper?.WriteLine($"{fine:F0} cm³ are hollow, {coarse:F0} on a coarse mesh");
        Assert.InRange(fine, 60, 300);
        Assert.Equal(0, coarse);

        static double Volume(AnimalPlan plan, float fineness)
        {
            var recipe = AnimalRecipe.From(plan, 1.5f, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
            var mesh = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe) { Fineness = fineness }, new GenContext(new GenScratch(64 << 20))).Levels[0];
            var volume = 0.0;
            for (var i = 0; i < mesh.Indices.Length; i += 3)
            {
                volume += Vector3.Dot(mesh.Vertices[(int)mesh.Indices[i]].Position, Vector3.Cross(mesh.Vertices[(int)mesh.Indices[i + 1]].Position, mesh.Vertices[(int)mesh.Indices[i + 2]].Position)) / 6;
            }

            return volume * 1e6;
        }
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

    // A horse's legs have the lengths measured on real ones, from joint to joint as a share of the height at the withers (docs/research/horse-and-riding.md), and her feet land as published: in the walk a
    // quarter of the stride apart, in the canter one hind foot, then the other with the fore one across from it, then the leading one.
    [Fact]
    public void A_horse_has_a_horses_bones_and_footfalls()
    {
        var horse = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.BlackForestHorse, 1.53f, Seed.From(1)) with { Variety = 0, GirthVariety = 0 }, new GenContext(new GenScratch(0)));
        Assert.InRange(horse.Physics.Mass, 500, 600);
        var bones = horse.Skeleton.Bones;
        for (var i = 0; i < 4; i++)
        {
            var leg = horse.Skeleton.Legs[i];
            float[] measured = i < 2 ? [0.245f, 0.3f, 0.262f] : [0.216f, 0.243f, 0.193f];
            int[] chain = [leg.Upper, leg.Lower, leg.Cannon, leg.Foot];
            for (var k = 0; k < 3; k++)
            {
                var share = Vector3.Distance(bones[chain[k]].Position, bones[chain[k + 1]].Position) / horse.Height;
                Assert.True(Math.Abs((share / measured[k]) - 1) < 0.05f, $"Bone {k} of leg {i} is {share:F3} of the height, measured is {measured[k]}.");
            }
        }

        // Hind left and right, fore left and right.
        Assert.Equal([0, 0.5f, 0.25f, 0.75f], horse.Gait.Phases);
        Assert.Equal([0, 0.5f, 0.5f, 0], horse.Faster[0].Phases);
        Assert.Equal([0, 0.25f, 0.25f, 0.5f], horse.Faster[1].Phases);
        Assert.InRange(horse.Gait.Speed, 1.48f * 0.9f, 1.48f * 1.1f);
        Assert.InRange(horse.Gait.Stride, 1.8f * 0.9f, 1.8f * 1.1f);
    }

    // One stands beside a horse, so its mesh is meant to be finer.
    private static float Fineness(string kind) => kind == "horse" ? 1.6f : 1;

    private static AnimalPlan Plan(string kind) => kind switch { "hind" => AnimalPlan.RedDeerHind, "horse" => AnimalPlan.BlackForestHorse, "donkey" => TestAnimals.Donkey, _ => TestAnimals.Barrel };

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
