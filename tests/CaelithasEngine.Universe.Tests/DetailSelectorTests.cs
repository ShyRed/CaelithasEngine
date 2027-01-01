using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;
using CsCheck;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// Detail Level selection: for any camera the selected Nodes cover the sphere exactly once, lie beyond their level's
/// reach unless balancing holds them back, reach the finest level under the camera at any pixel error, differ from
/// every neighbour by at most one level, flag each edge and corner that faces a coarser or finer neighbour, leave no T-junction
/// once the fine side drops its odd vertices on coarser edges, and at up to 4 px of error stay clear of the coarser
/// level's morph range. A spike in a Surface's bounds makes selection by error alone unbalanced, so it tests the
/// balancing rule. What a selector caches between selections never changes what it selects. A gate that refuses splits
/// keeps all of that but the error target. On ground with one trench, whose depth only the Nodes it lies in report, only those
/// and the ones right beside them split deepest, no Node it lies in is held back where it shows over
/// half more than the accepted error, and two of a level that end their morph
/// at different distances agree on the edge between them, as all that meet at a corner do on that corner.
/// </summary>
public sealed class DetailSelectorTests
{
    private const double Radius = 6.0e6;
    private const int Quads = 4;

    [Theory]
    [InlineData("8fs2D7dXHcV4", 150)] // The first sample: the floor of a Node's side decides there.
    [InlineData("2P_kGLDmyha2", 1)] // A trench rough only three levels below a Node that has to split for it (#673).
    public void Selection_ForAnyCamera_CoversTheSphereOnce_BalancedAndWithoutTJunctions(string firstSample, int samples)
    {
        var smooth = new SmoothSurface(Radius);
        var component = Gen.Double[-1, 1];

        Gen.Select(component, component, component, Gen.Double[0, 7.5], Gen.Int[0, 20], Gen.Double[3, 64], Gen.Int[0, 7], Gen.Int[0, 20]).Sample(
            (a, b, c, altitudeLog, maxLevel, pixelError, pick, contactLevel) =>
            {
                var length = Math.Sqrt((a * a) + (b * b) + (c * c));
                if (length < 1e-3)
                {
                    return;
                }

                var camera = new double3(a, b, c) * ((Radius + Math.Pow(10, altitudeLog)) / length);
                var view = DetailView.Perspective(camera, viewportHeight: 1080, verticalFov: Math.PI / 3, pixelError, maxLevel, contactLevel);
                var selector = new DetailSelector(capacity: pick == 0 ? 64 : 8192); // CsCheck samples on many threads

                // Half the samples put a spike a few kilometres from the point below the camera.
                var spiky = pick >= 4;
                var below = new double3(a, b, c) / length;
                var ground = spiky ? new SmoothSurface(Radius, below + new double3(1e-3, -5e-4, 2e-4)) : smooth;

                // Some have a trench instead, 20 m to 2 km deep and as wide or up to eight times, up to about its height away from
                // the camera and running any way.
                var trench = pick is 3 or 7
                    ? new TrenchSurface(smooth, below + (new double3(b, c, a) * Math.Pow(10, altitudeLog) / Radius), new double3(c, a, -b), 20 * Math.Pow(10, 2 * Math.Abs(a)), 20 * Math.Pow(10, 2 * Math.Abs(a)) * (1 + (7 * Math.Abs(b))), 200_000)
                    : null;
                spiky &= trench is null;
                ISurface surface = trench is null ? ground : trench;

                // Some samples refuse a quarter of the splits, as a renderer does for Nodes out of view or not resident.
                var gate = pick is 1 or 5 ? new RefusingGate(surface) : null;

                // This ground's error is the way between its points, so keeping Nodes whole whose points are close enough together
                // is the same as accepting as large an error, up to where the floor of a Node's side goes before it. Where the
                // error asks for less anyway, it changes nothing. The rest holds with it too, in some samples.
                var spaced = view with { LeastSpacing = 2 * pixelError };
                var coarse = view with { PixelError = Math.Clamp(view.ProjectionScale / (view.MinReach * SurfaceChunk.Quads), pixelError, 2 * pixelError) };
                if (trench is null)
                {
                    Assert.Equal(coarse.FinestLevel(surface), spaced.FinestLevel(surface));
                    Assert.Equal(Fresh(coarse), Fresh(spaced));
                    Assert.Equal(Fresh(view), Fresh(view with { LeastSpacing = pixelError / 2 }));
                }

                if (pick is 2 or 6)
                {
                    (view, pixelError) = (spaced, 2 * pixelError);
                }

                SelectedNode[] Fresh(DetailView from) => new DetailSelector(selector.Capacity).Select(surface, from, gate).ToArray();

                // A selector keeps what it learnt of a Surface between selections. After a selection from elsewhere,
                // on the smooth Surface, it still selects exactly what a fresh selector does, Surface swapped or not.
                selector.Select(smooth, view with { Camera = camera * 1.01 });
                var selected = selector.Select(surface, view, gate).ToArray();
                Assert.Equal(Fresh(view), selected);

                var leaves = new Dictionary<NodeId, SelectedNode>();
                var area = 0.0;
                foreach (var node in selected)
                {
                    leaves.Add(node.Node, node);
                    area += 1.0 / (1L << (2 * node.Node.Level));
                }

                Assert.Equal(6.0, area);
                CheckCorners(selected);
                Assert.True(selected.Length <= selector.Capacity);

                // However coarse the error, balancing never stops refinement under the camera short of its reach on
                // smooth ground. A spike's tall bounds may put the Node under the camera within reach while its
                // neighbours lie beyond theirs; balancing rightly holds it back then.
                var finest = view.FinestLevel(surface);
                Assert.InRange(finest, Math.Min(contactLevel, maxLevel), maxLevel);
                if (gate is null && !selector.Truncated && !spiky)
                {
                    var under = CoveringLeaf(leaves, CubeSphere.NodeAt(below, NodeId.MaxLevel), includeSelf: true)!.Value.Node;
                    var distance = CubeSphere.Bounds(under, Radius, surface.Bounds(under)).DistanceTo(camera);
                    Assert.True(
                        under.Level == finest || distance >= view.NodeReach(surface, under),
                        $"{under}, under the camera, {distance:f1} m away, stopped short of level {finest}.");
                }

                foreach (var node in selected)
                {
                    Assert.Null(CoveringLeaf(leaves, node.Node, includeSelf: false));
                    CheckEdges(leaves, node);

                    var bounds = CubeSphere.Bounds(node.Node, Radius, surface.Bounds(node.Node));
                    Assert.Equal(node.Node.Level == 0 ? double.PositiveInfinity : view.NodeReach(surface, node.Node.Parent), node.MorphEnd);
                    if (!spiky && trench is null && pixelError <= 4 && node.Node.Level > 0)
                    {
                        // CDLOD's safe condition: the coarser level next door has not started to morph anywhere here.
                        var farthest = double3.Distance(camera, bounds.Centre) + bounds.Radius;
                        Assert.True(farthest <= view.MorphStart(surface, node.Node.Level - 1), $"{node.Node} reaches into level {node.Node.Level - 1}'s morph range.");
                    }

                    var reach = view.NodeReach(surface, node.Node);
                    if (trench?.Touches(node.Node) == true && node.Node.Level > 0 && surface.NodeError(node.Node, node.Node.Level) > DetailView.Rougher * surface.LevelError(node.Node.Level))
                    {
                        // It splits for the trench before it morphs, or the trench would jump.
                        Assert.True(node.MorphStart >= Math.Min(reach, node.MorphEnd) - 1e-6 || reach <= view.Reach(surface, node.Node.Level), $"{node.Node} splits at {reach:f1} m, and morphs from {node.MorphStart:f1} to {node.MorphEnd:f1} m.");
                    }

                    Assert.True(node.Node.Level >= finest || reach >= view.Reach(surface, node.Node.Level));
                    var heldBack = node.CoarserEdges != NodeEdges.None || selector.Truncated || gate is not null;
                    Assert.True(
                        bounds.DistanceTo(camera) >= reach || heldBack,
                        $"{node.Node} lies {bounds.DistanceTo(camera):f1} m away, within its reach of {reach:f1} m.");
                    if (trench?.Touches(node.Node) == true && bounds.DistanceTo(camera) < reach && !selector.Truncated)
                    {
                        // Not by its reach, which holds a Node's side that only its neighbours need (#673). By the ground itself where its bounds say
                        // more: they are as tall as the trench is deep, and so near a camera over it whose ground lies far below.
                        const double Most = 1.5;
                        var shows = surface.NodeError(node.Node, node.Node.Level) * view.ProjectionScale / pixelError;
                        Assert.True(
                            shows <= Most * bounds.DistanceTo(camera) || shows <= Most * DistanceToGround(surface, node.Node, camera),
                            $"{node.Node} is held back where it shows over {Most} times the accepted error.");
                    }
                }

                if (trench is not null && !selector.Truncated)
                {
                    var deepest = selected.Max(node => node.Node.Level);
                    Assert.All(selected.Where(node => node.Node.Level == deepest && deepest > finest), node => Assert.True(IsBeside(trench, node.Node.Parent), $"{node.Node} is as deep as any, but neither in the trench nor beside it."));
                }
            },
            iter: samples,
            seed: firstSample);
    }

