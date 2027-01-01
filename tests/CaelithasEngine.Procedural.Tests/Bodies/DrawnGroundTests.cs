using System.Diagnostics.CodeAnalysis;
using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Time.Testing;
using static CaelithasEngine.Procedural.Tests.Bodies.BodyRegionsTests;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// A body's ground as it is drawn while its regions are made: one ground at every step, exact where it says it is final, and
/// coarse again where a region is let go. A class beside <see cref="BodyRegionsTests"/>, so that both run at once.
/// </summary>
public sealed class DrawnGroundTests
{
    // What is drawn while ground is made, around a cube corner, whose regions come one after another: always one ground over
    // the whole body, at every Detail Level and over every border; each step leads from the last to the next as it says; and
    // where all solves of a Node are in it, it is the exact ground to the bit and no later step changes it.
    [Fact]
    public void Drawn_StepByStep_IsOneGroundEverywhere_AndExactWhereItIsFinal()
    {
        var map = Map(Earth);
        var sizes = new ChangeLimit(300, 300);
        RegionStage[] Stages() => [new RegionHeightStage(), new FakeStage { Moves = sizes, Adds = (region, cell) => ((region * 37 % 7) - 3) * 40 + (cell % 3 * 50) }];
        using var launch = new Launch(stages: Stages(), isDrawn: true);
        var ground = launch.Regions.Of(Earth, map, 1);
        launch.Until(() => ground.Drawn is not null, "coarse ground is laid out");
        var drawn = ground.Drawn!;
        var coarse = new CoarseSurface(Earth, map);
        var nodes = Around(ground);
        var befores = AssertSame(coarse, drawn);

        var final = new HashSet<NodeId>();
        var exact = new HashSet<NodeId>();
        var (steps, changed) = (0, 0);
        int[] order = [0, 13, 1];
        for (var k = 0; k < order.Length; k++)
        {
            launch.UntilExact(ground, [.. order[..(k + 1)].Select(region => ground.Cut.NodeOf(region))]);
            while (TryStep(launch, ground, out var step))
            {
                steps++;
                Assert.Same(drawn, step.Before);
                Assert.Same(ground.Drawn, step.After);
                Assert.True(step.After.IsForLookingOnly);
                drawn = step.After;
                var seen = new Dictionary<double3, double3>();
                var after = BuildAll(nodes, (node, chunk, _) => chunk.BuildStep(step, node));

                // The ground after a step, built without it: where the step says it changes something, and a third of the rest in
                // turn. What a step changed and hid stays in the ground after it, so its turn or the whole ground at the end shows it.
                var isBuilt = nodes.Select((node, at) => step.Differs(node) || (at + steps) % 3 == 0).ToArray();
                var plain = BuildAll(nodes, (node, chunk, at) =>
                {
                    if (isBuilt[at])
                    {
                        step.After.Build(node, chunk);
                    }
                });

                // A Node that is final and exact stays as it is from then on, which the loop shows.
                var exacts = BuildAll(nodes, (node, chunk, _) =>
                {
                    if (step.IsFinal(node) && !exact.Contains(node) && ground.TryGround(node, out var surface))
                    {
                        surface.Build(node, chunk);
                    }
                });
                for (var at = 0; at < nodes.Length; at++)
                {
                    var (node, chunk, before) = (nodes[at], after[at], befores[at]);
                    var bounds = drawn.Bounds(node);
                    var most = 0f;
                    for (var n = 0; n < SurfaceChunk.TileLength; n++)
                    {
                        most = Math.Max(most, Math.Abs(chunk.Heights[n] - before.Heights[n] - chunk.Higher[n]));
                        Assert.True(Math.Abs(chunk.Higher[n]) <= step.Largest);
                    }

                    Assert.InRange(most, 0, 0.01);
                    Assert.True(!isBuilt[at] || IsSame(chunk, plain[at]), $"{node} isn't the ground after step {steps}");
                    Assert.True(chunk.NormalsBefore.SequenceEqual(before.Normals));

                    var differs = !chunk.Points.SequenceEqual(before.Points) || !chunk.Normals.SequenceEqual(before.Normals);
                    changed += differs ? 1 : 0;
                    Assert.True(step.Differs(node) || !differs, $"{node} changes, though step {steps} says it doesn't");
                    Assert.False(final.Contains(node) && step.Differs(node), $"{node} was final and changes in step {steps}");
                    for (var n = 0; n < 4 * SurfaceChunk.Quads; n++)
                    {
                        var (i, j) = OnEdge(n);
                        var index = SurfaceChunk.IndexOf(i, j);
                        Assert.InRange(chunk.Heights[index], bounds.Min, bounds.Max);
                        var direction = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                        Assert.True(seen.TryAdd(direction, chunk.Points[index]) || seen[direction] == chunk.Points[index], $"{node} parts from its neighbour in step {steps}");
                    }

                    Assert.Equal(step.IsFinal(node), ground.IsDrawnExact(node));
                    Assert.False(exact.Contains(node) && differs, $"{node} was exact and changes in step {steps}");
                    if (step.IsFinal(node))
                    {
                        // Nobody may have asked for the region it lies in: then there is no exact ground to ask yet.
                        final.Add(node);
                        if (exact.Contains(node) || !ground.TryGround(node, out _))
                        {
                            continue;
                        }

                        exact.Add(node);
                        Assert.True(chunk.Points.SequenceEqual(exacts[at].Points) && chunk.Normals.SequenceEqual(exacts[at].Normals), $"{node} isn't exact ground, though step {steps} says it is final");
                    }
                }

                befores = after;
            }
        }

        Assert.InRange(steps, 2, 30);
        Assert.InRange(final.Count, nodes.Length / 4, nodes.Length - 1);
        Assert.InRange(exact.Count, nodes.Length / 5, nodes.Length - 1); // each counted once
        Assert.InRange(changed, nodes.Length / 4, int.MaxValue);
        Assert.False(ground.TryStep(out _));

        // In one step, the same ground.
        using var other = new Launch(stages: Stages(), isDrawn: true);
        var again = other.Regions.Of(Earth, map, 1);
        other.UntilExact(again, [.. order.Reverse().Select(region => again.Cut.NodeOf(region))]);
        while (TryStep(other, again, out _))
        {
        }

        Assert.All(AssertSame(again.Drawn!, drawn).Zip(befores), pair => Assert.True(IsSame(pair.First, pair.Second)));

        static bool IsSame(SurfaceChunk one, SurfaceChunk other) => one.Points.SequenceEqual(other.Points) && one.Normals.SequenceEqual(other.Normals) && one.Heights.SequenceEqual(other.Heights);

        SurfaceChunk[] AssertSame(ISurface one, ISurface other)
        {
            var (these, those) = (BuildAll(nodes, (node, chunk, _) => one.Build(node, chunk)), BuildAll(nodes, (node, chunk, _) => other.Build(node, chunk)));
            Assert.All(these.Zip(those), pair => Assert.True(pair.First.Points.SequenceEqual(pair.Second.Points)));
            return those;
        }

        // The large Nodes, the regions around the cube corner, and small Nodes where those meet the first one's corners, from all sides.
        static NodeId[] Around(BodyGround ground)
        {
            var regions = ground.Cut.Needs(0).Select(ground.Cut.NodeOf).ToArray();
            return [.. Enumerable.Range(0, 6).Select(face => new NodeId(face, 0, 0, 0)), .. regions, .. regions.SelectMany(top => Enumerable.Range(0, 4).Where(k => IsAtTheFirst(Place(top, k))).SelectMany(k => (NodeId[])[Corner(top, k, k % 2 == 0 ? 2 : 6), Corner(top, k, 14)]))];

            bool IsAtTheFirst(double3 place) => Enumerable.Range(0, 4).Any(k => double3.Distance(Place(regions[0], k), place) < 1e-9);

            static double3 Place(NodeId top, int k) => CubeSphere.LatticeDirection(top, k & 1, k >> 1, 1);
        }
    }

