using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// Surface Chunk streaming into the Tile Pool, on the CPU: a real terrain Surface and real Generation threads, with a fake
// only at the GPU edge, where Surface Chunks would be uploaded. Selection refines only where the children are resident,
// so every Frame draws resident Nodes that never overlap; once streaming settles every drawn Node lies beyond its reach. At most
// 8 Surface Chunks integrate per Frame, and a full pool evicts the Nodes the eye least wants split, never
// one in use, a root or an ancestor of a drawn Node. A Node whose build throws is built once; its parent stays whole.
public sealed class TerrainStreamingTests
{
    private const double Radius = 6_371_000;

    // What a failed streaming test prints: the last Frames' stats and the Generation workers' state, since a Frame count
    // alone does not say why the pool settled where it did (issue 281).
    private sealed class FailureTrail(GenerationPool pool) : IDisposable
    {
        private const int Kept = 20;
        private readonly Queue<string> _frames = new();
        private bool _complete;

        public void Add(string line)
        {
            if (_frames.Count == Kept)
            {
                _frames.Dequeue();
            }

            _frames.Enqueue(line);
        }

        public void Complete() => _complete = true;

        public void Dispose()
        {
            if (!_complete)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(
                    $"The last {_frames.Count} Frames:\n{string.Join('\n', _frames)}\nGeneration workers: {pool.Threads} threads, boosted {pool.Boosted}, held {pool.IsHeld}, {pool.Stats}");
            }
        }
    }

    // A descent from orbit with TerrainOptions.HighReach, and with RenderingSettings.OrbitReach on top as in the sample: the ground only gets finer on
    // the way down, the selection stays under the share of the sample's Tile Pool that coarsens it, and near the ground nothing differs from the default.
    [Theory]
    [InlineData(4, 1)]
    [InlineData(2, 4)]
    public void From_high_up_levels_reach_farther_and_the_ground_never_gets_coarser_on_the_way_down(double high, double orbital)
    {
        var surface = Surface();
        using var pool = Pool();
        using var streamer = new TerrainStreamer(surface, new TerrainOptions { HighReach = high, PoolSlots = 2048 }, new RecordingUploads(), pool, new FakeTimeProvider()) { OrbitReach = orbital };
        using var plain = new TerrainStreamer(surface, new TerrainOptions { PoolSlots = 2048 }, new RecordingUploads(), pool, new FakeTimeProvider());
        var direction = new double3(0.3, 0.8, 0.5);
        // Room for the spheres of all the grounds it is asked about.
        var selector = new DetailSelector(65_536);
        var finest = 0;
        for (var altitude = 400_000.0; altitude > 1.7; altitude /= 1.3)
        {
            var eye = Eye(direction, altitude, pitch: -Math.PI / 2);
            var nodes = selector.Select(surface, streamer.Detail(eye)).ToArray().Where(node => InView(eye, CubeSphere.Bounds(node.Node, Radius, surface.Bounds(node.Node)))).ToArray();
            var level = nodes.Max(node => node.Node.Level);
            Assert.True(level >= finest, $"At {altitude:F0} m the finest level is {level}, after {finest} higher up.");
            Assert.InRange(nodes.Length, 1, 2048 * 0.9);
            finest = level;
            if (altitude < TerrainOptions.HighReachFrom)
            {
                Assert.Equal(plain.Detail(eye), streamer.Detail(eye));
            }
        }

        var orbit = Eye(direction, 400_000, pitch: -Math.PI / 2);
        Assert.Equal(4 * plain.Detail(orbit).Reach(surface, 6), streamer.Detail(orbit).Reach(surface, 6), 1e-6);
    }

    // Three seas: the terrain's own, one over all the ground, where every Node shows the sea alone, and one under all of
    // it, where none has liquid.
    // At half the points a Node (TerrainGrid.Half) too, one level deeper.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(20_000, 1)]
    [InlineData(-20_000, 1)]
    [InlineData(0, 2)]
    public void Streaming_draws_only_resident_Nodes_integrates_at_most_8_per_Frame_and_settles_on_the_error_target(double sea, int step)
    {
        var surface = new SeaSurface(Surface(), sea);
        var uploads = new RecordingUploads();
        var options = new TerrainOptions { PixelError = 3 };
        using var pool = Pool();
        using var streamer = new TerrainStreamer(surface, options, uploads, pool, new FakeTimeProvider()) { Step = step };
        var direction = new double3(0.3, 0.8, 0.5);
        var ground = surface.Sample(Normalize(direction)).Height;
        var eye = Eye(direction, altitude: 1500 + Math.Max(sea - ground, 0), pitch: -0.2);

        var settled = 0;
        var frames = 0;
        var error = 0.0;
        TerrainNode[] drawn = [];
        Eventually.Until(
            () =>
            {
                frames++;
                streamer.BeginFrame();
                drawn = streamer.Select(eye).ToArray();
                streamer.EndFrame();

                Assert.InRange(streamer.Stats.Integrated, 0, 8);
                AssertDrawable(drawn, uploads);
                settled = streamer.Stats is { Requested: 0, Integrated: 0 } && streamer.Stats.PixelError == error ? settled + 1 : 0;
                error = streamer.Stats.PixelError;
                return settled == 3;
            },
            "streaming to settle");

        var detail = streamer.Detail(eye);
        var finest = detail.FinestLevel(surface);
        Assert.NotEmpty(drawn);
        Assert.True(frames > 3, "Refining from the roots takes Frames.");
        Assert.Equal(options.PixelError, error);
        foreach (var node in drawn)
        {
            var bounds = Seen(node.Node);
            var reach = detail.Reach(surface, node.Node.Level);
            Assert.True(
                bounds.DistanceTo(eye.Position) >= reach || node.Selection.CoarserEdges != NodeEdges.None || node.Node.Level == finest,
                $"{node.Node} lies within its level's reach of {reach:F1} m once streaming settled at {error:F2} px.");
        }

        // As deep as selection by error alone goes in view: demoting Nodes out of view does not hold back those in it.
        var deepest = new DetailSelector(8192).Select(surface, detail).ToArray()
            .Where(n => InView(eye, Seen(n.Node)))
            .Max(n => n.Node.Level);
        Assert.Equal(deepest, drawn.Max(n => n.Node.Level));
        if (sea != 0)
        {
            Assert.All(drawn, node => Assert.Equal((sea < 0, sea > 0), (node.Ground, node.Liquid)));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{frames} Frames, {streamer.Stats}, deepest level {deepest}");
        if (sea > 0)
        {
            // From under the sea, and once it is hidden, only the ground shows, judged as if there were no sea.
            var under = Eye(direction, altitude: 1500, pitch: -0.2);
            AssertGroundOnly(under);
            streamer.LiquidVisible = false;
            AssertGroundOnly(eye);

            // One selector serving Views above and under the level in turn selects what a fresh one does for each.
            var shared = new DetailSelector(8192);
            foreach (var each in (DetailView[])[detail, under.Detail(3, 20), detail, under.Detail(3, 20), detail with { IgnoresLiquid = true }])
            {
                Assert.Equal(new DetailSelector(8192).Select(surface, each).ToArray(), shared.Select(surface, each).ToArray());
            }
        }

        void AssertGroundOnly(in TerrainEye from)
        {
            streamer.BeginFrame();
            var seen = streamer.Select(from).ToArray();
            streamer.EndFrame();
            Assert.NotEmpty(seen);
            Assert.All(seen, node => Assert.Equal((true, false), (node.Ground, node.Liquid)));
            var view = streamer.Detail(from);
            Assert.Equal(view.FinestLevel(new SeaSurface(Surface(), double.NegativeInfinity)), view.FinestLevel(surface));
        }

        // A Node's sphere around what shows of it: the higher of its ground and the sea.
        NodeBounds Seen(NodeId node)
        {
            var heights = surface.Bounds(node);
            return CubeSphere.Bounds(node, Radius, new HeightRange(Math.Max(heights.Min, sea), Math.Max(heights.Max, sea)));
        }
    }

    // Up a river, a Node's own level may stand above an eye that is above the liquid where it stands.
    [Fact]
    public void Liquid_that_rises_above_the_eye_ahead_of_it_still_draws()
    {
        var direction = Normalize(new double3(0.3, 0.8, 0.5));
        var surface = new SeaSurface(Surface(), 20_000, direction, grade: 0.05);
        using var pool = Pool();
        using var streamer = new TerrainStreamer(surface, new TerrainOptions { PixelError = 3 }, new RecordingUploads(), pool, new FakeTimeProvider());
        var altitude = 20_050.0;
        var eye = Eye(direction, altitude - surface.Sample(direction).Height, pitch: 0);
        TerrainNode[] drawn = [];
        Eventually.Until(
            () =>
            {
                streamer.BeginFrame();
                drawn = streamer.Select(eye).ToArray();
                streamer.EndFrame();
                return drawn.Any(node => surface.SampleLiquid(CubeSphere.LatticeDirection(node.Node, 0, 0, 1)).Level > altitude);
            },
            "a Node whose liquid stands above the eye");
        Assert.All(drawn, node => Assert.Equal((false, true), (node.Ground, node.Liquid)));
    }

    // Ground that leaves out what its grid can't hold is another for the half grid. So after a switch all that is drawn is built again, in place.
    [Fact]
    public void Ground_that_fits_its_grid_is_built_again_for_another()
    {
        var uploads = new RecordingUploads();
        using var pool = Pool();
        using var streamer = new TerrainStreamer(new LevelledSurface(Surface()), new TerrainOptions { PixelError = 16 }, uploads, pool, new FakeTimeProvider());
        foreach (var step in (int[])[1, 2, 1])
        {
            streamer.Step = step;
            var settled = 0;
            Eventually.Until(
                () =>
                {
                    streamer.BeginFrame();
                    var drawn = streamer.Select(Eye(new double3(0.3, 0.8, 0.5), altitude: 800, pitch: -0.3)).ToArray();
                    streamer.EndFrame();
                    AssertDrawable(drawn, uploads);
                    var isDone = drawn.Length > 20 && drawn.All(node => uploads.GridSteps[node.Slot] == step && uploads.GridSteps[node.Coarser?.Slot ?? node.Slot] == step);
                    settled = isDone && streamer.Stats is { Requested: 0, Integrated: 0 } ? settled + 1 : 0;
                    return settled == 3;
                },
                $"all ground built for every {step}. point");
        }
    }

    // What stands on the contact level's triangles stands on what is drawn, whatever the grid: level n + 1 at every second
    // point draws level n's own triangles. So the half grid goes one level deeper, past the options' finest too, and holds
    // the ground to the same error. No contact level stays none.
    [Theory]
    [InlineData(17, 20)]
    [InlineData(17, 17)]
    [InlineData(0, 20)]
    public void The_half_grid_refines_one_level_deeper_under_the_camera(int contact, int most)
    {
        var surface = Surface();
        using var pool = Pool();
        using var streamer = new TerrainStreamer(
            surface, new TerrainOptions { ContactLevel = contact, MaxLevel = most }, new RecordingUploads(), pool, new FakeTimeProvider());
        foreach (var altitude in (double[])[1.7, 300, 20_000])
        {
            var eye = Eye(new double3(0.3, 0.8, 0.5), altitude, pitch: -0.3);
            streamer.Step = 1;
            var full = streamer.Detail(eye).FinestLevel(surface);
            streamer.Step = 2;
            var half = streamer.Detail(eye).FinestLevel(surface);
            if (contact > 0)
            {
                Assert.Equal(full + 1, half);
            }

            Assert.Equal(streamer.Stats.PixelError, 4 * streamer.Detail(eye).PixelError);
            Assert.Equal(contact == 0 ? 0 : contact + 1, streamer.Detail(eye).ContactLevel);

            // Ground however rough splits no Node whose points are within 2 pixels, on either grid.
            var rough = new RaisedGround(surface, Normalize(new double3(0.3, 0.8, 0.5)), 0.01, 0) { Coarser = 1e6 };
            var view = streamer.Detail(eye) with { MinReach = 0 };
            Assert.Equal(DetailView.Spacing(Radius, 9) * view.ProjectionScale / 2, view.Reach(rough, 9), 1e-6);
        }
    }

    // In so small a pool one step of the error brings back a whole level of Nodes: from under six tenths of the slots in use to over nine. The error rests
    // all the same while the eye does, no coarser than its steps need, and on a slow walk it changes only now and then.
    [Theory]
    [InlineData(800, -0.3)]
    [InlineData(40_000, -1.4)]
    public void A_level_that_does_not_fit_the_pool_is_not_tried_again_and_again(double altitude, double pitch)
    {
        var options = new TerrainOptions { PixelError = 4, PoolSlots = 60 };
        using var pool = Pool();
        using var streamer = new TerrainStreamer(Surface(), options, new RecordingUploads(), pool, new FakeTimeProvider());
        var (rests, walked) = (0, 0.0);
        bool Changes()
        {
            var before = streamer.PixelError;
            streamer.BeginFrame();
            streamer.Select(Eye(new double3(0.3 + (walked / Radius), 0.8, 0.5), altitude, pitch));
            streamer.EndFrame();
            return streamer.PixelError != before;
        }

        Eventually.Until(
            () =>
            {
                rests = Changes() || streamer.Stats.Requested > 0 ? 0 : rests + 1;
                return rests == 200;
            },
            "the error to rest");
        Assert.InRange(streamer.PixelError, options.PixelError * 1.05, 24);

        // At a walker's pace, 60 Frames a second.
        var changes = 0;
        for (var frame = 0; frame < 600; frame++, walked += 1.4 / 60)
        {
            changes += Changes() ? 1 : 0;
        }

        Assert.True(changes <= 6, $"The error changed in {changes} of 600 Frames.");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_full_Tile_Pool_coarsens_selection_and_evicts_the_Nodes_showing_least_never_one_in_use_or_a_root(int step)
    {
        var surface = Surface();
        var uploads = new RecordingUploads();
        var options = new TerrainOptions { PixelError = 4, PoolSlots = 100 };
        using var pool = Pool();
        using var streamer = new TerrainStreamer(surface, options, uploads, pool, new FakeTimeProvider()) { Step = step };
        var frame = 0;
        var evictions = 0;
        var deepest = int.MaxValue;
        using var trail = new FailureTrail(pool);

        // Three places far apart, visited in turn, then the first again. Each needs about two thirds of the pool, coarse
        // Nodes that others need too among them: two places need 86 slots together, three 114 (issue 281).
        var needed = new HashSet<NodeId>();
        foreach (var direction in (double3[])[new(0.3, 0.8, 0.5), new(-0.6, -0.1, 0.7), new(0.2, -0.7, -0.6), new(0.3, 0.8, 0.5)])
        {
            var eye = Eye(direction, altitude: 800, pitch: -0.3);
            var settled = 0;
            Eventually.Until(
                () =>
                {
                    frame++;
                    uploads.Overwritten.Clear();
                    streamer.BeginFrame();
                    var drawn = streamer.Select(eye).ToArray();
                    var weigh = streamer.Detail(eye); // what eviction weighs by, before the Frame's end coarsens it
                    streamer.EndFrame();

                    AssertDrawable(drawn, uploads);
                    var inSight = new HashSet<NodeId>();
                    foreach (var node in drawn)
                    {
                        for (var at = node.Node; inSight.Add(at) && at.Level > 0;)
                        {
                            at = at.Parent;
                        }
                    }

                    // Every Node still resident that nothing holds is wanted at least as much as any evicted.
                    var worst = 0.0;
                    foreach (var evicted in uploads.Overwritten)
                    {
                        Assert.True(evicted.Level > 0, $"Root {evicted} was evicted.");
                        Assert.False(inSight.Contains(evicted), $"{evicted}, drawn or above a drawn Node, was evicted.");
                        worst = Math.Max(worst, Shown(surface, weigh, evicted, eye, uploads));
                        evictions++;
                    }

                    if (uploads.Overwritten.Count > 0)
                    {
                        foreach (var kept in uploads.Slots.Values)
                        {
                            Assert.True(
                                kept.Level == 0 || streamer.InUse(kept) || Shown(surface, weigh, kept, eye, uploads) >= worst,
                                $"{kept}, wanted {Shown(surface, weigh, kept, eye, uploads):G4}, was kept over a Node wanted {worst:G4}.");
                        }
                    }

                    settled = streamer.Stats is { Requested: 0, Integrated: 0 } && streamer.Stats.PixelError == weigh.PixelError * (step * step) ? settled + 1 : 0;
                    trail.Add($"Frame {frame} toward {direction}: {streamer.Stats}, pool scale {streamer.Stats.PixelError / options.PixelError:F3}, settled {settled}");
                    if (settled == 3)
                    {
                        // Short of slots, selection sheds its deepest levels, but still refines all the way to the
                        // finest it keeps under the camera: balancing never stalls it short.
                        var finest = weigh.FinestLevel(surface);
                        deepest = Math.Min(deepest, finest);
                        Assert.Equal(finest, drawn.Max(n => n.Node.Level));
                        needed.UnionWith(uploads.Slots.Values.Where(streamer.InUse));
                    }

                    return settled == 3;
                },
                "streaming to settle at " + direction);
        }

        // All of these were resident at some time, so more of them than slots means evictions, however the builds were
        // timed. Nodes left over from finer selections evict earlier, but how many of them get built is up to the threads.
        Assert.True(needed.Count > options.PoolSlots, $"The places need only {needed.Count} Nodes together, which fit the pool.");
        Assert.True(streamer.Stats.Evicted > 0, $"{needed.Count} Nodes took turns in 100 slots without an eviction: {streamer.Stats}, {frame} Frames.");
        Assert.Equal(streamer.Stats.Evicted, evictions);
        // 100 slots hold only a few levels' rings: most of the scaling, up to eight-fold, goes into shedding levels.
        Assert.InRange(streamer.Stats.PixelError, options.PixelError * 1.05, options.PixelError * 8);
        Assert.Equal(100, streamer.Stats.Resident);
        for (var face = 0; face < 6; face++)
        {
            Assert.True(streamer.IsResident(new NodeId(face, 0, 0, 0), out _));
        }

        trail.Complete();
        TestContext.Current.TestOutputHelper?.WriteLine($"{frame} Frames, {streamer.Stats}, deepest {deepest}");
    }

    // What lies behind a View that has turned is let go of: as much is in use as for one that just came, facing that way. Held for good it would fill
    // the pool without counting towards the budget, and what is in view could find no slot and be asked for without end. On ground rough enough
    // that Nodes far beyond their own size are split.
    [Fact]
    public void A_View_that_turned_round_keeps_no_more_in_use_than_one_that_just_came()
    {
        var surface = new QuickSurface(Surface()) { Error = 20 };
        var (ahead, behind) = (Facing(0), Facing(Math.PI));
        var (turned, fresh) = (InUseAfter(ahead, behind), InUseAfter(behind));
        TestContext.Current.TestOutputHelper?.WriteLine($"In use after a turn {turned}, after coming {fresh}");
        Assert.Equal(fresh, turned);

        // At 1440 px high, as Eye's 180 ask for little.
        static TerrainEye Facing(double turned)
        {
            var eye = Eye(new double3(0.3, 0.8, 0.5), altitude: 100, pitch: -0.3, turned);
            return new TerrainEye(eye.Position, eye.Right, eye.Up, eye.Back, eye.TanHalfWidth, eye.TanHalfHeight, viewportHeight: 1440);
        }

        (int Nodes, double PixelError) InUseAfter(params ReadOnlySpan<TerrainEye> eyes)
        {
            var uploads = new RecordingUploads();
            using var pool = Pool();
            using var streamer = new TerrainStreamer(surface, new TerrainOptions { PixelError = 4, PoolSlots = 1_000, MaxLevel = 14 }, uploads, pool, new FakeTimeProvider());
            foreach (var eye in eyes)
            {
                Rest(streamer, eye);
            }

            return (uploads.Slots.Values.Count(streamer.InUse), streamer.PixelError);
        }

        static void Rest(TerrainStreamer streamer, TerrainEye eye)
        {
            var quiet = 0;
            Eventually.Until(
                () =>
                {
                    streamer.BeginFrame();
                    streamer.Select(eye);
                    streamer.EndFrame();
                    quiet = streamer.Stats is { Requested: 0, Integrated: 0 } ? quiet + 1 : 0;
                    return quiet == 3;
                },
                "the ground to come to rest");
        }
    }

    // Risk 12: requests are made best first. After a jump to new ground, on one Generation thread the Nodes split for the
    // view build before those in the margin out of view, and nearer before farther.
    [Fact]
    public void After_a_jump_the_Nodes_in_view_build_first_and_nearest_first()
    {
        using var surface = new PermitSurface(Surface());
        var uploads = new RecordingUploads();
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 1, Priority = ThreadPriority.Normal });
        using var streamer = new TerrainStreamer(surface, new TerrainOptions { PixelError = 3 }, uploads, pool, new FakeTimeProvider());
        var here = Eye(new double3(0.3, 0.8, 0.5), altitude: 300, pitch: -0.1);
        var quiet = 0;
        Eventually.Until(
            () =>
            {
                streamer.BeginFrame();
                streamer.Select(here);
                streamer.EndFrame();
                quiet = streamer.Stats is { Requested: 0, Integrated: 0 } ? quiet + 1 : 0;
                return quiet == 3;
            },
            "streaming to settle before the jump");

        // One build at a time from here, so each pick is the best request left.
        surface.Gated = true;
        var there = Eye(new double3(0.3, 0.8, 0.5005), altitude: 300, pitch: -0.1);
        streamer.BeginFrame();
        streamer.Select(there);
        streamer.EndFrame(integrate: false);
        var requested = streamer.Stats.Requested;
        try
        {
            for (var built = 0; built < requested; built++)
            {
                surface.Permit();
                Eventually.Until(() => surface.Finished == built + 1, "the next build ends");
            }
        }
        finally
        {
            // A failed test must not leave the one thread waiting: disposing the pool joins it.
            surface.Gated = false;
            surface.Permit();
        }

        // Each child takes its parent's place: the view its parent was split for, and its distance in that level's reach.
        var detail = streamer.Detail(there);
        var children = surface.Order.Select(node =>
        {
            var parent = CubeSphere.Bounds(node.Parent, Radius, surface.Bounds(node.Parent));
            return (InView: InView(there, parent), Distance: parent.DistanceTo(there.Position) / detail.Reach(surface, node.Level - 1));
        }).ToArray();
        Assert.Contains(children, child => child.InView);
        Assert.Contains(children, child => !child.InView);
        var firstOutOfView = Array.FindIndex(children, child => !child.InView);
        Assert.All(children[firstOutOfView..], child => Assert.False(child.InView, "A Node in view built after one out of view."));
        var inView = children[..firstOutOfView].Select(child => child.Distance).ToArray();
        Assert.Equal(inView.Order(), inView);
    }

    // Two continent and two detail octaves: a real terrain Surface that builds a Surface Chunk in well under a millisecond.
    [Fact]
    public void A_Node_whose_build_throws_is_built_once_and_its_parent_stays_whole()
    {
        var surface = new FailingSurface(Surface());
        var uploads = new RecordingUploads();
        var options = new TerrainOptions { PixelError = 4 };
        using var pool = Pool();
        using var streamer = new TerrainStreamer(surface, options, uploads, pool, new FakeTimeProvider());
        var eye = Eye(new double3(0.3, 0.8, 0.5), altitude: 1500, pitch: -0.2);
        var frames = 0;
        TerrainNode[] drawn = [];
        Eventually.Until(
            () =>
            {
                streamer.BeginFrame();
                drawn = streamer.Select(eye).ToArray();
                streamer.EndFrame();
                frames = streamer.Stats is { Requested: 0, Integrated: 0 } ? frames + 1 : 0;
                return frames == 30 || surface.Failed.Values.Any(count => count > 1);
            },
            "streaming to settle around the failed Nodes");

        Assert.NotEmpty(surface.Failed);
        Assert.All(surface.Failed, pair => Assert.Equal(1, pair.Value));
        Assert.All(drawn, node => Assert.Equal(0, node.Node.Level));
    }

    // Out of view Nodes stay whole, and a Node splits only beside its neighbours: those behind the eye must not hold back
    // what it sees. Standing on one spot and turning round, the ground in view is as fine as it is without the view's rule.
    // Ground that changes while somebody walks and turns: at every Frame all that is drawn is the ground before the step, all of
    // it the ground after, or in a fade all of it between the two by one share, never some of each, and the step ends although new Nodes come into use all the time. So do
    // two steps in a row, where the second leaves the first one's hill alone and starts the Frame after the first ends, while
    // Nodes of the first are still being built. With a pool that has no room to spare too.
    [Theory]
    [InlineData(2048, 0)]
    [InlineData(150, 0)]
    [InlineData(2048, 0.5)]
    [InlineData(150, 0.5)]
    public void Ground_that_changes_is_drawn_all_as_it_was_and_then_all_as_it_is(int slots, double seconds)
    {
        var uploads = new RecordingUploads();
        var ground = Surface();
        using var pool = Pool();
        using var streamer = new TerrainStreamer(ground, new TerrainOptions { PixelError = 4, PoolSlots = slots, CanChange = true, ChangeSeconds = seconds }, uploads, pool, new FakeTimeProvider());
        var place = Normalize(new double3(0.3, 0.8, 0.5));
        using var first = new RaisedStep(ground, place, 0.02, 120, coarser: 1.3);
        using var second = new RaisedStep(first.After, Normalize(place + new double3(0.03, 0, 0)), 0.02, -80);
        var frame = 0;
        var fading = 0;
        TerrainNode[] last = [];
        var shadows = new Dictionary<(NodeId, int), (int Changes, double Height)>();
        var from = new Dictionary<NodeId, double3>();
        ISurface? between = null;
        // The first step finds Nodes under way, or a small pool settled.
        Eventually.Until(() => { Frame(ground); return streamer.Stats is { Drawn: > 30, Requested: > 8 } || (slots < 200 && streamer.Stats is { Requested: 0, Drawn: > 6 }); }, "ground to be drawn");
        // One new Node that only the first step changes is built when the second is under way.
        var there = uploads.Slots.Values.ToHashSet();
        var held = 0;
        first.Holds = node => !there.Contains(node) && !second.Differs(node) && Interlocked.Exchange(ref held, 1) == 0;
        foreach (var step in (RaisedStep[])[first, second])
        {
            step.Gate.Reset();
            from.Clear();
            streamer.ChangeTo(step);
            for (var n = 0; n < 40; n++)
            {
                Assert.True(streamer.IsChanging);
                Frame(step.Before);
                if (n == 5 && step == second)
                {
                    first.HeldGate.Set();
                }
            }

            // Nothing is asked for that could keep the ground in view from being built.
            Assert.InRange(streamer.Stats.Requested, 1, new TerrainOptions().Chunks);
            step.Gate.Set();
            var most = frame + 5_000;
            Eventually.Until(
                () =>
                {
                    // Every Frame takes a build in. A busy machine ran Frames faster than its threads built what came into view,
                    // and the step went on for good.
                    if (pool.Stats is { Queued: > 0, Finished: 0 })
                    {
                        return false;
                    }

                    Frame(step.Before, step.After);
                    Assert.True(frame < most, $"The step goes on after 5,000 Frames: {streamer.Stats}");
                    return !streamer.IsChanging;
                },
                "the step to end");
            Assert.Same(step.After, streamer.Surface);
            between = null;
            Assert.True(held == 1 || slots < 200, "No new Node came into use during the first step.");
        }

        for (var n = 0; n < 40; n++)
        {
            Frame(second.After);
        }

        // Two fades of 60 Frames a second; the last of each ends it.
        Assert.Equal(seconds == 0 ? 0 : 2 * ((int)(seconds * 60) - 1), fading);
        TestContext.Current.TestOutputHelper?.WriteLine($"{frame} Frames, {streamer.Stats}");

        // One Frame farther on, turned a little more, showing the ground before or, once the step is over, after it.
        void Frame(ISurface before, ISurface? after = null)
        {
            frame++;
            var eye = Eye(Normalize(place + new double3(0, 0, frame * 1e-5)), altitude: 300, pitch: -0.3, turned: frame * 0.004);
            streamer.Clock = frame / 60.0;
            streamer.BeginFrame();
            var drawn = streamer.Select(eye).ToArray();
            var toCome = streamer.IsChanging ? streamer.ToCome : 0;
            if (toCome is > 0 and < 1)
            {
                // One Surface for the whole fade, neither of the two, and never one to place on.
                fading++;
                between ??= streamer.Surface;
                Assert.Same(between, streamer.Surface);
                Assert.True(between.IsForLookingOnly && between != before && between != after);
                Assert.Equal("raised", between.SampleClass(place)?.Name);

                // Its Nodes were selected by the ground before, so the morph has to go by that too.
                Assert.Equal(before.LevelError(5), between.LevelError(5));
            }

            if (after is not null)
            {
                // Nothing that was in use went when the fade began or the step ended.
                Assert.All(last, node => Assert.True(streamer.IsResident(node.Node, out _), $"{node.Node} went with the step"));
            }

            last = drawn;
            foreach (var node in drawn)
            {
                Assert.Equal(node.Node, uploads.Slots[node.Slot]);
                var (distance, higher) = uploads.Middles[node.Slot];
                var middle = CubeSphere.LatticeDirection(node.Node, 1, 1, 2);
                var expected = Height(node.Node);
                Assert.Equal(Radius + expected, distance - (node.IsStep ? higher * toCome : 0), 0.01);
                Assert.Equal(expected, streamer.Surface.Sample(middle).Height, 0.001);
                Assert.Equal(0, node.Bounds.DistanceTo(middle * (Radius + expected)));
                if (node.IsStep && toCome == 1)
                {
                    from[node.Node] = node.Bounds.Centre;
                }
                else if (node.IsStep && from.TryGetValue(node.Node, out var centre))
                {
                    // Its bounds go the same way as its ground.
                    Assert.Equal(0, double3.Distance(uploads.Bounds[node.Node].Centre + ((centre - uploads.Bounds[node.Node].Centre) * toCome), node.Bounds.Centre), 0.001);
                }

                if (!streamer.IsChanging)
                {
                    Assert.Equal(uploads.Bounds[node.Node], node.Bounds);
                }
            }

            // A cached shadow is drawn again before the ground is a hand's width from where it was.
            var shadowsNow = new Dictionary<(NodeId, int), (int Changes, double Height)>();
            foreach (var node in streamer.Selected)
            {
                var height = Height(node.Node);
                var isKept = shadows.TryGetValue((node.Node, node.Slot), out var shadow) && shadow.Changes == node.Changes;
                Assert.True(!isKept || Math.Abs(height - shadow.Height) < 0.12, $"{node.Node}'s shadow is from {shadow.Height} m, its ground at {height} m");
                shadowsNow.Add((node.Node, node.Slot), isKept ? shadow : (node.Changes, height));
            }

            shadows = shadowsNow;
            streamer.EndFrame();

            double Height(NodeId node)
            {
                var middle = CubeSphere.LatticeDirection(node, 1, 1, 2);
                return double.Lerp((after ?? before).Sample(middle).Height, before.Sample(middle).Height, toCome);
            }
        }
    }

    // Builds that end at the worst moment. One of the old ground, under way when the step begins: it never gets in. The last
    // Node in use to be built again: the step waits for it. One of a new Node, still under way when the step has ended and the
    // next has begun, which leaves it alone: it shows the ground after the first step, as its neighbours do.
    [Fact]
    public void Ground_built_for_another_moment_of_a_step_is_never_drawn()
    {
        var uploads = new RecordingUploads();
        using var ground = new PermitSurface(Surface());
        using var pool = Pool();
        using var streamer = new TerrainStreamer(ground, new TerrainOptions { PixelError = 4, CanChange = true, ChangeSeconds = 0 }, uploads, pool, new FakeTimeProvider());
        var place = Normalize(new double3(0.3, 0.8, 0.5));
        TerrainNode[] drawn = [];
        var moved = 0;
        Settle();

        // Always in use: the face; and the finest Node under the eye once it has moved on twice.
        var last = CubeSphere.NodeAt(place, 0);
        var late = CubeSphere.NodeAt(At(2), drawn.Max(node => node.Node.Level));

        // Moved on: what comes into view waits, built from the old ground, as the step begins.
        ground.Gated = true;
        moved = 1;
        Eventually.Until(() => { Frame(ground); return !ground.Order.IsEmpty; }, "new Nodes to be built");
        using var first = new RaisedStep(ground, place, 0.02, 120) { Holds = node => node == last };
        using var second = new RaisedStep(first.After, Normalize(place + new double3(0.3, 0, 0)), 0.02, 120) { Holds = node => node == last };
        streamer.ChangeTo(first);
        ground.Gated = false;
        for (var n = 0; n < 64; n++)
        {
            ground.Permit();
        }

        // All but one are built again; then for a while nothing happens.
        var quiet = 0;
        var built = 0;
        Eventually.Until(
            () =>
            {
                Frame(ground);
                (quiet, built) = (streamer.BuiltAgain == built && streamer.Stats is { Requested: 1, Integrated: 0 } ? quiet + 1 : 0, streamer.BuiltAgain);
                return quiet == 20;
            },
            "all but one Node to be built again");
        Assert.True(streamer.IsChanging);

        // Moved on again: a new Node is under way when the last one comes, and the step ends without it.
        using var isUnderWay = new ManualResetEventSlim();
        first.Holds = node =>
        {
            if (node == late)
            {
                isUnderWay.Set();
                first.LateGate.Wait();
            }

            return false;
        };
        moved = 2;
        Eventually.Until(() => { Frame(ground); return isUnderWay.IsSet; }, "the new Node to be under way");
        first.HeldGate.Set();
        Eventually.Until(() => { Frame(ground, first.After); return !streamer.IsChanging; }, "the first step to end");
        Assert.False(streamer.IsResident(late, out _));
        Assert.True(first.Differs(late) && !second.Differs(late));
        streamer.ChangeTo(second);
        Frame(first.After);
        first.LateGate.Set();
        Eventually.Until(() => { Frame(first.After); return drawn.Any(node => node.Node == late); }, "the new Node to be drawn");
        Assert.True(streamer.IsChanging);
        second.HeldGate.Set();
        Eventually.Until(() => { Frame(first.After, second.After); return !streamer.IsChanging; }, "the second step to end");
        Settle(second.After);

        double3 At(int moves) => Normalize(place + new double3(0, 0, moves * 4e-4));

        void Settle(ISurface? shown = null) =>
            Eventually.Until(() => { Frame(shown ?? ground); return streamer.Stats is { Requested: 0, Integrated: 0 } && drawn.Length > 6; }, "streaming to settle");

        void Frame(ISurface before, ISurface? after = null)
        {
            streamer.BeginFrame();
            // In view or not, as all of it casts shadows.
            streamer.Select(Eye(At(moved), altitude: 300, pitch: -0.3));
            drawn = streamer.Selected.ToArray();
            var expected = streamer.IsChanging ? before : after ?? before;
            foreach (var node in drawn)
            {
                var (distance, higher) = uploads.Middles[node.Slot];
                Assert.Equal(Radius + expected.Sample(CubeSphere.LatticeDirection(node.Node, 1, 1, 2)).Height, distance - (node.IsStep ? higher : 0), 0.01);
            }

            streamer.EndFrame();
        }
    }

    // Going over to the ground after a step costs selection nothing: the bounds of the Nodes the step changes were worked out
    // as they arrived, and the others' stay. So for the next step at once, too.
    [Fact]
    public void Selecting_on_the_way_through_a_step_goes_by_where_the_ground_is_and_after_it_works_out_no_bounds_again()
    {
        var ground = Surface();
        var place = Normalize(new double3(0.3, 0.8, 0.5));
        using var first = new RaisedStep(ground, place, 0.01, 50);
        using var second = new RaisedStep(first.After, Normalize(place + new double3(0.02, 0, 0)), 0.01, 50);
        using var third = new RaisedStep(second.After, place, 0.01, 50);
        var view = Eye(place, altitude: 300, pitch: -0.3).Detail(4, 20);
        var selector = new DetailSelector(8192);
        Select(second.Before);
        selector.Expect(second);
        Warm(second);
        selector.Expect(third);
        Assert.Equal(0, Select(second.After));
        Warm(third);
        Assert.Equal(0, Select(third.After));

        // Half way up a hill that rises past the eye, with nothing worked out ahead: as fine as on one half as high, by
        // spheres a little larger.
        using var high = new RaisedStep(ground, place, 0.01, 4_000);
        var between = new DetailSelector(65_536);
        between.Select(ground, view);
        between.Expect(high);
        between.Weight = 0.5;
        var levels = Levels(between.Select(ground, view));
        var expectedLevels = Levels(new DetailSelector(65_536).Select(new RaisedGround(ground, place, 0.01, 2_000), view));
        Assert.Equal(expectedLevels.Finest, levels.Finest);
        Assert.InRange(levels.Count, expectedLevels.Count, 1.1 * expectedLevels.Count);

        // Ground that gets rougher is as fine as it needs to be from the step's start on, before any of it shows: one place of it, or
        // all. Errors on the way are held against those of the ground before, so the last is rough only once the step is over.
        foreach (var (coarser, rougher) in new[] { (1.0, 1_000.0), (3, 1), (0.5, 3) })
        {
            using var rough = new RaisedStep(ground, place, 0.002, 1e-3, coarser, rougher);
            var ahead = new DetailSelector(8192);
            var smooth = ahead.Select(ground, view).ToArray();
            ahead.Expect(rough);
            var refined = ahead.Select(ground, view).ToArray();
            Assert.True(refined.Length > smooth.Length == coarser * rougher > DetailView.Rougher, $"{refined.Length} Nodes after {smooth.Length}");
            var after = new DetailSelector(8192).Select(rough.After, view).ToArray();
            if (coarser == 1)
            {
                Assert.Equal(after, refined);
            }

            Assert.Equal(after, ahead.Select(rough.After, view).ToArray());
            Assert.Equal(smooth, ahead.Select(ground, view).ToArray());
        }

        static (int Count, int Finest) Levels(ReadOnlySpan<SelectedNode> nodes) => (nodes.Length, nodes[^1].Node.Level);

        // What the selection asks for: the selected Nodes and all above them, near enough.
        void Warm(RaisedStep step)
        {
            foreach (var node in new DetailSelector(8192).Select(step.After, view).ToArray())
            {
                for (var at = node.Node; ; at = at.Parent)
                {
                    if (step.Differs(at))
                    {
                        selector.Warm(at);
                    }

                    if (at.Level == 0)
                    {
                        break;
                    }
                }
            }
        }

        int Select(ISurface surface)
        {
            var before = ((RaisedGround)surface).BoundsAsked;
            var expected = new DetailSelector(8192).Select(surface, view).ToArray();
            var asked = ((RaisedGround)surface).BoundsAsked;
            Assert.Equal(expected, selector.Select(surface, view).ToArray());
            Assert.InRange(asked - before, 1, int.MaxValue);
            return ((RaisedGround)surface).BoundsAsked - asked;
        }
    }

    // A Node that can't be built again is let go, as its old ground would stand out, and its parent is drawn. Ground nobody
    // sees changes at once.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_step_ends_without_the_Nodes_that_fail_and_at_once_where_nobody_looks(bool isHidden)
    {
        var uploads = new RecordingUploads();
        var ground = Surface();
        using var pool = Pool();
        using var streamer = new TerrainStreamer(ground, new TerrainOptions { PixelError = 4, CanChange = true, ChangeSeconds = 0 }, uploads, pool, new FakeTimeProvider());
        var place = Normalize(new double3(0.3, 0.8, 0.5));
        var eye = Eye(place, altitude: 300, pitch: -0.3);
        TerrainNode[] drawn = [];
        Settle();
        var failing = drawn.MaxBy(node => node.Node.Level).Node;
        using var step = new RaisedStep(ground, place, 0.05, 120) { Fails = node => node == failing };
        streamer.ChangeTo(step);
        if (isHidden)
        {
            streamer.EndStep();
            Assert.False(streamer.IsChanging);
            Frame();
        }
        else
        {
            Eventually.Until(() => { Frame(); return !streamer.IsChanging; }, "the step to end");
        }

        Settle();
        Assert.NotEmpty(drawn);
        Assert.True(isHidden || drawn.All(node => node.Node != failing));
        foreach (var node in drawn)
        {
            var middle = CubeSphere.LatticeDirection(node.Node, 1, 1, 2);
            Assert.False(node.IsStep);
            Assert.Equal(Radius + step.After.Sample(middle).Height, uploads.Middles[node.Slot].Distance, 0.01);
        }

        void Settle() => Eventually.Until(() => { Frame(); return streamer.Stats is { Requested: 0, Integrated: 0 } && drawn.Length > 6; }, "streaming to settle");

        void Frame()
        {
            streamer.BeginFrame();
            drawn = streamer.Select(eye).ToArray();
            streamer.EndFrame();
        }
    }

    [Fact]
    public void Turning_round_on_one_spot_the_ground_in_view_is_as_fine_as_its_error_asks()
    {
        var surface = new SeaSurface(Surface(), double.NegativeInfinity);
        using var pool = Pool();
        using var streamer = new TerrainStreamer(surface, new TerrainOptions(), new RecordingUploads(), pool, new FakeTimeProvider());
        var direction = new double3(0.3, 0.8, 0.5);
        for (var degrees = 0; degrees < 360; degrees += 10)
        {
            var eye = Eye(direction, altitude: 1.7, pitch: 0.14, turned: degrees * Math.PI / 180);
            var quiet = 0;
            Eventually.Until(
                () =>
                {
                    streamer.BeginFrame();
                    streamer.Select(eye);
                    streamer.EndFrame();
                    quiet = streamer.Stats is { Requested: 0, Integrated: 0 } ? quiet + 1 : 0;
                    return quiet == 3;
                },
                "streaming to settle");
            streamer.BeginFrame();
            streamer.Select(eye);
            var selected = streamer.Selected.ToArray().Select(node => node.Node).ToHashSet();
            streamer.EndFrame();

            foreach (var node in new DetailSelector(8192).Select(surface, streamer.Detail(eye)))
            {
                Assert.True(
                    selected.Contains(node.Node) || !InView(eye, CubeSphere.Bounds(node.Node, Radius, surface.Bounds(node.Node))),
                    $"Turned by {degrees} degrees, {node.Node} is in view and drawn coarser.");
            }
        }
    }

    // Four threads at normal priority, as a test's own Generation pool.
    internal static GenerationPool Pool() => new(new GenerationPoolOptions { Threads = 4, Priority = ThreadPriority.Normal });

    internal static TerrainSurface Surface() => new TerrainGenerator().Generate(
        new TerrainRecipe { Seed = new Seed(15), Radius = Radius, ContinentOctaves = 2, DetailOctaves = 2 },
        new GenContext(new GenScratch(0)));

    // A 60 degree, 16:9 camera at 180 px high, `altitude` above the ground, looking along the ground towards
    // the body's +Y side, turned right from there by `turned` radians and pitched up by `pitch`.
    internal static TerrainEye Eye(double3 direction, double altitude, double pitch, double turned = 0)
    {
        var up = Normalize(direction);
        var east = Normalize(Cross(double3.UnitY, up));
        if (double.IsNaN(east.X))
        {
            east = Normalize(Cross(double3.UnitX, up));
        }

        var north = Cross(up, east);
        (north, east) = ((north * Math.Cos(turned)) + (east * Math.Sin(turned)), (east * Math.Cos(turned)) - (north * Math.Sin(turned)));
        var forward = (north * Math.Cos(pitch)) + (up * Math.Sin(pitch));
        var cameraUp = (up * Math.Cos(pitch)) - (north * Math.Sin(pitch));
        var tanHalfHeight = Math.Tan(Math.PI / 6);
        var ground = Surface().Sample(up).Height;
        return new TerrainEye(up * (Radius + ground + altitude), east, cameraUp, forward * -1, tanHalfHeight * 16 / 9, tanHalfHeight, 180);
    }

    // How much the eye wants a resident Node split, by the bounds its Surface Chunk gave: its level's reach over its
    // distance.
    private static double Shown(ISurface surface, in DetailView detail, NodeId node, TerrainEye eye, RecordingUploads uploads)
    {
        var distance = Math.Max(uploads.Bounds[node].DistanceTo(eye.Position), 1e-3);
        return detail.Reach(surface, node.Level) / distance;
    }

    private static bool InView(TerrainEye eye, NodeBounds bounds) =>
        eye.InFrustum(bounds.Centre, bounds.Radius) && !eye.BelowHorizon(bounds.Centre, bounds.Radius, Radius - 10_000);

    // Every drawn Node holds its own Surface Chunk and knows where its parent's lies, which it morphs into, and no drawn Node covers another.
    private static void AssertDrawable(TerrainNode[] drawn, RecordingUploads uploads)
    {
        var nodes = new HashSet<NodeId>();
        foreach (var node in drawn)
        {
            Assert.Equal(node.Node, uploads.Slots[node.Slot]);
            Assert.True(nodes.Add(node.Node), $"{node.Node} drawn twice.");
            Assert.True(node.Node.Level == 0 || (node.Coarser is { } above && uploads.Slots[above.Slot] == node.Node.Parent), $"{node.Node} is drawn without its parent.");
        }

        foreach (var node in drawn)
        {
            for (var at = node.Node; at.Level > 0;)
            {
                at = at.Parent;
                Assert.False(nodes.Contains(at), $"{node.Node} and its ancestor {at} are both drawn.");
            }
        }
    }

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Normalize(double3 v) => v * (1 / Math.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z)));

    // The same Nodes at the same distances, but of a bare sphere, which costs next to nothing to build.
    private sealed class QuickSurface(ISurface inner) : ISurface
    {
        public double Radius => inner.Radius;

        public bool IsForLookingOnly => inner.IsForLookingOnly;

        public HeightRange Bounds(NodeId node) => inner.Bounds(node);

        // Every level's, in metres; 0 for the inner Surface's.
        public double Error { get; init; }

        public double LevelError(int level) => Error > 0 ? Error : inner.LevelError(level);

        public SurfaceEstimate Estimate(NodeId node) => inner.Estimate(node);

        public SurfaceSample Sample(double3 direction) => inner.Sample(direction);

        public void Build(NodeId node, SurfaceChunk chunk)
        {
            chunk.Node = node;
            chunk.Heights.Clear();
            chunk.Normals.Clear();
            for (var j = 0; j < SurfaceChunk.Samples; j++)
            {
                for (var i = 0; i < SurfaceChunk.Samples; i++)
                {
                    chunk.Points[SurfaceChunk.IndexOf(i, j)] = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads) * Radius;
                }
            }
        }
    }

    // A Surface whose level-1 builds throw, counting them.
    private sealed class FailingSurface(ISurface inner) : ISurface
    {
        public System.Collections.Concurrent.ConcurrentDictionary<NodeId, int> Failed { get; } = new();

        public double Radius => inner.Radius;

        public bool IsForLookingOnly => inner.IsForLookingOnly;

        public HeightRange Bounds(NodeId node) => inner.Bounds(node);

        public double LevelError(int level) => inner.LevelError(level);

        public SurfaceEstimate Estimate(NodeId node) => inner.Estimate(node);

        public SurfaceSample Sample(double3 direction) => inner.Sample(direction);

        public LiquidSample SampleLiquid(double3 direction) => inner.SampleLiquid(direction);

        public HeightRange LiquidBounds(NodeId node) => inner.LiquidBounds(node);

        public void BuildLiquid(NodeId node, Span<LiquidSample> samples) => inner.BuildLiquid(node, samples);

        public void Build(NodeId node, SurfaceChunk chunk)
        {
            if (node.Level == 1)
            {
                Failed.AddOrUpdate(node, 1, static (_, count) => count + 1);
                throw new InvalidOperationException($"{node} cannot be built.");
            }

            inner.Build(node, chunk);
        }
    }

    // A Surface whose builds, once gated, each wait for a permit, recording the order they start in.
    private sealed class PermitSurface(ISurface inner) : ISurface, IDisposable
    {
        private readonly SemaphoreSlim _permits = new(0);
        private int _finished;

        // The builds started since Gated was set, in order.
        public System.Collections.Concurrent.ConcurrentQueue<NodeId> Order { get; } = new();

        // Builds ended since Gated was set.
        public int Finished => Volatile.Read(ref _finished);

        // Whether each build waits for a permit.
        public bool Gated { get; set; }

        public double Radius => inner.Radius;

        public bool IsForLookingOnly => inner.IsForLookingOnly;

        public void Permit() => _permits.Release();

        public void Dispose() => _permits.Dispose();

        public HeightRange Bounds(NodeId node) => inner.Bounds(node);

        public double LevelError(int level) => inner.LevelError(level);

        public SurfaceEstimate Estimate(NodeId node) => inner.Estimate(node);

        public SurfaceSample Sample(double3 direction) => inner.Sample(direction);

        public LiquidSample SampleLiquid(double3 direction) => inner.SampleLiquid(direction);

        public HeightRange LiquidBounds(NodeId node) => inner.LiquidBounds(node);

        public void BuildLiquid(NodeId node, Span<LiquidSample> samples) => inner.BuildLiquid(node, samples);

        public void Build(NodeId node, SurfaceChunk chunk)
        {
            if (!Gated)
            {
                inner.Build(node, chunk);
                return;
            }

            Order.Enqueue(node);
            _permits.Wait();
            inner.Build(node, chunk);
            Interlocked.Increment(ref _finished);
        }
    }

    // The GPU edge: which Node each slot was last given, the Nodes overwritten this Frame, and each Node's bounds.
    private sealed class RecordingUploads : ITileUploads
    {
        public Dictionary<int, NodeId> Slots { get; } = [];

        public List<NodeId> Overwritten { get; } = [];

        public Dictionary<NodeId, NodeBounds> Bounds { get; } = [];

        public Dictionary<int, int> GridSteps { get; } = [];

        // By slot, how far its Node's middle lies from the body's centre, and by how much farther than before a step.
        public Dictionary<int, (double Distance, double Higher)> Middles { get; } = [];

        public void Write(int slot, SurfaceChunk chunk, ReadOnlySpan<byte> classes, ReadOnlySpan<long> drawn, long frame)
        {
            Span<NodeBox> quarters = stackalloc NodeBox[NodeBox.Quarters];
            NodeBox.Of(chunk, quarters);
            Bounds[chunk.Node] = NodeBox.Of(quarters).Sphere(DetailView.Spacing(Radius, chunk.Node.Level));
            if (Slots.TryGetValue(slot, out var old))
            {
                Overwritten.Add(old);
            }

            Slots[slot] = chunk.Node;
            GridSteps[slot] = chunk.GridStep;
            var middle = SurfaceChunk.IndexOf(SurfaceChunk.Quads / 2, SurfaceChunk.Quads / 2);
            Middles[slot] = (chunk.Points[middle].Length(), chunk.IsStep ? chunk.Higher[middle] : 0);
        }
    }
}
