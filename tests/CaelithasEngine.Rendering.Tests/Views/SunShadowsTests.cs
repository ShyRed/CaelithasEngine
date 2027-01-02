using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

// The sun's cascades on the CPU (SunShadows), and the choice of cascade as shadows.slang makes it in float
// (SunShadows.Select and Weights mirror it): slice 20's measured bars in docs/plans/m3-slices-forest.md.
public sealed class SunShadowsTests
{
    private static readonly FrameId Frame = new ReferenceFrames().Root;
    private static readonly ShadowSettings High = ShadowSettings.Of(ShadowQuality.High, software: false);

    // A camera anywhere on a shell 6,400 km from its frame's origin, turned any way, and a sun anywhere above or below.
    private static readonly Gen<(double3 Camera, doubleQuat Turn, double3 Sun, double3 Step)> Poses = Gen.Select(
        Gen.Double[-1, 1].Array[3], Gen.Double[-1, 1].Array[4], Gen.Double[-1, 1].Array[3], Gen.Double[-1, 1].Array[3],
        (camera, q, sun, step) => (
            Normalize(new double3(camera[0], camera[1], camera[2] + 1e-3)) * 6.4e6,
            Normalize(new doubleQuat(q[0], q[1], q[2], q[3] + 1e-3)),
            Normalize(new double3(sun[0], sun[1] + 1e-3, sun[2])),
            new double3(step[0], step[1], step[2])));

    // A camera moving less than a texel of the nearest cascade moves each cascade by whole texels, so a fixed point
    // lands on the same spot of a texel in the map: the shadow's edges do not crawl. The point is followed through the
    // receivers' float maths.
    [Fact]
    public void A_snapped_cascade_moves_a_fixed_point_by_whole_texels_under_sub_texel_camera_motion_6400_km_from_the_body_centre()
    {
        Poses.Sample(
            pose =>
            {
                var sun = new SunShadows();
                var before = Prepare(sun, pose.Camera, pose.Turn, pose.Sun);
                var first = Receiver(sun, before);
                var step = pose.Step * (sun[0].Texel * 0.99 / Math.Sqrt(3));
                var after = Prepare(sun, pose.Camera + step, pose.Turn, pose.Sun);
                var second = Receiver(sun, after);

                for (var c = 0; c < High.Cascades; c++)
                {
                    // A point a third of the way into the cascade's box, ahead of the camera.
                    var point = pose.Camera - (before.AxisZ * (sun[c].Extent(High.Size) / 3));
                    var (u0, v0) = MapTexel(first.Cascades[c], ToView(before, point));
                    var (u1, v1) = MapTexel(second.Cascades[c], ToView(after, point));
                    var du = u1 - u0;
                    var dv = v1 - v0;
                    Assert.True(
                        Math.Abs(du - Math.Round(du)) < 0.02 && Math.Abs(dv - Math.Round(dv)) < 0.02,
                        $"Cascade {c} moved a fixed point by ({du:F4}, {dv:F4}) texels.");
                }
            },
            iter: 2_000);
    }

    // Turning the camera keeps every cascade's texel, so its shadows' resolution does not breathe, and each cascade's
    // box holds its whole slice of the frustum.
    [Theory]
    [InlineData(ShadowQuality.High)]
    [InlineData(ShadowQuality.Low)]
    public void A_cascade_keeps_its_texel_size_under_rotation_and_holds_its_slice_of_the_frustum(ShadowQuality quality)
    {
        var settings = ShadowSettings.Of(quality, software: false);
        Poses.Sample(
            pose =>
            {
                var sun = new SunShadows();
                var view = Prepare(sun, pose.Camera, pose.Turn, pose.Sun, settings);
                var texels = new double[settings.Cascades];
                for (var c = 0; c < settings.Cascades; c++)
                {
                    texels[c] = sun[c].Texel;
                }

                var receiver = Receiver(sun, view);
                Span<double> ends = stackalloc double[settings.Cascades + 1];
                SunShadows.Splits(ShadowSettings.Near, settings.Far, ShadowSettings.Lambda, ends);
                Assert.Equal(ShadowSettings.Near, ends[0]);
                Assert.Equal(settings.Far, ends[^1]);
                var (tanX, tanY) = Tangents(view);
                for (var c = 0; c < settings.Cascades; c++)
                {
                    HoldsSlice(receiver, c, tanX, tanY, ends);
                }

                _ = Prepare(sun, pose.Camera, Normalize(new doubleQuat(pose.Step.X, pose.Step.Y, pose.Step.Z, 0.5)), pose.Sun, settings);
                for (var c = 0; c < settings.Cascades; c++)
                {
                    Assert.Equal(texels[c], sun[c].Texel);
                }
            },
            iter: 2_000);
    }

