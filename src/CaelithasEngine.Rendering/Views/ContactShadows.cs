using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Views;

// Screen-space sun contact shadows (engine/shaders/contact-shadows.slang; docs/design/contact-shadows.md): a jittered
// march from each pixel towards the light over this Frame's pre-pass depth, whose noise steps with TAA's jitter phase
// so the history averages it. This part holds the march's numbers and March, the shader's maths on the CPU, which the
// tests drive: a change to one is a change to both.
internal sealed partial class ContactShadows
{
    // How far each pixel looks towards the light: this many pixels across the screen, so the steps stay a few pixels
    // apart at any distance, held to Shortest and Longest metres. A rock's crease and a tuft's shade, not the cascades'
    // cast shadows; grass, which casts none, gets its shade on the ground from here.
    public const float ReachPixels = 96f;
    public const float Shortest = 0.25f;
    public const float Longest = 2.5f;

    // The depth a pixel's surface is taken to fill behind itself, in metres at distance d: Base + PerMetre × d, and at
    // least Steps of the ray's own depth change a step, so a ray cannot step over a thin caster. In dense grass the blades
    // that shade a patch of ground hide behind nearer ones in the depth, so a nearer blade stands in for them as 30 cm
    // solid: thinner, and a low sun's shade under the grass is lost; much thicker, and near things shade far ground.
    public const float ThicknessBase = 0.3f;
    public const float ThicknessPerMetre = 0.02f;
    public const float ThicknessSteps = 1.5f;

    // A thin surface (Material.Thin) is taken for this thick, plus the same a metre and no less than a step, and leaves this share of the shade: a strand over a neck covers a part of its pixel, and what it hangs over is close behind it. The ray goes on past it, as something solid may follow.
    public const float ThinBase = 0.03f;
    public const float ThinShade = 0.35f;

    // How far the ray starts off its own surface along the normal, in the pixel's footprints there, so open ground never
    // meets itself between pixel centres; then a hit must lie this share of the distance behind the sample.
    public const float NormalOffset = 1.5f;
    public const float Bias = 0.001f;

    // The share a hit at the ray's far end leaves of a hit at its start: later hits fade a little, so a tuft's shade lightens away from it.
    public const float FarHit = 0.8f;

    // How thick what hides the ray surely is, in metres, where neither it nor the shaded surface sways: farther
    // behind it, up to the thickness above, the shade fades out. Taken for 30 cm in full, a leg of 12 cm threw a patch with
    // hard edges on bare ground beside its own shadow (#451). And over which last share of the march it fades out, so that it doesn't end in a line.
    public const float SolidBase = 0.1f;
    public const float ReachFade = 0.3f;

    // Contact shadows fade out between these distances, in metres: a crease or a tuft's shade is a few pixels there,
    // and the grass thins out.
    public const float FadeStart = 35f;
    public const float FadeEnd = 50f;

    // Steps along the ray: 12 at Medium and High, 8 below and on a software renderer, which draws Minimal at most, none
    // without shadows.
    public static int StepsFor(ShadowQuality quality, bool software = false) => (software && quality > ShadowQuality.Minimal ? ShadowQuality.Minimal : quality) switch
    {
        ShadowQuality.Off => 0,
        ShadowQuality.Minimal or ShadowQuality.Low => 8,
        _ => 12,
    };

    // The march's length at view distance d in a View height pixels tall with focal scale f (projection.y), in metres.
    public static float LengthAt(float d, int height, float f) => Math.Clamp(ReachPixels * Footprint(d, height, f), Shortest, Longest);

    // The ray's start in [0, 1) of a step: interleaved gradient noise of the pixel (Jimenez 2014), moved on by the golden
    // ratio each TAA jitter phase, so any run of phases covers the step evenly and the history averages them. Without TAA
    // the phase stays 0: a still dither, not bands.
    public static float Noise(int2 pixel, int phase)
    {
        var x = pixel.X + (5.588238f * phase);
        var y = pixel.Y + (5.588238f * phase);
        var ign = Fract(52.982918f * Fract((0.06711056f * x) + (0.00583715f * y)));
        return Fract(ign + (0.618034f * phase));
    }