    // A region let go goes back to coarse ground, in a step, and ground that stays isn't touched. The change is far larger
    // than all relief, so bounds that forget it show.
    [Fact]
    public void Drawn_OfARegionLetGo_IsCoarseAgain()
    {
        var time = new FakeTimeProvider();
        var map = Map(Earth);
        using var launch = new Launch(stages: [new RegionHeightStage(), new FakeStage { Moves = new(20_000, 20_000), Adds = (_, _) => 20_000 }], time: time, kept: 1, isDrawn: true);
        var ground = launch.Regions.Of(BodyRegionsTests.Plain, map, 1);
        var (first, second) = (Middle(ground.Cut.NodeOf(0)), Middle(ground.Cut.NodeOf(17)));
        IGroundStep? step = null;
        launch.UntilExact(ground, first);
        while (TryStep(launch, ground, out var next))
        {
            step = next;
        }

        Assert.True(step!.IsFinal(first));
        var here = Unit(first);
        var height = ground.Drawn!.Sample(here).Height;
        Assert.All((NodeId[])[new(0, 0, 0, 0), first.Parent.Parent.Parent.Parent.Parent, first], node => Assert.InRange(height, ground.Drawn.Bounds(node).Min, ground.Drawn.Bounds(node).Max));
        Assert.Equal(height, ground.Drawn.Estimate(first).MeanHeight, 5_000.0);
        time.Advance(TimeSpan.FromSeconds(6));
        launch.UntilExact(ground, second);
        while (TryStep(launch, ground, out var next))
        {
            step = next;
        }

        Assert.Equal((1, false, true), (ground.RegionsHeld, ground.IsDrawnExact(first), ground.IsDrawnExact(second)));
        var coarse = new CoarseSurface(BodyRegionsTests.Plain, map);
        var there = Unit(second);
        Assert.Equal(coarse.Sample(here).Height, ground.Drawn.Sample(here).Height);
        Assert.Equal(coarse.Sample(there).Height + 20_000, ground.Drawn.Sample(there).Height, 0.001);

        // Let go, and wanted again before the terrain took that step: the step is dropped, not the ground.
        time.Advance(TimeSpan.FromSeconds(6));
        launch.UntilExact(ground, first);
        launch.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, "the step without the second is ready", ground, first);
        launch.UntilExact(ground, second);
        while (TryStep(launch, ground, out var next))
        {
            Assert.False(next.Differs(second));
        }