    // Turning on the spot swings every cascade's box round the camera by the same share of its width, so on Low, where the
    // boxes scroll by steps, all cached cascades would scroll in the same Frames. Their steps are out of phase (#747): at 60°
    // a second and 30 Frames a second, over two full circles, all of them scroll in hardly any Frame, and no more than one
    // strip of any comes in at most of the Frames that scroll.
    [Fact]
    public void Turning_on_the_spot_scrolls_the_cached_cascades_in_different_frames()
    {
        var settings = ShadowSettings.Of(ShadowQuality.Low, software: false);
        var position = new double3(0, 6.4e6, 0);
        var noon = Normalize(new double3(0.3, 1, 0.2));
        var sun = new SunShadows();
        Prepare(sun, position, doubleQuat.Identity, noon, settings);
        var (all, scrolls, single) = (0, 0, 0);
        for (var f = 1; f <= 360; f++)
        {
            var half = f * Math.PI / 180;
            Prepare(sun, position, new doubleQuat(0, Math.Sin(half), 0, Math.Cos(half)), noon, settings, frames: 1);
            var (cascades, strips) = (0, 0);
            for (var c = settings.FirstCached; c < settings.Cascades; c++)
            {
                // A strip is a step wide; the rolling refresh's band is a few rows.
                var here = 0;
                foreach (var rect in sun.Rects(c))
                {
                    here += Math.Min(rect.X1 - rect.X0, rect.Y1 - rect.Y0) >= settings.ScrollStep ? 1 : 0;
                }

                (cascades, strips) = (cascades + (here > 0 ? 1 : 0), strips + here);
            }

            all += cascades == settings.Cascades - settings.FirstCached ? 1 : 0;
            scrolls += strips > 0 ? 1 : 0;
            single += strips == 1 ? 1 : 0;
        }

        Assert.True(scrolls > 100 && all <= scrolls / 20 && single > scrolls / 2, $"Of {scrolls} Frames that scroll, {all} scroll every cascade and {single} bring in one strip.");
    }

    // While somebody rides on for ten seconds at 60 Frames a second and turns, under a sun that turns at 20 times the day's pace,
    // half the ground around changes its detail in one Frame, now and then. No Frame then draws two cached cascades whole, or
    // much of one by rects; every cascade has drawn the new ground a quarter of a second later; and none that waits for that
    // leaves its slice of the view behind. Only the sun's own turn freezes one (Waits). Then the ground changes in every Frame
    // for half a second, as on arriving somewhere: once it stops, the cascades rest within as many Frames as there are.
    [Theory]
    [InlineData(ShadowQuality.High)]
    [InlineData(ShadowQuality.Low)]
    public void Ground_that_changes_all_around_redraws_one_cached_cascade_a_frame_and_starves_none(ShadowQuality quality)
    {
        var settings = ShadowSettings.Of(quality, software: false);
        Span<double> ends = stackalloc double[settings.Cascades + 1];
        SunShadows.Splits(ShadowSettings.Near, settings.Far, ShadowSettings.Lambda, ends);
        var (camera, noon) = (new double3(0, 6.4e6, 0), Normalize(new double3(0.3, 1, 0.2)));
        var sun = new SunShadows();
        Prepare(sun, camera, doubleQuat.Identity, noon, settings);
        var (changed, drawn, most) = (-1, new bool[settings.Cascades], 0.0);
        for (var f = 1; f <= 600; f++)
        {
            var half = f * (40.0 / 60) * Math.PI / 360;
            camera += new double3(-Math.Sin(2 * half), 0, -Math.Cos(2 * half)) * (4.5 / 60);
            var view = new CameraView(
                new Camera { Position = new UniversePosition(Frame, camera), Orientation = new doubleQuat(0, Math.Sin(half), 0, Math.Cos(half)) }, 16.0 / 9);
            var (tanX, tanY) = Tangents(view);
            sun.Prepare(settings, view, tanX, tanY, Turn(noon, double3.UnitX, f * 0.0014 * Math.PI / 180), anchor: default);
            if (f % 47 == 0)
            {
                (changed, drawn) = (f, new bool[settings.Cascades]);
                for (var n = 0; n < 64; n++)
                {
                    sun.InvalidateGround(camera + (new double3((n % 8) - 3.5, 0, (n / 8) - 3.5) * (settings.Far / 8)), settings.Far / 6);
                }
            }

            sun.Finish();
            sun.Recorded();
            var whole = 0;
            for (var c = settings.FirstCached; c < settings.Cascades; c++)
            {
                whole += sun.Update(c).Full ? 1 : 0;
                drawn[c] |= sun.Update(c).Full && f > changed;
                var cells = 0L;
                foreach (var rect in sun.Rects(c))
                {
                    cells += rect.Area;
                }

                most = Math.Max(most, cells / (double)(settings.Size * settings.Size));
            }

            Assert.InRange(whole, 0, 1);
            Assert.True(changed < 0 || f != changed + 15 || Array.TrueForAll(drawn[settings.FirstCached..], static d => d), $"Of the cascades {string.Join(", ", drawn)} redrew within 15 Frames.");
            var receiver = Receiver(sun, view);
            for (var c = 0; c < settings.Cascades; c++)
            {
                if (!sun.Waits(c))
                {
                    HoldsSlice(receiver, c, tanX, tanY, ends);
                }
            }
        }

        Assert.True(most < 0.25, $"A cascade drew {100 * most:F0}% of its map by rects in one Frame.");

        var still = new CameraView(new Camera { Position = new UniversePosition(Frame, camera), Orientation = doubleQuat.Identity }, 16.0 / 9);
        var (x, y) = Tangents(still);
        var last = 0;
        for (var f = 0; f < 60; f++)
        {
            sun.Prepare(settings, still, x, y, noon, anchor: default);
            if (f < 30)
            {
                sun.InvalidateGround(camera, settings.Far);
            }

            sun.Finish();
            sun.Recorded();
            last = sun.FrameFullRedraws > 0 ? f : last;
        }

        Assert.InRange(last, 30, 30 + settings.Cascades - settings.FirstCached - 1);
    }

