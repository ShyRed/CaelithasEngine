using System.Runtime.CompilerServices;
using Brutal.Numerics;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe.Surfaces;
using CaelithasEngine.Universe.Tests;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// The morph and the camera-relative position, through their CPU mirror of terrain.slang, on real Surface Chunks: for
// any camera, every edge vertex a selected Node draws comes out bit-identical to the same vertex drawn by its
// neighbour, whether the neighbour is as fine, coarser or finer, and every odd vertex snapped onto a coarser Node's
// edge lies on the line that Node draws, even where each level's ground lies differently. So the mesh is closed by construction at shared vertices, and each point is
// still where it should be relative to the camera to within the encoding's 15 µm.
public sealed class TerrainMorphTests
{
    private const int Built = 24;

    // A camera 182 m from a level-8 Node whose vertices lie 35 km from its centre: when Chunks stored floats relative
    // to each Node's own origin, two such Nodes drew a shared point 0.5 mm apart.
    private const string NearAWideNode = "deSgoltUvDE1";

    // The PR suite checks the pinned camera, about 0.2 s; the Slow variant sweeps 200 random ones nightly.
    // step: the full grid's, and TerrainGrid.Half's. hasTrench: with a deep, narrow trench ahead of the camera, whose Nodes
    // are finer than the others and end their morph farther away. hasLevels: with ground that lies differently at each level.
    [Theory]
    [InlineData(1, false, false)]
    [InlineData(2, false, true)]
    [InlineData(1, true, true)]
    [InlineData(2, true, false)]
    public void Morphed_Nodes_meet_every_neighbour_along_their_shared_edges(int step, bool hasTrench, bool hasLevels) => MeetAlongSharedEdges(NearAWideNode, iter: 1, step, hasTrench, hasLevels);

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(2, false, true)]
    [InlineData(1, true, true)]
    [InlineData(2, true, false)]
    [Trait("Category", "Slow")]
    public void Morphed_Nodes_meet_every_neighbour_along_their_shared_edges_for_many_cameras(int step, bool hasTrench, bool hasLevels) => MeetAlongSharedEdges(seed: null, iter: 200, step, hasTrench, hasLevels);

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

    // The ground textures' coordinates (TerrainDraw.TextureOrigin and TextureCoordinates, as terrain.slang works them
    // out) of ground points on both sides of a cube-face edge, from eyes as far away as a Node of each level is drawn:
    // they equal the body-fixed point in repeats, modulo the period (MacroRepeats, or HexRepeats for ground read through hexagons), within one texel of a 1,024-texel map or one
    // 4K pixel at a 60-degree field of view, whichever is larger. A point's coordinates depend only on the point and
    // the eye, so both faces' Nodes give it the same ones, and the colour's repeat and its larger, turned sample both
    // join across the edge.
    [Theory]
    [InlineData(TerrainDraw.MacroRepeats)]
    [InlineData(TerrainDraw.HexRepeats)]
    public void Ground_texture_coordinates_follow_the_body_fixed_point_across_cube_face_edges_at_every_level(int period)
    {
        const double radius = 6_360_000;
        const double tileSize = 4;
        var unit = TerrainPosition.Unit(radius);
        var component = Gen.Double[-1, 1];
        Gen.Select(Gen.Int[0, 20], Gen.Int[0, 5], Gen.Double[-1, 1], Gen.Double[-1, 1], Gen.Select(component, component, component), Gen.Double[0, 1]).Sample(
            (level, edge, along, across, direction, reach) =>
            {
                // A point on the edge where the faces of two axes meet (their components equal and largest), moved
                // across it by up to a Node's width, so it lies on either face.
                var nodeSize = radius * Math.PI / 2 / (1 << level);
                var (first, second) = (edge % 3, (edge + 1) % 3);
                var sign = edge < 3 ? 1.0 : -1.0;
                Span<double> onEdge = [along, along, along];
                onEdge[first] = sign;
                onEdge[second] = sign;
                var point = Normalize(new double3(onEdge[0], onEdge[1], onEdge[2])) * radius;
                Span<double> step = [0, 0, 0];
                step[first] = across * nodeSize / radius;
                step[second] = -across * nodeSize / radius;
                point = Normalize(point + (new double3(step[0], step[1], step[2]) * radius)) * radius;

                // An eye up to two Node widths away, in any direction.
                var (dx, dy, dz) = direction;
                var offset = new double3(dx, dy, dz);
                var distance = 2 * nodeSize * reach;
                var eye = point + (Length(offset) > 1e-6 ? offset * (distance / Length(offset)) : default);

                var relative = TerrainPosition.Relative(TerrainPosition.Sample(point, 0, unit), TerrainPosition.Eye(eye, unit));
                var texture = TerrainDraw.TextureCoordinates(TerrainDraw.TextureOrigin(eye, 1 / tileSize, period), relative, (float)(1 / tileSize));
                var texel = Math.Max(1.0 / 1024, Length(point - eye) * 2 * Math.Tan(Math.PI / 6) / 2160 / tileSize);
                Span<double> exact = [point.X / tileSize, point.Y / tileSize, point.Z / tileSize];
                Span<double> drawn = [texture.X, texture.Y, texture.Z];
                for (var axis = 0; axis < 3; axis++)
                {
                    var difference = drawn[axis] - exact[axis];
                    var error = Math.Abs(difference - (period * Math.Round(difference / period)));
                    Assert.True(error <= texel, $"Level {level}: {point}, seen from {eye}, has coordinate {axis} {drawn[axis]} against {exact[axis]}, off by {error} repeats, a texel being {texel}.");
                }

                // The far field's noise (TerrainLook) is the same at the point whichever period of it the eye lies in.
                const double cellsPerMetre = 1.0 / 220;
                var origin = TerrainLook.OriginOf(eye, cellsPerMetre);
                var seen = origin + (relative * (float)cellsPerMetre);
                var next = TerrainLook.OriginOf(point, cellsPerMetre) + new float3(TerrainLook.Period, 0, -TerrainLook.Period);
                var fieldStep = 16 * (Math.ScaleB(1, -12) + (Length(point - eye) * cellsPerMetre * Math.ScaleB(1, -21)));
                var key = new uint4(1, 2, 3, 0);
                var (field, reference) = (TerrainLook.FieldAt(key, seen), TerrainLook.FieldAt(key, next));
                Assert.True(Math.Abs(field - reference) <= fieldStep, $"Level {level}: the far field at {point}, seen from {eye}, is {field} against {reference}.");
            });
    }

    private static void MeetAlongSharedEdges(string? seed, long iter, int step, bool hasTrench, bool hasLevels)
    {
        var ground = TerrainStreamingTests.Surface();
        var radius = ground.Radius;
        var between = new StrongBox<int>();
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
                var altitude = Math.Pow(10, altitudeLog);
                var camera = up * (radius + ground.Sample(up).Height + altitude);

                // As far ahead as the camera is high, and a third as deep and wide.
                ISurface surface = hasTrench ? new TrenchSurface(ground, up + (new double3(b, c, a) * (altitude / radius)), new double3(c, a, -b), altitude / 3, altitude / 3, 10 * altitude) : ground;
                surface = hasLevels ? new LevelledSurface(surface) : surface;
                var view = DetailView.Perspective(camera, viewportHeight: 240, verticalFov: Math.PI / 3, pixelError: 4);
                var selected = new DetailSelector(8192).Select(surface, view).ToArray();

                // The Nodes nearest the camera, where levels change most, or those that end their morph elsewhere than one beside
                // them: their drawn edges, camera-relative.
                var nearest = selected
                    .OrderBy(n => hasTrench && n.MixedEdges == NodeEdges.None)
                    .ThenBy(n => CubeSphere.Bounds(n.Node, radius, surface.Bounds(n.Node)).DistanceTo(camera))
                    .Take(Built)
                    .ToDictionary(n => n.Node, n => Edges(surface, n, camera, step, between));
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
                        var drawnThere = lines.SelectMany(line => line).ToLookup(p => p.Ground, p => (p.Drawn, p.Joins));
                        foreach (var (ground, drawn, joins) in points)
                        {
                            // Where Nodes of three levels meet at a corner, the finest goes onto the middle one's grid and that onto the coarsest's.
                            var there = drawnThere[ground].Where(d => !(joins && d.Joins && theirs[0].Level != node.Level)).Select(d => d.Drawn).ToArray();
                            if (there.Length == 0 && drawnThere[ground].Any())
                            {
                                continue;
                            }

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
        Assert.True(!hasTrench || between.Value > 0, "No vertex between two Nodes that end their morph elsewhere is on its way.");
    }

    // A Node's four edges as drawn: each lattice vertex on it encoded for the Tile Pool, made camera-relative and morphed
    // by the vertex shader's rule into its parent's, keyed by the direction it stands for. One that lies on its parent's grid already is drawn at every
    // other of them. Joins: a corner that goes onto a coarser grid.
    private static Dictionary<NodeEdges, (double3 Ground, float3 Drawn, bool Joins)[]> Edges(ISurface surface, SelectedNode selected, double3 camera, int step, StrongBox<int> between)
    {
        var unit = TerrainPosition.Unit(surface.Radius);
        var eye = TerrainPosition.Eye(camera, unit);
        var relative = Relative(selected.Node);
        var coarser = selected.Node.Level == 0 ? relative : Relative(selected.Node.Parent);
        var isSparse = TerrainMorph.IsAllTheWay(selected, CubeSphere.Bounds(selected.Node, surface.Radius, surface.Bounds(selected.Node)).DistanceTo(camera));

        float3[] Relative(NodeId node)
        {
            var chunk = new SurfaceChunk();
            surface.Build(node, chunk);
            var relative = new float3[chunk.Points.Length];
            for (var n = 0; n < relative.Length; n++)
            {
                relative[n] = TerrainPosition.Relative(TerrainPosition.Sample(chunk.Points[n], chunk.Normals[n], unit), eye);

                // And precise: the encoding's 2^-16 m steps, then one float rounding at the point's distance.
                var exact = chunk.Points[n] - camera;
                var error = Length(Wide(relative[n]) - exact);
                Assert.True(error <= 3e-5 + (1e-7 * Length(exact)), $"A point {Length(exact):F0} m away is drawn {error:G3} m off.");
            }

            return relative;
        }

        (double3, float3, bool) Drawn(int i, int j)
        {
            var factor = TerrainMorph.Factor(selected, i, j, (float)Length(Wide(relative[SurfaceChunk.IndexOf(i, j)])));
            Assert.True(!isSparse || factor == 1, $"{selected.Node} is drawn on its parent's grid, though a vertex of it is only {factor} on its way there.");
            var edge = i == 0 ? NodeEdges.MinX : i == SurfaceChunk.Quads ? NodeEdges.MaxX : j == 0 ? NodeEdges.MinY : NodeEdges.MaxY;
            if (selected.MixedEdges.HasFlag(edge) && ((i | j) & step) != 0 && factor is > 0 and < 1)
            {
                Interlocked.Increment(ref between.Value);
            }

            var isCorner = i is 0 or SurfaceChunk.Quads && j is 0 or SurfaceChunk.Quads;
            var joins = isCorner && selected.CoarserCorners.HasFlag((NodeCorners)(1 << ((i == 0 ? 0 : 1) | (j == 0 ? 0 : 2))));
            return (CubeSphere.LatticeDirection(selected.Node, i, j, SurfaceChunk.Quads), TerrainMorph.Position(selected.Node, relative, coarser, i, j, step, factor), joins);
        }

        const int last = SurfaceChunk.Quads;
        var k = Enumerable.Range(0, SurfaceChunk.Samples).Where(n => n % (isSparse ? 2 * step : step) == 0).ToArray();
        return new Dictionary<NodeEdges, (double3, float3, bool)[]>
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

    private static double DistanceTo((double3 Ground, float3 Drawn, bool Joins)[] line, double3 point)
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

    private static double3 Normalize(double3 v) => v * (1 / Length(v));
}
