using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Rendering.Views;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

/// <summary>Meshes that bend, without a GPU: what a vertex hangs on, and the bounds that hold it in any pose.</summary>
public sealed class PosedShapeTests
{
    private const int Bones = 6;

    private static readonly Gen<Vector3> Points = Gen.Select(Gen.Float[-3, 3], Gen.Float[-3, 3], Gen.Float[-3, 3]).Select((x, y, z) => new Vector3(x, y, z));

    private static readonly Gen<BoneTransform> Turns = Gen.Select(Points, Points, Gen.Float[-MathF.PI, MathF.PI])
        .Select((at, axis, angle) => new BoneTransform(at, Quaternion.CreateFromAxisAngle(axis.Length() > 0.01f ? Vector3.Normalize(axis) : Vector3.UnitY, angle)));

    private static readonly Gen<(int Bone, float Weight)[]> Hung = Gen.Select(Gen.Int[0, Bones - 1], Gen.Float[0, 5])
        .Array[1, 7].Where(static w => w.Any(static x => x.Item2 > 0.001f));

    // Shares always make up the whole, the heaviest bone first, each within one share of its weight among the four kept.
    [Fact]
    public void Shares_of_a_vertex_add_up_to_the_whole_and_follow_its_weights()
    {
        Hung.Sample(hung =>
        {
            var weights = BoneWeights.Of(hung);
            var kept = hung.OrderByDescending(static w => w.Weight).Take(BoneWeights.MaxBones).ToArray();
            var sum = kept.Sum(static w => w.Weight);
            Assert.Equal(BoneWeights.Whole, Enumerable.Range(0, BoneWeights.MaxBones).Sum(i => weights[i].Share));
            for (var i = 0; i < kept.Length; i++)
            {
                Assert.InRange(weights[i].Share - (kept[i].Weight / sum * BoneWeights.Whole), -1.01, i == 0 ? 3.01 : 0.01);
            }
        });
    }

    // Whatever the bones do, the sphere holds every vertex where posing.slang puts it.
    [Fact]
    public void The_bounds_hold_every_vertex_in_any_pose()
    {
        Gen.Select(Points.Array[Bones], Turns.Array[Bones], Gen.Select(Points, Hung).Array[1, 40]).Sample((joints, pose, hung) =>
        {
            var vertices = hung.Select(static v => new MeshVertex(new float3(v.Item1.X, v.Item1.Y, v.Item1.Z), new float3(0, 1, 0))).ToArray();
            var bones = new MeshBones([.. joints], [.. hung.Select(static v => BoneWeights.Of(v.Item2))]);
            var rows = PosedShape.RowsOf(bones, pose);
            var sphere = PosedShape.Bounds(rows, PosedShape.SpheresOf(bones, vertices));
            for (var v = 0; v < vertices.Length; v++)
            {
                var bent = PosedShape.Bent(rows, bones.Weights[v], vertices[v].Position);
                var away = bent - new float3(sphere.X, sphere.Y, sphere.Z);
                var distance = MathF.Sqrt((away.X * away.X) + (away.Y * away.Y) + (away.Z * away.Z));
                Assert.True(distance <= sphere.W + 1e-5f, $"Vertex {v} lies {distance} m from the middle of a sphere of {sphere.W} m.");
            }
        });
    }

    [Fact]
    public void A_vertex_must_hang_on_a_bone_that_is_there()
    {
        var joints = ImmutableArray.Create(Vector3.Zero, Vector3.UnitY);
        Assert.Contains("bone 2", Assert.Throws<ArgumentException>(() => new MeshBones(joints, [BoneWeights.On(0), BoneWeights.On(2)])).Message, StringComparison.Ordinal);
        Assert.Contains("Vertex 1", Assert.Throws<ArgumentException>(() => new MeshBones(joints, [BoneWeights.On(0), default])).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => BoneWeights.Of([(1, 0f)]));
    }
}
