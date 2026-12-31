using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>One read of a body's weather, at places all over a body like Earth and minutes apart: <c>Weather.At</c> on the first day,
/// <c>Weather.AtDay9000</c> long after and <c>Weather.AtQuarter</c> with systems a quarter as large, which both must cost the same, and
/// <c>Weather.Air</c> for the air at a spot with its gust, <c>Weather.AirAloft</c> at 500 m, where there are thermals, <c>Weather.MeanWind</c> without. <c>Weather.Strikes</c> lists the lightning within 20 km for one Tick. The aim is 2 µs a read of
/// the weather and 5 µs one with gusts.</summary>
internal sealed class WeatherRead(string kind) : Benchmark
{
    private const long Day = 86_400_000_000;

    // One body for all of them: only its Climate counts here, not how it was baked.
    private static (BodyWeather Earths, BodyWeather Quarter)? _made;

    private BodyWeather? _weather;

    private readonly double3[] _places = new double3[4_096];

    public override string Name => "Weather." + kind;

    public override int OperationsPerInvoke => _places.Length;

    private readonly LightningStrike[] _strikes = new LightningStrike[16];

    public double Sum { get; private set; }

    public static Benchmark[] All() => [new WeatherRead("At"), new WeatherRead("AtDay9000"), new WeatherRead("AtQuarter"), new WeatherRead("Air"), new WeatherRead("AirAloft"), new WeatherRead("MeanWind"), new WeatherRead("Strikes")];

    public override void Setup(BenchContext context)
    {
        _made ??= Make();
        _weather = kind == "AtQuarter" ? _made.Value.Quarter : _made.Value.Earths;
        var random = context.Random();
        for (var k = 0; k < _places.Length; k++)
        {
            var (z, turn) = ((2 * random.NextDouble()) - 1, 2 * Math.PI * random.NextDouble());
            var across = Math.Sqrt(1 - (z * z));
            _places[k] = new double3(across * DetMath.Cos(turn), across * DetMath.Sin(turn), z);
        }
    }

    public override void Invoke()
    {
        var weather = _weather!;
        var from = kind == "AtDay9000" ? 9_000 * Day : Day;
        var sum = 0.0;
        for (var k = 0; k < _places.Length; k++)
        {
            var time = new UniverseTime(from + (k * 60_000_000L));
            sum += kind switch
            {
                "AirAloft" => weather.Air(_places[k], 500, WindTime.AtRealPace(time)).Wind.X,
                "Air" => weather.Air(_places[k], 10, WindTime.AtRealPace(time)).Wind.X,
                "MeanWind" => weather.MeanWind(_places[k], 10, WindTime.AtRealPace(time)).X,
                "Strikes" => weather.Strikes(new LightningSearch { Direction = _places[k], From = time, To = time + 50_000 }, _strikes, out _),
                _ => weather.At(_places[k], 0, time).Wind.X,
            };
        }

        Sum = sum;
    }

    private static (BodyWeather Earths, BodyWeather Quarter) Make()
    {
        using var pool = new GenerationPool(new GenerationPoolOptions { Priority = ThreadPriority.Normal });
        using var bakes = new BodyBakes(pool);
        var body = bakes.Request(BodyRecipe.Temperate with { Seed = 47 });
        while (body.Coarse is null)
        {
            if (body.State is BodyBakeState.Failed)
            {
                throw new InvalidOperationException("The body could not be made.");
            }

            bakes.Integrate();
            Thread.Sleep(1);
        }

        return (new BodyWeather(body.Coarse, body.Recipe), new BodyWeather(body.Coarse, body.Recipe, new WeatherRecipe { Size = 0.25 }));
    }
}
