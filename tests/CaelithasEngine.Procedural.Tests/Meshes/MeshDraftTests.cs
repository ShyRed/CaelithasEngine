using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Meshes;

/// <summary>
/// The mesh ops every mesh Generator builds on give the same bytes on every OS, keep their geometric promises, and
/// allocate nothing but the Detail Levels they make; the levels are Cooked Meshes inside one bound.
/// </summary>
public sealed class MeshDraftTests
{
    private const int Size = 40; // 19,200 triangles

    // Golden hashes, pinned on Windows and checked on Linux by PR CI. They depend on meshoptimizer's native build: a
    // BRUTAL.MeshOptimizer bump that changes one changes every mesh Generator's output, and bumps their Versions.
    public static TheoryData<string, string> Ops => new()
    {
        { "weld", "8a004992952588816d0cd4d0edc08159" },
        { "normals", "a0806a823e38bedaa08fa0658c5c543a" },
        { "flat normals", "355a328a9dfdf133bb95a26162c97a56" },
        { "box uvs", "a26e2c82774a2bf23806194e8a811de0" },
        { "tangents", "8fcca7a971572330a66f731b8c3475ec" },
        { "merge", "23ba2f166fb532376ea258e9cd0ee4c7" },
        { "bend", "677fb209d9538069304df5e41bba4f41" },
        { "twist", "9377649201a8b5efc13cb70ceb891044" },
        { "simplify", "78f3bedeb9d339db80486fb1e5a2634a" },
        { "detail level", "014e04670ab4f3f5c6da419394ff5260" },
    };

    [Theory]
    [MemberData(nameof(Ops))]
    public void Op_FixedMesh_GivesPinnedBytes(string op, string hash)
    {
        var scratch = new GenScratch(64 << 20);
        var mesh = NoisySphere.Take(scratch, Size, seed: 7, spare: NoisySphere.Indices(4));
        var other = MeshDraft.Take(scratch, NoisySphere.Vertices(Size), NoisySphere.Indices(Size));
        using var golden = new GoldenHash();
        mesh.Weld();
        switch (op)
        {
            case "normals":
                mesh.Normals();
                break;
            case "flat normals":
                mesh.Unweld();
                mesh.Normals(NormalSmoothing.PerVertex);
                break;
            case "box uvs":
                mesh.ProjectUvs(UvProjection.Box, metresPerTile: 0.5f);
                break;
            case "tangents":
                mesh.Normals();
                mesh.Tangents();
                break;
            case "merge":
                NoisySphere.Fill(ref other, 4, seed: 9);
                other.Weld();
                mesh.StartPart(1);
                mesh.Append(other, new MeshTransform(new Vector3(0.5f, 1.5f, -2), Quaternion.CreateFromYawPitchRoll(0.5f, 0.25f, 1), 0.3f));
                break;
            case "bend":
                mesh.Normals();
                mesh.Bend(0.8f);
                break;
            case "twist":
                mesh.Normals();
                mesh.Twist(-1.3f);
                break;
            case "simplify":
                mesh.Normals();
                var result = mesh.Simplify(ref other, maxTriangles: 2_000, maxError: 0.02f);
                golden.Add(result.Triangles).Add(result.Error);
                mesh = other;
                break;
            case "detail level":
                mesh.Normals();
                mesh.Tangents();
                var level = mesh.ToDetailLevel(error: 0, switchScreenHeight: 0.5f);
                golden.Add<MeshFileVertex>(level.Vertices).Add<uint>(level.Indices).Add<MeshFileSubmesh>(level.Submeshes)
                    .Add<MeshFileMeshlet>(level.Meshlets).Add<uint>(level.MeshletVertices).Add<byte>(level.MeshletTriangles)
                    .Add<Vector3>([level.BoundsMin, level.BoundsMax]).Add<Vector4>([level.Sphere]);
                break;
        }

        golden.Add<MeshFileVertex>(mesh.Vertices).Add<uint>(mesh.Indices);
        Assert.Equal(hash, golden.ToString());
    }

