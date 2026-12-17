using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Glare;

/// <summary>The input of a glare point-spread function: its Seed, size and reach, its needles and how much lenticular halo it has.</summary>
/// <param name="Seed">Places the needles and sets their intensities.</param>
/// <param name="Size">Texels along each side, from 16 to 1024; 256 for the sun.</param>
/// <param name="RadiusDegrees">How far from the centre the texture reaches, in degrees, from 1 to 45; 20 for the sun.</param>
/// <param name="Needles">How many radial needles the ciliary corona has, from 0 to 512; 96 for the sun.</param>
/// <param name="NeedleShare">How much of the corona and veil runs along the needles, from 0 (smooth) to 1; 0.6 for the sun.</param>
/// <param name="HaloWeight">Spencer's weight of the lenticular halo, from 0 to 0.1: 0 photopic, 0.016 mesopic, 0.033 scotopic.</param>
public readonly record struct GlareRecipe(Seed Seed, int Size, double RadiusDegrees, int Needles, double NeedleShare, double HaloWeight) : IRecipe
{
    /// <summary>The sun's glare: 256 texels over ±20°, 96 needles, the mesopic halo, so its colour shows.</summary>
    public static GlareRecipe Sun => new(Seed.From(1995), 256, 20, 96, 0.6, 0.016);

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Size);
        writer.Write(RadiusDegrees);
        writer.Write(Needles);
        writer.Write(NeedleShare);
        writer.Write(HaloWeight);
    }
}

/// <summary>A glare point-spread function: linear Rec. 709 density per steradian, normalised so its luminance over the texture sums to 1.</summary>
/// <param name="Size">Texels along each side.</param>
/// <param name="RadiusDegrees">The angle from the centre to an edge.</param>
/// <param name="Texels">RGBA, row by row from the top, alpha 0: the density in sr⁻¹ at each texel.</param>
[VisualOutput]
public sealed record GlarePsf(int Size, double RadiusDegrees, float[] Texels)
{
    /// <summary>The solid angle of one texel, in steradians: the texture is small enough to treat as flat.</summary>
    public double TexelSolidAngle
    {
        get
        {
            var side = 2 * RadiusDegrees * Math.PI / 180 / Size;
            return side * side;
        }
    }
}

/// <summary>Builds the glare around a bright source after Spencer, Shirley, Zimmerman and Greenberg (1995): the eye's scattered light, without its core.</summary>
/// <remarks>
/// <para>
/// The density at an angle θ in degrees from the centre is Spencer's photopic scatter, <c>0.478 f1 + 0.138 f2</c>, with
/// <c>f1 = 20.91 / (θ + 0.02)³</c> (the corona, dominant within a degree or two) and <c>f2 = 72.37 / (θ + 0.02)²</c>
/// (the veil), plus <see cref="GlareRecipe.HaloWeight"/> times the lenticular halo
/// <c>f3 = 436.9 (568 / λ) exp(−19.75 (θ − 3 λ / 568)²)</c>, a ring near 3° whose radius grows with wavelength, taken at
/// 611, 549 and 464 nm for red, green and blue. The core <c>f0</c> is left out: the source's own disc draws it, and the
/// texels within 0.27° of the centre (the sun's radius) are zero.
/// </para>
/// <para>
/// Needles: Spencer draws random antialiased radial lines of random intensity and normalises them to a local mean of 1,
/// then multiplies the corona and veil by them. Here each needle is a tent one texel wide at its angle, scaled by its
/// expected share of the ring at that radius, and <see cref="GlareRecipe.NeedleShare"/> of the corona and veil follows
/// them. The halo has no needles. A window <c>(1 − (θ / R)²)²</c> brings everything to 0 at the edge, so the quad drawn
/// with it shows no square. Radial terms are averaged over 4 × 4 points per texel within 2° of the centre.
/// </para>
/// <para>
/// The result is normalised so the luminance of density times texel solid angle sums to 1: drawn with a source's
/// illuminance times a strength, it spreads that share of the source's light. Pure (ADR 0006). Allocates the texels
/// (1 MiB at 256).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var psf = new GlareGenerator().Generate(GlareRecipe.Sun, context);
/// // Luminance at a texel, pre-exposed: sunIlluminance * strength * density
/// </code>
/// </example>
[Deterministic]
public sealed class GlareGenerator : Generator<GlareRecipe, GlarePsf>
{
    // Spencer's photopic weights of f1 and f2, and the core's radius left to the source's disc, in degrees.
    private const double CoronaWeight = 0.478;
    private const double VeilWeight = 0.138;
    private const double CoreRadius = 0.27;

    // Where the radial terms are supersampled, in degrees, and how finely.
    private const double FineRadius = 2;
    private const int Fine = 4;

    /// <inheritdoc/>
    public override string Id => "glare-psf";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    public override GlarePsf Generate(in GlareRecipe recipe, in GenContext context)
    {
        if (recipe.Size is < 16 or > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Size, "Size is the texels along a side, from 16 to 1024, such as 256.");
        }

