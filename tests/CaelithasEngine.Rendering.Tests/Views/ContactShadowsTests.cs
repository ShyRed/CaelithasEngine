using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

// Contact shadows' march on the CPU (ContactShadows.March mirrors contact-shadows.slang), over depth images ray-cast
// from analytic scenes as the pre-pass would draw them: reversed-Z with an infinite far plane, the camera's eye above
// open ground, a low sun. docs/design/contact-shadows.md gives the bars.
public sealed class ContactShadowsTests
{
    private const int Width = 320;
    private const int Height = 180;
    private const float Near = 0.1f;

    // A 65° vertical field of view at 16:9, as the sample's camera.
    private static readonly float Focal = 1f / MathF.Tan(65f * MathF.PI / 360f);

    // Eight of TAA's jitter phases, which the march's noise steps with: their mean is near what a still View settles to.
    private const int Phases = 8;

    // Open ground never shadows itself, whatever the eye's height, pitch, TAA jitter and the sun's place above the
    // horizon, at every quality: no acne, even at grazing angles where a pixel spans many centimetres of depth. Then
    // the same at the walk's resolution (High at 67% of 1080p) from eye height and near the ground, where a pixel of
    // ground 35 m off spans over a metre of depth, with the sun ahead, beside and behind, low and high.
    [Fact]
    public void Open_ground_never_shadows_itself()
    {
        Gen.Select(Gen.Float[0.3f, 3f], Gen.Float[2f, 60f], Gen.Float[3f, 80f], Gen.Float[0f, 360f], Gen.Int[0, Phases - 1], Gen.Int[0, 1], Gen.Float[-1f, 1f].Array[2]).Sample(
            (eye, pitch, elevation, azimuth, phase, quality, jitter) =>
            {
                var steps = ContactShadows.StepsFor(quality == 0 ? ShadowQuality.Minimal : ShadowQuality.High);
                var scene = new Scene(eye, pitch, Sun(elevation, azimuth), [], jitter: new float2(jitter[0] / Width, jitter[1] / Height));
                AssertLit(scene, steps, phase, 3);
            },
            iter: 200);

        foreach (var (eye, elevation) in ((float, float)[])[(1.7f, 3f), (1.7f, 5f), (1.7f, 80f), (0.3f, 3f)])
        {
            foreach (var azimuth in (ReadOnlySpan<float>)[0f, 90f, 180f])
            {
                var scene = new Scene(eye, 4f, Sun(elevation, azimuth), [], 1286, 724);
                AssertLit(scene, ContactShadows.StepsFor(ShadowQuality.High), 3, 2);
            }
        }
    }

    // A box on the ground darkens the ground at its foot on the side away from the sun, and leaves its sunward side lit;
    // ground farther from it than the march reaches stays lit. Averaged over TAA's phases, as the history settles.
    [Theory]
    [InlineData(ShadowQuality.Minimal)]
    [InlineData(ShadowQuality.High)]
    public void A_box_darkens_the_ground_at_its_foot_away_from_the_sun_and_nowhere_past_the_march(ShadowQuality quality)
    {
        // A 1 m box 6 m ahead and a little to the right. With the sun low beyond it (north, −z), its shade falls towards
        // the eye; with the sun in the west, the foot the eye sees faces the sun.
        var box = new Box(new float3(0.2f, 0, -6.5f), new float3(1.2f, 1f, -5.5f));
        var steps = ContactShadows.StepsFor(quality);
        var behind = new Scene(1.7f, 15f, Sun(12f, 0f), [box]);
        var shade = behind.MeanAt(new float3(0.7f, 0, -5.3f), steps);
        var beyond = behind.MeanAt(new float3(0.7f, 0, -5.5f + ContactShadows.Longest + 0.1f), steps);
        var sunward = new Scene(1.7f, 15f, Sun(12f, 270f), [box]).MeanAt(new float3(0.12f, 0, -6f), steps);
        Assert.True(shade < 0.5f, $"The ground at the box's shaded foot read {shade}.");
        Assert.Equal(1f, beyond);
        Assert.Equal(1f, sunward);
    }