    [Fact]
    public void Simplify_AnyMeshBudgetAndBound_KeepsTheBudgetPartsAndRoughlyItsErrorEstimate()
    {
        Gen.Select(Gen.Int[3, 9], Gen.ULong, Gen.Double[0.005, 1], Gen.Float[0.001f, 0.1f], Gen.Bool, Gen.Bool).Sample((n, seed, share, bound, lockBorder, twoParts) =>
        {
            // Two parts are two overlapping spheres, coloured by their material slot; tiny budgets force the sloppy pass.
            var scratch = new GenScratch(8 << 20); // one each: CsCheck samples on several threads
            var mesh = NoisySphere.Take(scratch, n, seed, spare: NoisySphere.Vertices(n));
            var simple = MeshDraft.Take(scratch, 2 * NoisySphere.Vertices(n), 2 * NoisySphere.Indices(n));
            var firstSphere = mesh.VertexCount;
            if (twoParts)
            {
                mesh.StartPart(1);
                NoisySphere.Fill(ref mesh, n, seed + 1);
            }

            for (var v = 0; v < mesh.VertexCount; v++)
            {
                mesh.Vertices[v] = mesh.Vertices[v] with { Color = v < firstSphere ? 0u : 1u };
            }

            mesh.Weld();
            mesh.Normals();
            var budget = (int)(mesh.Triangles * share);

            var result = mesh.Simplify(ref simple, budget, bound, lockBorder);

            Assert.InRange(result.Triangles, 0, budget);
            Assert.Equal(result.Triangles, simple.Triangles);
            Assert.Equal(result.Error <= bound, result.WithinError);
            if (simple.Triangles > 0)
            {
                // Every triangle stays in its own part, on its own part's vertices.
                var level = simple.ToDetailLevel();
                foreach (var submesh in level.Submeshes)
                {
                    for (var k = submesh.FirstIndex; k < submesh.FirstIndex + submesh.IndexCount; k++)
                    {
                        Assert.Equal(submesh.Material, level.Vertices[(int)level.Indices[(int)k]].Color);
                    }
                }
            }

            // The reported error is meshoptimizer's quadric estimate, not a bound: over 12,000 samples the farthest source
            // vertex lay up to 1.8 times as far from the simplified surface. Within 2.5 times, it still ranks levels.
            if (simple.Triangles > 0)
            {
                var worst = 0f;
                foreach (var vertex in mesh.Vertices)
                {
                    worst = Math.Max(worst, Distance(vertex.Position, simple));
                }

                Assert.True(worst <= (result.Error * 2.5f) + 1e-6f, $"a vertex lies {worst} m off, against a reported error of {result.Error} m");
            }
        }, iter: 200);
    }

    // Two triangles on the same vertices that face opposite ways are a fold, and both go; others on those vertices that
    // face the same way are not, and stay. The rest of the mesh keeps its order.
    [Fact]
    public void DropFolds_FoldAndRepeat_DropsOnlyTheFold()
    {
        var scratch = new GenScratch(8 << 20);
        var mesh = NoisySphere.Take(scratch, 4, seed: 3, spare: 12);
        mesh.Weld();
        var before = mesh.Indices.ToArray();
        var (a, b, c) = (0, mesh.VertexCount / 2, mesh.VertexCount - 1);
        mesh.AddTriangle(a, b, c);
        mesh.AddTriangle(b, c, a);
        mesh.AddTriangle(c, a, b);
        mesh.AddTriangle(b, a, c);

        var dropped = mesh.DropFolds();

        Assert.Equal(2, dropped);
        Assert.Equal([.. before, (uint)b, (uint)c, (uint)a, (uint)c, (uint)a, (uint)b], mesh.Indices.ToArray());
    }

    [Fact]
    public void Tangents_FixedMesh_AreUnitOrthogonalAndFollowU()
    {
        var mesh = NoisySphere.Take(new GenScratch(64 << 20), Size, seed: 3);
        mesh.Weld();
        mesh.Normals();

        mesh.Tangents();

        foreach (var vertex in mesh.Vertices)
        {
            var t = new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z);
            Assert.InRange(vertex.Normal.Length(), 0.999f, 1.001f);
            Assert.InRange(t.Length(), 0.999f, 1.001f);
            Assert.InRange(Math.Abs(Vector3.Dot(t, vertex.Normal)), 0, 1e-3f);
            Assert.Equal(1f, Math.Abs(vertex.Tangent.W));
        }

