using Brutal.Numerics;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe.Surfaces;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// The morph and the camera-relative position, through their CPU mirror of terrain.slang, on real Surface Chunks: for
// any camera, every edge vertex a selected Node draws comes out bit-identical to the same vertex drawn by its
// neighbour, whether the neighbour is as fine, coarser or finer, and every odd vertex snapped onto a coarser Node's
// edge lies on the line that Node draws. So the mesh is closed by construction at shared vertices, and each point is
// still where it should be relative to the camera to within the encoding's 15 µm.
public sealed class TerrainMorphTests
{
    private const int Built = 24;

    // A camera 182 m from a level-8 Node whose vertices lie 35 km from its centre: when Chunks stored floats relative
    // to each Node's own origin, two such Nodes drew a shared point 0.5 mm apart.
    private const string NearAWideNode = "deSgoltUvDE1";

    // The PR suite checks the pinned camera, about 0.2 s; the Slow variant sweeps 200 random ones nightly.
    [Fact]
    public void Morphed_Nodes_meet_every_neighbour_along_their_shared_edges() => MeetAlongSharedEdges(NearAWideNode, iter: 1);

    [Fact]
    [Trait("Category", "Slow")]
    public void Morphed_Nodes_meet_every_neighbour_along_their_shared_edges_for_many_cameras() => MeetAlongSharedEdges(seed: null, iter: 200);

    // Points a hair below a whole metre, whose rest rounds up to the full metre, still land within a step of 2^-16 m
    // relative to an eye nearby, as ordinary points do.
    [Theory]
    [InlineData(-1e-17, -3e-18, -1e-17)]
    [InlineData(-1e-9, 5.25, 6_371_000.0)]
    [InlineData(1_234_567.890625, -0.0, -2_500_000.1)]
    public void Encoded_points_land_within_a_step_of_the_ground(double x, double y, double z)
    {
        var unit = TerrainPosition.Unit(6_371_000);
        var point = new double3(x, y, z);
        var eye = point + new double3(0.5, -0.75, 0.25);
        var drawn = TerrainPosition.Relative(TerrainPosition.Sample(point, 0, unit), TerrainPosition.Eye(eye, unit));

        Assert.True(Length(Wide(drawn) - (point - eye)) <= Math.ScaleB(Math.Sqrt(3), -16), $"{point} is drawn at {drawn} from an eye {point - eye} away.");
    }

    // The ground textures' coordinates (TerrainDraw.TextureOrigin, as terrain.slang reads them) where two Nodes of a
    // face meet: a Node's far edges and the next Nodes' near edges along i and j, and a Node's middle and its child's
    // corner. They differ by a whole multiple of MacroRepeats, so the colour's repeat and its larger, turned second
    // sample both join. Within float rounding of the repeats per sample, at levels from 4 to 20.
    [Fact]
    public void Ground_texture_coordinates_differ_by_whole_repeats_where_Nodes_meet()
    {
        Gen.Select(Gen.Int[4, 20], Gen.Double[0, 1], Gen.Double[0, 1], Gen.Int[0, 5]).Sample((level, s, t, face) =>
        {
            var size = 1 << level;
            var node = new NodeId(face, level, (int)(s * (size - 2)), (int)(t * (size - 2)));
            var origin = TerrainDraw.TextureOrigin(node, 6_360_000, 4);
            var alongI = TerrainDraw.TextureOrigin(new NodeId(face, level, node.X + 1, node.Y), 6_360_000, 4);
            var alongJ = TerrainDraw.TextureOrigin(new NodeId(face, level, node.X, node.Y + 1), 6_360_000, 4);
            var child = TerrainDraw.TextureOrigin(node.Child(3), 6_360_000, 4);
            var span = SurfaceChunk.Quads * origin.Z;
            var tolerance = 1e-3 + (span * 1e-6);
            Assert.True(Joins(origin.X + span, alongI.X) && Joins(origin.Y, alongI.Y), $"{node}: its far i edge at {origin.X + span}, {origin.Y}; the next Node's {alongI.X}, {alongI.Y}.");
            Assert.True(Joins(origin.X, alongJ.X) && Joins(origin.Y + span, alongJ.Y), $"{node}: its far j edge at {origin.X}, {origin.Y + span}; the next Node's {alongJ.X}, {alongJ.Y}.");
            Assert.True(Joins(origin.X + (span / 2), child.X) && Joins(origin.Y + (span / 2), child.Y), $"{node}: its middle at {origin.X + (span / 2)}, {origin.Y + (span / 2)}; its child starts at {child.X}, {child.Y}.");

            // Both samples: the repeat itself, and the second sample's MacroRepeats-times larger one.
            bool Joins(double a, double b) => Whole(a - b) && Whole((a - b) / TerrainDraw.MacroRepeats);
            bool Whole(double value) => Math.Abs(value - Math.Round(value)) <= tolerance;
        });
    }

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
                var shared = 0;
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

