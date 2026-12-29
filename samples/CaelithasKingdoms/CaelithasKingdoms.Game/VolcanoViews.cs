using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// Where to stand and which way to look.
internal readonly record struct Landing(double3 Direction, double3 Heading);

// Where a steep volcano stands free before one: some way off on lower ground, with nothing in front of it and the light from the side. By
// fixed rules on the body's map, which says in which cells one stands, and on its ground, which says where in them. Some hundred
// milliseconds, so not in a Frame.
internal static class VolcanoViews
{
    // From the middle, in metres of a body like Earth: near enough to fill a part of the picture, far enough to see the foot.
    public const double Away = 12_000;

    private const string Layer = "steep";
    private const double Earth = 6_371_000;

    // Summits looked at, the highest over their land first, and directions around each.
    private const int MostSummits = 60;
    private const int Directions = 24;

    // Looks within a cell of the map, for its highest place.
    private const int Looks = 64;

    // So high is a volcano worth the way, in metres on Earth.
    private const double Least = 1_000;

    // light: how good a place is for looking that way, 0 for not at all.
    public static bool TryFind(BodyMap map, ISurface ground, Func<double3, double3, double> light, out Landing landing)
    {
        landing = default;
        if (map.Layers.FirstOrDefault(one => one.Name == Layer) is not BodyLayer<int> layer)
        {
            return false;
        }

        var size = Math.Min(1, ground.Radius / Earth);
        var away = Away * size / ground.Radius;
        var best = 0.0;
        foreach (var (summit, top) in Summits(map.Grid, layer, ground, light, away, Least * size))
        {
            for (var turn = 0; turn < Directions; turn++)
            {
                var place = Around(summit, away, turn * Math.Tau / Directions);
                var heading = Unit(summit - (place * double3.Dot(summit, place)));
                var (here, lit) = (Height(ground, place), light(place, heading));
                if (lit <= 0 || here < 2)
                {
                    continue;
                }

                // How steeply the view goes up to the summit, less what stands before it.
                var hidden = 0.0;
                for (var part = 0.01; part < 0.7; part *= 1.3)
                {
                    hidden = Math.Max(hidden, (Height(ground, Unit(place + (heading * (part * away)))) - here - 2) / (part * away * ground.Radius));
                }

                var good = (((top - here) / (away * ground.Radius)) - (0.8 * hidden)) * lit;
                if (good > best)
                {
                    (best, landing) = (good, new Landing(place, heading));
                }
            }
        }

        return best > 0;
    }

    private static List<(double3 Summit, double Height)> Summits(BodyGrid grid, BodyLayer<int> layer, ISurface ground, Func<double3, double3, double> light, double away, double least)
    {
        var highest = new Dictionary<int, (double3 Place, double Height)>();
        for (var cell = 0; cell < grid.Count; cell++)
        {
            var middle = grid.Direction(cell);
            if (layer[cell] == 0 || light(middle, Around(middle, 1, 0) - middle) <= 0)
            {
                continue;
            }

            // Evenly over a disc as wide as the cell's diagonal, which turns by the golden angle.
            for (var look = 0; look < Looks; look++)
            {
                var place = Around(middle, 1.2 / grid.Size * Math.Sqrt((look + 0.5) / Looks), look * 2.399963);
                var height = Height(ground, place);
                if (!highest.TryGetValue(layer[cell], out var known) || height > known.Height)
                {
                    highest[layer[cell]] = (place, height);
                }
            }
        }

        var summits = new List<(double3 Summit, double Height, double Over, int Number)>();
        foreach (var (number, found) in highest)
        {
            // Uphill, in ever smaller steps.
            var (place, height) = found;
            for (var step = away / 5; step > away / 300; step /= 2)
            {
                for (var turn = 0; turn < 8; turn++)
                {
                    var next = Around(place, step, turn * Math.Tau / 8);
                    var there = Height(ground, next);
                    (place, height) = there > height ? (next, there) : (place, height);
                }
            }

            var foot = 0.0;
            for (var turn = 0; turn < 8; turn++)
            {
                foot += Height(ground, Around(place, away, turn * Math.Tau / 8)) / 8;
            }

            if (height - foot > least)
            {
                summits.Add((place, height, height - foot, number));
            }
        }

        return [.. summits.OrderByDescending(summit => summit.Over).ThenBy(summit => summit.Number).Take(MostSummits).Select(summit => (summit.Summit, summit.Height))];
    }

    private static double Height(ISurface ground, double3 place) => Math.Max(ground.Sample(place).Height, 0);

    private static double3 Around(double3 middle, double away, double angle)
    {
        var east = Unit(double3.Cross(Math.Abs(middle.Z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0), middle));
        return Unit(middle + (((east * Math.Cos(angle)) + (double3.Cross(middle, east) * Math.Sin(angle))) * away));
    }

    private static double3 Unit(double3 v) => v / v.Length();
}