    // A grass blade, a few centimetres wide and half a metre tall, shades the ground at its foot, and the ground a little
    // behind it in depth, where a hidden blade would stand (the thickness), but casts no wall: ground past the march's
    // reach, and ground farther behind it in depth than the thickness, stays lit.
    [Fact]
    public void A_blade_shades_its_foot_and_casts_no_wall()
    {
        var blade = new Box(new float3(-0.02f, 0, -4.02f), new float3(0.02f, 0.5f, -3.98f));
        var scene = new Scene(1.7f, 20f, Sun(12f, 90f), [blade]);
        var steps = ContactShadows.StepsFor(ShadowQuality.High);
        var foot = scene.MeanAt(new float3(-0.06f, 0, -4f), steps);
        var past = scene.MeanAt(new float3(-0.02f - ContactShadows.Longest - 0.1f, 0, -4f), steps);
        var hidden = scene.MeanAt(new float3(-0.15f, 0, -4.2f), steps);
        var behind = scene.MeanAt(new float3(-0.15f, 0, -4.8f), steps);
        Assert.True(foot < 0.8f, $"The ground at the blade's foot read {foot}.");
        Assert.True(hidden < 1f, $"The ground a little behind the blade in depth read {hidden}.");
        Assert.Equal(1f, past);
        Assert.Equal(1f, behind);
    }

    // A strip of hair that hangs a centimetre and a half before a neck, in light that grazes it, leaves a soft shade under its edge, where a solid one leaves a dark one, and doesn't hide the shade of something solid farther on.
    [Fact]
    public void A_thin_thing_shades_softly_and_hides_nothing_solid()
    {
        var neck = new Box(new float3(-1f, 0, -3.5f), new float3(1f, 2f, -3f));
        var (low, high) = (new float3(-0.3f, 1.2f, -2.985f), new float3(0.3f, 1.5f, -2.98f));
        var ledge = new Box(new float3(-0.3f, 1.3f, -3f), new float3(0.3f, 1.34f, -2.7f));
        var (under, steps) = (new float3(0, 1.185f, -3f), ContactShadows.StepsFor(ShadowQuality.High));
        float Shade(params Box[] boxes) => new Scene(1.5f, 5f, Sun(60f, 100f), boxes, 1280, 720).MeanAt(under, steps);
        var (solid, thin) = (Shade(neck, new Box(low, high)), Shade(neck, new Box(low, high, IsThin: true)));
        Assert.True(solid < 0.3f, $"Under a solid strip the neck read {solid}.");
        Assert.InRange(thin, 1 - ContactShadows.ThinShade - 0.01f, 0.9f);
        Assert.Equal(Shade(neck, ledge), Shade(neck, ledge, new Box(low with { Y = 1.25f }, high with { Y = 1.29f }, IsThin: true)), 0.15f);
    }

    // A lifted leg, 12 cm thick, shades the bare ground beside it in full only as far behind as it surely reaches, and out to
    // nothing beyond and towards the march's end: about half the shade that what sways takes, or throws, where a blade stands
    // in for those it hides, and a third less hard edge (#451). What is left of that is where the leg's shade begins.
    [Fact]
    public void A_leg_shades_bare_ground_softer_than_what_sways()
    {
        var leg = new Box(new float3(-0.06f, 0.2f, -5.06f), new float3(0.06f, 1.1f, -4.94f));
        var (bare, grass) = (Of(new Scene(1.8f, 14f, Sun(40f, 60f), [leg], 1280, 720)), Of(new Scene(1.8f, 14f, Sun(40f, 60f), [leg], 1280, 720, groundSways: true)));
        Assert.Equal(grass, Of(new Scene(1.8f, 14f, Sun(40f, 60f), [leg], 1280, 720, boxesSway: true)));
        TestContext.Current.TestOutputHelper?.WriteLine($"Bare ground: shade {bare.Sum:F0}, hard edge {bare.Hard} pixels. What sways: {grass.Sum:F0}, {grass.Hard}.");
        Assert.True(bare.Hard < 0.8 * grass.Hard, $"The shade on bare ground has {bare.Hard} pixels of hard edge, on what sways {grass.Hard}.");
        Assert.InRange(bare.Sum, 0.2f * grass.Sum, 0.7f * grass.Sum);

        // The ground beside the leg, averaged over the phases: all its shade, and how many pixels of
        // it change by more than a third to the one four on, beside or below.
        static (float Sum, int Hard) Of(Scene scene)
        {
            var (light, steps) = (new float[240 * 200], ContactShadows.StepsFor(ShadowQuality.High));
            for (var i = 0; i < light.Length; i++)
            {
                var pixel = new int2(500 + (i % 240), 380 + (i / 240));
                var isGround = scene.Normals[(pixel.Y * scene.Width) + pixel.X].Y > 0.9f;
                for (var phase = 0; phase < Phases; phase++)
                {
                    light[i] += isGround ? scene.March(pixel, steps, phase) / Phases : float.NaN;
                }
            }

            var (sum, hard) = (0f, 0);
            for (var i = 0; i < light.Length; i++)
            {
                sum += float.IsNaN(light[i]) ? 0 : 1 - light[i];
                hard += (i % 240 < 236 && MathF.Abs(light[i] - light[i + 4]) > 0.33f) || (i + 960 < light.Length && MathF.Abs(light[i] - light[i + 960]) > 0.33f) ? 1 : 0;
            }

            return (sum, hard);
        }
    }