                        // Only their edges facing back: with balanced levels, the ones whose neighbour region is this Node,
                        // its parent or one of its children.
                        var lines = theirs
                            .SelectMany(m => nearest[m].Where(l => Covers(node, m.Neighbour(l.Key)) || Covers(m.Neighbour(l.Key), node)))
                            .Select(l => l.Value)
                            .ToArray();
                        var drawnThere = lines.SelectMany(line => line).ToLookup(p => p.Ground, p => p.Drawn);
                        foreach (var (ground, drawn) in points)
                        {
                            var there = drawnThere[ground].ToArray();
                            if (there.Length > 0)
                            {
                                // A vertex both Nodes have: the same bits from both, at any morph factor.
                                shared++;
                                Assert.All(there, d => Assert.True(Same(d, drawn), $"{node}'s {edge} edge draws a shared vertex at {drawn} and its neighbour at {d}."));
                                continue;
                            }

                            // An odd vertex snapped onto a coarser Node's straight edge: on that line, up to the float
                            // rounding of the midpoint at the point's distance. A crack the morph or snap leaves is the
                            // height between levels, metres at these levels.
                            var point = Wide(drawn);
                            var gap = lines.Min(line => DistanceTo(line, point));
                            var tolerance = 2e-6 * Length(point);
                            Assert.True(gap <= tolerance, $"{node}'s {edge} edge leaves a {gap:G3} m gap {Length(point):F0} m from the camera.");
                        }
                    }
                }

                Assert.True(shared > 0);
            },
            seed: seed,
            iter: iter);
    }

    // A Node's four edges as drawn: each lattice vertex on it encoded for the Tile Pool, made camera-relative and morphed
    // by the vertex shader's rule, keyed by the exact ground point it stands for.
    private static Dictionary<NodeEdges, (double3 Ground, float3 Drawn)[]> Edges(TerrainSurface surface, SelectedNode selected, in DetailView view, double3 camera)
    {
        var chunk = new SurfaceChunk();
        surface.Build(selected.Node, chunk);
        var unit = TerrainPosition.Unit(surface.Radius);
        var eye = TerrainPosition.Eye(camera, unit);
        var relative = new float3[chunk.Points.Length];
        for (var n = 0; n < relative.Length; n++)
        {
            relative[n] = TerrainPosition.Relative(TerrainPosition.Sample(chunk.Points[n], chunk.Normals[n], unit), eye);

            // And precise: the encoding's 2^-16 m steps, then one float rounding at the point's distance.
            var exact = chunk.Points[n] - camera;
            var error = Length(Wide(relative[n]) - exact);
            Assert.True(error <= 3e-5 + (1e-7 * Length(exact)), $"A point {Length(exact):F0} m away is drawn {error:G3} m off.");
        }

        var range = TerrainMorph.Range(view, surface.Radius, selected.Node.Level);
        var points = chunk.Points.ToArray();

        (double3, float3) Drawn(int i, int j)
        {
            var index = SurfaceChunk.IndexOf(i, j);
            var distance = Length(Wide(relative[index]));
            var factor = TerrainMorph.EdgeFactor(i, j, selected.CoarserEdges, selected.FinerEdges, TerrainMorph.Factor((float)distance, range));
            return (points[index], TerrainMorph.Position(relative, i, j, factor));
        }

        const int last = SurfaceChunk.Quads;
        var k = Enumerable.Range(0, SurfaceChunk.Samples).ToArray();
        return new Dictionary<NodeEdges, (double3, float3)[]>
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

    private static double DistanceTo((double3 Ground, float3 Drawn)[] line, double3 point)
    {
        var best = double.MaxValue;
        for (var i = 0; i + 1 < line.Length; i++)
        {
            var start = Wide(line[i].Drawn);
            var segment = Wide(line[i + 1].Drawn) - start;
            var t = Math.Clamp(Dot(point - start, segment) / Math.Max(Dot(segment, segment), 1e-300), 0, 1);
            best = Math.Min(best, Length(point - (start + (segment * t))));
        }

        return best;
    }

    private static bool Same(float3 a, float3 b) =>
        BitConverter.SingleToInt32Bits(a.X) == BitConverter.SingleToInt32Bits(b.X)
        && BitConverter.SingleToInt32Bits(a.Y) == BitConverter.SingleToInt32Bits(b.Y)
        && BitConverter.SingleToInt32Bits(a.Z) == BitConverter.SingleToInt32Bits(b.Z);

    private static double3 Wide(float3 v) => new(v.X, v.Y, v.Z);

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 v) => Math.Sqrt(Dot(v, v));
}
