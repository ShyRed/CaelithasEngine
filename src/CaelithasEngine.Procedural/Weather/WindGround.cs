using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>What the ground at a spot does to the wind over it.</summary>
/// <remarks>A body's own comes from its Body Map (<see cref="BodyWeather.GroundAt"/>), so it knows ranges and wide valleys, not the hill behind
/// the house. Who knows better says so: a glider hands in the slope of the exact ground below it.</remarks>
/// <example>
/// <code>
/// var ground = weather.GroundAt(direction) with { Slope = up };         // up: metres it climbs for each metre along the ground
/// var lift = double3.Dot(weather.Air(direction, 30, clock.WindNow, ground).Wind, direction);
/// </code>
/// </example>
[GameplayOutput]
public readonly record struct WindGround
{
    /// <summary>Creates level open ground, such as a meadow on a plain.</summary>
    public WindGround()
    {
    }

    /// <summary>How the ground climbs: along the way up, as long as the metres it climbs for each metre along the ground, in the body-fixed frame.
    /// 0 for level ground.</summary>
    public double3 Slope { get; init; }

    /// <summary>How many metres it stands above the land around it, some hundred kilometres wide. Less than 0 in a hollow or a valley.</summary>
    public double Above { get; init; }

    /// <summary>The roughness of the ground, in metres, as the logarithmic law of the wind has it: 0.0002 for a sea, 0.03 for grass, 1 for a
    /// forest.</summary>
    public double Roughness { get; init; } = 0.03;

    /// <summary>How well the ground warms the air over it in the sun, 0 to 1.5: dark dry ground 1, a meadow 0.7, a forest 0.5, water 0. Thermals rise where it
    /// is high.</summary>
    public double Heats { get; init; } = 0.7;

    /// <summary>What the slopes of the land around climb in the mean, in the unit of <see cref="SunWinds.ClimbsOn"/>.</summary>
    internal double Sinks { get; init; }
}
