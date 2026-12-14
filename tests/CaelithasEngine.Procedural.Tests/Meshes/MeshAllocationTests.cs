using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Tests.Meshes;

/// <summary>The mesh ops on a 20,000-triangle mesh allocate nothing; a Detail Level allocates only its own arrays.</summary>
[Collection(SerialTests.Name)]
public sealed class MeshAllocationTests
{
    private const int Size = 40; // 19,200 triangles

    [Fact]
    public void Ops_20000Triangles_AllocateNothingButTheirDetailLevel()
    {
        var scratch = new GenScratch(64 << 20);
        var triangles = 0;

        Allocations.AssertNone(() =>
        {
            scratch.Reset();
            var mesh = NoisySphere.Take(scratch, Size, seed: 5, spare: NoisySphere.Indices(2));
            var simple = MeshDraft.Take(scratch, NoisySphere.Vertices(Size), NoisySphere.Indices(Size));
            var part = MeshDraft.Take(scratch, 1_000, 1_000);
            NoisySphere.Fill(ref part, 2, seed: 6);
            mesh.Weld();
            mesh.StartPart(1);
            mesh.Append(part, new MeshTransform(Vector3.UnitY, Quaternion.Identity, 0.5f));
            mesh.Normals();
            mesh.ProjectUvs(UvProjection.Box, 1);
            mesh.Tangents();
            mesh.Bend(0.1f);
            mesh.Twist(0.2f);
            mesh.Simplify(ref simple, 2_000, 0.01f);
            simple.Unweld();
            simple.Normals(NormalSmoothing.PerVertex);
            triangles += simple.Triangles;
        }, runs: 5);

        Assert.True(triangles > 0);

        // Making a Detail Level allocates its own arrays and nothing more.
        scratch.Reset();
        var level0 = NoisySphere.Take(scratch, Size, seed: 5);
        level0.Weld();
        level0.Normals();
        _ = level0.ToDetailLevel();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var level = level0.ToDetailLevel();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var payload = (level.Vertices.Length * 64L) + (level.Indices.Length * 4L) + (level.Submeshes.Length * 32L) + (level.Meshlets.Length * 64L)
            + (level.MeshletVertices.Length * 4L) + level.MeshletTriangles.Length;
        Assert.InRange(allocated, payload, payload + 512);
    }
}