    // A surface facing away from the sun reads lit, so a backlit blade keeps the light it passes from behind.
    [Fact]
    public void A_surface_facing_away_from_the_sun_reads_lit()
    {
        var card = new Box(new float3(-0.3f, 0, -4.02f), new float3(0.3f, 0.6f, -3.98f));
        var scene = new Scene(1.7f, 10f, Sun(10f, 20f), [card]);
        var face = new float3(0, 0.3f, -3.98f);
        Assert.Equal(1f, scene.MeanAt(face, ContactShadows.StepsFor(ShadowQuality.High)));
    }

    // Every few pixels of a scene of open ground read lit.
    private static void AssertLit(Scene scene, int steps, int phase, int every)
    {
        for (var y = 0; y < scene.Height; y += every)
        {
            for (var x = 0; x < scene.Width; x += every)
            {
                if (scene.Depth[(y * scene.Width) + x] == 0)
                {
                    continue;
                }

                var light = scene.March(new int2(x, y), steps, phase);
                Assert.True(light == 1f, $"Open ground at pixel ({x}, {y}) of {scene.Width} x {scene.Height} read {light}.");
            }
        }
    }

    // The unit vector towards a sun at this elevation and azimuth (0° north along −z, 90° east along +x), in world axes.
    private static float3 Sun(float elevation, float azimuth)
    {
        var e = elevation * MathF.PI / 180f;
        var a = azimuth * MathF.PI / 180f;
        return new float3(MathF.Cos(e) * MathF.Sin(a), MathF.Sin(e), -MathF.Cos(e) * MathF.Cos(a));
    }

    private readonly record struct Box(float3 Min, float3 Max, bool IsThin = false);

    // Open ground at y = 0 with boxes on it, seen from an eye at (0, eye, 0) looking along −z, pitched down: the depth
    // and normals the pre-pass would draw, in view axes, and the march over them.
    private sealed class Scene
    {
        private readonly float _sin;
        private readonly float _cos;
        private readonly float _eye;
        private readonly float3 _toLight;

        private readonly int _w;
        private readonly int _h;
        private readonly float4 _projection;
        private readonly float2 _jitter;

