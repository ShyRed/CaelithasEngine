using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe.Surfaces;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// Node culling on real Surface Chunks, for any camera: the CPU drops a Node by frustum or horizon only when none of its
// vertices is both in the frustum and in sight past the ground, and every vertex terrain.slang can draw, at any morph
// factor and on its skirts, lies inside the sphere the GPU's Hi-Z test reads. The Hi-Z test is conservative for any
// sphere (InstanceCullTests), so culling never drops a Node that shows a pixel. The same goes for liquid: with a sea
// halfway up each Node's ground, all of it that can rise above the ground lies inside the liquid's own sphere, and none
// of a Node dropped past the sea's horizon is in sight over the sea.
public sealed class TerrainCullTests
{
    private const double Radius = 6_371_000;

    // Sees a Node whose parent's sea stands higher than its own only over the horizon.
    private const string OverTheHorizon = "0NNqKvU5pVw7";

    // The PR suite checks 12 cameras, about 0.5 s, and one that once failed; the Slow variant sweeps 200 nightly.
    [Theory]
    [InlineData(null, 12)]
    [InlineData(OverTheHorizon, 1)]
    public void Culling_keeps_every_Node_with_a_vertex_in_sight(string? seed, int cameras) => KeepEveryNodeInSight(seed, cameras);

    [Fact]
    [Trait("Category", "Slow")]
    public void Culling_keeps_every_Node_with_a_vertex_in_sight_for_many_cameras() => KeepEveryNodeInSight(seed: null, iter: 200);