        Assert.True(ground.IsDrawnExact(second));

        static double3 Unit(NodeId node) => CubeSphere.LatticeDirection(node, 1, 1, 2);
    }

    // With the first stage alone nothing changes, so a step has nothing to rebuild and only says what is final. A game that draws
    // nothing gets no steps.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Drawn_WhereNothingChanges_RebuildsNothing(bool isDrawn)
    {
        using var launch = new Launch(stages: [new RegionHeightStage()], isDrawn: isDrawn);
        var ground = launch.Regions.Of(BodyRegionsTests.Plain, Map(Earth), 1);
        var node = Middle(ground.Cut.NodeOf(0));
        launch.UntilExact(ground, node);
        Assert.Equal(isDrawn, TryStep(launch, ground, out var step));
        Assert.Equal(isDrawn, ground.Drawn is not null);
        if (step is not null)
        {
            Assert.Equal((0.0, false, false, true), (step.Largest, step.Differs(node), step.Differs(new NodeId(0, 0, 0, 0)), step.IsFinal(node)));
        }
    }

    // The next step, once all that is being made is taken in.
    private static bool TryStep(Launch launch, BodyGround ground, [NotNullWhen(true)] out IGroundStep? step)
    {
        launch.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, "all is taken in");
        return ground.TryStep(out step);
    }
}
