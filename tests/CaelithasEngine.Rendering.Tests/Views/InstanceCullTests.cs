using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

// The cull's maths as the GPU runs it (InstanceCull, the CPU mirror of cull.slang) against a double-precision oracle of
// the same tests: a sphere farther than its radius outside a frustum plane, or wholly nearer than the near plane, is
// culled; otherwise it draws in the finest Detail Level whose switch height its height on screen reaches, fading into
// the next across a band above that height, and below the last switch in its Impostor if it has one ready. HiZ, the mirror of the pyramid and its occlusion test, is checked against
// a ray-traced oracle, and the fade's dither against its promise that each pixel shows exactly one level.
public sealed class InstanceCullTests
{
    private static readonly FrameId Frame = new ReferenceFrames().Root;

    private static readonly Gen<Scene> Scenes =
        from camera in Vector(1e9)
        from turn in Gen.Double[-1, 1].Array[4]
        from fov in Gen.Double[0.3, 2.0]
        from aspect in Gen.Double[0.5, 2.5]
        from groupOffset in Vector(1e4)
        from position in Vector(512)
        from rotation in Gen.Double[-1, 1].Array[4]
        from scale in Gen.Float[0.25f, 4f]
        from centre in Vector(3)
        from radius in Gen.Float[0.05f, 30f]
        from distance in Gen.Double[-1, 4]
        from levels in Gen.Int[1, InstanceCull.MaxLevels]
        from heights in Gen.Float[0f, 1f].Array[InstanceCull.MaxLevels]
        from impostor in Gen.Bool
        from bias in Gen.Float[-2f, 3f]
        select new Scene(camera, Rotation.Normalize(new doubleQuat(turn[0], turn[1], turn[2], turn[3] + 1e-3)), fov, aspect,
            groupOffset, position, new doubleQuat(rotation[0], rotation[1], rotation[2], rotation[3] + 1e-3), scale, centre, radius,
            Math.Pow(10, distance), levels, heights, impostor, bias);

    // The first scene is CsCheck seed bW_O-O6rreBd. It failed when the cull added the instance's origin, 537 m from its
    // group's, to its sphere's centre in float before the group's offset cancelled it: that sum's rounding, 3e-5 m, moved
    // a sphere 1 m away by a fade step. The cull now sums as the mesh places a vertex.
    [Fact]
    public void The_cull_keeps_what_the_frustum_holds_and_picks_the_Detail_Level_its_fade_or_the_Impostor_by_height_on_screen_and_bias_from_1_m_to_1e9_m()
    {
        AssertPicks(new Scene(
            new double3(-907813963.3586994, 0, 971181170.4375055), new doubleQuat(-4.241780735903554E-58, 0, 0, -1), 1.8055295291953968,
            2.192946325812762, new double3(6.842000000000001E-23, -1.89E-75, -9.564E-59), new double3(2.609664E-27, -153.6, -512),
            new doubleQuat(-0.015151515151515152, 0, 9.099E-20, 1.001), 1.2928411f, new double3(0, 0.28658369763918046, 0), 1, 1, 1,
            [0.3f, 0.29803002f, 0.9661017f, 3.302E-10f], true, 0));
        Scenes.Sample(AssertPicks, iter: 20_000);
    }

