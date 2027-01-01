using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Rendering.Views;

// The shape a pose gives a mesh with bones (docs/design/posed-meshes.md): a mesh of its own in the mesh table, with the
// source mesh's triangles and materials and its own run of vertices, which the posing pass writes. The run holds the levels
// from Held on, twice: this Frame's and, for the motion, the last one's. Owned by the main thread.
internal sealed class PosedShape
{
    // How many Frames a finer level than any View needs is kept, so that a body at a switch doesn't take and give back its run.
    private const int KeepFrames = 120;

    // A bone's rows are rounded, and so is the mix of them: the sphere is this much larger.
    private const float Slack = 1.0001f;

    private readonly MeshBuffer _buffer;
    private readonly float4[] _rows;
    private int _coarserFrames;
    private bool _isBent;
    private int _half;

    public PosedShape(Mesh source, MeshBuffer buffer)
    {
        (Source, _buffer) = (source, buffer);
        _rows = new float4[source.Bones!.Joints.Length * 3];
        Mesh = new Mesh(source, buffer, this);
    }

    public Mesh Source { get; }

    // Its row in the mesh table, which its instance draws.
    public Mesh Mesh { get; }

    // Three rows a bone, from the mesh's axes at rest to its axes now, as posing.slang reads them.
    public ReadOnlySpan<float4> Rows => _rows;

    // A number of its own for each pose it was given: what it casts changes with it (ViewPass.RowSignature).
    public long Stamp { get; private set; }

    // Whether its run doesn't hold its pose, or not all the levels that show.
    public bool IsStale { get; private set; }

    // Its instance's MeshInstance.SwitchScale.
    public float SwitchScale { get; set; } = 1;

    // The finest level its run holds; -1 while it has none.
    public int Held { get; private set; } = -1;

    // In vertices, from where a vertex lies now to where the last Frame's lies; 0 while its shape is the last Frame's.
    public int Back { get; private set; }

    // What a draw adds to the source mesh's indices to find this Frame's vertices.
    public int VertexOffset => (int)(Mesh.Placement.Start + (_half * (long)Run.Count)) - Run.First;

    // The source's vertices its run holds.
    public (int First, int Count) Run => Source.HeldFrom(Held);

    // Returns whether the pose is another one than the last.
    [HotPath]
    public bool SetPose(ReadOnlySpan<BoneTransform> bones)
    {
        var joints = Source.Bones!.Joints;
        if (bones.Length != joints.Length)
        {
            ThrowOther(joints.Length, bones.Length);
        }

        // Before the first pose no row holds anything.
        var isNew = Write(joints, bones, _rows) || Stamp == 0;
        if (isNew)
        {
            Stamp++;
            IsStale = true;
            Mesh.Sphere = Bounds(_rows, Source.BoneSpheres);
        }

        return isNew;
    }

    // The finest level a View or a shadow may draw this Frame: makes room for it, and gives back what no longer shows.
    [HotPath]
    public void Hold(int level)
    {
        Back = 0;
        _coarserFrames = level > Held ? _coarserFrames + 1 : 0;
        if (Held >= 0 && level >= Held && _coarserFrames < KeepFrames)
        {
            return;
        }

        _buffer.FreeRun(Mesh);
        Held = level;
        _buffer.PlaceRun(Mesh, 2L * Run.Count);
        (_coarserFrames, _half, _isBent, IsStale) = (0, 0, false, true);
    }

    // Its next bend follows no last Frame's shape.
    public void Cut() => _isBent = false;

    // The posing pass writes its run now: where to.
    [HotPath]
    public long Bend()
    {
        // The first time, and after a cut, there is no last Frame's shape beside it.
        if (_isBent)
        {
            _half ^= 1;
            Back = _half == 0 ? Run.Count : -Run.Count;
        }

        (_isBent, IsStale) = (true, false);
        return Mesh.Placement.Start + (_half * (long)Run.Count);
    }

    public void Release() => _buffer.Release(Mesh);

    // Around every bone's sphere where its rows put it: a vertex is a mix of where its bones put it, so it lies among them.
    [HotPath]
    internal static float4 Bounds(ReadOnlySpan<float4> rows, ReadOnlySpan<float4> spheres)
    {
        var min = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var max = -min;
        for (var i = 0; i < spheres.Length; i++)
        {
            if (spheres[i].W >= 0)
            {
                var (c, r) = (Moved(rows, i, spheres[i]), spheres[i].W);
                min = new float3(MathF.Min(min.X, c.X - r), MathF.Min(min.Y, c.Y - r), MathF.Min(min.Z, c.Z - r));
                max = new float3(MathF.Max(max.X, c.X + r), MathF.Max(max.Y, c.Y + r), MathF.Max(max.Z, c.Z + r));
            }
        }

        var centre = (min + max) * 0.5f;
        var radius = 0f;
        for (var i = 0; i < spheres.Length; i++)
        {
            if (spheres[i].W >= 0)
            {
                var d = Moved(rows, i, spheres[i]) - centre;
                radius = MathF.Max(radius, MathF.Sqrt((d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z)) + spheres[i].W);
            }
        }

        return new float4(centre, radius * Slack);
    }