    private static double DistanceToGround(ISurface surface, NodeId node, double3 camera)
    {
        const int Steps = 32;
        var nearest = double.PositiveInfinity;
        for (var p = 0; p < (Steps + 1) * (Steps + 1); p++)
        {
            var up = CubeSphere.LatticeDirection(node, p % (Steps + 1), p / (Steps + 1), Steps);
            nearest = Math.Min(nearest, double3.Distance(up * (surface.Radius + surface.Sample(up).Height), camera));
        }

        return nearest;
    }

    /// <summary>Refuses a fixed quarter of the Nodes it is asked about, by a hash of the Node, and checks their bounds.</summary>
    private sealed class RefusingGate(ISurface surface) : IDetailGate
    {
        public bool MaySplit(NodeId node, in NodeBounds bounds, double reach)
        {
            var expected = CubeSphere.Bounds(node, Radius, surface.Bounds(node));
            Assert.Equal(expected.Centre, bounds.Centre);
            Assert.Equal(expected.Radius, bounds.Radius, 1e-9 * expected.Radius);
            return ((uint)(node.X * 31 + node.Y * 17 + node.Level) & 3) != 0;
        }
    }

    private static bool IsBeside(TrenchSurface trench, NodeId node)
    {
        Span<NodeId> around = stackalloc NodeId[8];
        var isBeside = trench.Touches(node);
        foreach (var beside in around[..node.Around(around)])
        {
            isBeside |= trench.Touches(beside);
        }

        return isBeside;
    }