        if (!(recipe.RadiusDegrees >= 1 && recipe.RadiusDegrees <= 45))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.RadiusDegrees, "RadiusDegrees is the reach from the centre, from 1 to 45 degrees, such as 20.");
        }

        if (recipe.Needles is < 0 or > 512 || !(recipe.NeedleShare >= 0 && recipe.NeedleShare <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Needles, "Needles is from 0 to 512 and NeedleShare from 0 to 1, such as 96 and 0.6.");
        }

        if (!(recipe.HaloWeight >= 0 && recipe.HaloWeight <= 0.1))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.HaloWeight, "HaloWeight is Spencer's f3 weight, from 0 to 0.1, such as 0.016.");
        }

        var size = recipe.Size;
        var texel = 2 * recipe.RadiusDegrees / size;
        var angles = new double[recipe.Needles];
        var intensities = new double[recipe.Needles];
        var totalIntensity = 0.0;
        for (var n = 0; n < recipe.Needles; n++)
        {
            angles[n] = recipe.Seed.At((ulong)(2 * n)).ToUnitDouble() * 2 * Math.PI;
            intensities[n] = recipe.Seed.At((ulong)((2 * n) + 1)).ToUnitDouble();
            totalIntensity += intensities[n];
        }

        var texels = new float[size * size * 4];
        var values = new double[size * size * 3];
        var luminance = 0.0;
        for (var y = 0; y < size; y++)
        {
            context.ThrowIfCancelled();
            for (var x = 0; x < size; x++)
            {
                var dx = (x + 0.5 - (size * 0.5)) * texel;
                var dy = (y + 0.5 - (size * 0.5)) * texel;
                var theta = Math.Sqrt((dx * dx) + (dy * dy));
                if (theta < CoreRadius || theta >= recipe.RadiusDegrees)
                {
                    continue;
                }

                // The smooth corona and veil, and the halo per channel, averaged over the texel near the centre.
                var steps = theta < FineRadius ? Fine : 1;
                var scatter = 0.0;
                double red = 0, green = 0, blue = 0;
                for (var j = 0; j < steps; j++)
                {
                    for (var i = 0; i < steps; i++)
                    {
                        var sx = dx + ((((i + 0.5) / steps) - 0.5) * texel);
                        var sy = dy + ((((j + 0.5) / steps) - 0.5) * texel);
                        var t = Math.Sqrt((sx * sx) + (sy * sy));
                        var u = t + 0.02;
                        scatter += (CoronaWeight * 20.91 / (u * u * u)) + (VeilWeight * 72.37 / (u * u));
                        red += Halo(t, 611);
                        green += Halo(t, 549);
                        blue += Halo(t, 464);
                    }
                }

                var samples = steps * steps;
                scatter /= samples;

                // The needles: tents one texel wide across their angle, over their expected share of this ring.
                var needles = 1.0;
                if (recipe.Needles > 0 && recipe.NeedleShare > 0)
                {
                    var phi = DetMath.Atan2(dy, dx);
                    var radius = theta / texel;
                    var lines = 0.0;
                    for (var n = 0; n < recipe.Needles; n++)
                    {
                        var apart = Math.Abs(phi - angles[n]) % (2 * Math.PI);
                        apart = Math.Min(apart, (2 * Math.PI) - apart);
                        lines += intensities[n] * Math.Max(0, 1 - (apart * radius));
                    }

                    var expected = totalIntensity / (2 * Math.PI * radius);
                    needles = (1 - recipe.NeedleShare) + (recipe.NeedleShare * lines / expected);
                }

                var window = 1 - ((theta / recipe.RadiusDegrees) * (theta / recipe.RadiusDegrees));
                window *= window;
                var smooth = scatter * needles;
                var halo = recipe.HaloWeight / samples;
                var index = ((y * size) + x) * 3;
                values[index] = window * (smooth + (halo * red));
                values[index + 1] = window * (smooth + (halo * green));
                values[index + 2] = window * (smooth + (halo * blue));
                luminance += (0.2126 * values[index]) + (0.7152 * values[index + 1]) + (0.0722 * values[index + 2]);
            }
        }

        var solidAngle = new GlarePsf(size, recipe.RadiusDegrees, texels).TexelSolidAngle;
        var scale = luminance > 0 ? 1 / (luminance * solidAngle) : 0;
        for (var p = 0; p < size * size; p++)
        {
            texels[p * 4] = (float)(values[p * 3] * scale);
            texels[(p * 4) + 1] = (float)(values[(p * 3) + 1] * scale);
            texels[(p * 4) + 2] = (float)(values[(p * 3) + 2] * scale);
        }

        return new GlarePsf(size, recipe.RadiusDegrees, texels);
    }

    // Spencer's lenticular halo at theta degrees for a wavelength in nm: a ring near 3 degrees, of unit volume.
    private static double Halo(double theta, double wavelength)
    {
        var offset = theta - (3 * wavelength / 568);
        return 436.9 * (568 / wavelength) * DetMath.Exp(-19.75 * offset * offset);
    }
}
