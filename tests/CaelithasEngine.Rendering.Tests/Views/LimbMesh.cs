using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Tests.Views;

// A plain body of round limbs on bones, to see posed meshes bend: each limb one closed tube along a chain of bones, soft at
// every joint between two of them, with vertices of its own in each Detail Level.
internal sealed class LimbMesh
{
    // Sides around and rings along a bone, level by level, and the height on screen each level draws down to.
    private static readonly (int Sides, int Rings, float SwitchHeight)[] Finish = [(14, 10, 0.25f), (8, 6, 0.1f), (6, 3, 0.04f), (5, 2, 0)];

    private readonly List<MeshVertex> _vertices = [];
    private readonly List<uint> _indices = [];
    private readonly List<BoneWeights> _weights = [];

    private LimbMesh(ImmutableArray<Vector3> joints, ReadOnlySpan<Limb> limbs, int levels)
    {
        Levels = new MeshDetailLevel[levels];
        for (var level = 0; level < levels; level++)
        {
            var first = _indices.Count;
            foreach (var limb in limbs)
            {
                Add(joints, limb, Finish[level].Sides, Finish[level].Rings);
            }

            Levels[level] = new MeshDetailLevel(first, _indices.Count - first, level == levels - 1 ? 0 : Finish[level].SwitchHeight);
        }

        Bones = new MeshBones(joints, [.. _weights]);
    }

    public MeshVertex[] Vertices => [.. _vertices];

    public uint[] Indices => [.. _indices];

    public MeshDetailLevel[] Levels { get; }

    public MeshBones Bones { get; }

    // A chain of bones, the first at its foot, and where the last one ends; its radius at each joint and at that end.
    public readonly record struct Limb(int[] Bones, Vector3 End, float[] Radii);

    // A tube up +y from its foot, a bone every length / bones: no legs, no Skeleton.
    public static LimbMesh Tube(int bones, float length, float radius, int levels = 4)
    {
        var joints = Enumerable.Range(0, bones).Select(i => new Vector3(0, length * i / bones, 0)).ToImmutableArray();
        var limb = new Limb([.. Enumerable.Range(0, bones)], new Vector3(0, length, 0), [.. Enumerable.Range(0, bones + 1).Select(i => radius * (1 - (0.6f * i / bones)))]);
        return new LimbMesh(joints, [limb], levels);
    }

