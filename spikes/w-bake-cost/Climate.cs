using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace WBakeCost;

/// <summary>Stage 2: temperature by latitude band and season, from the light that falls there.</summary>
/// <remarks>North's diffusive balance in x = sin(latitude), so every band has the same area: heat stored equals sunlight
/// kept, less heat lost to space (203.3 + 2.09 T), plus heat from the bands beside it (D = 0.649). Earth's numbers.</remarks>
[Deterministic]
internal sealed class EnergyBalance
{
    public const int Bands = 180, Steps = 360, Years = 10;
    private const double Sun = 1361, Tilt = 23.44 * Math.PI / 180;
    private const double LossAtZero = 203.3, LossPerDegree = 2.09, Spread = 0.649;

    /// <summary>Each band's yearly mean, and the cosine and sine parts of its yearly swing, in °C.</summary>
    public double[] Mean { get; } = new double[Bands];

    public double[] Cosine { get; } = new double[Bands];

    public double[] Sine { get; } = new double[Bands];

    public void Run(Grid grid, double[] height, double seaLevel)
    {
        // Whole area units a band, so the order of cells doesn't matter.
        var all = new long[Bands];
        var sea = new long[Bands];
        for (var c = 0; c < grid.Cells; c++)
        {
            var band = Band(grid.Direction[c].Z);
            all[band] += grid.Area[c];
            sea[band] += height[c] <= seaLevel ? grid.Area[c] : 0;
        }

        var light = new double[Bands * Steps];
        for (var s = 0; s < Steps; s++)
        {
            var sinDeclination = DetMath.Sin(Tilt) * DetMath.Sin(2 * Math.PI * (s + 0.5) / Steps);
            var cosDeclination = Math.Sqrt(1 - (sinDeclination * sinDeclination));
            for (var b = 0; b < Bands; b++)
            {
                light[(s * Bands) + b] = Sun / Math.PI * DayMean(Middle(b), sinDeclination, cosDeclination);
            }
        }

        const double Dx = 2.0 / Bands;
        const double Seconds = 365.25 * 86400 / Steps;
        var t = new double[Bands];
        var c1 = new double[Bands];
        var d1 = new double[Bands];
        for (var b = 0; b < Bands; b++)
        {
            t[b] = 28 - (45 * Middle(b) * Middle(b));
        }

        Array.Clear(Mean);
        Array.Clear(Cosine);
        Array.Clear(Sine);
        for (var step = 0; step < Years * Steps; step++)
        {
            var s = step % Steps;
            for (var b = 0; b < Bands; b++)
            {
                var wet = all[b] > 0 ? (double)sea[b] / all[b] : 0;
                var stored = ((wet * 2.1e8) + ((1 - wet) * 1.0e7)) / Seconds;
                var kept = t[b] < -10 ? 0.38 : 0.70 - (0.08 * ((1.5 * Middle(b) * Middle(b)) - 0.5));
                var x0 = -1 + (b * Dx);
                var x1 = x0 + Dx;
                var below = b == 0 ? 0 : Spread * (1 - (x0 * x0)) / (Dx * Dx);
                var above = b == Bands - 1 ? 0 : Spread * (1 - (x1 * x1)) / (Dx * Dx);
                var diagonal = stored + LossPerDegree + below + above;
                var right = (stored * t[b]) + (light[(s * Bands) + b] * kept) - LossAtZero;
                var pivot = 1 / (diagonal - (b == 0 ? 0 : below * c1[b - 1]));
                c1[b] = above * pivot;
                d1[b] = (right + (b == 0 ? 0 : below * d1[b - 1])) * pivot;
            }

            t[Bands - 1] = d1[Bands - 1];
            for (var b = Bands - 2; b >= 0; b--)
            {
                t[b] = d1[b] + (c1[b] * t[b + 1]);
            }

            if (step >= (Years - 1) * Steps)
            {
                var cos = DetMath.Cos(2 * Math.PI * (s + 0.5) / Steps);
                var sin = DetMath.Sin(2 * Math.PI * (s + 0.5) / Steps);
                for (var b = 0; b < Bands; b++)
                {
                    Mean[b] += t[b] / Steps;
                    Cosine[b] += 2 * t[b] * cos / Steps;
                    Sine[b] += 2 * t[b] * sin / Steps;
                }
            }
        }
    }

    /// <summary>A band field between band middles, at the sine of a latitude.</summary>
    public static double At(double[] field, double sine)
    {
        var x = Math.Min(Bands - 1.0, Math.Max(0, ((sine + 1) * (Bands / 2.0)) - 0.5));
        var b = Math.Min(Bands - 2, (int)x);
        return field[b] + ((x - b) * (field[b + 1] - field[b]));
    }

