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

    // A camera 182 m from a level-8 Node whose vertices lie 35 km from its Origin: two such Nodes store a shared point
    // 0.5 mm apart, which a tolerance without the Chunks' own float storage (0.46 mm there) failed.
    private const string NearAWideNode = "deSgoltUvDE1";

    // The PR suite checks the pinned camera, about 0.2 s; the Slow variant sweeps 200 random ones nightly.
    [Fact]
    public void Morphed_Nodes_meet_every_neighbour_along_their_shared_edges() => MeetAlongSharedEdges(NearAWideNode, iter: 1);

    [Fact]
    [Trait("Category", "Slow")]
    public void Morphed_Nodes_meet_every_neighbour_along_their_shared_edges_for_many_cameras() => MeetAlongSharedEdges(seed: null, iter: 200);

    private static void MeetAlongSharedEdges(string? seed, long iter)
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
                    foreach (var (edge, points) in edges.Lines)
                    {
                        var across = node.Neighbour(edge);
                        var theirs = nearest.Keys.Where(m => m != node && Covers(m, across)).ToArray();
                        if (theirs.Length == 0 || (theirs[0].Level > across.Level && theirs.Length < 4))
                        {
                            continue; // the neighbour was not among the Nodes built
                        }

                        checkedEdges++;
                        // Only their edges facing back: with balanced levels, the ones whose neighbour region is this Node,
                        // its parent or one of its children.
                        var lines = theirs
                            .SelectMany(m => nearest[m].Lines.Where(l => Covers(node, m.Neighbour(l.Key)) || Covers(m.Neighbour(l.Key), node)))
                            .Select(l => l.Value)
                            .ToArray();
                        var stored = edges.Precision + theirs.Max(m => nearest[m].Precision);
                        foreach (var point in points)
                        {
                            var gap = lines.Min(line => DistanceTo(line, point));

                            // Rounding the morph cannot remove: both sides store the shared ground points as floats
                            // relative to their own Origin (`stored`, which grows with the Node's size; a real seam the
                            // Skirts close, see terrain-rendering.md), and the camera-relative sum and the morph round
                            // again in float at the point's distance. A crack the morph or snap leaves is the height
                            // between levels, metres at these levels.
                            var tolerance = stored + 1e-4 + (2e-6 * Length(point));
                            Assert.True(gap <= tolerance, $"{node}'s {edge} edge leaves a {gap:G3} m gap {Length(point):F0} m from the camera.");
                        }
                    }
                }

                Assert.True(checkedEdges > 0);
            },
            seed: seed,
            iter: iter);
    }

    // A Node's four edges as drawn: each lattice vertex on it morphed by the vertex shader's rule, camera-relative.
    // `Precision` bounds how far a drawn edge point strays from the exact one through the Chunk's float storage: a
    // float rounds a vertex by at most |v| 2^-24, and the morph's midpoint rounds once more.
    private static (Dictionary<NodeEdges, double3[]> Lines, double Precision) Edges(TerrainSurface surface, SelectedNode selected, in DetailView view, double3 camera)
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

        var farthest = 0.0;
        foreach (var vertex in chunk.Vertices)
        {
            farthest = Math.Max(farthest, Length(Wide(vertex)));
        }

        const int last = SurfaceChunk.Quads;
        var k = Enumerable.Range(0, SurfaceChunk.Samples).ToArray();
        return (new Dictionary<NodeEdges, double3[]>
        {
            [NodeEdges.MinX] = [.. k.Select(j => Drawn(0, j))],
            [NodeEdges.MaxX] = [.. k.Select(j => Drawn(last, j))],
            [NodeEdges.MinY] = [.. k.Select(i => Drawn(i, 0))],
            [NodeEdges.MaxY] = [.. k.Select(i => Drawn(i, last))],
        }, 2 * farthest * Math.ScaleB(1, -24));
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