    // posing.slang's vertex on the CPU: the rest position by the mix of its bones' rows.
    internal static float3 Bent(ReadOnlySpan<float4> rows, BoneWeights weights, float3 rest)
    {
        var (row0, row1, row2) = (default(float4), default(float4), default(float4));
        for (var k = 0; k < BoneWeights.MaxBones; k++)
        {
            var (bone, share) = weights[k];
            var part = share * (1f / BoneWeights.Whole);
            row0 += rows[bone * 3] * part;
            row1 += rows[(bone * 3) + 1] * part;
            row2 += rows[(bone * 3) + 2] * part;
        }

        return new float3(Along(row0, rest), Along(row1, rest), Along(row2, rest));
    }

    // Per bone, a sphere at rest around the vertices that hang on it: xyz centre, w radius, below 0 for none.
    internal static float4[] SpheresOf(MeshBones bones, ReadOnlySpan<MeshVertex> vertices)
    {
        var count = bones.Joints.Length;
        var min = new float3[count];
        var max = new float3[count];
        Array.Fill(min, new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity));
        Array.Fill(max, new float3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity));
        for (var v = 0; v < vertices.Length; v++)
        {
            var p = vertices[v].Position;
            for (var k = 0; k < BoneWeights.MaxBones; k++)
            {
                if (bones.Weights[v][k] is var (bone, share) && share > 0)
                {
                    min[bone] = new float3(MathF.Min(min[bone].X, p.X), MathF.Min(min[bone].Y, p.Y), MathF.Min(min[bone].Z, p.Z));
                    max[bone] = new float3(MathF.Max(max[bone].X, p.X), MathF.Max(max[bone].Y, p.Y), MathF.Max(max[bone].Z, p.Z));
                }
            }
        }

        var spheres = new float4[count];
        for (var i = 0; i < count; i++)
        {
            spheres[i] = min[i].X <= max[i].X ? new float4((min[i] + max[i]) * 0.5f, 0) : new float4(0, 0, 0, -1);
        }

        for (var v = 0; v < vertices.Length; v++)
        {
            for (var k = 0; k < BoneWeights.MaxBones; k++)
            {
                if (bones.Weights[v][k] is var (bone, share) && share > 0)
                {
                    var c = spheres[bone];
                    var d = vertices[v].Position - new float3(c.X, c.Y, c.Z);
                    spheres[bone] = c with { W = MathF.Max(c.W, MathF.Sqrt((d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z))) };
                }
            }
        }

        return spheres;
    }

    private static float3 Moved(ReadOnlySpan<float4> rows, int bone, float4 sphere)
    {
        var c = new float3(sphere.X, sphere.Y, sphere.Z);
        return new float3(Along(rows[bone * 3], c), Along(rows[(bone * 3) + 1], c), Along(rows[(bone * 3) + 2], c));
    }

    private static float Along(float4 row, float3 p) => (row.X * p.X) + (row.Y * p.Y) + (row.Z * p.Z) + row.W;

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowOther(int joints, int bones) => throw new ArgumentException(
        $"The mesh has {joints} bones and the pose {bones}: give the pose of the Skeleton its MeshBones were made for.", nameof(bones));

    // A pose's rows for bones with these joints at rest; whether any differs from what rows held.
    internal static float4[] RowsOf(MeshBones bones, ReadOnlySpan<BoneTransform> pose)
    {
        var rows = new float4[pose.Length * 3];
        Write(bones.Joints, pose, rows);
        return rows;
    }

    [HotPath]
    private static bool Write(ImmutableArray<Vector3> joints, ReadOnlySpan<BoneTransform> pose, Span<float4> rows)
    {
        var isNew = false;
        for (var i = 0; i < pose.Length; i++)
        {
            var turn = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(pose[i].Rotation));

            // v' = R (v - joint at rest) + joint now. System.Numerics' matrices take row vectors, so its columns are the rows.
            var (from, to) = (joints[i], pose[i].Position);
            isNew |= Set(ref rows[i * 3], new Vector3(turn.M11, turn.M21, turn.M31), from, to.X, i);
            isNew |= Set(ref rows[(i * 3) + 1], new Vector3(turn.M12, turn.M22, turn.M32), from, to.Y, i);
            isNew |= Set(ref rows[(i * 3) + 2], new Vector3(turn.M13, turn.M23, turn.M33), from, to.Z, i);
        }

        return isNew;
    }

    private static bool Set(ref float4 row, Vector3 turn, Vector3 from, float to, int bone)
    {
        var next = new float4(turn.X, turn.Y, turn.Z, to - Vector3.Dot(turn, from));
        if (!float.IsFinite(next.X + next.Y + next.Z + next.W))
        {
            ThrowNowhere(bone);
        }

        var isNew = next.X != row.X || next.Y != row.Y || next.Z != row.Z || next.W != row.W;
        row = next;
        return isNew;
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowNowhere(int bone) =>
        throw new ArgumentException($"Bone {bone} is nowhere: its position and rotation must be finite, and its rotation not 0.");
}
