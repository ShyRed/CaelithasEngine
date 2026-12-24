using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Noise;

namespace WBakeCost;

/// <summary>Draws ground from orbit and from the ground, for people to judge. Not the game: heights, a plain height
/// colour and the stops' sun, and the same small noise in every picture.</summary>
internal sealed class Pictures
{
    private const int Wide = 1920, High = 1080;
    private const double Across = 906_000; // what the orbit stop sees
    private const double SunSine = 0.4694715627858908, SunCosine = 0.882947592858927;

    private readonly CoarseMap _map;
    private readonly Lattice _fine;
    private readonly Plates _plates;
    private readonly Crossings _crossings;
    private readonly Team _team;
    private readonly double[] _rough;
    private readonly RegionPlan _plan;
    private double3 _up, _east, _north;
    private double _strength; // how much too steep the bare pictures of a place are shaded; 0 until the first sets it

    private Pictures(CoarseMap map, Lattice fine, Team team, RegionPlan plan)
    {
        _plan = plan;
        (_map, _fine, _team) = (map, fine, team);
        _plates = new Plates(map.Body, fine.N);
        _crossings = new Crossings(map, fine, 100);

        // How steep a coarse cell's surroundings are: small noise follows it, so it is the same whatever the regions.
        _rough = new double[map.Cells];
        for (var c = 0; c < map.Cells; c++)
        {
            double low = map.Height[c], high = low;
            for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
            {
                var n = map.Neighbour[k];
                low = n < 0 ? low : Math.Min(low, map.Height[n]);
                high = n < 0 ? high : Math.Max(high, map.Height[n]);
            }

            _rough[c] = (high - low) / (2 * 10_007_543.0 / map.Lattice.N);
        }
    }

    /// <summary>Everything for the sheets, into a folder.</summary>
    public static int Run(Options o)
    {
        var folder = o.Text("out", "artifacts/region-pictures");
        Directory.CreateDirectory(folder);
        using var team = new Team(8, ThreadPriority.BelowNormal);
        var map = EdgeChecks.Coarse(o, team);
        var fine = new Lattice(map.Lattice.N * o.Whole("ratio", 4));
        var me = new Pictures(map, fine, team, Blended.PlanOf(o, o.Text("way", "B4")));
        var squares = Regions.Squares(map);
        var shapes = new[] { squares, Regions.Watersheds(map, map.Cells / 384, map.Cells / 384 / 4), Regions.Squares(map, shifted: true) };
        var tag = $"s{o.Body.Seed}";
        bool[] rules = [false, true];
        if (me._plan.Blend > 0)
        {
            // Way C is tried on squares and without the coarse-slopes rule.
            shapes = [squares, shapes[2]];
            rules = [false];
        }

        foreach (var what in o.Text("what", "orbit").Split(','))
        {
            switch (what)
            {
                case "orbit":
                    foreach (var (name, corner) in me.Corners(squares, o.Text("edge", "")))
                    {
                        me.Aim(me.CornerAt(corner), 0);
                        // The control with the rule off sets how strongly all six bare pictures of a place are shaded.
                        me._strength = 0;
                        int i = map.Lattice.Column(corner), j = map.Lattice.Row(corner), face = map.Lattice.Face(corner);
                        Console.WriteLine($"{name}: squares {squares.Of[corner]}, {squares.Of[map.Lattice.Cell(face, i - 1, j)]}, {squares.Of[map.Lattice.Cell(face, i, j - 1)]}, {squares.Of[map.Lattice.Cell(face, i - 1, j - 1)]} meet in the middle");
                        foreach (var rule in rules)
                        {
                            foreach (var shape in shapes.Reverse())
                            {
                                var cells = me.Fetch(shape, Across, coarseSlopes: rule);
                                var end = $"{tag}-{name}-{(rule ? "ruled" : "free")}-{shape.Shape}.png";
                                me.Orbit(cells, $"{folder}/orbit-{end}", h => h.Height, true);
                                me.Orbit(cells, $"{folder}/strong-{end}", h => h.Height, false, bare: true);
                            }
                        }
                    }

                    break;
                case "fine":
                    foreach (var (name, corner) in me.Corners(squares, o.Text("edge", "")))
                    {
                        me.Aim(me.CornerAt(corner), 0);
                        var ground = me.Fetch(squares, Across, coarseSlopes: true);
                        me.Orbit(ground, $"{folder}/tier-{tag}-{name}-before.png", h => h.Base, true);
                        me.Orbit(ground, $"{folder}/tier-{tag}-{name}-after-ruled.png", h => h.Height, true);
                        me.Orbit(me.Fetch(squares, Across, coarseSlopes: false), $"{folder}/tier-{tag}-{name}-after-free.png", h => h.Height, true);
                    }

                    break;
                case "dull":
                    me.Dull(o, squares, folder, tag);
                    break;
                case "rivers":
                    // Small rivers near a coast, where drawing them wider than they are makes a difference.
                    me.Aim(me.CornerAt(me.Corners(squares, "").First(c => c.Name == "lowland").Corner), 0);
                    var there = me.Fetch(squares, Across);
                    me.Orbit(there, $"{folder}/river-{tag}-true.png", h => h.Height, true);
                    me.Orbit(there, $"{folder}/river-{tag}-pixel.png", h => h.Height, true, leastPixels: 1);
                    break;
                case "lake":
                    var lake = OrderChecks.Places(map, squares).First(p => p.Name.StartsWith("planted", StringComparison.Ordinal)).Coarse;
                    me.Aim(me.LakeMiddle(lake), 0);
                    me.Orbit(me.Fetch(squares, Across / 2), $"{folder}/lake-{tag}.png", h => h.Height, true, across: Across / 2);
                    break;
                case "ground":
                    me.OnTheGround(shapes, folder, tag);
                    break;
            }
        }

        return 0;
    }