    /// <summary>Checks each edge of one selected Node against what lies across it.</summary>
    private static void CheckEdges(Dictionary<NodeId, SelectedNode> leaves, SelectedNode selected)
    {
        var node = selected.Node;
        foreach (var edge in CubeSphereTests.Edges)
        {
            var region = node.Neighbour(edge);
            var others = new List<SelectedNode>();
            if (CoveringLeaf(leaves, region, includeSelf: true) is { } coarse)
            {
                Assert.InRange(coarse.Node.Level, node.Level - 1, node.Level);
                Assert.Equal(coarse.Node.Level < node.Level, selected.CoarserEdges.HasFlag(edge));
                Assert.False(selected.FinerEdges.HasFlag(edge));
                var isMixed = coarse.Node.Level == node.Level && coarse.MorphEnd != selected.MorphEnd;
                Assert.Equal(isMixed, selected.MixedEdges.HasFlag(edge));
                if (isMixed)
                {
                    Assert.Equal(Math.Min(coarse.MorphEnd, selected.MorphEnd), selected.EdgeEnds[BitOperations.TrailingZeroCount((uint)edge)]);
                }

                others.Add(coarse);
            }
            else
            {
                // The region across is split: the two children touching this Node must be leaves, one level finer.
                for (var child = 0; child < 4; child++)
                {
                    var candidate = region.Child(child);
                    if (CubeSphereTests.Edges.Any(e => candidate.Neighbour(e).Parent == node))
                    {
                        Assert.True(leaves.TryGetValue(candidate, out var fine), $"{node} borders {candidate}'s finer children.");
                        others.Add(fine);
                    }
                }

                Assert.Equal(2, others.Count);
                Assert.True(selected.FinerEdges.HasFlag(edge));
                Assert.False(selected.CoarserEdges.HasFlag(edge));
            }

            // No T-junction: every vertex this edge keeps is a vertex the other side keeps too.
            var theirs = new HashSet<(long, long, long)>();
            foreach (var other in others)
            {
                theirs.UnionWith(Kept(other, CubeSphereTests.Edges.Single(e => Faces(other.Node.Neighbour(e), node))));
            }

            var mine = Kept(selected, edge);
            Assert.True(mine.IsSubsetOf(theirs), $"{node} leaves a T-junction on its {edge} edge.");
        }
    }