    // The tube's bones when each turns by this much about the axis from the one below it.
    public static BoneTransform[] Curl(LimbMesh tube, Vector3 axis, float angle)
    {
        var joints = tube.Bones.Joints;
        var pose = new BoneTransform[joints.Length];
        pose[0] = new BoneTransform(joints[0], Quaternion.Identity);
        for (var i = 1; i < pose.Length; i++)
        {
            pose[i] = new BoneTransform(
                pose[i - 1].Position + Vector3.Transform(joints[i] - joints[i - 1], pose[i - 1].Rotation),
                Quaternion.Normalize(pose[i - 1].Rotation * Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), angle)));
        }

        return pose;
    }

    // The body as a Generator hands one over: Level 0 as it is, and the others simplified from it, each vertex on its bones.
    public MeshBundle Bundle()
    {
        var scratch = new GenScratch(32 << 20);
        var mesh = MeshDraft.Take(scratch, 10_000, 60_000);
        var simple = MeshDraft.Take(scratch, 10_000, 60_000);
        foreach (var index in _indices[..Levels[0].IndexCount])
        {
            for (var v = mesh.VertexCount; v <= index; v++)
            {
                var (p, n, t) = (_vertices[v].Position, _vertices[v].Normal, _vertices[v].Tangent);
                mesh.Weigh(mesh.AddVertex(new MeshFileVertex
                {
                    Position = new Vector3(p.X, p.Y, p.Z), Normal = new Vector3(n.X, n.Y, n.Z), Tangent = new Vector4(t.X, t.Y, t.Z, t.W),
                    TexCoord0 = new Vector2(_vertices[v].TexCoord.X, _vertices[v].TexCoord.Y), Color = _vertices[v].Color,
                }), _weights[v]);
            }
        }

        for (var i = 0; i < Levels[0].IndexCount; i += 3)
        {
            mesh.AddTriangle((int)_indices[i], (int)_indices[i + 1], (int)_indices[i + 2]);
        }

        var budgets = new DetailBudgets(10_000, 1_500, 600, 300);
        var levels = new DetailLevel[MeshBundle.LevelCount];
        levels[0] = mesh.ToDetailLevel(switchScreenHeight: Finish[0].SwitchHeight);
        for (var n = 1; n < levels.Length; n++)
        {
            var result = mesh.Simplify(ref simple, budgets.Of(n), maxError: 0.002f * n);
            levels[n] = simple.ToDetailLevel(result.Error, Finish[n].SwitchHeight);
        }

        return MeshBundle.Create(levels, budgets, PhysicsDescription.None, joints: Bones.Joints);
    }

    // The same body bent for good by a pose, as a mesh without bones: what a posed one must look like.
    public MeshVertex[] Baked(ReadOnlySpan<BoneTransform> pose)
    {
        var rows = PosedShape.RowsOf(Bones, pose);
        return [.. _vertices.Select((v, i) => v with { Position = PosedShape.Bent(rows, Bones.Weights[i], v.Position) })];
    }

    // A plain four-legged animal, 1 m at the hip, on the Skeleton and gait a GaitDriver walks.
    public static (LimbMesh Mesh, Skeleton Skeleton, Gait Gait) FourLegged(int levels = 4)
    {
        var bones = ImmutableArray.CreateBuilder<Bone>();
        var legs = ImmutableArray.CreateBuilder<Leg>();
        bones.Add(new Bone(-1, new Vector3(0, 0.98f, -0.3f)));
        bones.Add(new Bone(0, new Vector3(0, 1.0f, 0.3f)));
        bones.Add(new Bone(1, new Vector3(0, 1.12f, 0.55f)));
        bones.Add(new Bone(2, new Vector3(0, 1.5f, 0.75f)));
        bones.Add(new Bone(0, new Vector3(0, 1.0f, -0.55f)));
        bones.Add(new Bone(4, new Vector3(0, 0.9f, -0.68f)));
        var limbs = new List<Limb>
        {
            new([0, 1, 2, 3], new Vector3(0, 1.42f, 1.08f), [0.21f, 0.22f, 0.15f, 0.1f, 0.05f]),
            new([4, 5], new Vector3(0, 0.75f, -0.74f), [0.06f, 0.04f, 0.02f]),
        };
        foreach (var (side, isFore) in ((float, bool)[])[(1, false), (1, true), (-1, false), (-1, true)])
        {
            var (x, z) = (0.14f * side, isFore ? 0.36f : -0.4f);
            var upper = bones.Count;
            var bend = isFore ? 0.04f : -0.05f;
            bones.Add(new Bone(isFore ? 1 : 0, new Vector3(x, 0.9f, z)));
            bones.Add(new Bone(upper, new Vector3(x, 0.5f, z - bend)));
            bones.Add(new Bone(upper + 1, new Vector3(x, 0.1f, z)));
            legs.Add(new Leg(upper, upper + 1, upper + 2, new Vector3(x, 0, z + 0.02f), new Vector3(0, 0, isFore ? 1 : -1)));
            limbs.Add(new Limb([upper, upper + 1, upper + 2], new Vector3(x, 0, z + 0.02f), [0.1f, 0.055f, 0.04f, 0.045f]));
        }

        var gait = new Gait { Phases = [0, 0.25f, 0.5f, 0.75f], Duty = 0.65f, Stride = 1.5f, Speed = 1.3f, Lift = 0.1f, Bob = 0.02f, Sway = 0.02f };
        var skeleton = new Skeleton(bones.ToImmutable(), legs.ToImmutable(), head: 3);
        return (new LimbMesh([.. skeleton.Bones.Select(static b => b.Position)], [.. limbs], levels), skeleton, gait);
    }

    private void Add(ImmutableArray<Vector3> joints, in Limb limb, int sides, int ringsPerBone)
    {
        var count = limb.Bones.Length;
        var points = new Vector3[count + 1];
        for (var i = 0; i < count; i++)
        {
            points[i] = joints[limb.Bones[i]];
        }

        points[count] = limb.End;

        // Rings with a radius, how far each leans back from its own middle (the round ends) and what they hang on.
        var rings = new List<(Vector3 Centre, float Radius, float Lean, BoneWeights Weights, int Bone)>();
        var ahead = Vector3.Normalize(points[1] - points[0]);
        foreach (var turn in (float[])[MathF.PI / 2, MathF.PI / 3, MathF.PI / 6])
        {
            rings.Add((points[0] - (ahead * limb.Radii[0] * MathF.Sin(turn)), limb.Radii[0] * MathF.Cos(turn), -MathF.Sin(turn), BoneWeights.On(limb.Bones[0]), 0));
        }

        for (var i = 0; i < count; i++)
        {
            for (var r = i == 0 ? 0 : 1; r <= ringsPerBone; r++)
            {
                var t = r / (float)ringsPerBone;
                rings.Add((Vector3.Lerp(points[i], points[i + 1], t), float.Lerp(limb.Radii[i], limb.Radii[i + 1], t), 0, Weights(limb.Bones, i, t), i));
            }
        }

        ahead = Vector3.Normalize(points[count] - points[count - 1]);
        foreach (var turn in (float[])[MathF.PI / 6, MathF.PI / 3, MathF.PI / 2])
        {
            rings.Add((points[count] + (ahead * limb.Radii[count] * MathF.Sin(turn)), limb.Radii[count] * MathF.Cos(turn), MathF.Sin(turn), BoneWeights.On(limb.Bones[count - 1]), count - 1));
        }

        var across = Vector3.Normalize(Vector3.Cross(points[1] - points[0], MathF.Abs(ahead.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
        var from = (uint)_vertices.Count;
        foreach (var (centre, radius, lean, weights, bone) in rings)
        {
            var along = Vector3.Normalize(points[bone + 1] - points[bone]);
            across = Vector3.Normalize(across - (along * Vector3.Dot(across, along)));
            var up = Vector3.Cross(along, across);
            var color = (bone & 1) == 0 ? 0xFF6A8FB0u : 0xFF4A6A8Cu;
            for (var s = 0; s < sides; s++)
            {
                var (sin, cos) = MathF.SinCos(s * MathF.Tau / sides);
                var out1 = (across * cos) + (up * sin);
                var normal = Vector3.Normalize((out1 * MathF.Sqrt(1 - (lean * lean))) + (along * lean));
                _vertices.Add(new MeshVertex(To(centre + (out1 * radius)), To(normal), new float4(To(along), 1), new float2(s / (float)sides, 0), color));
                _weights.Add(weights);
            }
        }

        for (var r = 0u; r < rings.Count - 1; r++)
        {
            for (var s = 0u; s < sides; s++)
            {
                var (a, b) = (from + (r * (uint)sides) + s, from + (r * (uint)sides) + ((s + 1) % (uint)sides));
                var (c, d) = (a + (uint)sides, b + (uint)sides);
                _indices.AddRange([a, b, d, a, d, c]);
            }
        }
    }

    // Half each at a joint, and one bone's alone past a third of its length.
    private static BoneWeights Weights(int[] bones, int i, float t)
    {
        const float Soft = 1f / 3;
        var toFirst = i > 0 ? Math.Clamp(1 - (t / Soft), 0, 1) : 0;
        var toNext = i < bones.Length - 1 ? Math.Clamp(1 - ((1 - t) / Soft), 0, 1) : 0;
        return toFirst > 0 ? BoneWeights.Between(bones[i], bones[i - 1], 0.5f * toFirst)
            : toNext > 0 ? BoneWeights.Between(bones[i], bones[i + 1], 0.5f * toNext)
            : BoneWeights.On(bones[i]);
    }

    private static float3 To(Vector3 v) => new(v.X, v.Y, v.Z);
}
