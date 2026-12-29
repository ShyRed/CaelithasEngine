using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Effects;

/// <summary>How a light or a flame wavers: a pure function of a Seed and the clock, so whatever asks the same gets the same beat.</summary>
/// <remarks>
/// <para>
/// Its depth, from the darkest to the brightest, is held at <see cref="MaxDepth"/> for every game. More than three flashes a second
/// that change a tenth of the screen's white over a quarter of the central view can cause seizures (WCAG 2.3.1), a torch flickers
/// faster than that, and the Anime look turns a tenth of the light into almost a tenth of the screen's white.
/// </para>
/// <para>
/// It also moves the light a little, which makes shadows dance: by <see cref="MaxShift"/> at most, as a light that goes farther
/// counts as carried and has its shadow maps drawn anew.
/// </para>
/// </remarks>
/// <param name="Rate">Beats a second: 1.5 over the root of a fire's width in metres.</param>
/// <param name="Depth">How much its brightness changes, 0 to <see cref="MaxDepth"/>.</param>
/// <param name="Shift">How far the light moves about its place, in metres, 0 to <see cref="MaxShift"/>.</param>
/// <example>
/// <code>
/// var beat = Flicker.Fire(width: 0.5);
/// float brightness = 150 * beat.At(seed, seconds);
/// </code>
/// </example>
[VisualOutput]
public readonly record struct Flicker(float Rate, float Depth, float Shift)
{
    /// <summary>The deepest a flicker goes, from its darkest to its brightest, as a share of its mean.</summary>
    public const float MaxDepth = 0.1f;

    /// <summary>The farthest a flicker moves a light from its place, in metres.</summary>
    public const float MaxShift = 0.02f;

    /// <summary>No flicker: steady.</summary>
    public static Flicker None => default;

    /// <summary>A candle in a room: slow and hardly to be seen.</summary>
    public static Flicker Calm => new(1.2f, 0.03f, 0.001f);

    /// <summary>An open fire of this width in metres: a torch of 0.1 m beats 4.7 times a second, a campfire of 0.5 m twice.</summary>
    public static Flicker Fire(double width) => new((float)(1.5 / Math.Sqrt(Math.Max(width, 0.01))), MaxDepth, (float)Math.Min(0.04 * width, MaxShift));

    /// <summary>The brightness now, about 1.</summary>
    public float At(Seed seed, double seconds) =>
        1 + (0.5f * Math.Clamp(Depth, 0, MaxDepth) * Wave(seed, seconds, 0));

    /// <summary>How far the light is from its place now, in metres.</summary>
    public Vector3 ShiftAt(Seed seed, double seconds)
    {
        // Each axis within 1/√3, so the whole within Shift.
        var reach = Math.Clamp(Shift, 0, MaxShift) * 0.577f;
        return new Vector3(Wave(seed, seconds, 1), Wave(seed, seconds, 2), Wave(seed, seconds, 3)) * reach;
    }

    // Three waves whose rates share no beat, -1 to 1.
    private float Wave(Seed seed, double seconds, ulong which)
    {
        var own = seed.At(which);
        return (0.5f * Sine(own.At(0), seconds * Rate)) + (0.3f * Sine(own.At(1), seconds * Rate * 1.618)) + (0.2f * Sine(own.At(2), seconds * Rate * 0.414));

        // Whole turns go in double, so it stays as smooth after a year as in the first second.
        static float Sine(Seed phase, double turns) => MathF.Sin(2 * MathF.PI * (float)((turns + phase.ToUnitDouble()) % 1));
    }
}
