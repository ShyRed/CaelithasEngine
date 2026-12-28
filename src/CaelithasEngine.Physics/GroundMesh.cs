using Brutal.JoltApi;
using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Physics;

/// <summary>Makes the Jolt mesh of a Surface Chunk. One for each thread at a time: it holds the buffers.</summary>
internal sealed class GroundMesh
{
    private readonly float3[] _vertices = new float3[SurfaceChunk.Samples * SurfaceChunk.Samples];
    private readonly IndexedTriangle[] _triangles = new IndexedTriangle[SurfaceChunk.Quads * SurfaceChunk.Quads * 2];
    private bool? _isOutward;

    /// <summary>The shape, which the caller disposes once, around <paramref name="centre"/>.</summary>
    /// <remarks>The very points that are drawn at this level, each quad split from <c>(i, j)</c> to <c>(i + 1, j + 1)</c> as
    /// terrain splits it (<see cref="ISurface.LevelError"/>). Two chunks share the points of their border to the bit, and
    /// each rounds them only against its own centre.</remarks>
    public Shape Build(SurfaceChunk chunk, out double3 centre)
    {
        const int Side = SurfaceChunk.Samples;
        var points = chunk.Points;
        centre = points[SurfaceChunk.IndexOf(SurfaceChunk.Quads / 2, SurfaceChunk.Quads / 2)];
        for (var j = 0; j < Side; j++)
        {
            for (var i = 0; i < Side; i++)
            {
                _vertices[(j * Side) + i] = Axes.ToFloat(points[SurfaceChunk.IndexOf(i, j)] - centre);
            }
        }

        // Jolt's triangles have a front, and faces of the cube may run either way round.
        var corner = points[SurfaceChunk.IndexOf(0, 0)];
        var across = double3.Cross(points[SurfaceChunk.IndexOf(SurfaceChunk.Quads, 0)] - corner, points[SurfaceChunk.IndexOf(0, SurfaceChunk.Quads)] - corner);
        Wind(double3.Dot(across, centre) > 0);

        using var settings = MeshShapeSettings.Create(_vertices, _triangles, []);
        return settings.CreateShape();
    }

    private void Wind(bool outward)
    {
        if (_isOutward == outward)
        {
            return;
        }

        _isOutward = outward;
        var count = 0;
        for (var j = 0; j < SurfaceChunk.Quads; j++)
        {
            for (var i = 0; i < SurfaceChunk.Quads; i++)
            {
                var a = (uint)((j * SurfaceChunk.Samples) + i);
                var (b, c, d) = (a + 1, a + SurfaceChunk.Samples, a + SurfaceChunk.Samples + 1);
                _triangles[count++] = outward ? IndexedTriangle.Create(a, b, d, 0, 0) : IndexedTriangle.Create(a, d, b, 0, 0);
                _triangles[count++] = outward ? IndexedTriangle.Create(a, d, c, 0, 0) : IndexedTriangle.Create(a, c, d, 0, 0);
            }
        }
    }
}
