using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// What somebody lands on.
internal enum LandingGround
{
    Shore,
    Land,
    Sea,
}

// Where the player lands on another world, and which way they look.
internal readonly record struct Landing(double3 Direction, double3 Heading, LandingGround Ground);

// Finds it on a body's map by fixed rules, always where it is day: with the sun 15 to 60 degrees up, as near to 35 as there
// is. First a shore with open water ahead, then the lowest flat land, then the shallowest sea, on whose surface the player
// stands until something floats. Some tens of milliseconds, so not in a Frame. A stand-in until a later slice chooses good
// places (docs/plans/worlds-sessions-runtime.md, W2f).
internal static class LandingSearch
{
    private const double Degree = Math.PI / 180;
    private const double LowestSun = 15 * Degree;
    private const double HighestSun = 60 * Degree;
    private const double BestSun = 35 * Degree;
    private const double Leeway = 5 * Degree;

    // Metres above the sea on the shore, so the eye stands on dry ground.
    private const double Beach = 2;

    // Shores looked at, those with the best sun first.
    private const int MostShores = 400;

    public static bool IsDay(double3 place, double3 sun) => Math.Asin(Math.Clamp(double3.Dot(place, sun), -1, 1)) is >= LowestSun and <= HighestSun;

    // Whether a place found before still will do. A little wider, so that one found at the edge doesn't fall out again while the
    // picture goes dark.
    public static bool IsStillDay(double3 place, double3 sun) => Math.Asin(Math.Clamp(double3.Dot(place, sun), -1, 1)) is >= LowestSun - Leeway and <= HighestSun + Leeway;

    // sun: the direction to it from the body's centre, in the body's axes.
    public static Landing Find(BodyMap map, ISurface ground, double3 sun)
    {
        var grid = map.Grid;
        var height = map.Layer<float>("height");
        var shores = new List<(double Off, int Cell)>();
        var (land, flattest) = (-1, double.PositiveInfinity);
        var (sea, shallowest) = (-1, double.PositiveInfinity);
        for (var cell = 0; cell < grid.Count; cell++)
        {
            if (!IsDay(grid.Direction(cell), sun))
            {
                continue;
            }

            var here = (double)height[cell];
            if (here < 0 && HasSea(ground))
            {
                if (-here < shallowest)
                {
                    (sea, shallowest) = (cell, -here);
                }

                continue;
            }

            var (steepest, isShore) = (0.0, false);
            for (var slot = 0; slot < 4; slot++)
            {
                var near = height[grid.Neighbour(cell, slot)];
                steepest = Math.Max(steepest, Math.Abs(near - here));
                isShore |= near < 0 && HasSea(ground);
            }

            if (isShore)
            {
                shores.Add((Math.Abs(Math.Asin(double3.Dot(grid.Direction(cell), sun)) - BestSun), cell));
            }

            // By the slope and, less, by the height: a plain, but no high one.
            var rough = steepest + (0.1 * Math.Abs(here));
            if (rough < flattest)
            {
                (land, flattest) = (cell, rough);
            }
        }

        shores.Sort((a, b) => a.Off != b.Off ? a.Off.CompareTo(b.Off) : a.Cell.CompareTo(b.Cell));
        for (var n = 0; n < Math.Min(shores.Count, MostShores); n++)
        {
            if (TryShore(grid, height, ground, shores[n].Cell, out var shore))
            {
                return shore;
            }
        }

        var place = grid.Direction(land >= 0 ? land : sea);

        // Across the sun, so that the light comes from the side.
        return new Landing(place, Unit(double3.Cross(place, sun)), land >= 0 ? LandingGround.Land : LandingGround.Sea);
    }

    public static bool HasSea(ISurface ground) => double.IsFinite(ground.LiquidBounds(new NodeId(0, 0, 0, 0)).Max);

    private static bool TryShore(BodyGrid grid, BodyLayer<float> height, ISurface ground, int cell, out Landing landing)
    {
        landing = default;
        var from = grid.Direction(cell);
        for (var slot = 0; slot < 4; slot++)
        {
            var next = grid.Neighbour(cell, slot);
            if (height[next] >= 0)
            {
                continue;
            }

            // From the land cell past the sea cell; the noise moves the shore, so it lies somewhere on the way or not at all.
            var way = (grid.Direction(next) - from) * 2;
            const int Steps = 100;
            for (var step = 1; step <= Steps; step++)
            {
                var (dry, wet) = ((step - 1.0) / Steps, (double)step / Steps);
                if (!(Above(dry) >= 0 && Above(wet) < 0))
                {
                    continue;
                }

                for (var halving = 0; halving < 40; halving++)
                {
                    var middle = (dry + wet) / 2;
                    (dry, wet) = Above(middle) >= 0 ? (middle, wet) : (dry, middle);
                }

                // Down the slope is out to sea.
                var shore = Unit(from + (way * dry));
                var normal = ground.Sample(shore).Normal;
                var down = Unit(normal - (shore * double3.Dot(normal, shore)));
                if (IsOpen(ground, shore, down))
                {
                    landing = new Landing(shore, down, LandingGround.Shore);
                    return true;
                }
            }

            double Above(double part) => ground.Sample(Unit(from + (way * part))).Height - Beach;
        }

        return false;
    }

    // Water ahead for 30 km, or for a twentieth of a small body's way round.
    private static bool IsOpen(ISurface ground, double3 shore, double3 ahead)
    {
        var far = Math.Min(30_000, 0.3 * ground.Radius);
        foreach (var part in (ReadOnlySpan<double>)[0.03, 0.1, 0.33, 0.67, 1])
        {
            if (ground.Sample(Unit(shore + (ahead * (part * far / ground.Radius)))).Height >= 0)
            {
                return false;
            }
        }

        return true;
    }

    private static double3 Unit(double3 v) => v / v.Length();
}