    // The light reaching a pixel through the scene near it, 1 lit, 0 in full contact shadow: contact-shadows.slang's
    // march. depth is reversed-Z with an infinite far plane (near / distance, 0 for the sky), size pixels; normal and
    // toLight are unit, in view axes; projection is CameraView.Projection (x = f / aspect, y = f, z = near); jitter is
    // this Frame's in NDC units, which the depth was drawn with. A surface facing away from the light reads 1: it takes
    // no direct light, and what it passes through from behind (foliage transmission) keeps its glow. materials are the
    // pre-pass's material bytes; without them nothing is thin and nothing sways.
    public static float March(
        ReadOnlySpan<float> depth, int2 size, int2 pixel, float3 normal, float4 projection, float2 jitter, float3 toLight, int steps, float noise,
        ReadOnlySpan<byte> materials = default)
    {
        var z = depth[(pixel.Y * size.X) + pixel.X];
        if (z <= 0 || steps <= 0 || Dot(normal, toLight) <= 0)
        {
            return 1;
        }

        var near = projection.Z;
        var d = near / z;
        if (d >= FadeEnd)
        {
            return 1;
        }

        var ndc = new float2((((pixel.X + 0.5f) / size.X) * 2) - 1 - jitter.X, (((pixel.Y + 0.5f) / size.Y) * 2) - 1 - jitter.Y);
        var p = new float3(ndc.X * d / projection.X, -ndc.Y * d / projection.Y, -d);

        // A pixel's footprint across, in metres, and how much larger it lies on a surface turned from the eye.
        var footprint = Footprint(d, size.Y, projection.Y);
        var toEye = -p / d;
        var facing = MathF.Max(Dot(normal, toEye), 0.25f);
        var start = p + (normal * (NormalOffset * footprint / facing));
        var length = LengthAt(d, size.Y, projection.Y);
        var light = 1f;
        var stepDepth = ThicknessSteps * MathF.Abs(toLight.Z) * length / steps;
        var sways = !materials.IsEmpty && (materials[(pixel.Y * size.X) + pixel.X] & ThinGBuffer.SwaysBit) != 0;
        for (var i = 0; i < steps; i++)
        {
            var t = (i + noise) / steps * length;
            var r = start + (toLight * t);
            var dr = -r.Z;
            if (dr <= near)
            {
                return light;
            }

            var sx = (int)MathF.Floor(((((r.X * projection.X / dr) + jitter.X) * 0.5f) + 0.5f) * size.X);
            var sy = (int)MathF.Floor(((((-r.Y * projection.Y / dr) + jitter.Y) * 0.5f) + 0.5f) * size.Y);
            if ((uint)sx >= (uint)size.X || (uint)sy >= (uint)size.Y)
            {
                return light;
            }

            var sz = depth[(sy * size.X) + sx];
            if (sz <= 0)
            {
                continue;
            }

            var ds = near / sz;
            var behind = dr - ds;
            var thickness = MathF.Max(ThicknessBase + (ThicknessPerMetre * ds), stepDepth);
            if (behind > Bias * ds && behind < thickness)
            {
                var occlusion = 1 - ((1 - FarHit) * i / steps);
                var fade = Math.Clamp((FadeEnd - d) / (FadeEnd - FadeStart), 0f, 1f);
                var hit = materials.IsEmpty ? (byte)0 : materials[(sy * size.X) + sx];
                if ((hit & ThinGBuffer.ThinBit) == 0)
                {
                    if (sways || (hit & ThinGBuffer.SwaysBit) != 0)
                    {
                        return Math.Min(light, 1 - (occlusion * fade));
                    }

                    var solid = MathF.Max(SolidBase, stepDepth);
                    var sure = thickness > solid ? 1 - Math.Clamp((behind - solid) / (thickness - solid), 0f, 1f) : 1;
                    var last = 1 - Math.Clamp((((i + noise) / steps) - (1 - ReachFade)) / ReachFade, 0f, 1f);
                    light = Math.Min(light, 1 - (occlusion * fade * sure * last));
                    continue;
                }

                if (behind < MathF.Max(ThinBase + (ThicknessPerMetre * ds), stepDepth))
                {
                    light = Math.Min(light, 1 - (occlusion * fade * ThinShade));
                }
            }
        }

        return light;
    }

    // A pixel's width at distance d, in metres.
    private static float Footprint(float d, int height, float f) => d * 2 / (height * f);

    private static float Dot(float3 a, float3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static float Fract(float x) => x - MathF.Floor(x);
}