        public Scene(float eye, float pitch, float3 sun, Box[] boxes, int width = ContactShadowsTests.Width, int height = ContactShadowsTests.Height, float2 jitter = default, bool groundSways = false, bool boxesSway = false)
        {
            (_w, _h, _jitter) = (width, height, jitter);
            _projection = new float4(Focal * height / width, Focal, Near, 0);
            _eye = eye;
            _sin = MathF.Sin(pitch * MathF.PI / 180f);
            _cos = MathF.Cos(pitch * MathF.PI / 180f);
            _toLight = ToView(sun);
            Depth = new float[_w * _h];
            Normals = new float3[_w * _h];
            Materials = new byte[_w * _h];
            for (var y = 0; y < _h; y++)
            {
                for (var x = 0; x < _w; x++)
                {
                    // The view ray through the pixel's centre, less the jitter the depth was drawn with, scaled to 1
                    // along −z, in world axes.
                    var ndc = new float2(((x + 0.5f) / _w * 2) - 1 - jitter.X, ((y + 0.5f) / _h * 2) - 1 - jitter.Y);
                    var ray = ToWorld(new float3(ndc.X / _projection.X, -ndc.Y / _projection.Y, -1));
                    var origin = new float3(0, eye, 0);
                    var best = float.PositiveInfinity;
                    var (normal, isThin, isBox) = (default(float3), false, false);
                    if (ray.Y < 0)
                    {
                        best = -eye / ray.Y;
                        normal = new float3(0, 1, 0);
                    }

                    foreach (var box in boxes)
                    {
                        if (Hit(origin, ray, box, out var t, out var n) && t < best)
                        {
                            (best, normal, isThin, isBox) = (t, n, box.IsThin, true);
                        }
                    }

                    // t scales a ray of length 1 along −z, so it is the view distance itself.
                    var i = (y * _w) + x;
                    Depth[i] = float.IsPositiveInfinity(best) ? 0 : Near / best;
                    Normals[i] = ToView(normal);
                    Materials[i] = (byte)(isThin ? ThinGBuffer.ThinBit : (isBox ? boxesSway : groundSways) ? ThinGBuffer.SwaysBit : 0);
                }
            }
        }

        public int Width => _w;

        public int Height => _h;

        public float[] Depth { get; }

        public float3[] Normals { get; }

        public byte[] Materials { get; }

        public float March(int2 pixel, int steps, int phase) =>
            ContactShadows.March(Depth, new int2(_w, _h), pixel, Normals[(pixel.Y * _w) + pixel.X], _projection, _jitter, _toLight, steps, ContactShadows.Noise(pixel, phase), Materials);

        // The march at the pixel showing this point, averaged over TAA's phases.
        public float MeanAt(float3 point, int steps)
        {
            var p = ToView(point - new float3(0, _eye, 0));
            var x = (int)MathF.Floor(((p.X * _projection.X / -p.Z) * 0.5f + 0.5f) * _w);
            var y = (int)MathF.Floor(((-p.Y * _projection.Y / -p.Z) * 0.5f + 0.5f) * _h);
            Assert.InRange(x, 0, _w - 1);
            Assert.InRange(y, 0, _h - 1);
            Assert.True(MathF.Abs((Near / Depth[(y * _w) + x]) + p.Z) < 0.15f, $"Pixel ({x}, {y}) does not show {point}.");
            var sum = 0f;
            for (var phase = 0; phase < Phases; phase++)
            {
                sum += March(new int2(x, y), steps, phase);
            }

            return sum / Phases;
        }

        // View axes from world axes: the eye pitched down about x.
        private float3 ToView(float3 w) => new(w.X, (w.Y * _cos) - (w.Z * _sin), (w.Y * _sin) + (w.Z * _cos));

        private float3 ToWorld(float3 v) => new(v.X, (v.Y * _cos) + (v.Z * _sin), (-v.Y * _sin) + (v.Z * _cos));

        // A slab test, with the face's normal.
        private static bool Hit(float3 origin, float3 ray, Box box, out float t, out float3 normal)
        {
            var near = float.NegativeInfinity;
            var far = float.PositiveInfinity;
            normal = default;
            for (var axis = 0; axis < 3; axis++)
            {
                var o = axis == 0 ? origin.X : axis == 1 ? origin.Y : origin.Z;
                var d = axis == 0 ? ray.X : axis == 1 ? ray.Y : ray.Z;
                var lo = axis == 0 ? box.Min.X : axis == 1 ? box.Min.Y : box.Min.Z;
                var hi = axis == 0 ? box.Max.X : axis == 1 ? box.Max.Y : box.Max.Z;
                if (MathF.Abs(d) < 1e-9f)
                {
                    if (o < lo || o > hi)
                    {
                        t = 0;
                        return false;
                    }

                    continue;
                }

                var t0 = (lo - o) / d;
                var t1 = (hi - o) / d;
                var sign = -1f;
                if (t0 > t1)
                {
                    (t0, t1) = (t1, t0);
                    sign = 1f;
                }

                if (t0 > near)
                {
                    near = t0;
                    normal = axis == 0 ? new float3(sign, 0, 0) : axis == 1 ? new float3(0, sign, 0) : new float3(0, 0, sign);
                }

                far = MathF.Min(far, t1);
            }

            t = near;
            return near <= far && near > 0;
        }
    }
}