    // Moving a point in view a centimetre changes what each cascade contributes to its shadow by no more than the blend
    // band's slope allows, where one cascade hands over to the next or to lit past the last. The band runs across the
    // light only (docs/design/sun-shadows.md, "Blend"), so there is one exception: a point that leaves a box by its depth
    // changes cascade at once, and always past that cascade's slice of the view. A cascade not yet drawn gives nothing.
    [Fact]
    public void The_cascade_pick_is_continuous_but_for_a_box_left_by_its_depth_past_its_slice()
    {
        // The step is normalised after its z gains 1e-3: not the one vector, [0, 0, -1e-3], that cancels to zero and NaNs.
        var steps = Gen.Double[-1, 1].Array[3].Where(step => step[0] != 0 || step[1] != 0 || step[2] != -1e-3);
        // A face is a cascade and one of its box's six sides, x, y and z, low then high: most points lie on it, as one
        // anywhere in view is hardly ever within a centimetre of a hand-over.
        var points = Gen.Select(
            Gen.Double[-1, 1], Gen.Double[-1, 1], Gen.Double[-0.3, 3.1], steps, Gen.Int[0, (High.Cascades * 6) - 1],
            (x, y, exponent, step, face) => (x, y, Math.Pow(10, exponent), step, face));
        Gen.Select(Poses, points).Sample(
            sample =>
            {
                var (pose, (x, y, anywhere, step, face)) = sample;
                var sun = new SunShadows();
                var view = Prepare(sun, pose.Camera, pose.Turn, pose.Sun);
                var receiver = Receiver(sun, view);
                var (tanX, tanY) = Tangents(view);
                var distance = ToFace(receiver.Cascades[face / 6], face % 6, x * tanX, y * tanY) is var on and > ShadowSettings.Near and < 1e4 ? on : anywhere;
                var p = new float3((float)(x * tanX * distance), (float)(y * tanY * distance), (float)-distance);
                var delta = Normalize(new double3(step[0], step[1], step[2] + 1e-3)) * 0.01;
                var q = p + new float3((float)delta.X, (float)delta.Y, (float)delta.Z);

                Span<float> a = stackalloc float[ShadowSettings.MaxCascades];
                Span<float> b = stackalloc float[ShadowSettings.MaxCascades];
                SunShadows.Weights(receiver, p, a);
                SunShadows.Weights(receiver, q, b);
                var bar = (0.01f * receiver.Cascades[0].Scales.X / ShadowSettings.Band * 2) + 1e-4f;
                Span<double> ends = stackalloc double[High.Cascades + 1];
                SunShadows.Splits(ShadowSettings.Near, High.Far, ShadowSettings.Lambda, ends);

                // The first cascade whose depth the step crosses, past its slice: the shares of the nearer ones still hold.
                var left = 0;
                while (left < High.Cascades && !(distance > ends[left + 1] - 0.02 && HoldsDepth(receiver.Cascades[left], p) != HoldsDepth(receiver.Cascades[left], q)))
                {
                    left++;
                }

                for (var c = 0; c < ShadowSettings.MaxCascades; c++)
                {
                    Assert.True(c >= left || Math.Abs(a[c] - b[c]) <= bar, $"Cascade {c}'s share jumps from {a[c]} to {b[c]} {distance:F1} m away.");
                }

                // Prepared once, only the first cached cascade has had its turn: the others hold no point, so their layers
                // are not read.
                var once = new SunShadows();
                once.Prepare(High, view, tanX, tanY, pose.Sun, anchor: default);
                once.Finish();
                var first = Receiver(once, view);
                for (var c = 0; c < High.Cascades; c++)
                {
                    Assert.True(once[c].Drawn || !SunShadows.Inside(first.Cascades[c], p).Inside, $"Cascade {c}, never drawn, holds a point {distance:F1} m away.");
                }
            },
            iter: 5_000);
    }

