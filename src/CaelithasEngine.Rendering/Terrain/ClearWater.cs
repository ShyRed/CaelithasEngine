using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering;

/// <summary>Whether one sees into a terrain's liquid, and how (<see cref="RenderingSettings.ClearWater"/>): its bed and what stands in it, fading with depth by
/// the <see cref="LiquidKind"/>'s own values. docs/design/clear-water.md gives the reasons and the costs.</summary>
/// <remarks>Only by the Photoreal Shading Preset and without MSAA; otherwise, and where a View has no liquid one could see into, it draws as with <see cref="Off"/>.</remarks>
public enum ClearWater
{
    /// <summary>The liquid is opaque: its floor is a colour worked out from the depth.</summary>
    Off,

    /// <summary>The liquid is blended over what lies behind it, which shows straight: no copy of the picture. For a GPU with little memory bandwidth.</summary>
    /// <remarks>It needs <see cref="DeviceFeatures.DualSourceBlend"/>, which <c>game.Rendering.Gpu.Info.Features</c> has where the GPU offers it, as nearly all do. Without it the liquid is opaque, as with <see cref="Off"/>.</remarks>
    Blended,

    /// <summary>What lies behind shows bent by the ripples, read from a copy of the View's colour and depth.</summary>
    Bent,
}

// What a View's terrains go by while one sees into their liquid. Reach: metres from the eye past which nothing of what lies behind shows, and no bed is
// drawn for it. Flattest, Steepest: the sines of the eye's angle to the level between which it comes: flatter, the reflection wins, a bent ray can't be followed,
// and a straight one meets a bed far from the one under the surface (Blended, which goes by that one's depth).
internal readonly record struct ClearWaterRules(double Reach, float Flattest, float Steepest)
{
    // How near in metres a drowned Node's bed is drawn however deep it lies, 0 for never: blended, a straight ray through shallow liquid may go on to it, and nothing else would
    // be there. Bent, the copy says so, and the reckoned floor stands in.
    public double AllBedsWithin { get; init; }

    // How near in metres any liquid lets a View see into it, however deep: what swims or stands there shows by its own depth. Farther off only liquid with a bed one sees does, and
    // blended everywhere, as all that is in it fades by the bed's depth: 0.
    public double AnyWithin { get; init; }

    // How far above the level an eye still meets it with its near plane, in metres: the liquid is cut open there, and all ground under it shows.
    public double Cut { get; init; }

    // The share of the image at which it counts as gone.
    public const double Least = 0.02;

    public bool IsOn => Reach > 0;

    public static ClearWaterRules Of(ClearWater water) => water switch
    {
        ClearWater.Blended => new(150, 0.12f, 0.30f) { AllBedsWithin = 200 },
        ClearWater.Bent => new(1_500, 0.04f, 0.10f) { AnyWithin = 200 },
        _ => default,
    };

    // How deep in metres a liquid's bed still shows, looked at from straight above: where the image's share of luminance, one way down by what is lost and one way up by
    // what is lost or scattered aside (water.slang), has fallen to Least. Channels fade apart, so by halving; to a centimetre.
    public static double SightDepth(LiquidKind kind)
    {
        var (absorption, backscatter) = (kind.Absorption, kind.Backscatter);
        var (shallow, deep) = (0.0, MostDepth);
        while (deep - shallow > 0.01)
        {
            var middle = (shallow + deep) / 2;
            var left = (0.2126 * Left(absorption.X, backscatter.X, middle)) + (0.7152 * Left(absorption.Y, backscatter.Y, middle)) + (0.0722 * Left(absorption.Z, backscatter.Z, middle));
            (shallow, deep) = left > Least ? (middle, deep) : (shallow, middle);
        }

        return deep;

        double Left(double a, double b, double depth) => Math.Exp(-((1.18 * (a + b)) + a + (b / kind.BackscatterShare)) * depth);
    }

    // No liquid shows a bed deeper than this: the clearest sea's disc goes at some 80 m.
    private const double MostDepth = 100;
}
