namespace CaelithasEngine.Rendering.Atmospheres;

// mist.slang's maths on the CPU, which the tests drive: how its slices grow, how the mist's light spreads, how much of it a
// way through the layer holds, and the march through the slices. A change here changes it there.
internal static class MistMath
{
    // The grid's reach in metres and its slices' growth.
    public const double Far = 200;
    public const double Curve = 4;

    // Henyey and Greenstein's forward and backward lobes, and the backward one's share.
    private const double Forward = 0.7;
    private const double Backward = -0.2;
    private const double BackwardShare = 0.35;

    // Where slice `slice` of `slices` begins, in metres of view depth.
    public static double SliceDepth(double slice, int slices) => Far * (Math.Exp(Curve * slice / slices) - 1) / (Math.Exp(Curve) - 1);

    // The share of the light, per steradian, that the mist throws by an angle of this cosine off its way.
    public static double Phase(double cosTheta) => ((1 - BackwardShare) * Lobe(Forward, cosTheta)) + (BackwardShare * Lobe(Backward, cosTheta));

    // The scattering a metre at a height above the layer's base.
    public static double Density(in MistLayer mist, double height) => mist.Scattering * Math.Exp(-Math.Max(height, 0) / mist.Depth);

    // The optical depth of a way of this length from a height above the base that climbs `climb` a metre, in closed form.
    public static double OpticalDepth(in MistLayer mist, double height, double climb, double way)
    {
        var steep = Math.Max(Math.Abs(climb), 1e-5);
        var low = Math.Min(height, height + (climb * way));
        var high = low + (steep * way);
        var below = Math.Max(Math.Min(high, 0) - low, 0);
        var above = mist.Depth * (Math.Exp(-Math.Max(low, 0) / mist.Depth) - Math.Exp(-Math.Max(high, 0) / mist.Depth));
        return mist.Scattering * (below + Math.Max(above, 0)) / steep;
    }

    // The march out to the grid's reach along a ray straight ahead, in light of 1 from everywhere: the light gathered and the
    // transmittance left.
    public static (double Light, double Through) March(in MistLayer mist, double height, double climb, int slices)
    {
        var (light, through) = (0.0, 1.0);
        for (var k = 0; k < slices; k++)
        {
            var (start, end) = (SliceDepth(k, slices), SliceDepth(k + 1, slices));
            var extinction = Density(mist, height + (climb * SliceDepth(k + 0.5, slices)));
            var passes = Math.Exp(-extinction * (end - start));
            light += through * (1 - passes);
            through *= passes;
        }

        return (light, through);
    }

    private static double Lobe(double g, double cosTheta)
    {
        var d = 1 + (g * g) - (2 * g * cosTheta);
        return (1 - (g * g)) / (4 * Math.PI * d * Math.Sqrt(d));
    }
}