    // A cached cascade's layer, followed cell by cell while the camera walks, jumps and turns, the sun turns and things
    // change under it: after every Frame, each texel of every cascade drawn since the reset holds the cell its wrap puts
    // there, drawn since that cell last changed, and the receivers' taps address that texel, held inside the box at its
    // edges. Scrolls, whole redraws, the rolling band and Invalidate all feed it; a Frame never recorded redraws whole.
    // Each rect is drawn as the shadows pass draws it: its pieces in the layer, each through its quadrant's viewport.
    // Each cascade drawn holds its slice of the frustum, so its centre follows the camera on its own axes. With a sun
    // step, a cascade scrolls and redraws rects on axes the nearest one has already left.
    // Meanwhile something moves about in it, rests, stands still for good or starts again, and now and then there is no memory
    // for Still Maps. Where a cascade is split, its Still Map holds all but what moves, as of now, and the map that is read holds
    // both, though it only ever takes the Still Map's texels and draws what moves.
    [Theory]
    [InlineData(0, false, 1, 300)]
    [InlineData(0.25, false, 1, 60)]
    [InlineData(0.25, true, 8, 60)]
    public void A_cached_cascade_holds_every_cell_where_its_wrap_puts_it_while_the_camera_walks(double sunStep, bool stillNear, int scrollStep, int walks)
    {
        var (heldAxes, copies, splitFrames) = (0, 0, 0);
        var steps = Gen.Select(Gen.Double[-1, 1].Array[3], Gen.Int[0, 99], Gen.Double[0, 1], (step, kind, size) => (Step: new double3(step[0], step[1], step[2]), Kind: kind, Size: size));
        Gen.Select(Poses, steps.Array[40]).Sample(
            sample =>
            {
                var (pose, walk) = sample;
                var settings = new ShadowSettings(3, 64, 100, 1, 3, sunStep, StillNear: stillNear, ScrollStep: scrollStep);
                Span<double> ends = stackalloc double[settings.Cascades + 1];
                SunShadows.Splits(ShadowSettings.Near, settings.Far, ShadowSettings.Lambda, ends);
                var size = settings.Size;
                var sun = new SunShadows();
                var layers = new (long X, long Y, int Version, int Mover)[settings.Cascades, size * size];
                var still = new (long X, long Y, int Version, int Mover)[settings.Cascades, size * size];
                var mover = (Centre: pose.Camera, Radius: 0.0, Place: 0, Moves: false);
                var versions = new Dictionary<(int, long, long), int>();
                var waited = new int[settings.Cascades];
                var camera = pose.Camera;
                var toLight = pose.Sun;
                var (rects, checkedTexels) = (0, 0);
                foreach (var (step, kind, amount) in walk)
                {
                    // Mostly a walk of up to 10 texels of the first cached cascade, sometimes a jump or a sun turn.
                    var stride = sun[1].Texel > 0 ? sun[1].Texel : 1;
                    camera += kind switch
                    {
                        < 5 => step * 1e3,
                        _ => step * (stride * 10 * amount),
                    };
                    toLight = kind is >= 5 and < 10 ? Normalize(toLight + (step * 0.01 * amount)) : toLight;
                    var view = new CameraView(new Camera { Position = new UniversePosition(Frame, camera), Orientation = pose.Turn }, 16.0 / 9);
                    var (tanX, tanY) = Tangents(view);
                    sun.Prepare(settings, view, tanX, tanY, toLight, anchor: default);

                    // What moves was drawn where it was last: a Still Map that starts as a copy leaves it out.
                    sun.Split(room: kind % 25 != 0);
                    if (mover.Moves)
                    {
                        sun.TakeOut(mover.Centre, mover.Radius);
                    }

                    if (kind % 11 == 0 && mover.Place > 0)
                    {
                        // It has rested, or is about to start.
                        mover.Moves = !mover.Moves;
                        sun.ChangeSides(mover.Centre, mover.Radius);
                    }
                    else if (kind % 5 != 1)
                    {
                        // Mostly near where it was, sometimes elsewhere at once.
                        Touch();
                        var near = kind % 7 == 0 || mover.Place == 0 ? camera + (step * (stride * size * 0.4)) : mover.Centre + (step * (stride * 6));
                        mover = (near, stride * (1 + (5 * amount)), mover.Place + 1, mover.Place == 0 || mover.Moves);
                        Touch();
                    }

                    // Something changes under a sphere: its cells' contents move on.
                    var changed = default((double3 Centre, double Radius));
                    if (kind is >= 10 and < 40)
                    {
                        changed = (camera + (step * (stride * size * 0.5)), stride * (1 + (8 * amount)));
                        sun.Invalidate(changed.Centre - camera + view.Origin, changed.Radius);
                    }

                    sun.Finish();
                    if (kind is >= 40 and < 45)
                    {
                        // Prepared, never recorded: nothing is drawn, so nothing changes in the layers, and a turn is lost.
                        Array.Clear(waited);
                        continue;
                    }

                    for (var c = settings.FirstCached; c < settings.Cascades; c++)
                    {
                        ref readonly var cascade = ref sun[c];
                        if (changed.Radius > 0 && cascade.Drawn)
                        {
                            Bump(c, cascade, changed.Centre - camera + view.Origin, changed.Radius);
                        }

                        // Waiting for its whole redraw behind the others', it keeps what it drew, changes and all, until its turn.
                        waited[c] = sun.Waits(c) ? waited[c] + 1 : 0;
                        Assert.True(waited[c] < settings.Cascades - settings.FirstCached, $"Cascade {c} waited {waited[c]} Frames for its turn.");
                    }

                    if (sun.Copied is >= 0 and var copied)
                    {
                        Assert.True(sun.IsSplit(copied) && !sun.Update(copied).Full);
                        Interlocked.Increment(ref copies);
                        for (var t = 0; t < size * size; t++)
                        {
                            still[copied, t] = layers[copied, t];
                        }
                    }

                    foreach (var c in sun.Drawn)
                    {
                        if (!sun.Cached(c))
                        {
                            continue;
                        }

                        ref readonly var cascade = ref sun[c];
                        var update = sun.Update(c);
                        if (cascade.Basis != sun[0].Basis)
                        {
                            Interlocked.Increment(ref heldAxes);
                        }

                        var part = sun.IsSplit(c) ? CasterPart.Still : CasterPart.All;
                        if (update.Full)
                        {
                            Draw(c, cascade, cascade.Box(size), part);
                        }

                        foreach (var rect in sun.Rects(c))
                        {
                            Draw(c, cascade, rect, part);
                            rects++;
                        }
                    }

                    foreach (var c in sun.Overlaid)
                    {
                        Assert.True(sun.IsSplit(c));
                        foreach (var rect in sun.OverlaidRects(c))
                        {
                            Draw(c, sun[c], rect, CasterPart.Moving);
                        }
                    }

                    sun.Recorded();
                    var receiver = sun.Receiver(view, FrameTransform.Identity);
                    foreach (var c in sun.Drawn)
                    {
                        foreach (var (d, x, y) in (ReadOnlySpan<(double, int, int)>)[(ends[c], -1, 1), (ends[c + 1], -1, -1), (ends[c + 1], 1, 1)])
                        {
                            var corner = new float3((float)(x * tanX * d), (float)(y * tanY * d), (float)-d);
                            Assert.True(SunShadows.Inside(receiver.Cascades[c], corner).Inside, $"Cascade {c} misses its slice's corner {d:F2} m away.");
                        }

                        // It lies up to half a step off its slice, but the blend into the next runs from the slice's own centre, so it never jumps.
                        Assert.True(Math.Max(Math.Abs(sun[c].ShiftX), Math.Abs(sun[c].ShiftY)) <= scrollStep * 0.5, $"Cascade {c} lies past half a step off its slice.");
                        var axial = SunShadows.SliceSphere(tanX, tanY, ends[c], ends[c + 1]).Axial;
                        var (_, edge) = SunShadows.Inside(receiver.Cascades[c], new float3(0, 0, (float)-axial));
                        var (pick, extent) = (receiver.Cascades[c].Pick, sun[c].Extent(size));
                        Assert.True(Math.Max(Math.Abs(pick.X), Math.Abs(pick.Y)) + (1 / pick.Z) <= extent * 1.0001, $"Cascade {c} takes points past its box.");
                        Assert.True(edge < (scrollStep > 1 ? 0.001f : 1.1f / size), $"Cascade {c} takes points around a centre {edge:F4} of its half side off its slice's.");
                    }

                    for (var c = settings.FirstCached; c < settings.Cascades; c++)
                    {
                        ref readonly var cascade = ref sun[c];
                        if (!cascade.Drawn)
                        {
                            continue;
                        }

                        var box = cascade.Box(size);
                        var split = sun.IsSplit(c) && waited[c] == 0;
                        if (split)
                        {
                            Interlocked.Increment(ref splitFrames);
                        }

                        for (var j = 0; j < size; j++)
                        {
                            for (var i = 0; i < size; i++)
                            {
                                var (x, y) = (box.X0 + i, box.Y0 + j);
                                var texel = Texel(cascade, x, y);
                                var held = layers[c, texel];
                                var version = waited[c] > 0 ? held.Version : versions.GetValueOrDefault((c, x, y));
                                var moverThere = MoverAt(c, cascade, x, y);
                                if (held.Mover != moverThere && waited[c] == 0)
                                {
                                    Assert.Fail($"Cascade {c}'s texel for cell ({x}, {y}) holds what moves as of its place {held.Mover}, not {moverThere}.");
                                }

                                if (split && still[c, texel] != (x, y, version, mover.Moves ? 0 : moverThere))
                                {
                                    Assert.Fail($"Cascade {c}'s Still Map holds {still[c, texel]} for cell ({x}, {y}) at version {version}, with what {(mover.Moves ? "moves" : "rests")} there as of {moverThere}.");
                                }

                                // The message only where it fails: some hundred million texels are checked.
                                if (held.X != x || held.Y != y || held.Version != version)
                                {
                                    Assert.Fail($"Cascade {c}'s texel for cell ({x}, {y}) holds ({held.X}, {held.Y}) at version {held.Version}, not {version}.");
                                }

                                checkedTexels++;

                                // The receivers' tap at the texel's centre reads that texel.
                                var tap = SunShadows.TapTexel(receiver.Cascades[c], i + 0.5f, j + 0.5f, size);
                                var read = (SunShadows.Wrap((long)MathF.Floor(tap.Y), size) * size) + SunShadows.Wrap((long)MathF.Floor(tap.X), size);
                                if (read != texel)
                                {
                                    Assert.Fail($"Cascade {c}'s tap at cell ({x}, {y}) reads texel {read}, not {texel}.");
                                }
                            }
                        }

                        // A tap past the box's edge reads the edge's texel, never the wrapped side.
                        var outside = SunShadows.TapTexel(receiver.Cascades[c], -3, size + 3, size);
                        Assert.Equal(Texel(cascade, box.X0, box.Y1 - 1), (SunShadows.Wrap((long)MathF.Floor(outside.Y), size) * size) + SunShadows.Wrap((long)MathF.Floor(outside.X), size));
                    }
                }

                // The walk drew rects into caches it then checked, not only whole redraws.
                Assert.True(rects > 0 && checkedTexels > 0, $"The walk drew {rects} rects and checked {checkedTexels} texels.");

                int Texel(in ShadowCascade cascade, long x, long y) => (SunShadows.Wrap(y + cascade.PhaseY, size) * size) + SunShadows.Wrap(x + cascade.PhaseX, size);

                void Touch()
                {
                    if (mover.Moves)
                    {
                        sun.InvalidateMoving(mover.Centre, mover.Radius);
                    }
                    else if (mover.Radius > 0)
                    {
                        sun.Invalidate(mover.Centre, mover.Radius);
                    }
                }

                // Which place of what moves covers a cell's centre, seen down the light; 0 for none.
                int MoverAt(int c, in ShadowCascade cascade, long u, long v)
                {
                    var p = mover.Centre - cascade.Anchor;
                    var (x, y, texel) = (Dot(p, cascade.AxisX), -Dot(p, cascade.AxisY), cascade.Texel);
                    var (cx, cy) = (((u + 0.5) * texel) - x, ((v + 0.5) * texel) - y);
                    if ((cx * cx) + (cy * cy) > mover.Radius * mover.Radius)
                    {
                        return 0;
                    }

                    var z = Dot(p, cascade.AxisZ) - (cascade.CellZ * texel);
                    var extent = cascade.Extent(size);
                    return z + mover.Radius < -extent - cascade.Slack || z - mover.Radius > extent + SunShadows.Toward ? 0 : mover.Place;
                }

                void Draw(int c, in ShadowCascade cascade, CellRect rect, CasterPart part)
                {
                    Span<int4> pieces = stackalloc int4[4];
                    Span<int> quadrants = stackalloc int[4];
                    var count = sun.Pieces(c, rect, pieces, quadrants);
                    var (ox, oy) = (cascade.OffsetX(size), cascade.OffsetY(size));
                    for (var p = 0; p < count; p++)
                    {
                        // The viewport puts the box's first texel at (ox, oy), less a layer's side past the wrap.
                        var (vx, vy) = (ox - ((quadrants[p] & 1) * size), oy - ((quadrants[p] >> 1) * size));
                        var piece = pieces[p];
                        Assert.True(piece.X >= 0 && piece.Y >= 0 && piece.X + piece.Z <= size && piece.Y + piece.W <= size, $"A piece {piece} leaves the layer.");
                        for (var ty = piece.Y; ty < piece.Y + piece.W; ty++)
                        {
                            for (var tx = piece.X; tx < piece.X + piece.Z; tx++)
                            {
                                var (x, y) = (cascade.FirstX(size) + tx - vx, cascade.FirstY(size) + ty - vy);
                                if (x < rect.X0 || x >= rect.X1 || y < rect.Y0 || y >= rect.Y1)
                                {
                                    Assert.Fail($"A piece's texel ({tx}, {ty}) draws cell ({x}, {y}) outside its rect.");
                                }

                                var at = (ty * size) + tx;
                                var there = MoverAt(c, cascade, x, y);
                                if (part == CasterPart.Still)
                                {
                                    still[c, at] = (x, y, versions.GetValueOrDefault((c, x, y)), mover.Moves ? 0 : there);
                                }
                                else if (part == CasterPart.All)
                                {
                                    layers[c, at] = (x, y, versions.GetValueOrDefault((c, x, y)), there);
                                }
                                else
                                {
                                    layers[c, at] = mover.Moves && there > 0 ? still[c, at] with { Mover = there } : still[c, at];
                                }
                            }
                        }
                    }
                }

                // The cells whose centres lie under the sphere, seen down the light, move on to a new version.
                void Bump(int c, in ShadowCascade cascade, double3 centre, double radius)
                {
                    var p = centre - cascade.Anchor;
                    var (x, y, texel) = (Dot(p, cascade.AxisX), -Dot(p, cascade.AxisY), cascade.Texel);
                    var z = Dot(p, cascade.AxisZ) - (cascade.CellZ * texel);
                    var extent = cascade.Extent(size);
                    if (z + radius < -extent - cascade.Slack || z - radius > extent + SunShadows.Toward)
                    {
                        return;
                    }

                    var box = cascade.Box(size);
                    for (var v = Math.Max(box.Y0, (long)Math.Floor((y - radius) / texel)); v < Math.Min(box.Y1, (long)Math.Ceiling((y + radius) / texel)); v++)
                    {
                        for (var u = Math.Max(box.X0, (long)Math.Floor((x - radius) / texel)); u < Math.Min(box.X1, (long)Math.Ceiling((x + radius) / texel)); u++)
                        {
                            var (cx, cy) = (((u + 0.5) * texel) - x, ((v + 0.5) * texel) - y);
                            if ((cx * cx) + (cy * cy) <= radius * radius)
                            {
                                versions[(c, u, v)] = versions.GetValueOrDefault((c, u, v)) + 1;
                            }
                        }
                    }
                }
            },
            iter: walks);
        Assert.Equal(sunStep > 0, heldAxes > 0);
        Assert.True(copies > walks && splitFrames > copies, $"{copies} Still Maps began as copies, and cascades were split {splitFrames} times.");
    }

