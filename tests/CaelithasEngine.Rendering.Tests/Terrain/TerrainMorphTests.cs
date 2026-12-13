using Brutal.Numerics;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe.Surfaces;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// The morph, through its CPU mirror of terrain.slang, on real Surface Chunks: for any camera, every edge vertex a
// selected Node draws, morphed and made camera-relative as the vertex shader does, lies on the edge its neighbour draws,
// whether the neighbour is as fine, coarser or finer. So no crack opens at any morph factor, up to float rounding.
public sealed class TerrainMorphTests
{
    private const int Built = 24;

    [Fact]
    public void Morphed_Nodes_meet_every_neighbour_along_their_shared_edges()
    {
        var surface = TerrainStreamingTests.Surface();
        var radius = surface.Radius;
        var component = Gen.Double[-1, 1];
        Gen.Select(component, component, component, Gen.Double[1.5, 5]).Sample(
            (a, b, c, altitudeLog) =>
            {
                var length = Math.Sqrt((a * a) + (b * b) + (c * c));
                if (length < 1e-3)
                {
                    return;
                }

                var up = new double3(a, b, c) * (1 / length);
                var camera = up * (radius + surface.Sample(up).Height + Math.Pow(10, altitudeLog));
                var view = DetailView.Perspective(camera, viewportHeight: 240, verticalFov: Math.PI / 3, pixelError: 4);
                var selected = new DetailSelector(8192).Select(surface, view).ToArray();

                // The Nodes nearest the camera, where levels change most: their drawn edges, camera-relative.
                var nearest = selected
                    .OrderBy(n => CubeSphere.Bounds(n.Node, radius, surface.Bounds(n.Node)).DistanceTo(camera))
                    .Take(Built)
                    .ToDictionary(n => n.Node, n => Edges(surface, n, view, camera));
                var checkedEdges = 0;
                foreach (var (node, edges) in nearest)
                {
                    foreach (var (edge, points) in edges)
                    {
                        var across = node.Neighbour(edge);
                        var theirs = nearest.Keys.Where(m => m != node && Covers(m, across)).ToArray();
                        if (theirs.Length == 0 || (theirs[0].Level > across.Level && theirs.Length < 4))
                        {
                            continue; // the neighbour was not among the Nodes built
                        }

                        checkedEdges++;
                        var lines = theirs.SelectMany(m => nearest[m].Values).ToArray();
                        foreach (var point in points)
                        {
                            var gap = lines.Min(line => DistanceTo(line, point));
                            var tolerance = 1e-4 + (2e-6 * Length(point));
                            Assert.True(gap <= tolerance, $"{node}'s {edge} edge leaves a {gap:G3} m gap {Length(point):F0} m from the camera.");
                        }
                    }
                }

                Assert.True(checkedEdges > 0);
            },
            iter: 12);
    }

    // A Node's four edges as drawn: each lattice vertex on it morphed by the vertex shader's rule, camera-relative.
    private static Dictionary<NodeEdges, double3[]> Edges(TerrainSurface surface, SelectedNode selected, in DetailView view, double3 camera)
    {
        var chunk = new SurfaceChunk();
        surface.Build(selected.Node, chunk);
        var offset = chunk.Origin - camera;
        var high = new float3((float)offset.X, (float)offset.Y, (float)offset.Z);
        var low = new float3((float)(offset.X - high.X), (float)(offset.Y - high.Y), (float)(offset.Z - high.Z));
        var relative = new CameraRelative(new float3(1, 0, 0), new float3(0, 1, 0), new float3(0, 0, 1), high, low);
        var range = TerrainMorph.Range(view, surface.Radius, selected.Node.Level);

        double3 Drawn(int i, int j)
        {
            var distance = Length(Wide(relative.Apply(chunk.Vertices[SurfaceChunk.IndexOf(i, j)])));
            var factor = TerrainMorph.EdgeFactor(i, j, selected.CoarserEdges, selected.FinerEdges, TerrainMorph.Factor((float)distance, range));
            return Wide(relative.Apply(TerrainMorph.Position(chunk.Vertices, i, j, factor)));
        }

        const int last = SurfaceChunk.Quads;
        var k = Enumerable.Range(0, SurfaceChunk.Samples).ToArray();
        return new Dictionary<NodeEdges, double3[]>
        {
            [NodeEdges.MinX] = [.. k.Select(j => Drawn(0, j))],
            [NodeEdges.MaxX] = [.. k.Select(j => Drawn(last, j))],
            [NodeEdges.MinY] = [.. k.Select(i => Drawn(i, 0))],
            [NodeEdges.MaxY] = [.. k.Select(i => Drawn(i, last))],
        };
    }

    // Whether a Node lies over `region`: the region itself, an ancestor of it, or one of its children.
    private static bool Covers(NodeId node, NodeId region)
    {
        if (node.Level > region.Level)
        {
            return node.Parent == region;
        }

        var at = region;
        while (at.Level > node.Level)
        {
            at = at.Parent;
        }

        return at == node;
    }

    private static double DistanceTo(double3[] line, double3 point)
    {
        var best = double.MaxValue;
        for (var i = 0; i + 1 < line.Length; i++)
        {
            var segment = line[i + 1] - line[i];
            var t = Math.Clamp(Dot(point - line[i], segment) / Math.Max(Dot(segment, segment), 1e-300), 0, 1);
            best = Math.Min(best, Length(point - (line[i] + (segment * t))));
        }

        return best;
    }

    private static double3 Wide(float3 v) => new(v.X, v.Y, v.Z);

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 v) => Math.Sqrt(Dot(v, v));
}
