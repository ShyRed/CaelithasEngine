using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// What somebody lands on.
internal enum LandingGround
{
    Shore,
    Land,

    // Before a mountain front.
    Front,
    Sea,
}

// Where the player lands on another world, and which way they look.
internal readonly record struct Landing(double3 Direction, double3 Heading, LandingGround Ground);

// Finds it on a body's map by fixed rules, always where it is day: with the sun 15 to 60 degrees up, as near to 35 as there
// is. First a shore with open water beside it, then the lowest flat land, then the shallowest sea, on whose surface the player
// stands until something floats. Where the planet asks for mountains or a volcano, low land before one comes first. Some tens of
// milliseconds, so not in a Frame. A stand-in until a later slice chooses good places (docs/plans/worlds-sessions-runtime.md, W2f).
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

    // How far from straight out to sea the player looks on a shore: at the usual field of view half of the picture is sea then, and
    // the other half the coast.
    private const double AlongShore = 55 * Degree;

    // Mountain fronts looked at more closely, those that rise steepest on the map first.
    private const int MostFronts = 200;

    // On a body with a sea the player stands no higher than this before a front, in metres: below the snow, and under a blue sky.
    private const double LowLand = 1_200;

    public static bool IsDay(double3 place, double3 sun) => Math.Asin(Math.Clamp(double3.Dot(place, sun), -1, 1)) is >= LowestSun and <= HighestSun;

    // Whether a place found before still will do. A little wider, so that one found at the edge doesn't fall out again while the
    // picture goes dark.
    public static bool IsStillDay(double3 place, double3 sun) => Math.Asin(Math.Clamp(double3.Dot(place, sun), -1, 1)) is >= LowestSun - Leeway and <= HighestSun + Leeway;

    // sun: the direction to it from the body's centre, in the body's axes.
    public static Landing Find(BodyMap map, ISurface ground, double3 sun, LandingHint hint = LandingHint.None)
    {
        var grid = map.Grid;
        var height = map.Layer<float>("height");
        if (hint == LandingHint.Mountains && TryFront(grid, height, ground, sun, out var front))
        {
            return front;
        }

        // With the light from the side, as from behind the volcano it would be dark.
        if (hint == LandingHint.Volcano
            && VolcanoViews.TryFind(map, ground, (place, heading) => IsDay(place, sun) ? 1 - (0.8 * Math.Abs(double3.Dot(Unit(heading), sun))) : 0, out var volcano))
        {
            return volcano;
        }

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
                    landing = new Landing(shore, Along(ground, shore, down), LandingGround.Shore);
                    return true;
                }
            }

            double Above(double part) => ground.Sample(Unit(from + (way * part))).Height - Beach;
        }

        return false;
    }

    // From straight out to sea towards the side with more and higher land in view.
    private static double3 Along(ISurface ground, double3 shore, double3 down)
    {
        var (best, most) = (down, double.NegativeInfinity);
        foreach (var side in (ReadOnlySpan<int>)[-1, 1])
        {
            var land = 0.0;
            foreach (var turn in (ReadOnlySpan<double>)[35 * Degree, 55 * Degree, 75 * Degree])
            {
                land += Math.Max(0, Skyline(ground, shore, Turned(shore, down, side * turn), Beach, from: 500));
            }

            if (land > most)
            {
                (best, most) = (Turned(shore, down, side * AlongShore), land);
            }
        }

        return best;
    }

    // Low land before a steep mountain front, rather not with the sun behind the mountains: by the map first, then on the ground, where the
    // player stands as near to it as the front looks highest.
    private static bool TryFront(BodyGrid grid, BodyLayer<float> height, ISurface ground, double3 sun, out Landing landing)
    {
        var low = new List<float>();
        for (var cell = 0; cell < grid.Count; cell++)
        {
            if (IsDay(grid.Direction(cell), sun) && IsLand(cell))
            {
                low.Add(height[cell]);
            }
        }

        landing = default;
        if (low.Count == 0)
        {
            return false;
        }

        low.Sort();
        var middle = HasSea(ground) ? LowLand : low[low.Count / 3];
        var fronts = new List<(double Rise, int Foot, int Top)>();
        for (var cell = 0; cell < grid.Count; cell++)
        {
            if (!IsLand(cell) || height[cell] > middle || !IsDay(grid.Direction(cell), sun))
            {
                continue;
            }

            var (steepest, top) = (0.0, -1);
            for (var slot = 0; slot < 4; slot++)
            {
                var ahead = cell;
                for (var steps = 0; steps < 2; steps++)
                {
                    ahead = grid.Neighbour(ahead, slot);
                    var metres = (grid.Direction(ahead) - grid.Direction(cell)).Length() * ground.Radius;
                    var rise = (height[ahead] - height[cell]) / metres;
                    (steepest, top) = rise > steepest ? (rise, ahead) : (steepest, top);
                }
            }

            if (top >= 0)
            {
                fronts.Add((steepest, cell, top));
            }
        }

        fronts.Sort((a, b) => a.Rise != b.Rise ? b.Rise.CompareTo(a.Rise) : a.Foot.CompareTo(b.Foot));
        var best = 0.0;
        for (var n = 0; n < Math.Min(fronts.Count, MostFronts); n++)
        {
            var (foot, top) = (grid.Direction(fronts[n].Foot), grid.Direction(fronts[n].Top));
            const int Steps = 32;
            for (var step = 0; step < Steps; step++)
            {
                var place = Unit(foot + ((top - foot) * ((double)step / Steps)));
                var here = ground.Sample(place).Height;
                if ((HasSea(ground) && here is < Beach or > LowLand) || !IsDay(place, sun))
                {
                    continue;
                }

                var heading = Unit(top - (place * double3.Dot(top, place)));
                var near = ground.Sample(Unit(place + (heading * (300 / ground.Radius)))).Height;
                if (Math.Abs(near - here) > 25)
                {
                    // Already on the slope.
                    continue;
                }

                // Mountains and no hill before them that hides them. Less where the sun stands over them, as they are dark then.
                var front = Skyline(ground, place, heading, here, from: 5_000, rise: 1_500);
                if (Skyline(ground, place, heading, here, from: 500, to: 5_000) > 0.4 * front)
                {
                    continue;
                }

                var high = front * (1 - (0.6 * Math.Max(0, double3.Dot(heading, sun))));
                if (high > best)
                {
                    (best, landing) = (high, new Landing(place, heading, LandingGround.Front));
                }
            }
        }

        // Less than some 3 degrees is no mountain front.
        return best > 0.05;

        bool IsLand(int cell) => height[cell] >= 0 || !HasSea(ground);
    }

    // How high the ground that way stands over the horizon at most, as a slope; the planet's own curve counted. Of ground that rises
    // so many metres at least.
    private static double Skyline(ISurface ground, double3 place, double3 heading, double here, double from, double to = 80_000, double rise = double.NegativeInfinity)
    {
        var highest = double.NegativeInfinity;
        for (var metres = from; metres <= Math.Min(to, 0.3 * ground.Radius); metres *= 1.4)
        {
            var above = Math.Max(0, ground.Sample(Unit(place + (heading * (metres / ground.Radius)))).Height) - here;
            if (above >= rise)
            {
                highest = Math.Max(highest, (above / metres) - (metres / (2 * ground.Radius)));
            }
        }

        return highest;
    }

    // A heading turned about the way up.
    private static double3 Turned(double3 up, double3 heading, double angle) => (heading * Math.Cos(angle)) + (double3.Cross(up, heading) * Math.Sin(angle));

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