    // The sun turning less than SunShadows.HoldDegrees keeps every cached cascade's grid; past it, each redraws whole,
    // one a Frame, and meanwhile the others wait. On Low only the nearest one does, which is cached there too: the others,
    // whose texels are coarser, wait until the sun has turned past their own holds. Moving away from the sun past a
    // cascade's slack redraws it whole too. pastFirst, pastLongest: how many redraw once the sun is past 0.05°, and then
    // past the longest hold. Under a sun that turns evenly, as the day's does, each cascade redraws once per its own hold.
    [Theory]
    [InlineData(ShadowQuality.High, 3, 0)]
    [InlineData(ShadowQuality.Low, 1, 3)]
    public void A_cached_cascade_redraws_whole_only_when_the_sun_turns_past_its_threshold_or_its_held_depth_runs_out(ShadowQuality quality, int pastFirst, int pastLongest)
    {
        var settings = ShadowSettings.Of(quality, software: false);
        Assert.Equal((quality == ShadowQuality.Low, quality == ShadowQuality.Low), (settings.PlainImpostors, settings.StillNear));
        var (nearest, farthest) = (settings.FirstCached, settings.Cascades - 1);
        Poses.Sample(
            pose =>
            {
                var sun = new SunShadows();
                var view = Prepare(sun, pose.Camera, pose.Turn, pose.Sun, settings);
                sun.TakeFullRedraws();
                var cached = settings.Cascades - nearest;

                var axis = Normalize(Cross(pose.Sun, Normalize(pose.Step + new double3(0.3, 0.1, 1e-3))));
                var within = Turn(pose.Sun, axis, (SunShadows.HoldDegrees * 0.8) * Math.PI / 180);
                for (var f = 0; f < cached + 1; f++)
                {
                    Step(sun, view, within);
                }

                Assert.Equal(0, sun.TakeFullRedraws());

                Redraws(Turn(pose.Sun, axis, (SunShadows.HoldDegrees * 1.25) * Math.PI / 180), pastFirst);
                var past = Turn(pose.Sun, axis, (settings.HoldDegrees(sun[farthest].Texel) * 1.25) * Math.PI / 180);
                Redraws(past, pastLongest);

                Assert.InRange(settings.HoldDegrees(sun[farthest].Texel), quality == ShadowQuality.Low ? 0.15 : 0.05, quality == ShadowQuality.Low ? 0.25 : 0.05);
                const double Pace = 0.00275;
                const int Frames = 300;
                Span<int> redraws = stackalloc int[settings.Cascades];
                redraws.Clear();
                var turned = settings.HoldDegrees(sun[farthest].Texel) * 1.25;
                for (var f = 0; f < Frames; f++)
                {
                    turned += Pace;
                    past = Turn(pose.Sun, axis, turned * Math.PI / 180);
                    Step(sun, view, past);
                    for (var c = nearest; c <= farthest; c++)
                    {
                        redraws[c] += sun.Update(c).Full ? 1 : 0;
                    }
                }

                for (var c = nearest; c <= farthest; c++)
                {
                    // Up to a Frame past the hold, and cached - 1 more waiting for the others' turns.
                    var hold = settings.HoldDegrees(sun[c].Texel);
                    Assert.InRange(redraws[c], (int)(Pace * Frames / (hold + (Pace * cached))) - 1, (int)(Pace * Frames / hold) + 1);
                }

                // Whoever still waited for its turn takes it now.
                for (var f = 0; f < cached; f++)
                {
                    Step(sun, view, past);
                }

                sun.TakeFullRedraws();

                // Straight away from the sun, so only the held depth moves: by half the least slack, then past it. Each
                // cascade whose slack that walk passes redraws whole, one a Frame.
                var away = Normalize(past);
                var nearView = Moved(-away * (SunShadows.LeastSlack * 0.5));
                Step(sun, nearView, past);
                Assert.Equal(0, sun.TakeFullRedraws());
                var walk = SunShadows.LeastSlack * 1.6;
                var expected = 0;
                for (var c = nearest; c < settings.Cascades; c++)
                {
                    Assert.True(sun[c].Slack >= SunShadows.LeastSlack);
                    expected += walk > sun[c].Slack + sun[c].Texel ? 1 : 0;
                }

                Assert.True(expected >= 1);
                var farView = Moved(-away * walk);
                var total = 0;
                for (var f = 0; f < cached; f++)
                {
                    Step(sun, farView, past);
                    var whole = sun.TakeFullRedraws();
                    Assert.InRange(whole, 0, 1);
                    total += whole;
                }

                Assert.Equal(expected, total);

                void Redraws(double3 toLight, int count)
                {
                    for (var f = 0; f < cached + 1; f++)
                    {
                        Step(sun, view, toLight);
                        Assert.Equal(f < count ? 1 : 0, sun.TakeFullRedraws());
                    }
                }

                CameraView Moved(double3 by) => new(new Camera { Position = new UniversePosition(Frame, pose.Camera + by), Orientation = pose.Turn }, 16.0 / 9);
            },
            iter: 500);

        void Step(SunShadows sun, in CameraView view, double3 toLight)
        {
            var (tanX, tanY) = Tangents(view);
            sun.Prepare(settings, view, tanX, tanY, toLight, anchor: default);
            sun.Finish();
            sun.Recorded();
        }
    }