    // RenderingSettings.FarDetailBias, on a tree's switch heights: walking away from 2 m, Level 0 lasts as far as it does
    // without it, the levels it leaves no distance, or less than a Fade Band, never show, not even inside a fade, and each level fades into the next
    // one shown, down to the Impostor (4).
    [Theory]
    [InlineData(1f, "0 1 2 3 4", 0.25f)]
    [InlineData(1.9f, "0 2 3 4", 0.266f)]
    [InlineData(2f, "0 2 3 4", 0.28f)]
    [InlineData(8f, "0 3 4", 0.5f / 1.1f)]
    public void A_far_bias_keeps_Level_0s_reach_and_fades_it_straight_into_the_next_level_that_shows(float farScale, string shows, float secondSwitch)
    {
        MeshDetailLevel[] levels = [new(0, 60_000, 0.5f), new(60_000, 18_000, 0.25f), new(78_000, 4_500, 0.14f), new(82_500, 900, 100f / 1080f)];
        float SwitchOf(int level) => InstanceCull.SwitchHeight(levels, level, farScale);
        int Mesh(int level) => level < 4 ? InstanceCull.ShownLevel(levels, level, farScale) : 4;
        var mesh = new MeshRow { Sphere = new float4(0, 0, 0, 1), SwitchHeight = new float4(SwitchOf(0), SwitchOf(1), SwitchOf(2), SwitchOf(3)), Levels = 4, Impostor = 0x10C0Cu };
        var view = new CameraView(new Camera { Position = new UniversePosition(Frame, default), VerticalFieldOfView = 1 }, 1.5);
        var cull = new CullView(view, 1);
        var record = new InstanceRecord(default, doubleQuat.Identity, 1, 0, default);
        var focal = 1 / Math.Tan(0.5);
        var shown = new List<int>();
        for (var distance = 2.0; distance < 40; distance *= 1.001)
        {
            var group = new GroupView(view.Relative(FrameTransform.Identity, new double3(0, 0, -distance), doubleQuat.Identity, 1), 1);
            var pick = InstanceCull.Pick(cull, group, record, mesh);
            Assert.Equal(focal / distance >= 0.5, pick.Level == 0);
            var now = Mesh(pick.Level);
            if (shown.Count == 0 || shown[^1] != now)
            {
                // The first one is Level 0, and each next one is what the one before it was fading into.
                shown.Add(now);
                Assert.True(shown.Count != 3 || Math.Abs((focal / distance) - secondSwitch) < 0.002, $"The second switch lies at {focal / distance:F3}.");
            }

            Assert.True(pick.Fade == 0 || Mesh(pick.Level + 1) == int.Parse(shows.Split(' ')[shown.Count], CultureInfo.InvariantCulture), $"Level {now} fades into Level {Mesh(pick.Level + 1)}.");
        }

        Assert.Equal(shows, string.Join(' ', shown));
    }

    // MeshInstance.DetailBias over the picture's: every level, fade and the Impostor come where a picture with the sum for its bias has them, whatever that is, and the sum has its ends.
    [Theory]
    [InlineData(1f, -2f, -1f)]
    [InlineData(-0.5f, 2f, 1.5f)]
    [InlineData(3f, 5f, 3f)]
    [InlineData(-2f, -100f, -4f)]
    public void An_instances_own_bias_switches_as_a_picture_with_the_sum_does(float pictures, float own, float sum)
    {
        var scale = InstanceCull.SwitchScale(pictures, own);
        var mesh = new MeshRow { Sphere = new float4(0, 0, 0, 1), SwitchHeight = new float4(0.5f, 0.25f, 0.14f, 0.09f), Levels = 4, Impostor = 0x10C0Cu };
        var biased = mesh with { SwitchHeight = mesh.SwitchHeight * scale };
        var view = new CameraView(new Camera { Position = new UniversePosition(Frame, default), VerticalFieldOfView = 1 }, 1.5);
        var (mine, other) = (new CullView(view, MathF.Pow(2, -pictures)), new CullView(view, MathF.Pow(2, -sum)));
        var record = new InstanceRecord(default, doubleQuat.Identity, 1, 0, default);
        var seen = 0;
        for (var distance = 2.0; distance < 2_000; distance *= 1.01)
        {
            var group = new GroupView(view.Relative(FrameTransform.Identity, new double3(0, 0, -distance), doubleQuat.Identity, 1), 1);
            var (pick, like) = (InstanceCull.Pick(mine, group, record, biased), InstanceCull.Pick(other, group, record, mesh));
            Assert.Equal(like.Level, pick.Level);
            Assert.InRange(pick.Fade - like.Fade, -1, 1);
            seen |= 1 << pick.Level;
        }

        Assert.True(seen >> 4 == 1, "The Impostor never came.");
        Assert.Equal(1, InstanceCull.SwitchScale(pictures, 0));
    }

