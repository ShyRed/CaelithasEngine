using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>What the weather asks of a place's Climate, on a coarse grid: the prevailing wind as one wave a year, and how often each
/// Kind comes. All of it is read at once.</summary>
[Deterministic]
internal sealed class WeatherGround
{
    /// <summary>Cells along a face: 300 km on Earth, where the finest wave of the prevailing wind is 3,300 km long.</summary>
    public const int Size = 32;

    // The wind's mean, cosine and sine, three axes each; what the day swings by; the rain's two waves a year; how much is sea; then three numbers a Kind.
    private const int Swing = 9;
    private const int Year = 10;
    private const int Sea = 14;
    private const int Winds = 15;
    private const int PerKind = 3;

    // A place whose rain comes from so few systems gets the whole year's in a few hours; fewer would make floods out of nothing.
    public const double FewestWet = 0.04;

    private readonly BodyGrid _grid = BodyGrid.Whole(Size);
    private readonly float[] _values;
    private readonly int _each;

    /// <summary>Works it out.</summary>
    /// <param name="map">The body.</param>
    /// <param name="recipe">What it was made from.</param>
    /// <param name="climate">Its Climate.</param>
    /// <param name="kinds">The Kinds of Weather System it has.</param>
    /// <param name="seasons">Times how far wet and dry seasons lie apart; 0 for none.</param>
    /// <param name="context">The run whose threads and memory it uses.</param>
    public WeatherGround(BodyMap map, in BodyRecipe recipe, BodyClimate climate, IReadOnlyList<WeatherKind> kinds, double seasons, GenContext context)
    {
        _each = Winds + (PerKind * kinds.Count);
        _values = new float[_each * _grid.Count];
        var input = WindInput.Of(recipe, BodyNature.Of(recipe));
        Belts = input.Belts;
        var winds = new Winds(input, map, context);

        // A wind is a sum over its belts' tables, so the yearly wave of the tables gives the yearly wave of the wind.
        var (steady, cosines, sines) = (new WindBelts(input.Radius), new WindBelts(input.Radius), new WindBelts(input.Radius));
        for (var season = 0; season < Climate.Winds.Seasons; season++)
        {
            var (belts, phase) = (winds.Belts(season), winds.PhaseOf(season));
            Add(steady, belts, 1.0 / Climate.Winds.Seasons);
            Add(cosines, belts, 2 * DetMath.Cos(phase) / Climate.Winds.Seasons);
            Add(sines, belts, 2 * DetMath.Sin(phase) / Climate.Winds.Seasons);
        }

        var height = new BodyField(map, HeightStage.Layer, unfinished: false, isForSamples: true);
        var years = seasons > 0 ? RainYear.Over(map, recipe, _grid, seasons, context) : [];
        context.For(_grid.Count, 128, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                var place = _grid.Direction(cell);
                var row = _values.AsSpan(cell * _each, _each);
                var across = Math.Sqrt((place.X * place.X) + (place.Y * place.Y));
                var (east, north) = (new double3(-place.Y / across, place.X / across, 0), new double3(-place.Z * place.X / across, -place.Z * place.Y / across, across));
                Put(row, 0, WindOf(steady));
                Put(row, 3, WindOf(cosines));
                Put(row, 6, WindOf(sines));

                double3 WindOf(WindBelts belts)
                {
                    var (eastward, northward) = winds.At(belts, place);
                    return (east * eastward) + (north * northward);
                }

                var latitude = DetMath.Asin(place.Z);
                var up = height.Sample(place);
                var here = new WeatherPlace
                {
                    Latitude = latitude,
                    Belt = Math.Abs(latitude) / (Math.PI / 2) * input.Belts,
                    Belts = input.Belts,
                    Temperature = climate.MeanAt(place, Math.Max(0, up)),
                    Rain = climate.RainAt(place),
                    Sea = up < 0 ? 1 : 0,
                };
                row[Sea] = (float)here.Sea;
                row[Swing] = (float)WeatherSun.SwingOf(here.Sea, here.Rain);
                var year = years.Length > 0 ? years[cell] : default;
                (row[Year], row[Year + 1], row[Year + 2], row[Year + 3]) = (year.Cosine, year.Sine, year.CosineTwice, year.SineTwice);
                for (var kind = 0; kind < kinds.Count; kind++)
                {
                    var chance = kinds[kind].ComesTo(here);
                    var share = Math.Max(0, chance.RainShare);
                    row[Winds + (PerKind * kind)] = (float)Math.Clamp(chance.Systems, 0, 1);
                    row[Winds + (PerKind * kind) + 1] = (float)Math.Clamp(chance.Wet, FewestWet, 1);
                    row[Winds + (PerKind * kind) + 2] = (float)share;
                }
            }
        });

        static void Add(WindBelts to, WindBelts from, double share)
        {
            for (var k = 0; k <= WindBelts.Steps; k++)
            {
                to.Eastward[k] += share * from.Eastward[k];
                to.Northward[k] += share * from.Northward[k];
                to.Swirl[k] += share * from.Swirl[k];
            }
        }

        static void Put(Span<float> row, int at, double3 value) => (row[at], row[at + 1], row[at + 2]) = ((float)value.X, (float)value.Y, (float)value.Z);
    }

    /// <summary>Belts of wind from the equator to a pole.</summary>
    public double Belts { get; }

    /// <summary>Reads a place.</summary>
    /// <param name="place">The unit direction.</param>
    /// <param name="cosine">Of the season's angle.</param>
    /// <param name="sine">And its sine.</param>
    /// <param name="chances">Takes one a Kind; the rain's shares as they are, not yet of one.</param>
    /// <param name="swing">Takes what the day swings by, <see cref="WeatherSun.SwingOf"/>.</param>
    /// <param name="year">Takes how much it rains at this time of year against the mean.</param>
    /// <param name="sea">Takes 1 at sea, 0 on land.</param>
    /// <returns>The prevailing wind, level with the ground, m/s.</returns>
    [HotPath]
    public double3 Read(double3 place, double cosine, double sine, Span<WeatherChance> chances, out double swing, out double year, out double sea)
    {
        (swing, sea) = (0, 0);
        var (once, onceSine, twice, twiceSine) = (0.0, 0.0, 0.0, 0.0);
        Span<int> cells = stackalloc int[BodyField.MostCells];
        Span<double> weights = stackalloc double[BodyField.MostCells];
        var count = BodyField.CellsAt(_grid, place, cells, weights);
        var wind = default(double3);
        chances.Clear();
        for (var k = 0; k < count; k++)
        {
            var row = _values.AsSpan(cells[k] * _each, _each);
            var weight = weights[k];
            swing += weight * row[Swing];
            sea += weight * row[Sea];
            (once, onceSine) = (once + (weight * row[Year]), onceSine + (weight * row[Year + 1]));
            (twice, twiceSine) = (twice + (weight * row[Year + 2]), twiceSine + (weight * row[Year + 3]));
            wind += new double3(
                row[0] + (row[3] * cosine) + (row[6] * sine), row[1] + (row[4] * cosine) + (row[7] * sine), row[2] + (row[5] * cosine) + (row[8] * sine)) * weight;
            for (var kind = 0; kind < chances.Length; kind++)
            {
                var at = Winds + (PerKind * kind);
                ref var chance = ref chances[kind];
                chance = new(chance.Systems + (weight * row[at]), chance.Wet + (weight * row[at + 1]), chance.RainShare + (weight * row[at + 2]));
            }
        }

        // Twice the angle by the angle's own cosine and sine. Rounding alone could take it below 0.
        year = Math.Max(0, 1 + (once * cosine) + (onceSine * sine) + (twice * ((cosine * cosine) - (sine * sine))) + (twiceSine * 2 * sine * cosine));
        return wind - (place * double3.Dot(wind, place));
    }

    /// <summary>The year's mean wind to the east along a parallel.</summary>
    /// <param name="sine">The sine of its latitude.</param>
    public double EastwardAt(double sine)
    {
        const int Around = 32;
        var across = Math.Sqrt(1 - (sine * sine));
        var sum = 0.0;
        for (var k = 0; k < Around; k++)
        {
            var (cos, sin) = (DetMath.Cos((k + 0.5) * (2 * Math.PI / Around)), DetMath.Sin((k + 0.5) * (2 * Math.PI / Around)));
            var wind = Read(new double3(across * cos, across * sin, sine), 0, 0, [], out _, out _, out _);
            sum += (wind.Y * cos) - (wind.X * sin);
        }

        return sum / Around;
    }
}