    // A Frame prepared but never recorded (the swapchain was out of date) leaves every cached cascade undrawn, so its
    // receivers read it as lit, and the next Frames redraw them whole, one a Frame.
    [Fact]
    public void A_frame_prepared_but_never_recorded_redraws_the_cached_cascades_whole()
    {
        var sun = new SunShadows();
        var view = Prepare(sun, new double3(0, 6.4e6, 0), doubleQuat.Identity, Normalize(new double3(0.3, 1, 0.2)));
        sun.TakeFullRedraws();
        var (tanX, tanY) = Tangents(view);
        sun.Prepare(High, view, tanX, tanY, Normalize(new double3(0.3, 1, 0.2)), anchor: default);
        sun.Finish();
        sun.Prepare(High, view, tanX, tanY, Normalize(new double3(0.3, 1, 0.2)), anchor: default);
        Assert.True(sun[1].Drawn);
        Assert.False(sun[2].Drawn);
        Assert.False(sun[3].Drawn);
        sun.Finish();
        sun.Recorded();
        Assert.Equal(1, sun.TakeFullRedraws());
    }

    // A cascade that froze waiting for its whole redraw still takes it when what made it stale goes away first (the
    // camera jumps and jumps back; each cascade is visited once a Frame, so none slips through unfrozen), and one dark
    // Frame (no light) keeps what changed under it for a whole redraw. A Frame never recorded, then a dark one, still
    // redraws whole. While something under them moves on every Frame and the camera walks, they take turns, each drawn whole
    // or not at all, so none holds two moments.
    [Fact]
    public void A_frozen_or_dark_cached_cascade_keeps_what_changed_for_a_whole_redraw()
    {
        var toLight = Normalize(new double3(0.3, 1, 0.2));
        var home = new double3(0, 6.4e6, 0);
        var sun = new SunShadows();
        var view = Prepare(sun, home, doubleQuat.Identity, toLight);
        sun.TakeFullRedraws();
        var cached = High.Cascades - 1;

        // Away by more than any cascade's half side, then back: each cached cascade redraws whole, one a Frame.
        Step(sun, Moved(new double3(5000, 0, 0)), toLight);
        Assert.Equal(1, sun.TakeFullRedraws());
        var total = 0;
        for (var f = 0; f < cached + 1; f++)
        {
            Step(sun, view, toLight);
            total += sun.TakeFullRedraws();
        }

        Assert.Equal(cached, total);

        // Dark: something changes under every cascade; when the light comes back, each redraws whole.
        var (tanX, tanY) = Tangents(view);
        sun.Prepare(High, view, tanX, tanY, default, anchor: default);
        sun.Invalidate(view.Origin - (view.AxisZ * 30), 10);
        sun.Invalidate(view.Origin - (view.AxisZ * 200), 10);
        sun.Invalidate(view.Origin - (view.AxisZ * 600), 10);
        sun.Finish();
        total = 0;
        for (var f = 0; f < cached + 1; f++)
        {
            Step(sun, view, toLight);
            total += sun.TakeFullRedraws();
        }

        Assert.Equal(cached, total);

        // Never recorded, then dark: the cached cascades read lit again, but for the one taking its whole redraw now.
        sun.TakeFullRedraws();
        sun.Prepare(High, view, tanX, tanY, toLight, anchor: default);
        sun.Finish();
        sun.Prepare(High, view, tanX, tanY, default, anchor: default);
        sun.Finish();
        sun.Prepare(High, view, tanX, tanY, toLight, anchor: default);
        sun.Finish();
        var drawn = Enumerable.Range(1, cached).Where(c => sun[c].Drawn).ToArray();
        Assert.Single(drawn);
        Assert.True(sun.Update(drawn[0]).Full);
        Assert.Equal(1, sun.TakeFullRedraws());

        sun.Recorded();
        List<int> turns = [];
        for (var f = 0; f < 4 * cached; f++)
        {
            sun.RedrawInTurn(view.Origin - (view.AxisZ * 30), 1_000);
            Step(sun, Moved(new double3(f, 0, 0)), toLight);
            turns.Add(Assert.Single(Enumerable.Range(1, cached), c => sun.Update(c).Full));
            Assert.All(Enumerable.Range(1, cached), c => Assert.Equal(0, sun.Update(c).Count));
        }

        Assert.All(Enumerable.Range(cached, turns.Count - cached), f => Assert.Equal(turns[f - cached], turns[f]));
        Assert.Equal(cached, turns.Distinct().Count());

        static void Step(SunShadows sun, in CameraView view, double3 toLight)
        {
            var (tanX, tanY) = Tangents(view);
            sun.Prepare(High, view, tanX, tanY, toLight, anchor: default);
            sun.Finish();
            sun.Recorded();
        }

        CameraView Moved(double3 by) => new(new Camera { Position = new UniversePosition(Frame, home + by), Orientation = doubleQuat.Identity }, 16.0 / 9);
    }