    private static int Band(double sine) => Math.Min(Bands - 1, (int)((sine + 1) * (Bands / 2.0)));

    private static double Middle(int band) => -1 + ((band + 0.5) * (2.0 / Bands));

    private static double DayMean(double sinLatitude, double sinDeclination, double cosDeclination)
    {
        var cosLatitude = Math.Sqrt(1 - (sinLatitude * sinLatitude));
        var a = sinLatitude * sinDeclination;
        var b = cosLatitude * cosDeclination;
        if (a >= b)
        {
            return Math.PI * a;
        }

        if (a <= -b)
        {
            return 0;
        }

        var cosSunset = -a / b;
        var sinSunset = Math.Sqrt(1 - (cosSunset * cosSunset));
        return (DetMath.Atan2(sinSunset, cosSunset) * a) + (b * sinSunset);
    }
}

/// <summary>Stage 3: vapour picked up over the sea, carried by the wind and rained out; then the runoff left for
/// rivers.</summary>
/// <remarks>
/// <para>
/// Steady state of one air layer in each of four seasons. What crosses a cell's edge leaves one cell and enters the
/// other, to the bit, so water is conserved but for what the last sweep still changed (<see cref="Imbalance"/>).
/// </para>
/// <para>
/// A sweep visits fixed tiles, 4 × 4 a face at any N. Inside a tile, cells run downwind and read what was just written;
/// across a tile's edge they read the sweep before. So the bits depend on the tiles, never on the threads.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class Moisture
{
    private const int TilesPerSide = 4, Seasons = 4, Ring = 720;
    private const double SecondsPerYear = 365.25 * 86400;

    private readonly Grid _grid;
    private readonly float[] _flux;      // Outward volume rate a metre of depth, over the body's radius, 4 a cell.
    private readonly double[] _loss;     // Share of the vapour that rains a second.
    private readonly double[] _source;   // Exchange rate with the surface, a second.
    private readonly double[] _full;     // Vapour the air can hold, kg/m².
    private readonly double[] _given;    // What the surface gives the cell's air, and
    private readonly double[] _share;    // one over what leaves it for each unit of vapour: fixed for a season.
    private readonly float[] _into;      // Inward part of _flux.
    private readonly int[] _beside;      // The four edge neighbours, close together.
    private readonly double[] _vapour;
    private readonly double[] _before;
    private readonly double[] _rainRate = new double[Ring + 1];
    private readonly double[] _windEast = new double[Ring + 1];
    private readonly double[] _windNorth = new double[Ring + 1];
    private readonly sbyte[] _runI = new sbyte[6 * TilesPerSide * TilesPerSide];
    private readonly sbyte[] _runJ = new sbyte[6 * TilesPerSide * TilesPerSide];

    public Moisture(Grid grid)
    {
        _grid = grid;
        _flux = new float[grid.Cells * 4];
        _loss = new double[grid.Cells];
        _source = new double[grid.Cells];
        _full = new double[grid.Cells];
        _given = new double[grid.Cells];
        _share = new double[grid.Cells];
        _into = new float[grid.Cells * 4];
        _beside = new int[grid.Cells * 4];
        for (var c = 0; c < grid.Cells; c++)
        {
            grid.Neighbour.AsSpan(c * Grid.Slots, 4).CopyTo(_beside.AsSpan(c * 4, 4));
        }

        _vapour = new double[grid.Cells];
        _before = new double[grid.Cells];
        Rain = new double[grid.Cells];
        Runoff = new long[grid.Cells];
    }

    /// <summary>Yearly rain in mm.</summary>
    public double[] Rain { get; }

    /// <summary>What a year leaves for rivers, in 2^-10 mm times area units.</summary>
    public long[] Runoff { get; }

    /// <summary>The vapour each season settled at, where a finer size may start.</summary>
    public double[][] Settled { get; } = new double[Seasons][];

    /// <summary>(Evaporation − rain) / evaporation over the body and year: what the sweeps left unsettled.</summary>
    public double Imbalance { get; private set; }

    private double Radius { get; set; }

    /// <summary>For the ridge fixture: one wind everywhere, in m/s along the local east.</summary>
    public double? UniformWind { get; init; }

    public void Run(Team team, double[] height, double seaLevel, EnergyBalance heat, double radius, int sweeps, bool measureImbalance, (Grid Grid, Moisture Moisture)? coarse = null)
    {
        Radius = radius;
        Array.Clear(Rain);
        double evaporated = 0, rained = 0;
        for (var season = 0; season < Seasons; season++)
        {
            var phase = 2 * Math.PI * (season + 0.5) / Seasons;
            MakeWinds(12 * DetMath.Sin(phase));
            Prepare(team, height, seaLevel, heat, radius, DetMath.Cos(phase), DetMath.Sin(phase), season == 0);
            if (coarse is { } from64)
            {
                Refine.Field(from64.Grid, from64.Moisture.Settled[season], _grid, _vapour, team);
            }

            for (var s = 0; s < sweeps; s++)
            {
                team.For(6 * TilesPerSide * TilesPerSide, 1, Remember);
                team.For(6 * TilesPerSide * TilesPerSide, 1, SweepTiles);
            }

            team.For(_grid.Cells, 4096, (from, to) =>
            {
                for (var c = from; c < to; c++)
                {
                    Rain[c] += RainRate(c) * (SecondsPerYear / Seasons);
                }
            });
            Settled[season] = (double[])_vapour.Clone();
            if (measureImbalance)
            {
                for (var c = 0; c < _grid.Cells; c++)
                {
                    evaporated += _source[c] * (_full[c] - _vapour[c]) * _grid.Area[c];
                    rained += RainRate(c) * _grid.Area[c];
                }
            }
        }

        Imbalance = measureImbalance ? (evaporated - rained) / evaporated : double.NaN;
        team.For(_grid.Cells, 4096, (from, to) =>
        {
            for (var c = from; c < to; c++)
            {
                Runoff[c] = height[c] <= seaLevel ? 0 : RunoffOf(c, height[c] - seaLevel, heat);
            }
        });
    }

    private long RunoffOf(int c, double altitude, EnergyBalance heat)
    {
        // Budyko-like: evaporation takes nearly all rain where the air could take more than falls. Never quite none, so
        // that a dry body still has valleys.
        var warm = Math.Min(30, Math.Max(0, EnergyBalance.At(heat.Mean, _grid.Direction[c].Z) - (0.0065 * altitude)));
        var wanted = 58.9 * warm;
        var left = Rain[c] > 0 ? Rain[c] * DetMath.Exp(-wanted / Rain[c]) : 0;
        return (long)(Math.Max(2, left) * 1024) * _grid.Area[c];
    }

    // Prevailing wind and how readily it rains, by latitude relative to where the trades meet.
    private void MakeWinds(double meeting)
    {
        for (var k = 0; k <= Ring; k++)
        {
            var latitude = -90 + (k * (180.0 / Ring));
            var side = latitude >= meeting ? 1.0 : -1.0;
            var pole = side > 0 ? 90 - meeting : 90 + meeting;
            var away = Math.Abs(latitude - meeting) * 90 / pole;
            var wave = DetMath.Sin(Math.PI * away / 30);
            _windEast[k] = UniformWind ?? -7 * wave;
            _windNorth[k] = UniformWind is null ? -side * (away < 30 ? 2.5 : 1.2) * wave : 0;
            var rise = DetMath.Cos(Math.PI * away / 30); // 1 where the trades meet and near 60, −1 near 30
            _rainRate[k] = (UniformWind is null ? 1 + (0.7 * rise) + (away < 8 ? 1.5 * (1 - (away / 8)) : 0) : 1) / (11 * 86400.0);
        }
    }

    private void Prepare(Team team, double[] height, double seaLevel, EnergyBalance heat, double radius, double cos, double sin, bool first)
    {
        team.For(_grid.Cells, 1024, (from, to) =>
        {
            for (var c = from; c < to; c++)
            {
                var wet = height[c] <= seaLevel;
                var ground = wet ? seaLevel : height[c];
                double climb = 0, outflow = 0;
                for (var k = 0; k < 4; k++)
                {
                    var e = (c * 4) + k;
                    var ring = RingAt(_grid.EdgeLatitude[e]);
                    var flux = (float)((At(_windEast, ring) * _grid.EdgeEast[e]) + (At(_windNorth, ring) * _grid.EdgeNorth[e]));
                    _flux[e] = flux;
                    _into[e] = Math.Max(0, -flux);
                    outflow += Math.Max(0, flux);
                    if (flux < 0)
                    {
                        var beside = height[_grid.Neighbour[(c * Grid.Slots) + k]];
                        climb -= flux * Math.Max(0, ground - Math.Max(seaLevel, beside));
                    }
                }

                var area = _grid.Area[c] * (4 * Math.PI / Grid.UnitsPerSphere);
                var lift = climb / (area * radius); // m/s
                var sine = _grid.Direction[c].Z;
                var temperature = EnergyBalance.At(heat.Mean, sine) + (cos * EnergyBalance.At(heat.Cosine, sine))
                    + (sin * EnergyBalance.At(heat.Sine, sine)) - (0.0065 * (ground - seaLevel));
                _full[c] = 50 * DetMath.Exp(0.065 * (temperature - 25));
                _loss[c] = At(_rainRate, RingAt(_grid.Latitude[c])) + (lift / 2500);
                _source[c] = (wet ? 0.2 : 0.05) / 86400;
                _given[c] = _source[c] * _full[c] * area * radius;
                _share[c] = 1 / (outflow + ((_loss[c] + _source[c]) * area * radius));
                if (first)
                {
                    _vapour[c] = wet ? 0.5 * _full[c] : 0;
                }
            }
        });
        FindRuns();
    }

    // Which way each tile's cells run: with the tile's own mean wind.
    private void FindRuns()
    {
        var side = _grid.N / TilesPerSide;
        for (var tile = 0; tile < _runI.Length; tile++)
        {
            var first = TileStart(tile, side);
            double i = 0, j = 0;
            for (var y = 0; y < side; y++)
            {
                for (var x = 0; x < side; x++)
                {
                    var e = (first + (y * _grid.N) + x) * 4;
                    i += (double)_flux[e + Grid.East] - _flux[e + Grid.West];
                    j += (double)_flux[e + Grid.North] - _flux[e + Grid.South];
                }
            }

            _runI[tile] = (sbyte)(i >= 0 ? 1 : -1);
            _runJ[tile] = (sbyte)(j >= 0 ? 1 : -1);
        }
    }

    private static double RingAt(double latitude) => (latitude + 90) * (Ring / 180.0);

    private static double At(double[] table, double ring)
    {
        var k = Math.Min(Ring - 1, (int)ring);
        return table[k] + ((ring - k) * (table[k + 1] - table[k]));
    }

    private int TileStart(int tile, int side)
    {
        var face = tile / (TilesPerSide * TilesPerSide);
        var column = tile % TilesPerSide;
        var row = tile / TilesPerSide % TilesPerSide;
        return (((face * _grid.N) + (row * side)) * _grid.N) + (column * side);
    }

    private void Remember(int from, int to)
    {
        var side = _grid.N / TilesPerSide;
        for (var tile = from; tile < to; tile++)
        {
            var first = TileStart(tile, side);
            for (var y = 0; y < side; y++)
            {
                _vapour.AsSpan(first + (y * _grid.N), side).CopyTo(_before.AsSpan(first + (y * _grid.N), side));
            }
        }
    }

    private void SweepTiles(int from, int to)
    {
        var side = _grid.N / TilesPerSide;
        for (var tile = from; tile < to; tile++)
        {
            var first = TileStart(tile, side);
            int runI = _runI[tile], runJ = _runJ[tile];
            for (var y = 0; y < side; y++)
            {
                var row = runJ > 0 ? y : side - 1 - y;
                for (var x = 0; x < side; x++)
                {
                    var column = runI > 0 ? x : side - 1 - x;
                    var c = first + (row * _grid.N) + column;
                    var e = c * 4;
                    var inflow = (_into[e] * (column < side - 1 ? _vapour : _before)[_beside[e]])
                        + (_into[e + 1] * (column > 0 ? _vapour : _before)[_beside[e + 1]])
                        + (_into[e + 2] * (row < side - 1 ? _vapour : _before)[_beside[e + 2]])
                        + (_into[e + 3] * (row > 0 ? _vapour : _before)[_beside[e + 3]]);
                    _vapour[c] = Math.Min(_full[c], (inflow + _given[c]) * _share[c]);
                }
            }
        }
    }

    // Rain in kg/m² a second: the steady share, and whatever arrives beyond what the air can hold.
    private double RainRate(int c)
    {
        var area = _grid.Area[c] * (4 * Math.PI / Grid.UnitsPerSphere) * Radius;
        double inflow = 0;
        for (var k = 0; k < 4; k++)
        {
            var flux = _flux[(c * 4) + k];
            inflow -= flux < 0 ? flux * _vapour[_grid.Neighbour[(c * Grid.Slots) + k]] : flux * _vapour[c];
        }

        var gained = (inflow / area) + (_source[c] * (_full[c] - _vapour[c]));
        var steady = _loss[c] * _vapour[c];
        return _vapour[c] < _full[c] ? steady : Math.Max(steady, gained);
    }
}
