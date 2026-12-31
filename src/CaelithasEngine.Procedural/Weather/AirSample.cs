using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>The air that moves at a spot, from <see cref="BodyWeather.Air(double3, double, CaelithasEngine.Universe.Atmospheres.WindTime)"/>. All in m/s in the
/// body-fixed frame.</summary>
/// <param name="Mean">The wind over some minutes, as the ground there lets it through. Over ground that climbs with the wind it rises.</param>
/// <param name="Gust">What the gust of this second adds to it.</param>
/// <param name="Thermal">What a thermal adds: straight up in its core, slowly down far round it, and nothing below 30 m.</param>
[GameplayOutput]
public readonly record struct AirSample(double3 Mean, double3 Gust, double3 Thermal = default)
{
    /// <summary>All of it: what pushes a sail.</summary>
    public double3 Wind => Thermal == default ? Mean + Gust : Mean + Gust + Thermal;
}