    // A cascade's box, as the receivers read it, holds the corners of its slice of the view.
    private static void HoldsSlice(in ShadowConstants receiver, int c, double tanX, double tanY, ReadOnlySpan<double> ends)
    {
        foreach (var d in (ReadOnlySpan<double>)[ends[c], ends[c + 1]])
        {
            foreach (var corner in (ReadOnlySpan<(int, int)>)[(-1, -1), (-1, 1), (1, -1), (1, 1)])
            {
                var p = new float3((float)(corner.Item1 * tanX * d), (float)(corner.Item2 * tanY * d), (float)-d);
                Assert.True(SunShadows.Inside(receiver.Cascades[c], p).Inside, $"Cascade {c} misses its slice's corner {d:F2} m away.");
            }
        }
    }

    // Every cascade drawn: the cached ones take one whole redraw a Frame, so the same pose is prepared until each has.
    private static CameraView Prepare(SunShadows sun, double3 position, doubleQuat turn, double3 toLight) => Prepare(sun, position, turn, toLight, High);

    private static CameraView Prepare(SunShadows sun, double3 position, doubleQuat turn, double3 toLight, in ShadowSettings settings, int? frames = null)
    {
        var camera = new Camera { Position = new UniversePosition(Frame, position), Orientation = turn };
        var view = new CameraView(camera, 16.0 / 9);
        var (tanX, tanY) = Tangents(view);
        for (var f = 0; f < (frames ?? settings.Cascades); f++)
        {
            sun.Prepare(settings, view, tanX, tanY, toLight, anchor: default);
            sun.Finish();
            sun.Recorded();
        }

        return view;
    }