    private readonly record struct Cell(double Height, double Base, bool Lake = false);

    // Corners of squares with land all around: the highest, and the lowest that still has some shape.
    // Or the end, with the most land around, of the edge between two squares that are asked for.
    private IEnumerable<(string Name, int Corner)> Corners(Regions squares, string edge)
    {
        var asked = edge.Length > 0 ? Array.ConvertAll(edge.Split(','), int.Parse) : [];
        var side = _map.Lattice.N / 8;
        var all = new List<(double Height, int Cell)>();
        for (var c = 0; c < _map.Cells; c++)
        {
            int i = _map.Lattice.Column(c), j = _map.Lattice.Row(c);
            if (i % side != 0 || j % side != 0 || i == 0 || j == 0)
            {
                continue;
            }

            if (asked.Length > 0 && !asked.All(r => new[] { (0, 0), (-1, 0), (0, -1), (-1, -1) }.Any(d => squares.Of[_map.Lattice.Cell(_map.Lattice.Face(c), i + d.Item1, j + d.Item2)] == r)))
            {
                continue;
            }

            double sum = 0;
            var land = 0;
            for (var y = -6; y < 6; y++)
            {
                for (var x = -11; x < 11; x++)
                {
                    var n = _map.Lattice.Cell(_map.Lattice.Face(c), i + x, j + y);
                    land += _map.Sea[n] ? 0 : 1;
                    sum += _map.Height[n] - _map.SeaLevel;
                }
            }

            if (asked.Length > 0)
            {
                all.Add((land, c));
            }
            else if (land == 22 * 12)
            {
                all.Add((sum / land, c));
            }
        }

        all.Sort();
        return all.Count == 0 ? [] : asked.Length > 0 ? [($"edge{asked[0]}-{asked[1]}", all[^1].Cell)] : [("mountains", all[^1].Cell), ("lowland", all[0].Cell)];
    }

    // The point where four squares meet.
    private double3 CornerAt(int coarse)
    {
        var a = _map.Lattice.Direction(coarse);
        var b = _map.Lattice.Direction(_map.Lattice.Neighbour(_map.Lattice.Neighbour(coarse, Grid.West), Grid.South));
        return Unit(a + b);
    }

    private double3 LakeMiddle(int first)
    {
        var sum = new double3(0, 0, 0);
        var seen = new HashSet<int> { first };
        var queue = new Queue<int>([first]);
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            sum += _map.Lattice.Direction(c);
            for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
            {
                var n = _map.Neighbour[k];
                if (n >= 0 && _map.Lake[n] && seen.Add(n))
                {
                    queue.Enqueue(n);
                }
            }
        }

