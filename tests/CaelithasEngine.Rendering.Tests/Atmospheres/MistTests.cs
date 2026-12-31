using CaelithasEngine.Rendering.Atmospheres;

namespace CaelithasEngine.Rendering.Tests.Atmospheres;

/// <summary>Mist with light shafts: its maths, which mist.slang follows (MistMath).</summary>
public sealed class MistTests
{
    // For thin and thick mist and for ways up, down and level, above the layer's base and through it: the march through the
    // grid's slices leaves the light the closed form does, which takes over where the grid ends, so no step shows there;
    // what the mist takes from the picture and what it adds make a whole, so in even light it is never brighter than that
    // light; a longer way is never clearer; and no mist changes nothing.
    [Theory]
    [InlineData(0.0008, 0.0)]
    [InlineData(0.0008, -0.3)]
    [InlineData(0.008, 0.02)]
    [InlineData(0.03, 0.6)]
    [InlineData(0.03, -0.05)]
    public void March_AnyWay_MeetsTheClosedFormAndKeepsTheLight(double scattering, double climb)
    {
        foreach (var height in new[] { -20.0, 1.7, 40.0 })
        {
            var mist = new MistLayer(scattering, 30, 0);
            foreach (var slices in new[] { 64, 128 })
            {
                var (light, through) = MistMath.March(mist, height, climb, slices);
                var closed = Math.Exp(-MistMath.OpticalDepth(mist, height, climb, MistMath.Far));
                Assert.True(Math.Abs(through - closed) < 0.001, $"From {height} m, {slices} slices let {through} through and the closed form {closed}.");
                Assert.Equal(1, light + through, 9);
            }

            var last = 1.0;
            for (var way = 50.0; way <= 30_000; way *= 2)
            {
                var through = Math.Exp(-MistMath.OpticalDepth(mist, height, climb, way));
                Assert.True(through <= last, $"From {height} m, {way} m of mist are clearer ({through}) than half of them ({last}).");
                last = through;
            }

            Assert.Equal((0, 1), MistMath.March(mist with { Scattering = 0 }, height, climb, 64));
        }
    }

    // The glow around a light: for rays that pass it near and far, before it and beyond its reach's half, the march through the slices
    // gives what a sum in steps of a centimetre gives, though a slice at 40 m is metres deep and the light falls with the square of the
    // distance. So for a torch in the player's own hand, with and without the glow's fade before the eye. A ray through the light itself gives a number, the brightest one.
    [Theory]
    [InlineData(6, 0.05, 0)]
    [InlineData(20, 0.3, 4)]
    [InlineData(40, 0.3, 4)]
    [InlineData(0.6, 0.1, 0)]
    [InlineData(0.6, 0.1, 4)]
    public void Glow_AroundALight_MeetsTheFineSum(double ahead, double radius, double near)
    {
        const double Reach = 40;
        var mist = new MistLayer(0.008, 30, 0, LocalLightsNear: near);
        var last = MistMath.Glow(mist, 0, ahead, 0, Reach, radius, 0.012, 128);
        foreach (var beside in new[] { 0.5, 1, 3, 10 })
        {
            var glow = MistMath.Glow(mist, 0, ahead, beside, Reach, radius, 0.012, 128);
            Assert.Equal(1, glow / FineGlow(mist.Scattering, ahead, beside, Reach, MistMath.Far, near), 0.05);
            Assert.True(glow < last, $"{beside} m beside the light the mist glows by {glow}, nearer to it by {last}.");
            last = glow;
        }
    }

    // What even mist scatters towards the eye from a light of one candela, in cd/m², on a ray that passes it `beside` metres off `ahead`
    // metres away and ends at `end`, coming in over the first `near` metres; none of it from the air less than `shaded` metres before and behind the point nearest to the light.
    internal static double FineGlow(double scattering, double ahead, double beside, double reach, double end, double near, double shaded = 0)
    {
        const double Step = 0.01;
        var sum = 0.0;
        for (var way = Step / 2; way < end; way += Step)
        {
            var along = way - ahead;
            var square = (beside * beside) + (along * along);
            var window = Math.Max(1 - (square * square / Math.Pow(reach, 4)), 0);
            var comesIn = near > 0 ? Math.Min(way / near, 1) : 1;
            sum += Math.Abs(along) < shaded ? 0 : comesIn * comesIn * (3 - (2 * comesIn)) * scattering * Math.Exp(-scattering * way) * MistMath.Phase(-along / Math.Sqrt(square)) * window * window / square * Step;
        }

        return sum;
    }

    // The mist passes on all the light it scatters: its phase function sums to 1 over the sphere, brightest towards the sun.
    [Fact]
    public void Phase_OverTheSphere_KeepsAllLight()
    {
        const int Steps = 20_000;
        var sum = 0.0;
        for (var i = 0; i < Steps; i++)
        {
            sum += MistMath.Phase(-1 + ((i + 0.5) * 2 / Steps)) * 2 * Math.PI * 2 / Steps;
        }

        Assert.Equal(1, sum, 4);
        Assert.True(MistMath.Phase(1) > 10 * MistMath.Phase(0));
    }
}
