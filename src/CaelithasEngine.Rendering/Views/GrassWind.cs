using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Views;

// The CPU mirror of grass.slang's travelling gusts: a periodic value noise over GrassWind.Period cells, its offset moved
// downwind by the wind's speed times Speed, integrated in double and wrapped to the period, so neither the wind clock's
// wrap nor a change of speed makes it jump. docs/research/nature-grass-blades.md, section 4, gives the reasons.
internal static class GrassWind
{
    // Metres a cell; cells a period; the gusts' speed over the wind's.
    public const double Cell = 6;
    public const double Period = 64;
    public const double Speed = 1.5;

    // The clock's step from last to now, seconds: the wind clock wraps at FoliageWind.Period, so a step back is a wrap.
    public static double Step(double last, double now)
    {
        if (double.IsNaN(last))
        {
            return 0;
        }

        var step = now - last;
        return step < 0 ? step + FoliageWind.Period : step;
    }

    // The offset, in cells, after a step at a wind speed in m/s, wrapped to [0, Period).
    public static double Advance(double offset, double speed, double step)
    {
        if (!double.IsFinite(speed) || !double.IsFinite(step))
        {
            return offset;
        }

        var moved = (offset + (speed * Speed * step / Cell)) % Period;
        return moved < 0 ? moved + Period : moved;
    }

    // The gust at a point of the field, in cells: from 0 to 1, periodic in Period. grass.slang's gustNoise.
    public static float Gust(float2 p)
    {
        var sum = 0f;
        var weight = 0f;
        var scale = 1f;
        var amplitude = 1f;
        for (var octave = 0u; octave < 2; octave++)
        {
            var q = p * scale;
            var i = new float2(MathF.Floor(q.X), MathF.Floor(q.Y));
            var f = q - i;
            var s = new float2(f.X * f.X * (3 - (2 * f.X)), f.Y * f.Y * (3 - (2 * f.Y)));
            var period = 64u * (uint)scale;
            var ax = (uint)((int)i.X & (int)(period - 1));
            var ay = (uint)((int)i.Y & (int)(period - 1));
            var bx = (ax + 1) & (period - 1);
            var by = (ay + 1) & (period - 1);
            var h00 = Unit(BladePlacement.Hash(BladePlacement.Hash(ax, ay), octave));
            var h10 = Unit(BladePlacement.Hash(BladePlacement.Hash(bx, ay), octave));
            var h01 = Unit(BladePlacement.Hash(BladePlacement.Hash(ax, by), octave));
            var h11 = Unit(BladePlacement.Hash(BladePlacement.Hash(bx, by), octave));
            var top = h00 + ((h10 - h00) * s.X);
            var bottom = h01 + ((h11 - h01) * s.X);
            sum += amplitude * (top + ((bottom - top) * s.Y));
            weight += amplitude;
            scale *= 2;
            amplitude *= 0.5f;
        }

        return sum / weight;
    }

    // The gusts' factor on the mean wind where the field has this gust: 1 +- gusts, as FoliageWind.Gust has it for a tree.
    public static float Factor(float gusts, float gust) => 1 + (gusts * ((2 * gust) - 1));

    private static float Unit(uint h) => (h >> 8) * (1f / 16777216);
}

// How far the gusts have gone downwind, in cells: this Frame and the last. Every reader of the field takes it from here, so that what hangs
// in the wind (Renderer.WindAt) and the grass below it feel one gust. Moved on once a Frame by the Views pass.
internal sealed class GustDrift
{
    private double _lastSeconds = double.NaN;

    public double Offset { get; private set; }

    public double LastOffset { get; private set; }

    // Integrated, so a change of speed never makes the field jump, and wrapped in double, so it never loses cells.
    public void Advance(double speed, double windSeconds)
    {
        var step = GrassWind.Step(_lastSeconds, windSeconds);
        _lastSeconds = windSeconds;
        LastOffset = Offset;
        Offset = GrassWind.Advance(Offset, speed, step);
    }
}
