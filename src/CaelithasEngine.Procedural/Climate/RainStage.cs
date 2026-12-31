using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>What <see cref="RainStage"/> reads besides height and temperatures.</summary>
/// <param name="Wind">What the winds depend on.</param>
/// <param name="Gravity">Earth's = 1: the same air holds the less water over a square metre, the more it is pulled down.</param>
/// <param name="Lapse">Colder by this with each metre of height.</param>
/// <param name="Light">The year's mean, W/m² above the air.</param>
/// <param name="HasAir">Whether there is air for clouds.</param>
/// <param name="Mean">The mean rain asked for, metres a year, or null.</param>
/// <param name="Factor">Times the rain.</param>
internal readonly record struct RainParameters(WindInput Wind, double Gravity, double Lapse, double Light, bool HasAir, double? Mean, double Factor) : IRecipe
{
    public static RainParameters Of(in BodyRecipe recipe, in BodyNature nature) => new(
        WindInput.Of(recipe, nature), Math.Clamp(nature.Gravity, 0.01, 100), nature.Lapse, LightOf(nature), nature.Pressure >= BodyNature.TriplePoint, recipe.Rainfall, recipe.RainFactor);

    public static double LightOf(in BodyNature nature) =>
        nature.Orbit.Light / Math.Sqrt((1 - nature.Orbit.Eccentricity) * (1 + nature.Orbit.Eccentricity));

    /// <summary>The most rain that light can lift off a body over a year, in metres: 0.7 of it warms the ground, and evaporation
    /// takes 2.45 MJ/kg. Earth's is 3.1 m.</summary>
    /// <param name="light">The year's mean, W/m² above the air.</param>
    public static double MostUnder(double light) => 0.7 * light / 4 / 2.45e6 * RainStage.Year / 1_000;

    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Wind.Radius);
        writer.Write(Wind.Belts);
        writer.Write(Gravity);
        writer.Write(Lapse);
        writer.Write(Light);
        writer.Write(HasAir);
        writer.Write(Mean);
        writer.Write(Factor);
    }
}

