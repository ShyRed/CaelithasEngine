using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>The weather at a place and time, from <see cref="BodyWeather.At"/>.</summary>
[GameplayOutput]
public readonly record struct WeatherSample
{
    /// <summary>The wind of the area, as a station on open level land measures it at 10 m, in m/s along the axes of the body-fixed frame:
    /// where it blows to, without its gusts. What of it blows at a spot is <see cref="BodyWeather.Air(double3, double, CaelithasEngine.Universe.Atmospheres.WindTime)"/>.</summary>
    public double3 Wind { get; init; }

    /// <summary>How much it gusts about the mean, 0 for steady to 1 for between still air and twice as much.</summary>
    public double Gusts { get; init; }

    /// <summary>The air's temperature near the ground, in kelvin: the day's mean, as the time of day isn't in it.</summary>
    public double Temperature { get; init; }

    /// <summary>What falls just now, rain and snow as water, in metres a second. Times 3.6 million it is millimetres an hour: 1 is
    /// steady rain, 10 heavy.</summary>
    public double Precipitation { get; init; }

    /// <summary>How much of it is snow, 0 to 1.</summary>
    public double SnowShare { get; init; }
}