        return Unit(sum);
    }

    // Inside a square, edges far away: what the rules that calm the edge do to the ground.
    private void Dull(Options o, Regions squares, string folder, string tag)
    {
        var hardness = o.Number("hardness", 3);
        var bake = new Bake(o.Body, o.Plan("64:50,256:100,1024:100") with { Hardness = hardness }, _team);
        bake.Run();
        var whole = bake.Finest.Drainage;
        var coarse = new Bake(o.Body, o.Plan("64:50,256:100") with { Hardness = hardness }, _team);
        coarse.Run();
        var rough = new CoarseMap(o.Body, coarse, calmDetail: false);

        // The square with the highest land among those without sea.
        var best = Enumerable.Range(0, squares.Count).Where(r => squares.Cells[r].Count(c => _map.Sea[c]) < 40)
            .OrderByDescending(r => squares.Cells[r].Average(c => _map.Height[c])).ThenBy(r => r).First();
        var middle = squares.Cells[best][0];
        var side = _map.Lattice.N / 8;
        _strength = 0;
        Aim(_map.Lattice.Direction(_map.Lattice.Cell(_map.Lattice.Face(middle), _map.Lattice.Column(middle) + (side / 2), _map.Lattice.Row(middle) + (side / 2))), 0);
        var calm = Fetch(squares, Across, coarseSlopes: true);
        var free = Fetch(squares, Across, coarseSlopes: false);
        var all = calm.ToDictionary(k => k.Key, k => new Cell(whole.Sea[k.Key] ? _map.SeaLevel : whole.Height[k.Key], 0));
        var off = Fetch(squares, Across, rough, coarseSlopes: false);
        foreach (var (name, cells) in new[] { ("whole-map", all), ("rules-off", off), ("rule-off", free), ("rules-on", calm) })
        {
            Orbit(cells, $"{folder}/dull-{tag}-{name}.png", h => h.Height, true);
            Orbit(cells, $"{folder}/dull-strong-{tag}-{name}.png", h => h.Height, false, bare: true);
        }
    }

    private static double3 Unit(double3 v) => v * (1 / Math.Sqrt(Grid.Dot(v, v)));

    // Points the camera; turn is where up in the picture lies, clockwise from north.
    private void Aim(double3 at, double turn)
    {
        _up = Unit(at);
        var east = Unit(new double3(-_up.Y, _up.X, 0));
        var north = Grid.Cross(_up, east);
        var (sin, cos) = Math.SinCos(turn);
        _east = (east * cos) - (north * sin);
        _north = (north * cos) + (east * sin);
    }

    private double3 At(double right, double ahead) => Unit(_up + (_east * (right / _map.Body.Radius)) + (_north * (ahead / _map.Body.Radius)));

    /// <summary>Solves the regions a picture of this width needs.</summary>
    private Dictionary<int, Cell> Fetch(Regions regions, double across, CoarseMap? map = null, bool? coarseSlopes = null)
    {
        var need = new SortedSet<int>();
        for (var y = -40; y <= 40; y++)
        {
            for (var x = -40; x <= 40; x++)
            {
                need.Add(regions.Of[_map.Lattice.CellAt(At(x / 40.0 * across * 0.54, y / 40.0 * across * 0.32))]);
            }
        }

        var results = Measures.Solve(map ?? _map, regions, _fine, [.. need], _plan with { CoarseSlopes = coarseSlopes ?? _plan.CoarseSlopes }, _team, []);
        var cells = new Dictionary<int, Cell>();
        foreach (var r in results)
        {
            for (var c = 0; c < r.Cells.Length; c++)
            {
                cells[r.Cells[c]] = new Cell(r.Height[c], r.Base[c], r.Outlet[c] && IsLake(_crossings.Ground.CoarseOf(r.Cells[c]), r.Height[c]));
            }
        }

        return cells;
    }

    // Whether water at this level belongs to a coarse lake here or beside.
    private bool IsLake(int coarse, double level)
    {
        var found = _map.Lake[coarse] && _map.Filled[coarse] == level;
        for (var k = coarse * Grid.Slots; !found && k < (coarse + 1) * Grid.Slots; k++)
        {
            var n = _map.Neighbour[k];
            found = n >= 0 && _map.Lake[n] && _map.Filled[n] == level;
        }

        return found;
    }

    // Ground between cells: a quadratic B-spline over 3 × 3 fine cells, smooth in value and slope.
    private double Smooth(Dictionary<int, Cell> cells, Func<Cell, double> of, double3 at)
    {
        var face = CaelithasEngine.Universe.Surfaces.CubeSphere.FaceOf(at, out var s, out var t);
        int i = Math.Clamp((int)(s * _fine.N), 0, _fine.N - 1), j = Math.Clamp((int)(t * _fine.N), 0, _fine.N - 1);
        double x = (s * _fine.N) - i - 0.5, y = (t * _fine.N) - j - 0.5;
        var home = _fine.Cell(face, i, j);
        ReadOnlySpan<double> wx = [0.5 * (0.5 - x) * (0.5 - x), 0.75 - (x * x), 0.5 * (0.5 + x) * (0.5 + x)];
        ReadOnlySpan<double> wy = [0.5 * (0.5 - y) * (0.5 - y), 0.75 - (y * y), 0.5 * (0.5 + y) * (0.5 + y)];
        ReadOnlySpan<int> slots = [7, Grid.South, 6, Grid.West, -1, Grid.East, 5, Grid.North, 4];
        double sum = 0, weight = 0;
        for (var k = 0; k < 9; k++)
        {
            var n = slots[k] < 0 ? home : _fine.Neighbour(home, slots[k]);
            if (n >= 0 && cells.TryGetValue(n, out var cell))
            {
                var w = wx[k % 3] * wy[k / 3];
                sum += w * of(cell);
                weight += w;
            }
        }

        return weight > 0 ? sum / weight : _map.SeaLevel;
    }

    private double Rough(double3 at)
    {
        var face = CaelithasEngine.Universe.Surfaces.CubeSphere.FaceOf(at, out var s, out var t);
        var n = _map.Lattice.N;
        double x = Math.Clamp((s * n) - 0.5, 0, n - 1.001), y = Math.Clamp((t * n) - 0.5, 0, n - 1.001);
        int i = (int)x, j = (int)y;
        (x, y) = (x - i, y - j);
        double Of(int a, int b) => _rough[_map.Lattice.Cell(face, i + a, j + b)];
        return ((1 - y) * (((1 - x) * Of(0, 0)) + (x * Of(1, 0)))) + (y * (((1 - x) * Of(0, 1)) + (x * Of(1, 1))));
    }

    // Waves from 8 km down to what a picture can show, each half as long as the last and a little flatter.
    private double Noise(double3 at, double rough, double shortest)
    {
        var sum = 0.0;
        var key = new NoiseKey(7, 11, 13);
        var height = 0.12 * 8000 * Math.Max(0.0008, rough) * 8;
        for (var length = 8000.0; length >= shortest; length /= 2)
        {
            sum += height * GradientNoise.Sample(key, at * (_map.Body.Radius / length));
            height *= 0.45;
        }

        return sum;
    }

    private bool IsSea(double3 at)
    {
        Span<double> dots = stackalloc double[Plates.Count];
        dots.Clear();
        return !_map.Dry && _plates.Sample(at, dots, out _) <= _map.SeaLevel;
    }

    private static double3 Mix(double3 a, double3 b, double t) => a + ((b - a) * Math.Clamp(t, 0, 1));

    // Linear light.
    private static double3 Colour(double height, double slope)
    {
        var low = new double3(0.070, 0.105, 0.035);
        var dry = new double3(0.200, 0.165, 0.080);
        var stone = new double3(0.185, 0.160, 0.135);
        var snow = new double3(0.720, 0.740, 0.780);
        var c = Mix(low, dry, height / 900);
        c = Mix(c, stone, (height - 900) / 1600);
        c = Mix(c, stone, (slope - 0.35) / 0.3);
        return Mix(c, snow, (height - 3200) / 900);
    }

    private static readonly double3 WaterColour = new(0.012, 0.035, 0.070);

    private void Orbit(Dictionary<int, Cell> cells, string path, Func<Cell, double> of, bool rivers, double leastPixels = 0, double across = Across, bool bare = false)
    {
        var step = across / Wide;
        var height = new double[(Wide + 2) * (High + 2)];
        var sea = new bool[height.Length];
        var lake = new bool[height.Length];
        _team.For(High + 2, 8, (from, to) =>
        {
            for (var y = from; y < to; y++)
            {
                for (var x = 0; x < Wide + 2; x++)
                {
                    var at = At((x - (Wide / 2.0) - 0.5) * step, ((High / 2.0) + 0.5 - y) * step);
                    var k = (y * (Wide + 2)) + x;
                    sea[k] = IsSea(at);
                    lake[k] = !sea[k] && Smooth(cells, h => h.Lake ? 1 : 0, at) > 0.5;
                    height[k] = sea[k] ? 0 : Math.Max(0, Smooth(cells, of, at) - _map.SeaLevel) + (bare ? 0 : Noise(at, Rough(at), 2 * step));
                }
            }
        });
        if (bare && _strength == 0)
        {
            double sum = 0;
            var count = 0;
            for (var y = 1; y <= High; y++)
            {
                for (var x = 1; x <= Wide; x++)
                {
                    var k = (y * (Wide + 2)) + x;
                    double dx = (height[k + 1] - height[k - 1]) / (2 * step), dy = (height[k - Wide - 2] - height[k + Wide + 2]) / (2 * step);
                    if (!sea[k] && !sea[k - 1] && !sea[k + 1] && !sea[k - Wide - 2] && !sea[k + Wide + 2])
                    {
                        sum += (dx * dx) + (dy * dy);
                        count++;
                    }
                }
            }

            _strength = Math.Round(0.12 / Math.Sqrt(sum / Math.Max(1, count)));
            Console.WriteLine($"slopes shaded {_strength} times too steep from here on");
        }

        var water = rivers ? Draw(step, leastPixels) : new float[Wide * High];
        var image = new byte[Wide * High * 3];
        for (var y = 0; y < High; y++)
        {
            for (var x = 0; x < Wide; x++)
            {
                var k = ((y + 1) * (Wide + 2)) + x + 1;
                double dx = (height[k + 1] - height[k - 1]) / (2 * step), dy = (height[k - Wide - 2] - height[k + Wide + 2]) / (2 * step);
                (dx, dy) = bare ? (dx * _strength, dy * _strength) : (dx, dy);
                var slope = Math.Sqrt((dx * dx) + (dy * dy));

                // The sun stands where up in the picture points, as at the orbit stop.
                var light = Math.Max(0, (SunSine - (dy * SunCosine)) / Math.Sqrt(1 + (slope * slope)));
                var colour = sea[k] || lake[k] ? WaterColour : Mix((bare ? new double3(0.2, 0.2, 0.2) : Colour(height[k], slope)) * (light / SunSine), WaterColour, water[(y * Wide) + x]);
                Put(image, (y * Wide) + x, colour);
            }
        }

        Save(path, image);
    }

    private static void Put(byte[] image, int pixel, double3 linear)
    {
        ReadOnlySpan<double> c = [linear.X, linear.Y, linear.Z];
        for (var k = 0; k < 3; k++)
        {
            var v = Math.Clamp(c[k] * 1.6, 0, 1);
            v = v <= 0.0031308 ? 12.92 * v : (1.055 * Math.Pow(v, 1 / 2.4)) - 0.055;
            image[(pixel * 3) + k] = (byte)((v * 255) + 0.5);
        }
    }

    private static void Save(string path, byte[] image)
    {
        using var file = File.Create(path);
        Png.Write(file, new PngFormat(Wide, High, PngColour.Rgb), image);
        Console.WriteLine(path);
    }

    // How much of each pixel rivers cover. A river keeps the coarse map's course and water; its bends are rounded by
    // drawing from middle to middle of its steps.
    private float[] Draw(double step, double leastPixels)
    {
        var cover = new float[Wide * High];
        for (var c = 0; c < _map.Cells; c++)
        {
            if (_map.Sea[c] || !_crossings.IsLarge(c) || Grid.Dot(_map.Lattice.Direction(c), _up) < 0.99 || _crossings.CourseIn(c) is not { } course)
            {
                continue;
            }

            var ratio = _crossings.Ground.Ratio;
            var width = Math.Max(leastPixels, _map.Width(c) / step);
            for (var k = 0; k < course.Next.Length; k++)
            {
                if (course.Next[k] < 0)
                {
                    continue;
                }

                var here = _crossings.Ground.FineOf(c, k % ratio, k / ratio);
                var next = course.Next[k];
                var home = _crossings.Ground.CoarseOf(next);
                var after = _crossings.CourseIn(home) is { } on ? on.Next[_crossings.Place(next)] : -1;
                var (a, b) = (Pixel(here, step), Pixel(next, step));
                var end = after >= 0 ? (b + Pixel(after, step)) * 0.5 : b;
                Curve(cover, (a + b) * 0.5, b, end, width);
                Curve(cover, a, (a + b) * 0.5, (a + b) * 0.5, IsStart(here) ? width : 0);
            }
        }

        return cover;
    }

    // Whether no other step of a course ends here.
    private bool IsStart(int cell)
    {
        for (var k = 0; k < Grid.Slots; k++)
        {
            var n = _fine.Neighbour(cell, k);
            if (n >= 0 && _crossings.CourseIn(_crossings.Ground.CoarseOf(n)) is { } course && course.Next[_crossings.Place(n)] == cell)
            {
                return false;
            }
        }

        return true;
    }

    private double3 Pixel(int cell, double step)
    {
        var d = _fine.Direction(cell);
        var far = Grid.Dot(d, _up);
        return new double3((Wide / 2.0) + (Grid.Dot(d, _east) / far * _map.Body.Radius / step), (High / 2.0) - (Grid.Dot(d, _north) / far * _map.Body.Radius / step), 0);
    }

    private static void Curve(float[] cover, double3 a, double3 b, double3 c, double width)
    {
        if (width <= 0)
        {
            return;
        }

        var last = a;
        for (var s = 1; s <= 8; s++)
        {
            var t = s / 8.0;
            var next = (((a * (1 - t)) + (b * t)) * (1 - t)) + (((b * (1 - t)) + (c * t)) * t);
            var reach = (width / 2) + 1;
            for (var y = Math.Max(0, (int)(Math.Min(last.Y, next.Y) - reach)); y <= Math.Min(High - 1, (int)(Math.Max(last.Y, next.Y) + reach)); y++)
            {
                for (var x = Math.Max(0, (int)(Math.Min(last.X, next.X) - reach)); x <= Math.Min(Wide - 1, (int)(Math.Max(last.X, next.X) + reach)); x++)
                {
                    var p = new double3(x + 0.5, y + 0.5, 0) - last;
                    var along = next - last;
                    var u = Math.Clamp(Grid.Dot(p, along) / Math.Max(1e-12, Grid.Dot(along, along)), 0, 1);
                    var off = p - (along * u);
                    var away = Math.Sqrt(Grid.Dot(off, off));

                    // A thin river covers its width of a pixel, spread over the pixels it runs between.
                    var part = width >= 1 ? Math.Clamp((width / 2) + 0.5 - away, 0, 1) : width * Math.Clamp(1 - away, 0, 1);
                    cover[(y * Wide) + x] = Math.Max(cover[(y * Wide) + x], (float)part);
                }
            }

            last = next;
        }
    }

    // Looking across an edge that squares and watersheds share, where the shifted squares have none.
    private void OnTheGround(Regions[] shapes, string folder, string tag)
    {
        var (squares, waters, shifted) = (shapes[0], shapes[1], shapes[2]);
        int from = -1, to = -1;
        double most = -1;
        for (var c = 0; c < _map.Cells; c++)
        {
            for (var k = 0; k < 4; k++)
            {
                var n = _map.Lattice.Neighbour(c, k);
                if (_map.Sea[c] || _map.Sea[n] || squares.Of[c] == squares.Of[n] || waters.Of[c] == waters.Of[n] || _crossings.IsLarge(c) || _crossings.IsLarge(n))
                {
                    continue;
                }

                // Nothing of the control's edges within eight coarse cells.
                int i = _map.Lattice.Column(c) % 32, j = _map.Lattice.Row(c) % 32;
                if (Math.Abs(i - 16) < 8 || Math.Abs(j - 16) < 8 || _map.Lattice.Face(c) != _map.Lattice.Face(n))
                {
                    continue;
                }

                var steep = _rough[c] + _rough[n];
                if (steep > most)
                {
                    (from, to, most) = (c, n, steep);
                }
            }
        }

        if (from < 0)
        {
            Console.WriteLine("no edge that squares and watersheds share");
            return;
        }

        var edge = Unit(_map.Lattice.Direction(from) + _map.Lattice.Direction(to));
        Aim(edge, 0);
        var toward = _map.Lattice.Direction(to) - _map.Lattice.Direction(from);
        var turn = Math.Atan2(Grid.Dot(toward, _east), Grid.Dot(toward, _north));
        foreach (var shape in shapes)
        {
            foreach (var (name, eye, back) in new[] { ("walk", 1.8, 1500.0), ("air", 500.0, 20_000.0) })
            {
                Aim(edge, turn);
                Aim(At(0, -back), turn);
                foreach (var rule in new[] { false, true })
                {
                    Look(Fetch(shape, 700_000, coarseSlopes: rule), $"{folder}/ground-{tag}-{name}-{(rule ? "ruled" : "free")}-{shape.Shape}.png", eye);
                }
            }
        }
    }

    // One column of pixels at a time, from near to far: whatever rises over all before it shows.
    private void Look(Dictionary<int, Cell> cells, string path, double eye)
    {
        const double Tangent = 0.637; // half of 65° across the picture's height would be too wide a view: this is 65° down
        var pixel = 2 * Tangent / High;
        double Height(double right, double ahead, double finest)
        {
            var at = At(right, ahead);
            return IsSea(at) ? _map.SeaLevel : Math.Max(_map.SeaLevel, Smooth(cells, h => h.Height, at)) + Noise(at, Rough(at), finest);
        }

        var stand = Height(0, 0, 0.5) + eye;
        var image = new byte[Wide * High * 3];
        for (var y = 0; y < High; y++)
        {
            for (var x = 0; x < Wide; x++)
            {
                var rise = ((High / 2.0) - y) * pixel;
                Put(image, (y * Wide) + x, Mix(new double3(0.42, 0.52, 0.62), new double3(0.10, 0.22, 0.45), rise / 0.6));
            }
        }

        _team.For(Wide, 8, (from, to) =>
        {
            for (var x = from; x < to; x++)
            {
                var side = (x + 0.5 - (Wide / 2.0)) * pixel;
                var top = High;
                for (var far = Math.Max(0.5, eye * 0.4); far < 250_000 && top > 0; far *= 1.004)
                {
                    var finest = Math.Max(0.5, far * pixel * 3);
                    double right = side * far, h = Height(right, far, finest);
                    var curve = far * far * (1 + (side * side)) / (2 * _map.Body.Radius);
                    var y = (int)Math.Ceiling((High / 2.0) - ((h - curve - stand) / far / pixel));
                    if (y >= top)
                    {
                        continue;
                    }

                    var d = Math.Max(0.5, far * 0.003);
                    double dx = (Height(right + d, far, finest) - Height(right - d, far, finest)) / (2 * d);
                    double dy = (Height(right, far + d, finest) - Height(right, far - d, finest)) / (2 * d);
                    var slope = Math.Sqrt((dx * dx) + (dy * dy));

                    // Sun from the left and a little ahead, so that ground shows its shape.
                    var light = Math.Max(0, (SunSine + (((0.8 * dx) - (0.6 * dy)) * SunCosine)) / Math.Sqrt(1 + (slope * slope)));
                    var colour = h <= _map.SeaLevel ? WaterColour : Colour(h - _map.SeaLevel, slope) * ((0.25 + light) / (0.25 + SunSine));
                    colour = Mix(colour, new double3(0.42, 0.52, 0.62), 1 - Math.Exp(-far / 90_000));
                    for (var row = Math.Max(0, y); row < top; row++)
                    {
                        Put(image, (row * Wide) + x, colour);
                    }

                    top = Math.Max(0, y);
                }
            }
        });
        Save(path, image);
    }
}