    private static void AssertPicks(Scene scene)
    {
        var camera = new Camera
        {
            Position = new UniversePosition(Frame, scene.Camera),
            Orientation = scene.Turn,
            VerticalFieldOfView = scene.Fov,
        };
        var view = new CameraView(camera, scene.Aspect);
        var cull = new CullView(view, MathF.Pow(2, -scene.Bias));

        // The group's origin is placed so the instance's sphere lies about Distance in front of the camera, at a
        // random bearing: half of the cases land outside the frustum.
        var record = new InstanceRecord(Narrow(scene.Position), scene.Rotation, scene.Scale, 0, default);
        var q = record.Rotation();
        var sphereCentre = Narrow(scene.Centre);
        var offset = Add(new double3(scene.Position.X, scene.Position.Y, scene.Position.Z), Rotate(q, Widen(sphereCentre) * scene.Scale));
        var ahead = Add(Scale(view.AxisZ, -scene.Distance), Scale(scene.GroupOffset, scene.Distance * 1e-4));
        var groupOrigin = Add(Subtract(scene.Camera, offset), ahead);
        var group = new GroupView(view.Relative(FrameTransform.Identity, groupOrigin, doubleQuat.Identity, 1), 1);
        var mesh = new MeshRow
        {
            Sphere = new float4(sphereCentre, scene.Radius),
            SwitchHeight = Descending(scene.Heights),
            Levels = (uint)scene.Levels,
            Impostor = scene.Impostor ? 0x10C0Cu : 0,
        };

        var actual = InstanceCull.Pick(cull, group, record, mesh);
        var (expected, fade, margin) = Oracle(view, groupOrigin, record, mesh, scene.Bias);

        // Within a part in 1e5 of a plane, a switch, a band's top or a fade step, float rounding may land either way.
        if (margin > 1e-5)
        {
            Assert.True(
                expected == actual.Level && fade == actual.Fade,
                $"Level {actual.Level} fade {actual.Fade}, expected {expected} fade {fade}, for a sphere of {scene.Radius * scene.Scale:F2} m at {scene.Distance:E2} m with the camera {Length(scene.Camera):E2} m from its frame's origin.");
        }
    }

    // The same tests in double, on the instance as the record stores it, with the planes worked exactly; and how far
    // the nearest decision was from going the other way, relative to the sphere's distance.
    private static (int Level, byte Fade, double Margin) Oracle(in CameraView view, double3 groupOrigin, in InstanceRecord record, in MeshRow mesh, float bias)
    {
        var q = record.Rotation();
        var sphere = new double3(mesh.Sphere.X, mesh.Sphere.Y, mesh.Sphere.Z);
        var centre = Add(Add(groupOrigin, Widen(record.Position)), Rotate(q, sphere * record.Scale));
        var relative = Subtract(centre, view.Origin);
        var radius = (double)mesh.Sphere.W * record.Scale;
        var v = new double3(Dot(view.AxisX, relative), Dot(view.AxisY, relative), Dot(view.AxisZ, relative));
        var distance = Length(relative);
        var scale = distance + radius;

        double x = view.Projection.X;
        double y = view.Projection.Y;
        var lx = Math.Sqrt((x * x) + 1);
        var ly = Math.Sqrt((y * y) + 1);
        ReadOnlySpan<double> outside =
        [
            (v.Z - radius) + view.Projection.Z,
            (((v.X * x) + v.Z) / lx) - radius,
            (((-v.X * x) + v.Z) / lx) - radius,
            (((v.Y * y) + v.Z) / ly) - radius,
            (((-v.Y * y) + v.Z) / ly) - radius,
        ];
        var margin = double.MaxValue;
        var culled = false;
        foreach (var amount in outside)
        {
            margin = Math.Min(margin, Math.Abs(amount) / scale);
            culled |= amount > 0;
        }

        if (culled)
        {
            return (-1, 0, margin);
        }

        // Height on screen as a fraction of the screen's, f r / d, which a Detail Level bias of b scales by 2^-b.
        var height = y * Math.Pow(2, -bias) * radius / distance;
        for (var level = 0; level < mesh.Levels; level++)
        {
            var s = level switch { 0 => mesh.SwitchHeight.X, 1 => mesh.SwitchHeight.Y, 2 => mesh.SwitchHeight.Z, _ => mesh.SwitchHeight.W };
            margin = Math.Min(margin, Math.Abs(height - s) / Math.Max(height, 1e-30));
            if (height >= s)
            {
                // Inside the band above the switch, the finer level keeps the share t of the pixels, in 127 steps.
                var top = s * (1 + (double)InstanceCull.FadeBand);
                margin = Math.Min(margin, Math.Abs(height - top) / height);
                if (height >= top)
                {
                    return (level, 0, margin);
                }

                var step = (height / s - 1) / InstanceCull.FadeBand * 127;
                margin = Math.Min(margin, Math.Abs(step - Math.Round(step)) * 1e-3);
                return (level, (byte)(1 + Math.Min((int)step, 126)), margin);
            }
        }

        // Below the last switch: the Impostor, past the mesh's levels, at any size.
        return (mesh.Impostor != 0 ? (int)mesh.Levels : -1, 0, margin);
    }

