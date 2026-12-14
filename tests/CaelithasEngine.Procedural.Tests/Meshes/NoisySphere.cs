using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Tests.Meshes;

/// <summary>
/// A test mesh like a rock: a cube's six faces of n × n quads, pushed onto a unit sphere and roughened by gradient
/// noise. Each quad has its own four vertices, so a weld has work; UVs run 0 to 1 across each face, so the faces meet
/// at seams of equal positions. Built with exact arithmetic, so it is the same on every OS. n = 40 makes 19,200
/// triangles.
/// </summary>
internal static class NoisySphere
{
    private static readonly (double3 Normal, double3 U, double3 V)[] Faces =
    [
        (new(1, 0, 0), new(0, 1, 0), new(0, 0, 1)),
        (new(-1, 0, 0), new(0, 0, 1), new(0, 1, 0)),
        (new(0, 1, 0), new(0, 0, 1), new(1, 0, 0)),
        (new(0, -1, 0), new(1, 0, 0), new(0, 0, 1)),
        (new(0, 0, 1), new(1, 0, 0), new(0, 1, 0)),
        (new(0, 0, -1), new(0, 1, 0), new(1, 0, 0)),
    ];

    public static int Vertices(int n) => 6 * 6 * n * n;

    public static int Indices(int n) => 6 * 6 * n * n;

    /// <summary>Takes a draft from <paramref name="scratch"/> with room for <see cref="MeshDraft.Unweld"/>, and <paramref name="spare"/> more, and fills it.</summary>
    public static MeshDraft Take(GenScratch scratch, int n, ulong seed, int spare = 0)
    {
        var mesh = MeshDraft.Take(scratch, Vertices(n) + spare, Indices(n) + spare);
        Fill(ref mesh, n, seed);
        return mesh;
    }

    public static void Fill(ref MeshDraft mesh, int n, ulong seed)
    {
        var key = NoiseKey.From(Seed.From(seed));
        foreach (var (normal, u, v) in Faces)
        {
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    var a = Corner(key, normal, u, v, n, i, j);
                    var b = Corner(key, normal, u, v, n, i + 1, j);
                    var c = Corner(key, normal, u, v, n, i + 1, j + 1);
                    var d = Corner(key, normal, u, v, n, i, j + 1);
                    var (ia, ib, ic, id) = (mesh.AddVertex(a), mesh.AddVertex(b), mesh.AddVertex(c), mesh.AddVertex(d));
                    mesh.AddTriangle(ia, ib, ic);
                    mesh.AddTriangle(ia, ic, id);
                }
            }
        }
    }

    private static MeshFileVertex Corner(in NoiseKey key, double3 normal, double3 u, double3 v, int n, int i, int j)
    {
        var s = ((2.0 * i) / n) - 1;
        var t = ((2.0 * j) / n) - 1;
        var cube = normal + (u * s) + (v * t);
        var direction = cube / Math.Sqrt((cube.X * cube.X) + (cube.Y * cube.Y) + (cube.Z * cube.Z));
        var radius = 1 + (0.05 * GradientNoise.Sample(key, direction * 3));
        var position = direction * radius;
        return new MeshFileVertex(
            new Vector3((float)position.X, (float)position.Y, (float)position.Z),
            new Vector3((float)direction.X, (float)direction.Y, (float)direction.Z),
            Vector4.Zero,
            new Vector2((float)i / n, (float)j / n),
            Vector2.Zero,
            uint.MaxValue,
            0);
    }
}