    private static double3 Turn(double3 v, double3 axis, double angle) =>
        (v * Math.Cos(angle)) + (Cross(axis, v) * Math.Sin(angle)) + (axis * (Dot(axis, v) * (1 - Math.Cos(angle))));

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static ShadowConstants Receiver(SunShadows sun, in CameraView view) => sun.Receiver(view, FrameTransform.Identity);

    private static (double X, double Y) Tangents(in CameraView view) => (1 / (double)view.Projection.X, 1 / (double)view.Projection.Y);

    // How far ahead the ray through (x, y, -1) in view axes meets a side of a cascade's box: x, y and z, low then high.
    private static double ToFace(in ShadowCascadeConstants c, int side, double x, double y)
    {
        var row = side < 2 ? c.RowX : side < 4 ? c.RowY : c.RowZ;
        var high = side % 2;
        var at = side < 4 ? ((2 * high) - 1) / c.Scales.X : (high - c.Scales.Z) / c.Scales.Y;
        return (at - row.W) / ((row.X * x) + (row.Y * y) - row.Z);
    }

    // Whether a point lies between a cascade's near and far sides along the light, as shadows.slang judges it.
    private static bool HoldsDepth(in ShadowCascadeConstants c, float3 p) =>
        (((c.RowZ.X * p.X) + (c.RowZ.Y * p.Y) + (c.RowZ.Z * p.Z) + c.RowZ.W) * c.Scales.Y) + c.Scales.Z is >= 0 and <= 1;

    // A point relative to the camera in its view axes, as the GPU gets it.
    private static float3 ToView(in CameraView view, double3 point)
    {
        var d = point - view.Origin;
        return new float3((float)Dot(d, view.AxisX), (float)Dot(d, view.AxisY), (float)Dot(d, view.AxisZ));
    }

    // shadows.slang's map coordinates of a point in texels, in float.
    private static (double U, double V) MapTexel(in ShadowCascadeConstants c, float3 p)
    {
        var x = (c.RowX.X * p.X) + (c.RowX.Y * p.Y) + (c.RowX.Z * p.Z) + c.RowX.W;
        var y = (c.RowY.X * p.X) + (c.RowY.Y * p.Y) + (c.RowY.Z * p.Z) + c.RowY.W;
        var size = High.Size;
        return ((((x * c.Scales.X * 0.5f) + 0.5f) * size), (((-y * c.Scales.X * 0.5f) + 0.5f) * size));
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Normalize(double3 v) => v * (1 / Math.Sqrt(Dot(v, v)));

    private static doubleQuat Normalize(doubleQuat q)
    {
        var length = Math.Sqrt((q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z) + (q.W * q.W));
        return new doubleQuat(q.X / length, q.Y / length, q.Z / length, q.W / length);
    }
}