    /// <summary>Checks what each selected Node says of its corners against all Nodes that meet there, by the corners' bits.</summary>
    private static void CheckCorners(SelectedNode[] selected)
    {
        // A corner lies on another's corner or, where that one is coarser, in the middle of its edge.
        var meeting = new Dictionary<(long, long, long), List<SelectedNode>>();
        foreach (var node in selected)
        {
            foreach (var place in CubeSphereTests.Edges.SelectMany(edge => CubeSphereTests.EdgeVertices(node.Node, edge, quads: 2)).Distinct())
            {
                if (!meeting.TryGetValue(place, out var there))
                {
                    meeting[place] = there = [];
                }

                there.Add(node);
            }
        }

        foreach (var node in selected)
        {
            for (var corner = 0; corner < 4; corner++)
            {
                var there = meeting[CubeSphereTests.Bits(CubeSphere.LatticeDirection(node.Node, (corner & 1) * 2, (corner >> 1) * 2, 2))];
                var flag = (NodeCorners)(1 << corner);
                var isCoarser = there.Any(other => other.Node.Level < node.Node.Level);
                var isFiner = !isCoarser && there.Any(other => other.Node.Level > node.Node.Level);
                var isMixed = !isCoarser && !isFiner && there.Any(other => other.MorphEnd != node.MorphEnd);
                var says = (node.CoarserCorners.HasFlag(flag), node.FinerCorners.HasFlag(flag), node.MixedCorners.HasFlag(flag));
                Assert.True(says == (isCoarser, isFiner, isMixed), $"{node.Node} says {says} of {flag}, where {string.Join(", ", there.Select(other => other.Node))} meet.");
                if (isMixed)
                {
                    Assert.Equal(there.Min(other => other.MorphEnd), node.CornerEnds[corner]);
                }
            }
        }
    }

    /// <summary>The edge vertices a Node draws: on an edge facing a coarser Node its odd vertices morph away.</summary>
    private static HashSet<(long, long, long)> Kept(SelectedNode node, NodeEdges edge) =>
        CubeSphereTests.EdgeVertices(node.Node, edge, Quads, node.CoarserEdges.HasFlag(edge) ? 2 : 1);

    /// <summary>Whether the region across another Node's edge is <paramref name="node"/>, its parent or its child.</summary>
    private static bool Faces(NodeId across, NodeId node) =>
        across == node || (across.Level > 0 && across.Parent == node) || (node.Level > 0 && node.Parent == across);

    private static SelectedNode? CoveringLeaf(Dictionary<NodeId, SelectedNode> leaves, NodeId node, bool includeSelf)
    {
        for (var at = includeSelf ? node : node.Level > 0 ? node.Parent : (NodeId?)null; at is { } current; at = current.Level > 0 ? current.Parent : null)
        {
            if (leaves.TryGetValue(current, out var leaf))
            {
                return leaf;
            }
        }

        return null;
    }
}