    private static void KeepEveryNodeInSight(string? seed, long iter)
    {
        var surface = new LevelledSurface(TerrainStreamingTests.Surface());

        // The streamer's occluder: a ball as low as the lowest ground any root admits.
        var ground = Enumerable.Range(0, 6).Min(face => Radius + surface.Bounds(new NodeId(face, 0, 0, 0)).Min);
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 1 });
        var direction = Gen.Select(Gen.Double[-1, 1], Gen.Double[-1, 1], Gen.Double[-1, 1], (x, y, z) => new double3(x, y, z));
        Gen.Select(direction, direction, Gen.Double[0.2, 5], Gen.Double[-1.4, 0.4], Gen.Int[0, 1_000_000]).Sample(
            (place, look, altitudeLog, pitch, pick) =>
            {
                if (Length(place) < 1e-3 || Length(Cross(look, place)) < 1e-3)
                {
                    return;
                }

                var eye = Eye(surface.Sample(Normalize(place)).Height, Normalize(place), look, Math.Pow(10, altitudeLog), pitch);
                var selected = new DetailSelector(8192).Select(surface, eye.Detail(4, 20)).ToArray();

                // The nearest Nodes, where the frustum's edges and the eye's own hill matter, and a few from anywhere,
                // most of them behind the horizon.
                var nodes = selected.OrderBy(n => CubeSphere.Bounds(n.Node, Radius, surface.Bounds(n.Node)).DistanceTo(eye.Position)).Take(3)
                    .Concat(Enumerable.Range(0, 3).Select(k => selected[(pick + (k * 7919)) % selected.Length]))
                    .Select(n => n.Node)
                    .Distinct();
                var (chunk, coarser) = (new SurfaceChunk(), new SurfaceChunk());
                foreach (var node in nodes)
                {
                    surface.Build(node, chunk);
                    if (node.Level > 0)
                    {
                        surface.Build(node.Parent, coarser);
                    }

                    var above = node.Level > 0 ? coarser : chunk;
                    var skirt = DetailView.Spacing(Radius, node.Level);
                    var bounds = BoundsOf(chunk, above, skirt);
                    var sphere = eye.Cull(bounds);
                    var kept = eye.InFrustum(bounds.Centre, bounds.Radius) && !eye.BelowHorizon(bounds.Centre, bounds.Radius, ground);
                    foreach (var vertex in Vertices(chunk, above, skirt, 1).Concat(Vertices(chunk, above, skirt, 2)))
                    {
                        Assert.True(
                            Length(vertex - bounds.Centre) <= bounds.Radius * (1 + 1e-12),
                            $"{node} draws a vertex {Length(vertex - bounds.Centre) - bounds.Radius:G3} m outside its bounds.");
                        var d = vertex - eye.Position;
                        var axes = new double3(Dot(d, eye.Right), Dot(d, eye.Up), Dot(d, eye.Back));
                        var off = Length(axes - new double3(sphere.X, sphere.Y, sphere.Z));
                        Assert.True(off <= sphere.W, $"{node} draws a vertex {off - sphere.W:G3} m outside the sphere the GPU tests.");
                        Assert.True(kept || !InSight(eye, vertex, ground), $"{node} was culled, yet its vertex {Length(d):F0} m away is in sight.");
                    }

                    HoldTheShownLiquid(surface, chunk, above, eye, pool, 0.5, 1);
                    HoldTheShownLiquid(surface, chunk, above, eye, pool, 0.02, 2);
                }
            },
            seed: seed,
            iter: iter);
    }

    // Lifts the built Node's grid to a sea a share of the way up its ground, as water.slang does, at three moments of a morph into its parent, which
    // comes to the streamer after it and stands under more of it, as far as a level's error goes: a puddle here may be a lake there. A quad
    // with a corner above the ground may show, so all of it must lie inside the bounds; the rest is under the ground.
    private static void HoldTheShownLiquid(ISurface surface, SurfaceChunk chunk, SurfaceChunk above, TerrainEye eye, GenerationPool pool, double share, int step)
    {
        var points = chunk.Points.ToArray();
        var heights = new List<double>();
        for (var j = 0; j <= SurfaceChunk.Quads; j++)
        {
            for (var i = 0; i <= SurfaceChunk.Quads; i++)
            {
                heights.Add(Length(points[SurfaceChunk.IndexOf(i, j)]) - Radius);
            }
        }

        var level = double.Lerp(heights.Min(), heights.Max(), share);
        ISurface sea = new SeaSurface(surface, level);
        if (above != chunk)
        {
            sea = new SteppedSea(sea, new SeaSurface(surface, level + surface.LevelError(above.Node.Level)), above.Node.Level);
            above.BuildLiquid(sea);
        }

        chunk.BuildLiquid(sea);

        var depths = chunk.LiquidDepths.ToArray();
        var (coarser, coarserDepths) = (above.Points.ToArray(), above.LiquidDepths.ToArray());
        using var streamer = new TerrainStreamer(sea, new TerrainOptions { PoolSlots = 32 }, new NoUploads(), pool);
        streamer.Integrate(chunk);
        if (above != chunk)
        {
            streamer.Integrate(above);
        }

        Assert.True(streamer.IsResident(chunk.Node, out var slot));
        var (bounds, highest) = (streamer.LiquidOf(slot).Bounds, streamer.LiquidOf(slot).Highest);
        var past = eye.PastHorizon(bounds.Centre, bounds.Radius, Radius + level, Radius + highest);
        var shown = 0;
        foreach (var factor in (double[])[0, 0.5, 1])
        {
            for (var j = 0; j < SurfaceChunk.Quads; j += step)
            {
                for (var i = 0; i < SurfaceChunk.Quads; i += step)
                {
                    var corners = (ReadOnlySpan<(double3 Point, double Depth)>)[Lifted(i, j), Lifted(i + step, j), Lifted(i, j + step), Lifted(i + step, j + step)];
                    if (corners[0].Depth <= 0 && corners[1].Depth <= 0 && corners[2].Depth <= 0 && corners[3].Depth <= 0)
                    {
                        continue;
                    }

                    shown++;
                    foreach (var (point, _) in corners)
                    {
                        var off = Length(point - bounds.Centre) - bounds.Radius;
                        Assert.True(off <= bounds.Radius * 1e-12, $"{chunk.Node} shows liquid {off:G3} m outside its bounds, at quad {i}, {j}, morphed by {factor}.");
                        Assert.True(!past || !InSight(eye, point, Radius + level), $"{chunk.Node}'s liquid was culled past the horizon, yet a point of it is in sight.");
                    }
                }
            }

            (double3 Point, double Depth) Lifted(int i, int j)
            {
                var (a, b) = TerrainMorph.Targets(i, j, step);
                var (own, first, second) = (At(points, depths, SurfaceChunk.IndexOf(i, j)), Above(a), Above(b));
                return (
                    own.Point + ((((first.Point + second.Point) * 0.5) - own.Point) * factor),
                    own.Depth + ((((first.Depth + second.Depth) * 0.5) - own.Depth) * factor));
            }
        }

        Assert.True(shown > 0, $"{chunk.Node} shows no liquid.");

        (double3 Point, double Depth) Above(int2 at) =>
            At(coarser, coarserDepths, above == chunk ? SurfaceChunk.IndexOf(at.X, at.Y) : TerrainMorph.IndexInParent(chunk.Node, at.X, at.Y));

        static (double3 Point, double Depth) At(double3[] points, float[] depths, int index) =>
            (points[index] * (1 + (depths[index] / Length(points[index]))), depths[index]);
    }

    private sealed class NoUploads : ITileUploads
    {
        public void Write(int slot, SurfaceChunk chunk, ReadOnlySpan<byte> classes, ReadOnlySpan<long> drawn, long frame)
        {
        }
    }

    // Every point a Node's vertices can take, at every step-th row and column: the grid unmorphed and fully morphed (a morph moves along the line between),
    // and each edge vertex of both on its skirt, `skirt` below along the way up.
    private static IEnumerable<double3> Vertices(SurfaceChunk chunk, SurfaceChunk above, double skirt, int step)
    {
        var points = chunk.Points.ToArray();
        var coarser = above.Points.ToArray();
        for (var j = 0; j <= SurfaceChunk.Quads; j += step)
        {
            for (var i = 0; i <= SurfaceChunk.Quads; i += step)
            {
                var own = points[SurfaceChunk.IndexOf(i, j)];
                var (a, b) = TerrainMorph.Targets(i, j, step);
                var morphed = (coarser[In(a)] + coarser[In(b)]) * 0.5;
                yield return own;
                yield return morphed;
                if (i == 0 || j == 0 || i == SurfaceChunk.Quads || j == SurfaceChunk.Quads)
                {
                    var up = Normalize(own);
                    yield return own - (up * skirt);
                    yield return morphed - (up * skirt);
                }
            }
        }

        int In(int2 at) => above == chunk ? SurfaceChunk.IndexOf(at.X, at.Y) : TerrainMorph.IndexInParent(chunk.Node, at.X, at.Y);
    }

    // As the streamer bounds a Node: around its own points and the quarter of its parent's it morphs into.
    private static NodeBounds BoundsOf(SurfaceChunk chunk, SurfaceChunk above, double skirt)
    {
        Span<NodeBox> quarters = stackalloc NodeBox[NodeBox.Quarters];
        NodeBox.Of(chunk, quarters);
        var box = NodeBox.Of(quarters);
        NodeBox.Of(above, quarters);
        return (above == chunk ? box : box.With(quarters[(chunk.Node.X & 1) | ((chunk.Node.Y & 1) << 1)])).Sphere(skirt);
    }

    // Whether a point lies in the frustum and the line to it from the eye clears the ground ball.
    private static bool InSight(TerrainEye eye, double3 point, double ground)
    {
        var d = point - eye.Position;
        var z = -Dot(d, eye.Back);
        if (z <= 0 || Math.Abs(Dot(d, eye.Right)) > z * eye.TanHalfWidth || Math.Abs(Dot(d, eye.Up)) > z * eye.TanHalfHeight)
        {
            return false;
        }

        // The segment's nearest point to the body's centre lies outside the ball, which is solid: a skirt that hangs
        // into it is hidden.
        var t = Math.Clamp(-Dot(eye.Position, d) / Dot(d, d), 0, 1);
        return Length(eye.Position + (d * t)) >= ground;
    }

    // A 60 degree, 16:9 camera at 180 px high, `altitude` above the ground at `up`, looking along the ground towards
    // `look` and pitched by `pitch` radians.
    private static TerrainEye Eye(double height, double3 up, double3 look, double altitude, double pitch)
    {
        var east = Normalize(Cross(look, up));
        var north = Cross(up, east);
        var forward = (north * Math.Cos(pitch)) + (up * Math.Sin(pitch));
        var cameraUp = (up * Math.Cos(pitch)) - (north * Math.Sin(pitch));
        var tanHalfHeight = Math.Tan(Math.PI / 6);
        return new TerrainEye(up * (Radius + height + altitude), east, cameraUp, forward * -1, tanHalfHeight * 16 / 9, tanHalfHeight, 180);
    }

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Normalize(double3 v) => v * (1 / Length(v));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 v) => Math.Sqrt(Dot(v, v));

    // A sea that stands at another level in the Nodes of one level, as a river does whose banks that level can't hold.
    private sealed class SteppedSea(ISurface sea, ISurface other, int level) : ISurface
    {
        public double Radius => sea.Radius;

        public bool IsForLookingOnly => sea.IsForLookingOnly;

        public HeightRange Bounds(NodeId node) => sea.Bounds(node);

        public double LevelError(int nodeLevel) => sea.LevelError(nodeLevel);

        public double NodeError(NodeId area, int nodeLevel) => sea.NodeError(area, nodeLevel);

        public SurfaceEstimate Estimate(NodeId node) => sea.Estimate(node);

        public void Build(NodeId node, SurfaceChunk chunk) => sea.Build(node, chunk);

        public SurfaceSample Sample(double3 direction) => sea.Sample(direction);

        public LiquidSample SampleLiquid(double3 direction) => sea.SampleLiquid(direction);

        public HeightRange LiquidBounds(NodeId node) => At(node).LiquidBounds(node);

        public void BuildLiquid(NodeId node, Span<LiquidSample> samples) => At(node).BuildLiquid(node, samples);

        private ISurface At(NodeId node) => node.Level == level ? other : sea;
    }
}