        // Each corner's tangent points the way u grows across its triangle.
        var v = mesh.Vertices;
        var i = mesh.Indices;
        for (var k = 0; k < i.Length; k += 3)
        {
            var (a, b, c) = (v[(int)i[k]], v[(int)i[k + 1]], v[(int)i[k + 2]]);
            var (e1, e2) = (b.Position - a.Position, c.Position - a.Position);
            var (d1, d2) = (b.TexCoord0 - a.TexCoord0, c.TexCoord0 - a.TexCoord0);
            var alongU = (e1 * d2.Y) - (e2 * d1.Y);
            alongU *= MathF.Sign((d1.X * d2.Y) - (d2.X * d1.Y));
            Assert.True(Vector3.Dot(alongU, new Vector3(a.Tangent.X, a.Tangent.Y, a.Tangent.Z)) > 0, $"triangle {k / 3}");
        }
    }

    [Fact]
    public void Append_WithoutRoomOrIntoItself_ThrowsAndLeavesTheDraft()
    {
        var scratch = new GenScratch(1 << 20);
        var mesh = MeshDraft.Take(scratch, NoisySphere.Vertices(2), NoisySphere.Indices(2), maxParts: 2);
        var other = MeshDraft.Take(scratch, NoisySphere.Vertices(2), NoisySphere.Indices(2));
        NoisySphere.Fill(ref mesh, 1, seed: 1);
        other.StartPart(1);
        NoisySphere.Fill(ref other, 1, seed: 2);
        other.StartPart(2);
        NoisySphere.Fill(ref other, 1, seed: 3);
        var (vertices, indices) = (mesh.VertexCount, mesh.IndexCount);

        Assert.IsType<InvalidOperationException>(Append(ref mesh, other)); // three parts, room for two
        Assert.IsType<ArgumentException>(Append(ref mesh, mesh));

        Assert.Equal((vertices, indices), (mesh.VertexCount, mesh.IndexCount));

        // A lambda cannot capture a ref struct, so Assert.Throws cannot reach the drafts.
        static Exception? Append(ref MeshDraft into, in MeshDraft source)
        {
            try
            {
                into.Append(source, MeshTransform.Identity);
                return null;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                return e;
            }
        }
    }

    [Fact]
    public void Create_LevelsSimplifiedFromLevel0_AreCookedMeshesThatReadBackByteForByteInsideOneBoundAndWithinBudget()
    {
        var scratch = new GenScratch(64 << 20);
        var mesh = NoisySphere.Take(scratch, Size, seed: 11);
        var simple = MeshDraft.Take(scratch, NoisySphere.Vertices(Size), NoisySphere.Indices(Size));
        mesh.Weld();
        mesh.Normals();
        mesh.Tangents();
        var budgets = DetailBudgets.Rock with { Level0 = 20_000 };
        var levels = new DetailLevel[MeshBundle.LevelCount];
        levels[0] = mesh.ToDetailLevel(switchScreenHeight: 0.5f);
        for (var n = 1; n < levels.Length; n++)
        {
            var result = mesh.Simplify(ref simple, budgets.Of(n), maxError: 0.01f * n);
            levels[n] = simple.ToDetailLevel(result.Error, switchScreenHeight: 0.5f / (2 << n));
        }

        var bundle = MeshBundle.Create(levels, budgets, PhysicsDescription.None, ImpostorRequest.For(Vector3.Zero));

        foreach (var level in bundle.Levels)
        {
            var file = MeshFile.Write(level.ToMeshFileContent([Bark]));
            Assert.True(MeshFile.TryRead(file, out var header, out var problem), problem);
            Assert.Equal(level.Triangles * 3, header.IndexCount);
            var read = DetailLevel.FromMeshFile(file, level.Error, level.SwitchScreenHeight);
            Assert.Equal(file, MeshFile.Write(read.ToMeshFileContent([Bark])));
            Assert.Equal((level.Error, level.SwitchScreenHeight), (read.Error, read.SwitchScreenHeight));
            Assert.Throws<InvalidDataException>(() => DetailLevel.FromMeshFile(file.AsSpan(0, file.Length - 4)));
            Assert.True(Vector3.Min(level.BoundsMin, bundle.BoundsMin) == bundle.BoundsMin && Vector3.Max(level.BoundsMax, bundle.BoundsMax) == bundle.BoundsMax);
        }

        Assert.Throws<ArgumentException>(() => MeshBundle.Create(levels, budgets with { Level2 = levels[2].Triangles - 1 }, PhysicsDescription.None));
        Assert.Throws<ArgumentException>(() => MeshBundle.Create(levels, budgets with { LowPoly = true }, PhysicsDescription.None));

        // A Caster Level inside the levels' box leaves the bundle's bounds as they were; one past Level 3's budget, or
        // reaching out of the box (Level 0 scaled up), is refused.
        var cast = MeshBundle.Create(levels, budgets, PhysicsDescription.None, ImpostorRequest.For(Vector3.Zero), levels[3]);
        Assert.Equal((bundle.BoundsMin, bundle.BoundsMax, bundle.Sphere), (cast.BoundsMin, cast.BoundsMax, cast.Sphere));
        Assert.Same(levels[3], cast.Caster);
        Assert.True(levels[2].Triangles > budgets.Of(3));
        Assert.Throws<ArgumentException>(() => MeshBundle.Create(levels, budgets, PhysicsDescription.None, caster: levels[2]));
        var outside = MeshDraft.Take(scratch, NoisySphere.Vertices(Size), NoisySphere.Indices(Size));
        _ = mesh.Simplify(ref outside, budgets.Of(3), maxError: 0.04f);
        foreach (ref var vertex in outside.Vertices)
        {
            vertex = vertex with { Position = vertex.Position * 2 };
        }

        var outsideLevel = outside.ToDetailLevel(0, switchScreenHeight: 0.01f);
        Assert.True(outsideLevel.Triangles <= budgets.Of(3));
        Assert.Throws<ArgumentException>(() => MeshBundle.Create(levels, budgets, PhysicsDescription.None, caster: outsideLevel));
    }

    // Two unlike meshes that bend: a rope 2 m long, and an animal's body on a Skeleton, with legs of three bones. However few
    // triangles a level has, bent by a radian at every joint it lies near the full mesh bent alike. The body's legs are even along
    // their length, so by their shape alone the simplifier drops the rings its knees bend at: up to 0.21 m off if bones don't count.
    [Theory]
    [InlineData("a rope", 0.06f)]
    [InlineData("a body on a Skeleton", 0.1f)]
    public void Create_LevelsOfAMeshWithBones_BendAsLevel0Does(string shape, float farthest)
    {
        var (joints, parents, limbs) = shape == "a rope" ? Rope() : Body();
        var scratch = new GenScratch(64 << 20);
        var mesh = MeshDraft.Take(scratch, 20_000, 100_000);
        var simple = MeshDraft.Take(scratch, 20_000, 100_000);
        foreach (var (bones, end, radius) in limbs)
        {
            AddLimb(ref mesh, joints, bones, end, radius);
        }

        mesh.Weld();
        mesh.Normals();
        var budgets = new DetailBudgets(20_000, 1_000, 700, 500);
        var levels = new DetailLevel[MeshBundle.LevelCount];
        levels[0] = mesh.ToDetailLevel(switchScreenHeight: 0.5f);
        for (var n = 1; n < levels.Length; n++)
        {
            var result = mesh.Simplify(ref simple, budgets.Of(n), maxError: 0.001f);
            levels[n] = simple.ToDetailLevel(result.Error, switchScreenHeight: 0.5f / (2 << n));
        }

        // What a game does to a bundle afterwards keeps the bones, too.
        var bundle = MeshBundle.Create(levels, budgets, PhysicsDescription.None, joints: joints)
            .Recolour(static v => v.Color ^ 1).WithBoxUvs(0.5f).EndingAt(0.01f);

        Assert.Equal(joints, bundle.Joints);
        var pose = Turned(joints, parents, 1);
        var full = Bent(bundle.Levels[0], joints, pose);
        for (var n = 1; n < MeshBundle.LevelCount; n++)
        {
            var level = bundle.Levels[n];
            Assert.InRange(level.Triangles, 1, budgets.Of(n));
            var (bent, worst) = (Bent(level, joints, pose), 0f);
            var i = level.Indices;
            for (var v = 0; v < full.Length; v += 7)
            {
                var best = float.MaxValue;
                for (var k = 0; k < i.Length; k += 3)
                {
                    best = Math.Min(best, Vector3.Distance(full[v], Closest(full[v], bent[(int)i[k]], bent[(int)i[k + 1]], bent[(int)i[k + 2]])));
                }

                worst = Math.Max(worst, best);
            }

            Assert.True(worst <= farthest, $"{shape}: bent, Level {n} with {level.Triangles} triangles lies up to {worst} m from Level 0");
        }

        // Bones without joints for them, too few joints, an Impostor of a mesh at rest, and a vertex that hangs on nothing.
        Assert.Throws<ArgumentException>(() => MeshBundle.Create(levels, budgets, PhysicsDescription.None));
        Assert.Throws<ArgumentException>(() => MeshBundle.Create(levels, budgets, PhysicsDescription.None, joints: joints[..^1]));
        Assert.Throws<ArgumentException>(() => MeshBundle.Create(levels, budgets, PhysicsDescription.None, ImpostorRequest.For(Vector3.Zero), joints: joints));
        mesh.AddTriangle(0, 1, mesh.AddVertex(new MeshFileVertex { Position = Vector3.One }));
        var isRefused = false;
        try
        {
            _ = mesh.ToDetailLevel();
        }
        catch (InvalidOperationException)
        {
            isRefused = true;
        }

        Assert.True(isRefused);
    }

    // A dark spot on a body that bends, such as an eye, is still there with a fifteenth of the triangles, and so is one as bright as what is
    // around it that only its alpha tells apart, such as a cap's edge on a forehead. On everything else colour counts
    // for nothing: a mesh without bones, such as a rock or a tree with its wind words, and a bending one of a single colour come out the
    // same to the bit, whatever the colour.
    [Fact]
    public void Simplify_CountsColourAndAlphaOnlyOnABendingMeshOfSeveral()
    {
        const uint White = 0xFFFFFFFF, Dark = 0xFF000000, Other = 0x40FFFFFF;
        var spotted = Reduced(isBending: true, static at => IsSpot(at) ? Dark : White);
        Assert.Contains(spotted, static vertex => vertex.Color == Dark);
        Assert.Contains(Reduced(isBending: true, static at => IsSpot(at) ? Other : White), static vertex => vertex.Color == Other);
        Assert.Equal(Places(Reduced(isBending: true, static _ => White)), Places(Reduced(isBending: true, static _ => 0xFF204080)));
        Assert.Equal(Places(Reduced(isBending: false, static _ => White)), Places(Reduced(isBending: false, static at => IsSpot(at) ? Dark : White)));
        Assert.Equal(Places(Reduced(isBending: false, static _ => White)), Places(Reduced(isBending: false, static at => IsSpot(at) ? Other : White)));

        static bool IsSpot(Vector3 at) => Math.Abs(at.Y - 0.875f) < 0.03f && at.X > 0.04f;

        static Vector3[] Places(MeshFileVertex[] corners) => [.. corners.Select(static vertex => vertex.Position)];

        // The corners of the triangles that are left, in their order.
        static MeshFileVertex[] Reduced(bool isBending, Func<Vector3, uint> colour)
        {
            var (joints, _, limbs) = Rope();
            var scratch = new GenScratch(64 << 20);
            var mesh = MeshDraft.Take(scratch, 20_000, 100_000);
            var simple = MeshDraft.Take(scratch, 20_000, 100_000);
            AddLimb(ref mesh, joints, limbs[0].Bones, limbs[0].End, limbs[0].Radius);
            if (!isBending)
            {
                var stiff = MeshDraft.Take(scratch, 20_000, 100_000);
                foreach (ref readonly var vertex in mesh.Vertices)
                {
                    stiff.AddVertex(vertex with { TexCoord1 = default });
                }

                for (var k = 0; k < mesh.Indices.Length; k += 3)
                {
                    stiff.AddTriangle((int)mesh.Indices[k], (int)mesh.Indices[k + 1], (int)mesh.Indices[k + 2]);
                }

                mesh = stiff;
            }

            foreach (ref var vertex in mesh.Vertices)
            {
                vertex = vertex with { Color = colour(vertex.Position) };
            }

            mesh.Normals();
            _ = mesh.Simplify(ref simple, mesh.Triangles / 15, maxError: 0.001f);
            var corners = new MeshFileVertex[simple.IndexCount];
            for (var k = 0; k < corners.Length; k++)
            {
                corners[k] = simple.Vertices[(int)simple.Indices[k]];
            }

            return corners;
        }
    }

    private static (ImmutableArray<Vector3> Joints, int[] Parents, (int[] Bones, Vector3 End, float Radius)[] Limbs) Rope() =>
        ([.. Enumerable.Range(0, 8).Select(static i => new Vector3(0, i * 0.25f, 0))], [.. Enumerable.Range(-1, 8)], [([0, 1, 2, 3, 4, 5, 6, 7], new Vector3(0, 2, 0), 0.06f)]);

    private static (ImmutableArray<Vector3> Joints, int[] Parents, (int[] Bones, Vector3 End, float Radius)[] Limbs) Body()
    {
        var bones = ImmutableArray.CreateBuilder<Bone>();
        bones.Add(new Bone(-1, new Vector3(0, 1, -0.5f)));
        bones.Add(new Bone(0, new Vector3(0, 1, 0.1f)));
        bones.Add(new Bone(1, new Vector3(0, 1.1f, 0.5f)));
        var legs = ImmutableArray.CreateBuilder<Leg>();
        var limbs = new List<(int[] Bones, Vector3 End, float Radius)> { ([0, 1, 2], new Vector3(0, 1.4f, 0.9f), 0.18f) };
        foreach (var (x, z, on) in ((float, float, int)[])[(0.14f, -0.4f, 0), (-0.14f, -0.4f, 0), (0.14f, 0.4f, 1), (-0.14f, 0.4f, 1)])
        {
            var upper = bones.Count;
            bones.Add(new Bone(on, new Vector3(x, 0.95f, z)));
            bones.Add(new Bone(upper, new Vector3(x, 0.5f, z)));
            bones.Add(new Bone(upper + 1, new Vector3(x, 0.1f, z)));
            legs.Add(new Leg(upper, upper + 1, upper + 2, new Vector3(x, 0, z), Vector3.UnitZ));
            limbs.Add(([upper, upper + 1, upper + 2], new Vector3(x, 0, z), 0.06f));
        }

        var skeleton = new Skeleton(bones.ToImmutable(), legs.ToImmutable());
        return (skeleton.Joints, [.. skeleton.Bones.Select(static bone => bone.Parent)], [.. limbs]);
    }

    // A closed tube along a chain of bones, soft for a third of a bone on either side of each joint.
    private static void AddLimb(ref MeshDraft mesh, ImmutableArray<Vector3> joints, int[] bones, Vector3 end, float radius)
    {
        const int Sides = 16;
        const int Rings = 12;
        var first = mesh.VertexCount;
        var rings = 0;
        for (var b = 0; b < bones.Length; b++)
        {
            var (from, to) = (joints[bones[b]], b + 1 < bones.Length ? joints[bones[b + 1]] : end);
            var along = Vector3.Normalize(to - from);
            var across = Vector3.Normalize(Vector3.Cross(along, MathF.Abs(along.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
            for (var r = b == 0 ? 0 : 1; r <= Rings; r++, rings++)
            {
                var t = r / (float)Rings;
                var weights = t < 1 / 3f && b > 0 ? BoneWeights.Between(bones[b - 1], bones[b], 0.5f + (1.5f * t))
                    : t > 2 / 3f && b + 1 < bones.Length ? BoneWeights.Between(bones[b], bones[b + 1], 1.5f * (t - (2 / 3f)))
                    : BoneWeights.On(bones[b]);
                for (var s = 0; s < Sides; s++)
                {
                    var (sin, cos) = MathF.SinCos(s * MathF.Tau / Sides);
                    var place = Vector3.Lerp(from, to, t) + (((across * cos) + (Vector3.Cross(along, across) * sin)) * radius);
                    mesh.Weigh(mesh.AddVertex(new MeshFileVertex { Position = place, Color = uint.MaxValue }), weights);
                }
            }
        }

        for (var r = 0; r < rings - 1; r++)
        {
            for (var s = 0; s < Sides; s++)
            {
                var (a, b) = (first + (r * Sides) + s, first + (r * Sides) + ((s + 1) % Sides));
                mesh.AddTriangle(a, b, b + Sides);
                mesh.AddTriangle(a, b + Sides, a + Sides);
            }
        }

        for (var s = 1; s < Sides - 1; s++)
        {
            var last = first + ((rings - 1) * Sides);
            mesh.AddTriangle(first, first + s + 1, first + s);
            mesh.AddTriangle(last, last + s, last + s + 1);
        }
    }

    // Every bone turned by an angle against its parent, about axes that change from bone to bone.
    private static (Vector3 Place, Quaternion Turn)[] Turned(ImmutableArray<Vector3> joints, int[] parents, float angle)
    {
        var pose = new (Vector3 Place, Quaternion Turn)[joints.Length];
        for (var i = 0; i < pose.Length; i++)
        {
            var own = Quaternion.CreateFromAxisAngle(i % 3 == 2 ? Vector3.UnitZ : Vector3.UnitX, i % 2 == 0 ? angle : angle * 0.6f);
            pose[i] = parents[i] < 0 ? (joints[i], own)
                : (pose[parents[i]].Place + Vector3.Transform(joints[i] - joints[parents[i]], pose[parents[i]].Turn), pose[parents[i]].Turn * own);
        }

        return pose;
    }

    // Where a pose puts a level's vertices, each a mix of where its bones would have it.
    private static Vector3[] Bent(DetailLevel level, ImmutableArray<Vector3> joints, (Vector3 Place, Quaternion Turn)[] pose)
    {
        Assert.Equal(level.Vertices.Length, level.Weights.Length);
        var bent = new Vector3[level.Vertices.Length];
        for (var v = 0; v < bent.Length; v++)
        {
            for (var k = 0; k < BoneWeights.MaxBones; k++)
            {
                var (bone, share) = level.Weights[v][k];
                bent[v] += (pose[bone].Place + Vector3.Transform(level.Vertices[v].Position - joints[bone], pose[bone].Turn)) * (share / (float)BoneWeights.Whole);
            }
        }

        return bent;
    }

    private static MeshFileMaterial Bark => new(
        Vector4.One, new Vector4(0, 0, 0, 1), 0, 1, 1, 1, 0.5f, MeshFileAlphaMode.Opaque, 0, 0,
        MeshFileTextureSlot.None, MeshFileTextureSlot.None, MeshFileTextureSlot.None, MeshFileTextureSlot.None, MeshFileTextureSlot.None);

    // The distance from a point to the nearest triangle of a mesh.
    private static float Distance(Vector3 point, in MeshDraft mesh)
    {
        var best = float.MaxValue;
        var v = mesh.Vertices;
        var i = mesh.Indices;
        for (var k = 0; k < i.Length; k += 3)
        {
            var closest = Closest(point, v[(int)i[k]].Position, v[(int)i[k + 1]].Position, v[(int)i[k + 2]].Position);
            best = Math.Min(best, Vector3.Distance(point, closest));
        }

        return best;
    }

    // Ericson, Real-Time Collision Detection, 5.1.5: the closest point of triangle abc to p.
    private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var (ab, ac, ap) = (b - a, c - a, p - a);
        var (d1, d2) = (Vector3.Dot(ab, ap), Vector3.Dot(ac, ap));
        if (d1 <= 0 && d2 <= 0)
        {
            return a;
        }

        var bp = p - b;
        var (d3, d4) = (Vector3.Dot(ab, bp), Vector3.Dot(ac, bp));
        if (d3 >= 0 && d4 <= d3)
        {
            return b;
        }

        var vc = (d1 * d4) - (d3 * d2);
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
        {
            return a + (ab * (d1 / (d1 - d3)));
        }

        var cp = p - c;
        var (d5, d6) = (Vector3.Dot(ab, cp), Vector3.Dot(ac, cp));
        if (d6 >= 0 && d5 <= d6)
        {
            return c;
        }

        var vb = (d5 * d2) - (d1 * d6);
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
        {
            return a + (ac * (d2 / (d2 - d6)));
        }

        var va = (d3 * d6) - (d5 * d4);
        if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0)
        {
            return b + ((c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6))));
        }

        var denominator = 1 / (va + vb + vc);
        return a + (ab * (vb * denominator)) + (ac * (vc * denominator));
    }
}
