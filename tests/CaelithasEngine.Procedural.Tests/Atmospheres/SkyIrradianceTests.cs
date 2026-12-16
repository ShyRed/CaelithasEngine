using Brutal.Numerics;
using CaelithasEngine.Procedural.Atmospheres;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Procedural.Tests.Atmospheres;

// The slice's SH reference: what the harmonics show a white Lambertian surface, for every normal, against the sky's
// own integral. A constant sky over a ground of the same light lights every normal alike; a sky over a black ground
// gives π L (1 + n·z) / 2 (over π here); a dawn sky from the reference tables, over a ground it lights, is within 3%
// on average and 9% at worst of brute-force integration (Ramamoorthi and Hanrahan's bound for any lighting). Errors are
// shares of the brightest normal's light. Measured: 0.01% and 0.04% for the first two, 1.4% and 6.2% at dawn.
public sealed class SkyIrradianceTests(EarthNoonTables earthNoon) : IClassFixture<EarthNoonTables>
{
    private const double GroundAlbedo = 0.3;

    [Theory]
    [InlineData("uniform")]
    [InlineData("hemisphere")]
    [InlineData("dawn")]
    public void The_harmonics_light_a_white_surface_as_the_sky_around_it_does(string sky)
    {
        var light = new double3(1, 2, 3);
        Span<double3> harmonics = stackalloc double3[SkyIrradiance.Coefficients];
        Func<double3, double3> expected;
        double meanBound, maxBound;
        if (sky == "dawn")
        {
            // The sun 3 degrees up, as the dawn golden has it, 2 m above the ground.
            var earth = AtmosphereDesc.Earth;
            var viewRadius = earth.GroundRadius + 2;
            var table = new double3[AtmosphereReference.SkyViewWidth * AtmosphereReference.SkyViewHeight];
            AtmosphereReference.SkyView(earth, earthNoon.Tables.Transmittance, earthNoon.Tables.MultiScattering, viewRadius, sunCosZenith: 0.05, AtmosphereReferenceTests.SunAboveAtmosphere, table);
            SkyIrradiance.FromSkyView(earth, table, viewRadius, new double3(GroundAlbedo), directOnGround: default, floor: 0, harmonics);
            var reference = new BruteForce(earth, table, viewRadius);
            expected = reference.Shown;
            (meanBound, maxBound) = (0.03, 0.09);
        }
        else
        {
            Span<double3> radiance = new double3[SkyIrradiance.Directions];
            radiance.Fill(light);
            SkyIrradiance.Project(radiance, harmonics);
            if (sky == "uniform")
            {
                SkyIrradiance.AddBelowHorizon(harmonics, light);
                expected = _ => light;
            }
            else
            {
                expected = n => light * ((1 + n.Z) / 2);
            }

            (meanBound, maxBound) = (0.001, 0.002);
        }

        // Every normal on a Fibonacci sphere, the error against the light's brightest showing, per colour.
        var shown = harmonics.ToArray();
        const int normals = 256;
        var errors = new double[normals];
        var scale = 0.0;
        for (var i = 0; i < normals; i++)
        {
            scale = Math.Max(scale, Max(expected(Normal(i, normals))));
        }

        for (var i = 0; i < normals; i++)
        {
            var n = Normal(i, normals);
            var difference = SkyIrradiance.Evaluate(shown, n) - expected(n);
            errors[i] = Max(new double3(Math.Abs(difference.X), Math.Abs(difference.Y), Math.Abs(difference.Z))) / scale;
        }

        var mean = errors.Average();
        var max = errors.Max();
        TestContext.Current.TestOutputHelper?.WriteLine($"{sky}: mean error {mean:P2}, max {max:P2} of the brightest");
        Assert.True(mean <= meanBound, $"mean error {mean:P2}, bound {meanBound:P0}");
        Assert.True(max <= maxBound, $"max error {max:P2}, bound {maxBound:P0}");
    }

    private static double Max(double3 v) => Math.Max(v.X, Math.Max(v.Y, v.Z));

    private static double3 Normal(int i, int count)
    {
        var z = 1 - ((2 * (i + 0.5)) / count);
        var r = Math.Sqrt(Math.Max(0, 1 - (z * z)));
        var phi = i * 2.39996322972865332;
        return new double3(r * Math.Cos(phi), r * Math.Sin(phi), z);
    }

    // The sky's cosine-weighted integral on a fine grid over the upper hemisphere, read from the table as the pass reads
    // it; below the horizon a ground of GroundAlbedo lit by that sky alone, exactly (1 - n·z) / 2 of it.
    private sealed class BruteForce
    {
        private const int Rings = 128;
        private const int Sectors = 256;
        private readonly double3[] _directions = new double3[Rings * Sectors];
        private readonly double3[] _weighted = new double3[Rings * Sectors];
        private readonly double3 _ground;

        public BruteForce(AtmosphereDesc earth, double3[] table, double viewRadius)
        {
            var step = Math.PI / 2 / Rings;
            var turn = 2 * Math.PI / Sectors;
            for (var ring = 0; ring < Rings; ring++)
            {
                var zenith = (ring + 0.5) * step;
                var solidAngle = Math.Sin(zenith) * step * turn;
                for (var sector = 0; sector < Sectors; sector++)
                {
                    var azimuth = (sector + 0.5) * turn;
                    var d = new double3(Math.Sin(zenith) * Math.Cos(azimuth), Math.Sin(zenith) * Math.Sin(azimuth), Math.Cos(zenith));
                    var index = (ring * Sectors) + sector;
                    _directions[index] = d;
                    _weighted[index] = AtmosphereReference.SampleSkyView(earth, table, viewRadius, d.Z, Math.Cos(azimuth)) * (solidAngle / Math.PI);
                }
            }

            _ground = SkyOnly(new double3(0, 0, 1)) * GroundAlbedo;
        }

        public double3 Shown(double3 n) => SkyOnly(n) + (_ground * ((1 - n.Z) / 2));

        private double3 SkyOnly(double3 n)
        {
            var sum = default(double3);
            for (var i = 0; i < _directions.Length; i++)
            {
                var d = _directions[i];
                var cos = (d.X * n.X) + (d.Y * n.Y) + (d.Z * n.Z);
                if (cos > 0)
                {
                    sum += _weighted[i] * cos;
                }
            }

            return sum;
        }
    }
}
