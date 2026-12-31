using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>Where and when lightning strikes.</summary>
/// <remarks>
/// <para>
/// The ground is cut into cells of 100 km² and time into beats of 20 s. In each there may be one strike, at a place and an instant that the Seed draws,
/// and it is one if another draw lies under how likely the weather makes it just there and then. So a strike is there or not by itself, whoever asks,
/// for whatever area and span, in any order. Weather with more lightning than one each has several layers of them, told apart by their numbers.
/// </para>
/// <para>How likely follows from the shower's rain: over land one flash to the ground comes with some 200,000 t of it, over warm sea with fifty times as
/// much (Petersen and Rutledge 1998). Light rain and cold air have none.</para>
/// </remarks>
[Deterministic]
internal static class WeatherLightning
{
    /// <summary>Microseconds of a beat.</summary>
    public const long Beat = 20_000_000;

    /// <summary>What a cell and a beat hold at most: strikes a second for each square metre, if there is always one.</summary>
    public const double Most = 1 / (Cell * (Beat / 1e6));

    /// <summary>The most layers there are.</summary>
    public const int MostLayers = 100;

    // Square metres.
    private const double Cell = 1e8;

    // Kilograms of rain with each flash to the ground.
    private const double OverLand = 2e8;
    private const double OverSea = 1e10;

    /// <summary>Strikes a second for each square metre.</summary>
    /// <param name="showers">The showers' rain, in metres a second.</param>
    /// <param name="sea">1 at sea, 0 on land.</param>
    /// <param name="celsius">The air near the ground.</param>
    [HotPath]
    public static double Likely(double showers, double sea, double celsius) =>
        showers * 1_000 * (((1 - sea) / OverLand) + (sea / OverSea)) * WeatherCurves.Rise(((showers * 3.6e6) - 1) / 4) * WeatherCurves.Rise((celsius - 5) / 10);

    /// <summary>The first candidates of a search, or none of a beat: see <see cref="MoveNext"/>.</summary>
    public ref struct Candidates
    {
        private readonly Seed _seed;
        private readonly LightningSearch _search;
        private readonly double _latitude;
        private readonly double _turns;
        private readonly double _reach;
        private readonly double _cosine;
        private readonly double _width;
        private readonly double _height;
        private readonly double _perSquare;
        private readonly int _south;
        private readonly int _north;
        private readonly long _beat;
        private readonly int _layers;
        private int _layer;
        private int _row;
        private int _cells;
        private int _next;
        private int _last;
        private double _low;
        private double _rise;
        private Seed _own;

        public Candidates(Seed seed, in LightningSearch search, double radius, long beat, int layers)
        {
            (_seed, _search, _beat, _layers) = (seed, search, beat, layers);
            _reach = Math.Min(Math.PI, search.Radius / radius);
            _cosine = DetMath.Cos(_reach);
            _latitude = DetMath.Asin(Math.Clamp(search.Direction.Z, -1, 1));
            _turns = DetMath.Atan2(search.Direction.Y, search.Direction.X) / (2 * Math.PI);
            var (sine, across) = (DetMath.Sin(Math.Min(_reach, Math.PI / 2)), DetMath.Cos(_latitude));
            _width = _reach >= Math.PI / 2 || sine >= across ? 0.5 : DetMath.Asin(sine / across) / (2 * Math.PI);
            var rows = Math.Max(2, (int)Math.Round(Math.PI * radius / Math.Sqrt(Cell)));
            _height = Math.PI / rows;
            _perSquare = 2 * Math.PI * radius * radius / Cell;
            _south = Math.Max(0, (int)Math.Floor((_latitude - _reach + (Math.PI / 2)) / _height));
            _north = Math.Min(rows - 1, (int)Math.Floor((_latitude + _reach + (Math.PI / 2)) / _height));
            (_row, _next, _last) = (_south - 1, 0, -1);
        }

        /// <summary>What the weather's likelihood has to lie above, in <see cref="Most"/>: its layer and a draw, 0 to 1, times what the cell lacks or has more than 100 km².</summary>
        public double Draw { get; private set; }

        public LightningStrike Current { get; private set; }

        [HotPath]
        public bool MoveNext()
        {
            while (true)
            {
                while (_next <= _last)
                {
                    var layer = _layer;
                    var cell = ((_next % _cells) + _cells) % _cells;
                    var own = _own.At((ulong)cell).At((ulong)_beat);
                    own = layer == 0 ? own : own.At((ulong)(layer + 3));
                    if (++_layer >= _layers)
                    {
                        (_layer, _next) = (0, _next + 1);
                    }

                    var place = own.At(0);
                    var time = new UniverseTime((_beat * Beat) + (long)(own.At(1).ToUnitDouble() * Beat));
                    if (time < _search.From || time >= _search.To)
                    {
                        continue;
                    }

                    var z = Math.Clamp(_low + (_rise * place.ToUnitDouble()), -1, 1);
                    var turn = 2 * Math.PI * ((cell + own.At(2).ToUnitDouble()) / _cells);
                    var across = Math.Sqrt(1 - (z * z));
                    var direction = new double3(across * DetMath.Cos(turn), across * DetMath.Sin(turn), z);
                    if (double3.Dot(direction, _search.Direction) >= _cosine)
                    {
                        Draw = (layer + own.ToUnitDouble()) * _cells / (_perSquare * _rise);
                        Current = new LightningStrike(direction, time, own.At(3).ToUnitDouble());
                        return true;
                    }
                }

                if (++_row > _north)
                {
                    return false;
                }

                // A row of cells of one area, as near to 100 km² as a whole number of them comes.
                var from = (_row * _height) - (Math.PI / 2);
                _low = DetMath.Sin(from);
                _rise = DetMath.Sin(from + _height) - _low;
                _cells = Math.Max(1, (int)Math.Round(_perSquare * _rise));
                _own = _seed.At((ulong)_row);
                (_next, _last) = ((int)Math.Floor((_turns - _width) * _cells), (int)Math.Floor((_turns + _width) * _cells));
                if (_last - _next + 1 >= _cells)
                {
                    (_next, _last) = (0, _cells - 1);
                }
            }
        }
    }
}