/// <summary>The Bake's Climate, second part: layer <c>rain</c>, and layer <c>runoff</c>, what of it the ground doesn't give back
/// to the air. Both in metres of water a year of 365.25 days, whatever the body's own year.</summary>
/// <remarks>
/// <para>
/// Eight times a year <see cref="AirMoisture"/> finds how much water stands in the air over each cell when as much comes in as
/// goes: from the sea, with the <see cref="Winds"/>, out as rain. Air over cold and high ground holds less, so it rains out
/// where the wind climbs, and what sinks behind a ridge is dry. The same air rains more on its way to a pole, less on its way to
/// the equator, and hardly at all over cool sea (<see cref="CoolSeas"/>).
/// </para>
/// <para>
/// <b><c>runoff</c> is worked out for every cell as if it were land,</b> also at sea: fine ground moves coasts a little, and new land needs
/// its value. Frozen ground gives nothing back, so there all snow is runoff.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class RainStage : BodyStage<RainParameters>
{
    /// <summary>The layer of rain and snow, as water.</summary>
    public const string Rain = "rain";

    /// <summary>The layer of what is left of it for rivers.</summary>
    public const string Runoff = "runoff";

    /// <summary>Seconds in the year that rain is counted for.</summary>
    public const double Year = 365.25 * 86_400;

    // Metres a year that warm ground gives back for each degree above freezing (Holdridge 1959).
    private const double DryingPerDegree = 0.058_93;

    // Over hotter ground the air counts as this warm: beyond it the sums for Earth's air mean nothing.
    private const double WarmestAir = 60;

    // How much more air holds for each kelvin, and what it holds at 25 °C under Earth's gravity, kg/m².
    private const double HoldsMore = 0.065;
    private const double Holds = 50;

    // A second: what the sea adds of what is missing, and what rains of what is there.
    private const double Evaporates = 0.24 / 86_400;
    private const double Rains = 0.345 / 86_400;

    // More with each m/s towards the pole.
    private const double WithPoleward = 0.15;

    // What cool sea takes of what rises from it and of what rains over it: air above it is held down.
    private const double CoolKeeps = 0.35;
    private const double CoolHoldsDown = 0.95;

    // Metres that the ground has to climb to wring the air out, and how fast it falls, m/s, to halve the rain.
    private const double Climb = 6_000;
    private const double Fall = 0.012;

    // How far the air evens out the ground under it: half the square of some 80 km, on a unit sphere of Earth's size. And in how many
    // runs.
    private const double Evens = 6.4e-5;
    private const int EvenRuns = 4;

    // What MixingWeights give a cell and its neighbours together, at most, for the area of a mean cell. A step longer than one part in
    // so many takes more from a cell than it has.
    private const double Stiffest = 7.2;

    // The most that one cell gets: so many times the body's mean, and never less than so many metres.
    private const double MostOverMean = 12;
    private const double LeastCeiling = 30;

    // Of Expected: cells along a face, and corrections a season. More change nothing that is asked of it, and some bodies never settle.
    private const int ExpectedSize = 16;
    private const int ExpectedCycles = 8;

    private const int Grain = 2048;

    public override string Id => "body-rain";

    public override int Version => 4;

    /// <summary>The most rain that one cell gets, in metres a year: 12 times the body's mean, as Earth's wettest places have, and at least
    /// 30 m. What falls beyond it goes to the other cells, so the mean stays.</summary>
    /// <remarks>Up to a mean of 2.5 m the 30 m hold: a dry body's few wet coasts may lie far above 12 times next to nothing. No body
    /// made from a Seed alone was found to reach the ceiling.</remarks>
    /// <param name="mean">The body's, in metres a year.</param>
    public static double CeilingAt(double mean) => Math.Max(LeastCeiling, MostOverMean * mean);

    /// <summary>Metres a year that ground of a temperature in °C can give back at most.</summary>
    public static double DryingAt(double celsius) => DryingPerDegree * Math.Clamp(celsius, 0, WarmestAir);

    protected override RainParameters Read(BodyInput body) => RainParameters.Of(body.Recipe, body.Nature);

    protected override BodyMap Run(RainParameters parameters, BodyStageInput input, GenContext context)
    {
        var (rain, runoff) = Over(parameters, input.Before, context);
        return new BodyMap(input.Grid, [new BodyLayer<float>(Rain, rain), new BodyLayer<float>(Runoff, runoff)]);
    }

    /// <summary>The year's rain and runoff over some ground.</summary>
    /// <param name="parameters">The body.</param>
    /// <param name="map">Its heights and temperatures.</param>
    /// <param name="context">The run whose threads and memory it uses.</param>
    internal static (float[] Rain, float[] Runoff) Over(RainParameters parameters, BodyMap map, GenContext context)
    {
        var (rain, runoff) = (new float[map.Grid.Count], new float[map.Grid.Count]);
        if (parameters.HasAir && parameters.Mean != 0 && parameters.Factor > 0)
        {
            new Sky(parameters, map, context).Fill(rain, runoff);
        }

        return (rain, runoff);
    }

    /// <summary>About the mean rain a body has by itself, in metres a year, before anything is baked: from a map of 16 cells along a
    /// face, not worn. The finished body's lies within some 5%.</summary>
    internal static double Expected(BodyInput body, GenContext context)
    {
        BodyMap? map = null;
        foreach (var stage in (BodyStage[])[new PlateStage(), new HeightStage(), new ClimateStage()])
        {
            var recipe = new BodyStageRecipe { Work = stage.For(body), Size = ExpectedSize, BeforeKey = 0, CoarserKey = 0, Before = map };
            var made = new BodyStageGenerator(stage).Generate(recipe, context);
            map = map is null ? made : map.Overlay(made);
        }

        return new Sky(RainParameters.Of(body.Recipe, body.Nature), map!, context).Derived(ExpectedCycles);
    }

    /// <summary>The year's rain of one body in the making.</summary>
    internal sealed class Sky
    {
        private readonly RainParameters _parameters;
        private readonly BodyMap _map;
        private readonly GenContext _context;
        private readonly AirMoisture _air;
        private readonly Winds _winds;
        private readonly int _count;

        // Of each cell: the height that the air meets, how much less it holds up there than at sea level, where its latitude
        // lies in the tables, how the seas' waves change to the east, and how cool the sea can be, under trades and along the
        // equator.
        private readonly Memory<float> _smooth;
        private readonly Memory<float> _thins;
        private readonly Memory<float> _latitude;
        private readonly Memory<float> _eastward;
        private readonly Memory<float> _cool;
        private readonly Memory<float> _coolAlong;

        // Of each side: how much of a wind to the east and to the north goes out over it, its latitude, and how much higher than
        // the cell's middle the air meets the ground there.
        private readonly Memory<Side> _sides;

        // Of each corner, a face's rows of them after one another: the seas' waves, its latitude, and the season's stream function.
        private readonly Memory<float> _waves;
        private readonly Memory<float> _cornerLatitude;
        private readonly Memory<float> _stream;
        private readonly Memory<float> _weights;

        private readonly Memory<CellAir> _cells;
        private readonly Memory<float> _mixing;

        public Sky(RainParameters parameters, BodyMap map, GenContext context)
        {
            (_parameters, _map, _context) = (parameters, map, context);
            var grid = map.Grid;
            _count = grid.Count;
            _winds = new Winds(parameters.Wind, map, context);
            _air = new AirMoisture(grid, context);
            _weights = AirMoisture.MixingWeights(grid, _air.Neighbours, context);
            (_thins, _latitude, _eastward, _cool, _coolAlong) = (context.Rent<float>(_count), context.Rent<float>(_count), context.Rent<float>(_count), context.Rent<float>(_count), context.Rent<float>(_count));
            (_cells, _mixing, _sides) = (context.Rent<CellAir>(_count), context.Rent<float>(_count), context.Rent<Side>(4 * _count));
            var corners = 6 * (grid.Size + 1) * (grid.Size + 1);
            (_waves, _cornerLatitude, _stream) = (context.Rent<float>(corners), context.Rent<float>(corners), context.Rent<float>(corners));
            _smooth = Smoothed();
            Measure();
        }

        /// <summary>The winds it reads.</summary>
        public Winds Winds => _winds;

        /// <summary>How often <see cref="AirMoisture"/> corrected the air so far.</summary>
        public int Corrections { get; private set; }

        /// <summary>Works out one of the year's times.</summary>
        /// <param name="season">Which, up to <see cref="Winds.Seasons"/>.</param>
        /// <param name="isWetEverywhere">Whether all ground is as wet as the sea.</param>
        /// <param name="rain">Takes the rain, in metres a year.</param>
        /// <param name="exact">As <see cref="AirMoisture.Solve"/> has it.</param>
        /// <param name="most">As <see cref="AirMoisture.Solve"/> has it.</param>
        /// <returns>Rain, what rises from sea and land, and what of it from the sea, as means over the body in metres a year.</returns>
        public (double Rain, double Evaporation, double FromSea) Solve(int season, bool isWetEverywhere, Memory<float> rain, double exact = AirMoisture.Exact, int most = AirMoisture.MostCycles)
        {
            Blow(season, isWetEverywhere);
            Corrections += _air.Solve(_cells, exact, most);
            var rows = 6 * _map.Grid.Size;
            var (fallen, returned, sea, all) = (new double[rows], new double[rows], new double[rows], new double[rows]);
            _context.For(rows, Math.Max(1, Grain / _map.Grid.Size), (from, to) =>
            {
                var cells = _cells.Span;
                var humidity = _air.Humidity.Span;
                var areas = _air.Areas.Span;
                for (var row = from; row < to; row++)
                {
                    for (var cell = row * _map.Grid.Size; cell < (row + 1) * _map.Grid.Size; cell++)
                    {
                        ref readonly var own = ref cells[cell];
                        var falls = own.Rain(humidity[cell], out var kept, out _);
                        rain.Span[cell] = (float)(falls * (Year / 1_000));
                        fallen[row] += falls * areas[cell];
                        all[row] += areas[cell];
                        returned[row] += (falls - kept) * areas[cell];
                        sea[row] += own.Source * (double)own.Full * (1 - humidity[cell]) * areas[cell];
                    }
                }
            });
            var each = Year / 1_000 / all.Sum();
            return (fallen.Sum() * each, (returned.Sum() + sea.Sum()) * each, sea.Sum() * each);
        }

        /// <summary>The mean rain that the sea and the light give, before anything is asked for, in metres a year.</summary>
        /// <param name="most">As <see cref="AirMoisture.Solve"/> has it.</param>
        public double Derived(int most) => Derive(_context.Rent<float>(Winds.Seasons * _count), most).Derived;

        /// <summary>Writes the year's rain and runoff.</summary>
        public void Fill(float[] rain, float[] runoff)
        {
            // By season, as the ground gives back a dry season's rain and lets a wet one's go.
            var falls = _context.Rent<float>(Winds.Seasons * _count);
            var (mean, derived) = Derive(falls);
            var wanted = (_parameters.Mean ?? derived) * _parameters.Factor;

            // A little sea's rain falls on a few coasts. What is asked for beyond twice of it falls as if the ground were wet.
            var bySea = _parameters.Mean is null ? wanted : Math.Min(wanted, 2 * derived);
            var (share, more) = (mean > 0 ? bySea / mean : 0, 0.0);
            var fromGround = Memory<float>.Empty;
            if (wanted > bySea)
            {
                fromGround = _context.Rent<float>(Winds.Seasons * _count);
                more = (wanted - bySea) / Pattern(fromGround, isWetEverywhere: true).Rain;
            }

            Write(1, double.PositiveInfinity);
            var ceiling = CeilingAt(wanted);
            if (rain.AsSpan().ContainsAnyExceptInRange(0, (float)ceiling))
            {
                Write(Shared(rain, ceiling), ceiling);
            }

            // The year of every cell: so many times what the winds bring, up to a ceiling, by which every season is cut alike.
            void Write(double times, double ceiling)
            {
                var (warmth, cosines, sines) = Temperatures();
                var height = _map.Layer<float>(HeightStage.Layer).Memory;
                _context.For(_count, Grain, (from, to) =>
                {
                    Span<double> cos = stackalloc double[Winds.Seasons];
                    Span<double> sin = stackalloc double[Winds.Seasons];
                    for (var season = 0; season < Winds.Seasons; season++)
                    {
                        (cos[season], sin[season]) = (DetMath.Cos(_winds.PhaseOf(season)), DetMath.Sin(_winds.PhaseOf(season)));
                    }

                    for (var cell = from; cell < to; cell++)
                    {
                        var (year, left) = (0.0, 0.0);
                        var own = rain[cell] * times > ceiling ? ceiling / rain[cell] : times;
                        var ground = warmth.Span[cell] - BodyClimate.Freezing - (_parameters.Lapse * Math.Max(0, height.Span[cell]));
                        for (var season = 0; season < Winds.Seasons; season++)
                        {
                            var at = (season * _count) + cell;
                            var fall = ((falls.Span[at] * share) + (more > 0 ? fromGround.Span[at] * more : 0)) * own;
                            var drying = DryingAt(ground + (cosines.Span[cell] * cos[season]) + (sines.Span[cell] * sin[season]));
                            year += fall;
                            left += fall - (drying > 0 ? fall / Math.Sqrt(1 + (fall / drying * (fall / drying))) : 0);
                        }

                        (rain[cell], runoff[cell]) = ((float)(year / Winds.Seasons), (float)(left / Winds.Seasons));
                    }
                });
            }
        }

        /// <summary>The rain of each of the year's times by itself, which <see cref="Fill"/> adds up: for the weather, which shares a year's rain
        /// out over its seasons. Without the ceiling, which cuts all times of a cell alike.</summary>
        /// <param name="falls">Takes <see cref="Winds.Seasons"/> times every cell, one time after another. All 0 where it never rains.</param>
        public void Seasons(Memory<float> falls)
        {
            var (mean, derived) = Derive(falls);
            var wanted = (_parameters.Mean ?? derived) * _parameters.Factor;
            var bySea = _parameters.Mean is null ? wanted : Math.Min(wanted, 2 * derived);
            var share = mean > 0 ? bySea / mean : 0;
            var fromGround = Memory<float>.Empty;
            var more = 0.0;
            if (wanted > bySea)
            {
                fromGround = _context.Rent<float>(Winds.Seasons * _count);
                more = (wanted - bySea) / Pattern(fromGround, isWetEverywhere: true).Rain;
            }

            _context.For(Winds.Seasons * _count, Grain, (from, to) =>
            {
                for (var at = from; at < to; at++)
                {
                    falls.Span[at] = (float)((falls.Span[at] * share) + (more > 0 ? fromGround.Span[at] * more : 0));
                }
            });
        }

        // How many times its rain every cell below the ceiling gets, so that the body's mean stays when none gets more than that.
        // Each round finds the cells that reach it by the last one's, and ends when they are the same.
        private double Shared(ReadOnlySpan<float> rain, double ceiling)
        {
            var areas = _air.Areas.Span;
            var (all, times) = (0.0, 1.0);
            for (var cell = 0; cell < rain.Length; cell++)
            {
                all += rain[cell] * areas[cell];
            }

            while (true)
            {
                var (below, full) = (0.0, 0.0);
                for (var cell = 0; cell < rain.Length; cell++)
                {
                    if (rain[cell] * times > ceiling)
                    {
                        full += areas[cell];
                    }
                    else
                    {
                        below += rain[cell] * areas[cell];
                    }
                }

                // Where rain falls on too little ground, all of it gets the most there is, and the mean falls short.
                var next = full == 0 || below == 0 ? times : (all - (ceiling * full)) / below;
                if (!(next > times))
                {
                    return times;
                }

                times = next;
            }
        }

        // The rain of every season as the sea gives it. Its mean over the body and the year, and what the light leaves of that.
        private (double Mean, double Derived) Derive(Memory<float> falls, int most = AirMoisture.MostCycles)
        {
            var (mean, fromSea) = _winds.SeaShare > 0 ? Pattern(falls, isWetEverywhere: false, most) : (0, 0);

            // The model knows no light, and a hot sea, or a small one under dry air, would give more water than the light on it can
            // lift. Far below that nothing changes: Earth's rain loses one percent.
            var over = mean > 0 ? fromSea / _winds.SeaShare / Math.Max(1e-9, RainParameters.MostUnder(_parameters.Light)) : 0;
            return (mean, mean / Math.Sqrt(Math.Sqrt(1 + (over * over * over * over))));
        }

        // The rain of every season. Its mean over the body and the year, and that of what rises from the sea.
        private (double Rain, double FromSea) Pattern(Memory<float> falls, bool isWetEverywhere, int most = AirMoisture.MostCycles)
        {
            var (sum, sea) = (0.0, 0.0);
            for (var season = 0; season < Winds.Seasons; season++)
            {
                var (rain, _, fromSea) = Solve(season, isWetEverywhere, falls.Slice(season * _count, _count), most: most);
                (sum, sea) = (sum + rain, sea + fromSea);
            }

            return (sum / Winds.Seasons, sea / Winds.Seasons);
        }

        private (ReadOnlyMemory<float> Mean, ReadOnlyMemory<float> Cosine, ReadOnlyMemory<float> Sine) Temperatures() => (
            _map.Layer<float>(ClimateStage.Temperature).Memory, _map.Layer<float>(ClimateStage.Cosine).Memory, _map.Layer<float>(ClimateStage.Sine).Memory);

        // Sets each cell's air and the flows between them for a season.
        private void Blow(int season, bool isWetEverywhere)
        {
            var belts = _winds.Belts(season);
            var (cos, sin) = (DetMath.Cos(_winds.PhaseOf(season)), DetMath.Sin(_winds.PhaseOf(season)));
            var (warmth, cosines, sines) = Temperatures();
            var height = _map.Layer<float>(HeightStage.Layer).Memory;
            var fresh = season == 0;
            _context.For(_count, Grain, (from, to) =>
            {
                var latitude = _latitude.Span;
                var eastward = _eastward.Span;
                var sea = _winds.Sea.Span;
                var smooth = _smooth.Span;
                for (var cell = from; cell < to; cell++)
                {
                    double at = latitude[cell];
                    var celsius = warmth.Span[cell] + (cosines.Span[cell] * cos) + (sines.Span[cell] * sin) - BodyClimate.Freezing;
                    var ground = celsius - (_parameters.Lapse * Math.Max(0, height.Span[cell]));
                    celsius = Math.Min(celsius - (_parameters.Lapse * smooth[cell]), WarmestAir);
                    var wet = sea[cell] > 0 || isWetEverywhere;

                    // Air on its way to a pole rises, on its way to the equator it sinks: near the equator the less so.
                    var northward = WindBelts.Read(belts.Northward, at) + (WindBelts.Read(belts.Swirl, at) * eastward[cell] / belts.Metres);
                    var poleward = Math.Clamp(northward, -6, 6) * Math.Clamp((at - (WindBelts.Steps / 2)) * (180.0 / WindBelts.Steps / 15), -1, 1);
                    var ice = Math.Clamp((-1 - celsius) / 6, 0, 1);
                    var cool = wet && !isWetEverywhere ? 1 - ((1 - (_cool.Span[cell] * WindBelts.Read(belts.Trades, at))) * (1 - (_coolAlong.Span[cell] * WindBelts.Read(belts.Equator, at)))) : 0;

                    // Under ice no wind moves the water.
                    cool *= 1 - ice;
                    _cells.Span[cell] = new CellAir(
                        (float)(Holds * DetMath.Exp(HoldsMore * (celsius - 25)) / _parameters.Gravity),
                        wet ? (float)(Evaporates * (1 - (0.9 * ice)) * (1 - (CoolKeeps * cool))) : 0,
                        (float)(Rains * DetMath.Exp(WithPoleward * poleward) * (1 - (CoolHoldsDown * cool))),
                        0,
                        (float)(DryingAt(ground) * (1_000 / Year)),
                        !wet);
                    _mixing.Span[cell] = (float)WindBelts.Read(belts.Mixing, at);
                    if (fresh)
                    {
                        _air.Humidity.Span[cell] = wet ? 0.6 : 0.18;
                    }
                }
            });
            var points = _map.Grid.Size + 1;
            _context.For(_stream.Length, 2 * Grain, (from, to) =>
            {
                for (var k = from; k < to; k++)
                {
                    _stream.Span[k] = (float)(_waves.Span[k] * WindBelts.Read(belts.Swirl, _cornerLatitude.Span[k]) / belts.Metres);
                }
            });
            _context.For(_count, Grain / 2, (from, to) =>
            {
                var cells = _cells.Span;
                var sides = _sides.Span;
                var neighbours = _air.Neighbours.Span;
                var weights = _weights.Span;
                var inflow = _air.Inflow.Span;
                var carried = _air.Carried.Span;
                var areas = _air.Areas.Span;
                var thins = _thins.Span;
                var mixing = _mixing.Span;
                var stream = _stream.Span;
                for (var cell = from; cell < to; cell++)
                {
                    var climbs = 0.0;
                    var (face, x, y) = _map.Grid.Place(cell);
                    var corner = (((face * points) + y) * points) + x;
                    for (var slot = 0; slot < BodyGrid.Slots; slot++)
                    {
                        var k = (cell * BodyGrid.Slots) + slot;
                        var other = neighbours[k];

                        // Over a crest goes only what the air can hold up there, or cold high ground would be fed by both sides.
                        var over = Math.Min(1, thins[cell] / thins[other]) * (double)cells[other].Full / belts.Metres;
                        var mixed = weights[k] * 0.5 * (mixing[cell] + mixing[other]) / belts.Metres;
                        var wind = 0.0;
                        if (slot < 4)
                        {
                            var (start, end) = AirMoisture.EndsOf(slot);
                            var round = stream[corner + (start & 1) + ((start >> 1) * points)] - (double)stream[corner + (end & 1) + ((end >> 1) * points)];
                            var side = sides[(cell * 4) + slot];
                            var comes = round - side.Flow(belts);
                            climbs -= comes * side.Rise;
                            wind = Math.Max(0, comes);
                            carried[(cell * 4) + slot] = (float)(wind * over);
                        }

                        inflow[k] = (float)((wind + mixed) * over);
                    }

                    // From a flow over the sides to metres a second, up or down: one or the other. Counted side by side, wind along
                    // a slope would climb over one side and fall over the next, the more the cells are skewed.
                    var up = climbs / (areas[cell] * belts.Metres);
                    ref var own = ref cells[cell];
                    own = own with { Rate = (float)(own.Rate / (1 + (Math.Max(0, -up) / Fall))), Lift = (float)(Math.Max(0, up) / Climb) };
                }
            });
        }

        // Heights as the air meets them: means over some 80 km. Air rises well before a cliff and carries its drops on, so the rain
        // doesn't all fall in one cell. In metres, not in cells: a small body has Earth's heights on far shorter slopes. With the
        // weights of the mixing, as means of the four neighbours reach further along the cells' longer diagonal.
        private Memory<float> Smoothed()
        {
            var height = _map.Layer<float>(HeightStage.Layer).Memory;
            var (now, next) = (_context.Rent<float>(_count), _context.Rent<float>(_count));
            _context.For(_count, 2 * Grain, (from, to) =>
            {
                for (var cell = from; cell < to; cell++)
                {
                    now.Span[cell] = Math.Max(0, height.Span[cell]);
                }
            });

            // Runge, Kutta and Legendre's steps (Meyer, Balsara and Aslam 2014): n of them reach as far as (n² + n) / 2 plain ones, so
            // a small body, whose cells are short, takes some fifty and not 360. In several runs, as a single one spreads a peak into
            // a ring.
            var last = _context.Rent<float>(_count);
            var one = 4 * Math.PI / _count / Stiffest;
            var plain = Evens / (_parameters.Wind.Radius * _parameters.Wind.Radius) / EvenRuns / one;
            var steps = (int)Math.Ceiling((Math.Sqrt(1 + (8 * plain)) - 1) / 2);
            var length = 2 * plain * one / (((double)steps * steps) + steps);
            for (var run = 0; run < EvenRuns; run++)
            {
                for (var step = 1; step <= steps; step++)
                {
                    var (more, less) = (((2.0 * step) - 1) / step, (step - 1.0) / step);
                    _context.For(_count, Grain, (from, to) =>
                    {
                        var values = now.Span;
                        var before = last.Span;
                        var better = next.Span;
                        var neighbours = _air.Neighbours.Span;
                        var weights = _weights.Span;
                        var areas = _air.Areas.Span;
                        for (var cell = from; cell < to; cell++)
                        {
                            var (sum, own) = (0.0, (double)values[cell]);
                            for (var k = cell * BodyGrid.Slots; k < (cell + 1) * BodyGrid.Slots; k++)
                            {
                                sum += weights[k] * (values[neighbours[k]] - own);
                            }

                            better[cell] = (float)((more * (own + (length * sum / areas[cell]))) - (step > 1 ? less * before[cell] : 0));
                        }
                    });
                    (last, now, next) = (now, next, last);
                }
            }

            return now;
        }

        private void Measure()
        {
            var grid = _map.Grid;

            // A face has one corner more along its sides than cells.
            var points = grid.Size + 1;
            _context.For(6 * points, 2, (from, to) =>
            {
                for (var row = from; row < to; row++)
                {
                    for (var column = 0; column < points; column++)
                    {
                        var place = CubeSphere.Direction(row / points, (double)column / grid.Size, (double)(row % points) / grid.Size);
                        _waves.Span[(row * points) + column] = (float)_winds.Waves.Sample(place, out _);
                        _cornerLatitude.Span[(row * points) + column] = (float)WindBelts.Position(DetMath.Asin(place.Z));
                    }
                }
            });
            _context.For(_count, 256, (from, to) =>
            {
                for (var cell = from; cell < to; cell++)
                {
                    var place = grid.Direction(cell);
                    var slope = SlopeAt(cell, place);
                    _thins.Span[cell] = (float)DetMath.Exp(-HoldsMore * _parameters.Lapse * _smooth.Span[cell]);
                    _latitude.Span[cell] = (float)WindBelts.Position(_winds.Latitude.Span[cell]);
                    _winds.Waves.Sample(place, out var eastward);
                    _cool.Span[cell] = (float)_winds.Cool.At(place, out var along);
                    _coolAlong.Span[cell] = (float)along;
                    _eastward.Span[cell] = (float)(eastward / Math.Sqrt((place.X * place.X) + (place.Y * place.Y)));
                    for (var slot = 0; slot < 4; slot++)
                    {
                        var outward = AirMoisture.Side(grid, cell, slot, out var middle, out _, out _);
                        var across = Math.Sqrt((middle.X * middle.X) + (middle.Y * middle.Y));
                        _sides.Span[(cell * 4) + slot] = new Side(
                            (float)(((outward.Y * middle.X) - (outward.X * middle.Y)) / across),
                            (float)((outward.Z * across) - (middle.Z * ((outward.X * middle.X) + (outward.Y * middle.Y)) / across)),
                            (float)WindBelts.Position(DetMath.Asin(middle.Z)),
                            (float)double3.Dot(slope, middle - place));
                    }
                }
            });
        }

        // The slope that fits the heights around a cell best, the nearer ones more: right for an even slope however the cells lie,
        // also over a face's edge, where they lean the other way.
        private double3 SlopeAt(int cell, double3 place)
        {
            var (x, z) = (place.X * place.X) + (place.Y * place.Y) > 0.5
                ? (new double3(-place.Y, place.X, 0), new double3(-place.Z * place.X, -place.Z * place.Y, (place.X * place.X) + (place.Y * place.Y)))
                : (new double3(0, -place.Z, place.Y), new double3((place.Y * place.Y) + (place.Z * place.Z), -place.X * place.Y, -place.X * place.Z));
            var (xx, xz, zz, xh, zh) = (0.0, 0.0, 0.0, 0.0, 0.0);
            for (var k = cell * BodyGrid.Slots; k < (cell + 1) * BodyGrid.Slots; k++)
            {
                var other = _air.Neighbours.Span[k];
                if (other != cell)
                {
                    var away = _map.Grid.Direction(other) - place;
                    var (along, across, near) = (double3.Dot(away, x), double3.Dot(away, z), 1 / double3.Dot(away, away));
                    var higher = ((double)_smooth.Span[other] - _smooth.Span[cell]) * near;
                    (xx, xz, zz) = (xx + (along * along * near), xz + (along * across * near), zz + (across * across * near));
                    (xh, zh) = (xh + (along * higher), zh + (across * higher));
                }
            }

            var all = 1 / ((xx * zz) - (xz * xz));
            return (x * (((xh * zz) - (zh * xz)) * all)) + (z * (((zh * xx) - (xh * xz)) * all));
        }

        private readonly record struct Side(float East, float North, float Middle, float Rise)
        {
            // What the belts carry out over a side, in m/s times its length on the unit sphere.
            public double Flow(WindBelts belts) => (East * WindBelts.Read(belts.Eastward, Middle)) + (North * WindBelts.Read(belts.Northward, Middle));
        }
    }
}
