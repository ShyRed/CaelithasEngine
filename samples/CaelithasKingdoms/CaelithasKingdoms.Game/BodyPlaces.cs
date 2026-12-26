using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// Where a --body run's camera stops are: found on the body's map by fixed rules, so that any Seed has them and nobody picks
// a pretty place. All lie within 50 degrees of the equator, where the sun rises every day. Up is +Z, as for HomeSky.
internal sealed class BodyPlaces(BodyMap map, ISurface ground)
{
    private const double MostSine = 0.766;

    // Metres above the sea on the shore, so the eye stands on dry ground.
    private const double Beach = 2;

    private readonly BodyGrid _grid = map.Grid;
    private readonly BodyLayer<float> _height = map.Layer<float>("height");
    private readonly BodyLayer<float> _uplift = map.Layer<float>("uplift");

    // The place of a stop, and which way it faces there.
    public (double3 Direction, double3 Heading) Find(in CameraStop stop, double3 near) => stop.Name switch
    {
        "inland" => Inland(),
        "belt" => Belt(),
        _ => Coast(near),
    };

    // The shore nearest to a direction that has open water for 30 km ahead.
    private (double3 Direction, double3 Heading) Coast(double3 near)
    {
        var cells = new List<int>();
        for (var cell = 0; cell < _grid.Count; cell++)
        {
            if (IsLand(cell) && SeaBeside(cell) >= 0)
            {
                cells.Add(cell);
            }
        }

        cells.Sort((a, b) =>
        {
            var order = double3.Dot(_grid.Direction(b), near).CompareTo(double3.Dot(_grid.Direction(a), near));
            return order != 0 ? order : a.CompareTo(b);
        });
        foreach (var cell in cells)
        {
            // From the land cell past the sea cell; the noise moves the shore, so it lies somewhere on the way or not at all.
            var from = _grid.Direction(cell);
            var way = (_grid.Direction(SeaBeside(cell)) - from) * 2;
            const int Steps = 400;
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
                if (IsOpen(shore, down))
                {
                    return (shore, down);
                }
            }

            double Above(double part) => ground.Sample(Unit(from + (way * part))).Height - Beach;
        }

        throw new InvalidOperationException("This body has no shore with open water between 50 degrees north and south: pick another Seed.");
    }

    private bool IsOpen(double3 shore, double3 ahead)
    {
        foreach (var metres in (ReadOnlySpan<double>)[1_000, 3_000, 10_000, 20_000, 30_000])
        {
            if (ground.Sample(Unit(shore + (ahead * (metres / ground.Radius)))).Height >= 0)
            {
                return false;
            }
        }

        return true;
    }

    // The low land farthest from the sea, looking west, with the morning sun behind.
    private (double3 Direction, double3 Heading) Inland()
    {
        var away = new int[_grid.Count];
        var queue = new Queue<int>();
        for (var cell = 0; cell < away.Length; cell++)
        {
            away[cell] = _height[cell] < 0 ? 0 : -1;
            if (away[cell] == 0)
            {
                queue.Enqueue(cell);
            }
        }

        while (queue.TryDequeue(out var cell))
        {
            for (var slot = 0; slot < 4; slot++)
            {
                var next = _grid.Neighbour(cell, slot);
                if (away[next] < 0)
                {
                    away[next] = away[cell] + 1;
                    queue.Enqueue(next);
                }
            }
        }

        var best = -1;
        for (var cell = 0; cell < away.Length; cell++)
        {
            if (IsLand(cell) && _uplift[cell] < 100 && (best < 0 || away[cell] > away[best]) && ground.Sample(_grid.Direction(cell)).Height > Beach)
            {
                best = cell;
            }
        }

        var place = best >= 0 ? _grid.Direction(best) : throw new InvalidOperationException("This body has no low land between 50 degrees north and south: pick another Seed.");
        return (place, East(place) * -1);
    }

    // Low land before the steepest mountain front: where the ground one or two cells on stands highest over the horizon.
    private (double3 Direction, double3 Heading) Belt()
    {
        var (best, top, steepest) = (-1, -1, 0.0);
        for (var cell = 0; cell < _grid.Count; cell++)
        {
            // By the finished ground: at a steep front it lies hundreds of metres from the cell's own height.
            var place = _grid.Direction(cell);
            var height = IsLand(cell) ? ground.Sample(place).Height : 0;
            if (height is < 100 or > 1_500)
            {
                continue;
            }

            for (var slot = 0; slot < 4; slot++)
            {
                var ahead = cell;
                for (var steps = 0; steps < 2; steps++)
                {
                    ahead = _grid.Neighbour(ahead, slot);
                    var metres = (_grid.Direction(ahead) - place).Length() * ground.Radius;
                    var rise = ((ground.Sample(_grid.Direction(ahead)).Height - height) / metres) - (metres / (2 * ground.Radius));
                    if (rise > steepest)
                    {
                        (best, top, steepest) = (cell, ahead, rise);
                    }
                }
            }
        }

        if (best < 0)
        {
            throw new InvalidOperationException("This body has no mountains beside low land between 50 degrees north and south: pick another Seed.");
        }

        var (foot, peak) = (_grid.Direction(best), _grid.Direction(top));
        return (foot, Unit(peak - (foot * double3.Dot(peak, foot))));
    }

    private bool IsLand(int cell) => _height[cell] >= 0 && Math.Abs(_grid.Direction(cell).Z) <= MostSine;

    private int SeaBeside(int cell)
    {
        for (var slot = 0; slot < 4; slot++)
        {
            var next = _grid.Neighbour(cell, slot);
            if (_height[next] < 0)
            {
                return next;
            }
        }

        return -1;
    }

    private static double3 East(double3 up) => Unit(new double3(-up.Y, up.X, 0));

    private static double3 Unit(double3 v) => v / v.Length();
}