    [Fact]
    public void Hi_Z_culls_a_sphere_only_when_every_pixel_it_covers_is_nearer_and_culls_every_sphere_behind_a_wall_filling_the_View()
    {
        // A View of odd size, a sphere in front of the camera, and up to four walls: rectangles facing the camera around
        // where the sphere shows, some nearer than it and some farther, so its box often straddles their edges; with
        // full, one more fills the View. Each pixel's depth and the sphere's depth along its centre ray are worked in double.
        var scenes =
            from width in Gen.Int[1, 97]
            from height in Gen.Int[1, 61]
            from fov in Gen.Double[0.3, 2.0]
            from direction in Gen.Double[-1.5, 1.5].Array[2]
            from distance in Gen.Double[-1, 3]
            from radius in Gen.Double[0.002, 0.3]
            from walls in Gen.Double[-0.5, 0.5].Array[4].Array[Gen.Int[0, 4]]
            from wallDistances in Gen.Double[0.2, 1.6].Array[5]
            from full in Gen.Bool
            select (width, height, fov, direction, Math.Pow(10, distance), radius, walls, wallDistances, full);
        scenes.Sample(
            scene =>
            {
                var (width, height, fov, direction, distance, radiusShare, walls, wallDistances, full) = scene;
                var area = new int2(width, height);
                var camera = new Camera { Position = new UniversePosition(Frame, default), VerticalFieldOfView = fov };
                var view = new CameraView(camera, width / (double)height);
                var cull = new CullView(view);
                double px = view.Projection.X, py = view.Projection.Y, near = view.Projection.Z;

                // The sphere: its centre along a random ray, in view axes with the camera looking down -z.
                var forward = near * distance * 4;
                var centre = new double3(direction[0] * forward / px, -direction[1] * forward / py, -forward);
                var radius = radiusShare * forward;

                // A wall is a centre offset and half-size in clip space from where the sphere's centre shows. The full wall
                // goes first; a wall marked by a distance below 0.5 is instead a hole a pixel or two wide, punched through
                // everything drawn before it.
                var depth = new float[width * height];
                var wallDepth = 0.0;
                for (var k = 0; k < walls.Length + (full ? 1 : 0); k++)
                {
                    var w = full ? k - 1 : k;
                    var hole = w >= 0 && wallDistances[w] < 0.5;
                    var size = hole ? 4.0 / Math.Max(width, height) : 1;
                    var (x0, x1, y0, y1) = w >= 0
                        ? (direction[0] + walls[w][0] - (Math.Abs(walls[w][2]) * size), direction[0] + walls[w][0] + (Math.Abs(walls[w][2]) * size),
                            direction[1] + walls[w][1] - (Math.Abs(walls[w][3]) * size), direction[1] + walls[w][1] + (Math.Abs(walls[w][3]) * size))
                        : (-2, 2, -2, 2);
                    wallDepth = hole ? 0 : near / Math.Max(forward * wallDistances[Math.Max(w, 0) + (w < 0 ? 4 : 0)], near);
                    for (var y = 0; y < height; y++)
                    {
                        for (var x = 0; x < width; x++)
                        {
                            var (cx, cy) = (((x + 0.5) / width * 2) - 1, ((y + 0.5) / height * 2) - 1);
                            if (cx >= x0 && cx <= x1 && cy >= y0 && cy <= y1)
                            {
                                depth[(y * width) + x] = hole ? 0 : MathF.Max(depth[(y * width) + x], (float)wallDepth);
                            }
                        }
                    }
                }

                var pyramid = new float[HiZ.Length(area)];
                HiZ.Build(depth, area, pyramid);

                var occluded = HiZ.Occluded(cull, Narrow(centre), (float)radius, area, pyramid);

                // Wholly behind a wall that fills the View, it is culled; culled, every pixel whose centre ray meets it
                // has a wall nearer than where the ray meets it.
                if (full && walls.Length == 0 && forward - radius > (near / wallDepth) * (1 + 1e-5))
                {
                    Assert.True(occluded, $"A sphere {forward - radius:G4} m away, behind a wall filling the View at {near / wallDepth:G4} m, is drawn.");
                }

                if (!occluded)
                {
                    return;
                }

                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var ray = new double3((((x + 0.5) / width * 2) - 1) / px, -((((y + 0.5) / height * 2) - 1) / py), -1);
                        var along = Dot(ray, centre);
                        var discriminant = (along * along) - (Dot(ray, ray) * (Dot(centre, centre) - (radius * radius)));
                        if (discriminant < 0)
                        {
                            continue;
                        }

                        // The ray's direction has z = -1, so its parameter at the hit is the distance along the view axis.
                        var hit = (along - Math.Sqrt(discriminant)) / Dot(ray, ray);
                        Assert.True(
                            depth[(y * width) + x] >= (near / hit) * (1 - 1e-5),
                            $"A culled sphere shows at pixel ({x}, {y}) of {width} x {height}: its depth {near / hit:G6} is nearer than {depth[(y * width) + x]:G6}.");
                    }
                }
            },
            iter: 10_000);
    }

    [Fact]
    public void In_a_Detail_Level_fade_each_pixel_shows_exactly_one_level_and_each_8_by_8_block_shows_the_finer_in_proportion()
    {
        // Under every TAA phase's fade offset as well as without TAA's (0).
        Gen.Select(Gen.UInt[0, 1u << 20], Gen.UInt[0, 1u << 20], Gen.Int[1, 127], Gen.Int[-1, TemporalAa.Phases - 1]).Sample(
            (left, top, q, phase) =>
            {
                var offset = phase < 0 ? 0 : TemporalAa.FadeOffset(phase);
                var finer = (byte)q;
                var coarser = (byte)(q | InstanceCull.FadeCoarser);
                var kept = 0;
                for (var y = top; y < top + 8; y++)
                {
                    for (var x = left; x < left + 8; x++)
                    {
                        var showsFiner = InstanceCull.Keeps(x, y, finer, offset);
                        Assert.True(showsFiner != InstanceCull.Keeps(x, y, coarser, offset), $"Pixel ({x}, {y}) at threshold {q} and offset {offset} shows both levels or neither.");
                        kept += showsFiner ? 1 : 0;
                    }
                }

                // R2's dither puts each 8 x 8 block within 3 of 64 pixels of the share.
                Assert.InRange(kept, (q / 2.0) - 3, (q / 2.0) + 3);
            },
            iter: 20_000);
    }

    // An arrival (CpuScatterLayers.ArrivalSeconds): the new mesh keeps a share of the pixels that grows with the time
    // since it arrived, from almost none to all over a quarter of a second, and draws whole from then on. The mesh it
    // replaced keeps the other side of the same dither (the Detail Level fade's test above), and shadow cascades, which
    // never fade, swap to the new one halfway.
    // A cached cascade's cull (cull.slang's castCached, InstanceCull.CastCached): only a sphere over one of the
    // cascade's dirty rects and inside its depth casts, and it casts its ready Impostor where the cascade asks for them,
    // else its mesh's Caster Level, one command, else its last level's commands. Two rects, (0, 0)–(10, 4) and
    // (20, -6)–(24, 6) metres; depth 300 m away from the sun and 2,050 m towards it; a mesh of 4 levels of 2 Submeshes.
    [Theory]
    [InlineData(5f, 2f, 0f, 1f, false, true, false, 8, 1)]         // inside the first rect: its Caster Level
    [InlineData(5f, 2f, 0f, 1f, false, false, false, 6, 2)]        // no Caster Level: the last level's two Submeshes
    [InlineData(5f, 2f, 0f, 1f, true, true, true, 8, 1)]           // a ready Impostor where the cascade asks
    [InlineData(5f, 2f, 0f, 1f, true, true, false, 9, 1)]          // the Caster Level where the cascade does not
    [InlineData(-0.9f, 2f, 0f, 1f, false, true, false, 8, 1)]      // straddles the first rect's left edge
    [InlineData(-1.1f, 2f, 0f, 1f, false, true, false, -1, 0)]     // just past it
    [InlineData(15f, 0f, 0f, 1f, false, true, false, -1, 0)]       // between the rects
    [InlineData(22f, 6.5f, 0f, 1f, false, true, false, 8, 1)]      // over the second rect's top edge
    [InlineData(22f, 0f, -301.5f, 1f, false, true, false, -1, 0)]  // past the depth away from the sun
    [InlineData(22f, 0f, -300.5f, 1f, false, true, false, 8, 1)]   // inside it
    [InlineData(22f, 0f, 2051.5f, 1f, false, true, false, -1, 0)]  // past it towards the sun
    public void A_cached_cascade_casts_only_over_its_dirty_rects_and_picks_its_Impostor_caster_Level_or_last_level(
        float x, float y, float z, float radius, bool impostor, bool caster, bool impostors, int first, int count)
    {
        var mesh = new MeshRow { Levels = 4, Submeshes = 2, Impostor = impostor ? 0x10C0Cu : 0, Caster = caster ? (uint)(impostor ? 10 : 9) : 0 };
        ReadOnlySpan<float4> rects = [new float4(0, 0, 10, 4), new float4(20, -6, 24, 6)];
        var cast = InstanceCull.CastCached(new float3(x, y, z), radius, rects, new float4(1000, 300, 2050, 0), mesh, impostors);
        Assert.Equal((first, count), cast);
    }

    [Fact]
    public void An_arrival_fades_in_by_its_time_over_a_quarter_of_a_second_and_its_shadow_swaps_halfway()
    {
        Gen.Double[0, 1].Sample(
            seconds =>
            {
                // By the time the renderer is given, in whole ticks: a drawn time may round down across a step.
                var elapsed = TimeSpan.FromSeconds(seconds);
                var threshold = InstanceCull.ArrivalThreshold(elapsed);
                var later = InstanceCull.ArrivalThreshold(TimeSpan.FromSeconds(seconds + 0.01));
                if (elapsed.TotalSeconds >= CpuScatterLayers.ArrivalSeconds)
                {
                    Assert.Equal(0, threshold);
                    return;
                }

                var share = elapsed.TotalSeconds / CpuScatterLayers.ArrivalSeconds;
                Assert.InRange(threshold / 127.0, share, share + (1.5 / 127));
                Assert.True(later == 0 || later >= threshold, $"{threshold} at {seconds} s fell to {later}.");
                if (Math.Abs(share - 0.5) > 1.0 / 127)
                {
                    Assert.Equal(share > 0.5, threshold >= InstanceCull.ArrivalShadowSwap);
                }
            },
            iter: 10_000);
    }

    // Under TAA the thresholds step with the jitter's phases (TemporalAa.CutoutOffset and FadeOffset, which
    // instances.slang's cutoutThreshold adds to a pixel's own threshold and its dither to the R2 value): over one period
    // a pixel passes a cut-out's coverage, whatever its own threshold, and keeps the finer level of a fade, in
    // proportion to within one phase of eight. So the history averages both to soft coverage.
    [Fact]
    public void Over_TAAs_jitter_phases_each_pixels_cut_out_and_fade_thresholds_average_to_its_coverage()
    {
        Gen.Select(Gen.UInt[0, 1u << 20], Gen.UInt[0, 1u << 20], Gen.Int[1, 127], Gen.Float[0f, 1f], Gen.Float[0f, 0.99999994f]).Sample(
            (x, y, q, coverage, own) =>
            {
                var (passed, finer) = (0, 0);
                for (var phase = 0; phase < TemporalAa.Phases; phase++)
                {
                    var threshold = own + TemporalAa.CutoutOffset(phase);
                    threshold -= threshold >= 1f ? 1f : 0f;
                    passed += coverage > threshold ? 1 : 0;

                    finer += InstanceCull.Keeps(x, y, (byte)q, TemporalAa.FadeOffset(phase)) ? 1 : 0;
                }

                Assert.InRange(passed, (coverage * TemporalAa.Phases) - 1, (coverage * TemporalAa.Phases) + 1);
                Assert.InRange(finer, (q / 128.0 * TemporalAa.Phases) - 1, (q / 128.0 * TemporalAa.Phases) + 1);
            },
            iter: 20_000);
    }

    private static float4 Descending(float[] heights)
    {
        var sorted = heights.OrderDescending().ToArray();
        return new float4(sorted[0], sorted[1], sorted[2], sorted[3]);
    }

    private static Gen<double3> Vector(double size) =>
        Gen.Double[-1, 1].Array[3].Select(v => new double3(v[0] * size, v[1] * size, v[2] * size));

    private static double3 Rotate(float4 q, double3 v)
    {
        var u = new double3(q.X, q.Y, q.Z);
        var t = Cross(u, v) * 2;
        return Add(Add(v, t * q.W), Cross(u, t));
    }

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Add(double3 a, double3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    private static double3 Subtract(double3 a, double3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    private static double3 Scale(double3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 v) => Math.Sqrt(Dot(v, v));

    private static double3 Widen(float3 v) => new(v.X, v.Y, v.Z);

    private static float3 Narrow(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    private sealed record Scene(
        double3 Camera, doubleQuat Turn, double Fov, double Aspect, double3 GroupOffset, double3 Position, doubleQuat Rotation,
        float Scale, double3 Centre, float Radius, double Distance, int Levels, float[] Heights, bool Impostor, float Bias);
}
