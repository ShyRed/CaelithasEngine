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
    [Fact]
    public void A_cascade_keeps_its_texel_size_under_rotation_and_holds_its_slice_of_the_frustum()
    {
        Poses.Sample(
            pose =>
            {
                var sun = new SunShadows();
                var view = Prepare(sun, pose.Camera, pose.Turn, pose.Sun);
                var texels = new double[High.Cascades];
                for (var c = 0; c < High.Cascades; c++)
                {
                    texels[c] = sun[c].Texel;
                }

                var receiver = Receiver(sun, view);
                Span<double> ends = stackalloc double[High.Cascades + 1];
                SunShadows.Splits(ShadowSettings.Near, High.Far, ShadowSettings.Lambda, ends);
                Assert.Equal(ShadowSettings.Near, ends[0]);
                Assert.Equal(High.Far, ends[^1]);
                var (tanX, tanY) = Tangents(view);
                for (var c = 0; c < High.Cascades; c++)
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

                _ = Prepare(sun, pose.Camera, Normalize(new doubleQuat(pose.Step.X, pose.Step.Y, pose.Step.Z, 0.5)), pose.Sun);
                for (var c = 0; c < High.Cascades; c++)
                {
                    Assert.Equal(texels[c], sun[c].Texel);
                }
            },
            iter: 2_000);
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
    // step, a cascade scrolls and redraws rects on axes the nearest one has already left. With whole redraws spread, under
    // a sun that turns every Frame, a cascade's next version draws in bands into the spare layer while the old one goes on
    // as above; what its receivers read is whole on every Frame, the one the two swap on included.
    [Theory]
    [InlineData(0, false, 1, 1, 300)]
    [InlineData(0.25, false, 1, 1, 60)]
    [InlineData(0.25, true, 8, 1, 60)]
    [InlineData(0, false, 1, 5, 200)]
    [InlineData(0, true, 8, 5, 60)]
    public void A_cached_cascade_holds_every_cell_where_its_wrap_puts_it_while_the_camera_walks(double sunStep, bool stillNear, int scrollStep, int spread, int walks)
    {
        var (heldAxes, swaps) = (0, 0);
        var steps = Gen.Select(Gen.Double[-1, 1].Array[3], Gen.Int[0, 99], Gen.Double[0, 1], (step, kind, size) => (Step: new double3(step[0], step[1], step[2]), Kind: kind, Size: size));
        Gen.Select(Poses, steps.Array[40]).Sample(
            sample =>
            {
                var (pose, walk) = sample;
                var settings = new ShadowSettings(3, 64, 100, 1, 3, sunStep, StillNear: stillNear, ScrollStep: scrollStep, SpreadFrames: spread);
                Span<double> ends = stackalloc double[settings.Cascades + 1];
                SunShadows.Splits(ShadowSettings.Near, settings.Far, ShadowSettings.Lambda, ends);
                var size = settings.Size;
                var sun = new SunShadows();
                var layers = new (long X, long Y, int Version)[settings.Layers, size * size];
                var versions = new Dictionary<(int, long, long), int>();
                var waited = new int[settings.Cascades];
                var camera = pose.Camera;
                var toLight = pose.Sun;
                var axis = Normalize(Cross(pose.Sun, new double3(0.3, 0.1, 0.9)));
                var holding = Enumerable.Range(0, settings.Cascades).ToArray();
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
                    toLight = spread > 1 ? Normalize(Turn(toLight, axis, 0.004 * Math.PI / 180)) : toLight;
                    var view = new CameraView(new Camera { Position = new UniversePosition(Frame, camera), Orientation = pose.Turn }, 16.0 / 9);
                    var (tanX, tanY) = Tangents(view);
                    sun.Prepare(settings, view, tanX, tanY, toLight, anchor: default);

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
                        if (changed.Radius > 0 && cascade.Drawn && !(sun.Builds(c) && sun.LayerOf(c) == sun.LayerOf(SunShadows.Next)))
                        {
                            Bump(c, cascade, changed.Centre - camera + view.Origin, changed.Radius);
                        }

                        // Waiting for its whole redraw behind the others', it keeps what it drew, changes and all, until its turn.
                        if (holding[c] != sun.LayerOf(c))
                        {
                            Interlocked.Increment(ref swaps);
                            holding[c] = sun.LayerOf(c);
                        }

                        waited[c] = sun.Waits(c) ? waited[c] + 1 : 0;
                        Assert.True(waited[c] < settings.Cascades - settings.FirstCached, $"Cascade {c} waited {waited[c]} Frames for its turn.");
                    }

                    if (changed.Radius > 0 && sun.CascadeOf(SunShadows.Next) >= 0)
                    {
                        Bump(SunShadows.Next, sun[SunShadows.Next], changed.Centre - camera + view.Origin, changed.Radius);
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

                        if (update.Full)
                        {
                            Draw(c, cascade, cascade.Box(size));
                        }

                        foreach (var rect in sun.Rects(c))
                        {
                            Draw(c, cascade, rect);
                            rects++;
                        }
                    }

                    sun.Recorded();
                    var receiver = sun.Receiver(view, FrameTransform.Identity);
                    foreach (var drawn in sun.Drawn)
                    {
                        // A cascade whose next version draws holds its slice too, on the axes it had.
                        var c = sun.CascadeOf(drawn);
                        foreach (var (d, x, y) in (ReadOnlySpan<(double, int, int)>)[(ends[c], -1, 1), (ends[c + 1], -1, -1), (ends[c + 1], 1, 1)])
                        {
                            var corner = new float3((float)(x * tanX * d), (float)(y * tanY * d), (float)-d);
                            Assert.True(SunShadows.Inside(receiver.Cascades[c], corner).Inside, $"Cascade {c} misses its slice's corner {d:F2} m away.");
                        }

                        // It moves by whole steps, but the blend into the next runs from its slice's own centre, so it never jumps.
                        Assert.True(!sun.Cached(c) || (sun[c].CellX % scrollStep == 0 && sun[c].CellY % scrollStep == 0), $"Cascade {c} left its steps.");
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

                        Assert.Equal(sun.LayerOf(c), (int)receiver.Cascades[c].Offset.W);
                        var box = cascade.Box(size);
                        for (var j = 0; j < size; j++)
                        {
                            for (var i = 0; i < size; i++)
                            {
                                var (x, y) = (box.X0 + i, box.Y0 + j);
                                var texel = Texel(cascade, x, y);
                                var held = layers[sun.LayerOf(c), texel];
                                var version = waited[c] > 0 ? held.Version : versions.GetValueOrDefault((sun.LayerOf(c), x, y));
                                Assert.True(held == (x, y, version), $"Cascade {c}'s texel for cell ({x}, {y}) holds ({held.X}, {held.Y}) at version {held.Version}, not {version}.");
                                checkedTexels++;

                                // The receivers' tap at the texel's centre reads that texel.
                                var tap = SunShadows.TapTexel(receiver.Cascades[c], i + 0.5f, j + 0.5f, size);
                                Assert.Equal(texel, (SunShadows.Wrap((long)MathF.Floor(tap.Y), size) * size) + SunShadows.Wrap((long)MathF.Floor(tap.X), size));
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

                void Draw(int c, in ShadowCascade cascade, CellRect rect)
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
                                Assert.True(x >= rect.X0 && x < rect.X1 && y >= rect.Y0 && y < rect.Y1, $"A piece's texel ({tx}, {ty}) draws cell ({x}, {y}) outside its rect.");
                                layers[sun.LayerOf(c), (ty * size) + tx] = (x, y, versions.GetValueOrDefault((sun.LayerOf(c), x, y)));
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
                                versions[(sun.LayerOf(c), u, v)] = versions.GetValueOrDefault((sun.LayerOf(c), u, v)) + 1;
                            }
                        }
                    }
                }
            },
            iter: walks);
        Assert.Equal(sunStep > 0 || spread > 1, heldAxes > 0);
        Assert.True(spread == 1 ? swaps == 0 : swaps > walks, $"{swaps} next versions took over in {walks} walks.");
    }

    // The sun turning less than SunShadows.HoldDegrees keeps every cached cascade's grid; past it, each redraws. On High
    // that is spread: none redraws whole in one Frame, each in turn takes over its next version once it is drawn, and all
    // have by the sun's next step. A sun that jumps past SunShadows.MostLagDegrees redraws them whole, one a Frame. On Low
    // each redraws whole, one a Frame, and meanwhile the others wait, and only the nearest one does, which is cached there too: the others,
    // whose texels are coarser, wait until the sun has turned past their own holds. Moving away from the sun past a
    // cascade's slack redraws it whole too. pastFirst, pastLongest: how many redraw whole once the sun is past 0.05°, and then
    // past the longest hold. Under a sun that turns evenly, as the day's does, each cascade redraws once per its own hold.
    [Theory]
    [InlineData(ShadowQuality.High, 0, 0)]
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
                Settle();
                for (var c = nearest; c <= farthest; c++)
                {
                    Assert.True(settings.SpreadFrames == 1 || sun[c].Basis == sun[0].Basis, $"Cascade {c} never followed the sun.");
                }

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
                    var held = (sun.LayerOf(1), sun.LayerOf(2), sun.LayerOf(3));
                    Step(sun, view, past);
                    var now = (sun.LayerOf(1), sun.LayerOf(2), sun.LayerOf(3));
                    for (var c = nearest; c <= farthest; c++)
                    {
                        // Drawn whole, or its next version took over: never both.
                        var took = c switch { 1 => held.Item1 != now.Item1, 2 => held.Item2 != now.Item2, 3 => held.Item3 != now.Item3, _ => false };
                        Assert.False(settings.SpreadFrames > 1 && sun.Update(c).Full, $"Cascade {c} redrew whole in one Frame.");
                        redraws[c] += took || sun.Update(c).Full ? 1 : 0;
                        var lag = Math.Acos(Math.Min(1, Dot(sun[c].AxisZ, Normalize(past)))) * 180 / Math.PI;
                        // Spread: the shared axes step on the first Frame past the hold, so the sun has then turned by up to
                        // HoldDegrees + Pace since a cascade was drawn. Its next version takes over before they step again,
                        // which is as much once more: 2 x (0.05 + 0.00275) = 0.1055 degrees. But the sun set off from rest,
                        // so its first step, up to HoldDegrees / Pace + 1 Frames in, finds redraws still at SpreadFrames each:
                        // the last of them is done cached x SpreadFrames = 36 Frames later, 0.05275 + 36 x 0.00275 = 0.152.
                        var slowest = cached * settings.SpreadFrames;
                        var settled = f > (SunShadows.HoldDegrees / Pace) + 1 + slowest;
                        var most = settings.SpreadFrames == 1 ? settings.HoldDegrees(sun[c].Texel) + (Pace * (cached + 1))
                            : SunShadows.HoldDegrees + Pace + (settled ? SunShadows.HoldDegrees + Pace : Pace * slowest);
                        Assert.True(lag < most, $"Cascade {c} lags the sun by {lag:F3} degrees in Frame {f}, not under {most:F3}.");
                    }
                }

                for (var c = nearest; c <= farthest; c++)
                {
                    // Up to a Frame past the hold, and cached - 1 more waiting for the others' turns.
                    var hold = settings.HoldDegrees(sun[c].Texel);
                    Assert.InRange(redraws[c], (int)(Pace * Frames / (hold + (Pace * cached))) - 1, (int)(Pace * Frames / hold) + 1);
                }

                // Whoever still waited for its turn takes it now. Then the light jumps: every cascade at once, spread or not.
                Settle();
                sun.TakeFullRedraws();
                past = Turn(past, axis, 1 * Math.PI / 180);
                Redraws(past, cached);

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

                void Settle()
                {
                    for (var f = 0; f <= cached * settings.SpreadFrames; f++)
                    {
                        Step(sun, view, past);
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
    // redraws whole. A Shadow Quality that changes on a dark one lays the layers out afresh.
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

        // The Shadow Quality changes on a dark Frame, amid spread redraws that swapped layers: its maps hold each cascade
        // in a layer of its own, and the spare one is nobody's.
        for (var f = 0; f < 60 || sun.LayerOf(1) == 1; f++)
        {
            Assert.True(f < 600, "No next version took over.");
            toLight = Turn(toLight, new double3(1, 0, 0), 0.0014 * Math.PI / 180);
            Step(sun, view, toLight);
        }

        foreach (var settings in (ReadOnlySpan<ShadowSettings>)[ShadowSettings.Of(ShadowQuality.Low, software: false), High])
        {
            sun.Prepare(settings, view, tanX, tanY, default, anchor: default);
            sun.Finish();
            for (var f = 0; f < settings.Cascades; f++)
            {
                sun.Prepare(settings, view, tanX, tanY, toLight, anchor: default);
                sun.Finish();
                sun.Recorded();
                var layers = Enumerable.Range(0, settings.Cascades).Select(sun.LayerOf).Append(sun.LayerOf(SunShadows.Next)).ToArray();
                Assert.All(layers[..^1], layer => Assert.InRange(layer, 0, settings.Layers - 1));
                Assert.Equal(layers.Length, layers.Distinct().Count());
            }
        }

        static void Step(SunShadows sun, in CameraView view, double3 toLight)
        {
            var (tanX, tanY) = Tangents(view);
            sun.Prepare(High, view, tanX, tanY, toLight, anchor: default);
            sun.Finish();
            sun.Recorded();
        }

        CameraView Moved(double3 by) => new(new Camera { Position = new UniversePosition(Frame, home + by), Orientation = doubleQuat.Identity }, 16.0 / 9);
    }

    // Every cascade drawn: the cached ones take one whole redraw a Frame, so the same pose is prepared until each has.
    private static CameraView Prepare(SunShadows sun, double3 position, doubleQuat turn, double3 toLight) => Prepare(sun, position, turn, toLight, High);

    private static CameraView Prepare(SunShadows sun, double3 position, doubleQuat turn, double3 toLight, in ShadowSettings settings)
    {
        var camera = new Camera { Position = new UniversePosition(Frame, position), Orientation = turn };
        var view = new CameraView(camera, 16.0 / 9);
        var (tanX, tanY) = Tangents(view);
        for (var f = 0; f < settings.Cascades; f++)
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
