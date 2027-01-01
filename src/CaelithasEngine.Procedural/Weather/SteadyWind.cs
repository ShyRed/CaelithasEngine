using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>An Atmosphere with one wind that a game chooses, for a body without a Body Map, a fixed scene or a game without weather. It gusts, and
/// slows down towards the ground, by the same laws as a <see cref="BodyWeather"/>.</summary>
/// <example>
/// <code>
/// IAtmosphere air = new SteadyWind(atmosphere) { Mean = new double3(0, 6, 0), Seed = 7 };
/// var push = air.Wind(direction, altitude: 5, clock.WindNow);
/// </code>
/// </example>
/// <param name="still">The Atmosphere, such as the Atmosphere Generator's.</param>
[Deterministic]
[GameplayOutput]
public sealed class SteadyWind(IAtmosphere still) : IAtmosphere, IGustSource
{
    private readonly IAtmosphere _still = still ?? throw new ArgumentNullException(nameof(still));

    /// <summary>A wind in the air that a description tells of.</summary>
    /// <param name="still">The air, such as <see cref="AtmosphereDesc.Earth"/> on the body's radius.</param>
    public SteadyWind(AtmosphereDesc still)
        : this(new Described(still))
    {
    }

    /// <summary>The wind at 10 m over open land, m/s in the body-fixed frame; of it only what is level counts at a place.</summary>
    public double3 Mean { get; init; }

    /// <summary>Times how much it gusts, 0 to 3: 0 for a wind that never changes.</summary>
    public double Gustiness { get; init; } = 1;

    /// <summary>The ground, the same everywhere.</summary>
    public WindGround Ground { get; init; } = new();

    /// <summary>Picks the gusts.</summary>
    public Seed Seed { get; init; }

    /// <inheritdoc/>
    public AtmosphereDesc Desc => _still.Desc;

    /// <inheritdoc/>
    public double Density(double altitude) => _still.Density(altitude);

    /// <inheritdoc/>
    [HotPath]
    public double3 Wind(double3 direction, double altitude, WindTime time) => Air(direction, altitude, time, Ground).Wind;

    /// <inheritdoc/>
    [HotPath]
    public double3 MeanWind(double3 direction, double altitude, WindTime time) => GroundWind.At(Mean - (direction * double3.Dot(Mean, direction)), direction, altitude, Ground, out _);

    /// <inheritdoc/>
    [HotPath]
    public GustPatterns GustsAt(double3 direction, double altitude, WindTime time) => GustsAt(direction, altitude, time, Ground);

    /// <summary>The air at a spot over ground that the caller knows, mean and gust apart.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="time">The instant.</param>
    /// <param name="ground">The ground there.</param>
    [HotPath]
    public AirSample Air(double3 direction, double altitude, WindTime time, in WindGround ground)
    {
        var gusts = GustsAt(direction, altitude, time, ground);
        return new(gusts.Mean, gusts.OldShare + gusts.NewShare > 0 ? gusts.At(direction, direction * (Desc.GroundRadius + Math.Max(0, altitude))) : default);
    }

    private GustPatterns GustsAt(double3 direction, double altitude, WindTime time, in WindGround ground)
    {
        var open = Mean - (direction * double3.Dot(Mean, direction));
        var mean = GroundWind.At(open, direction, altitude, ground, out var spread);
        if (Gustiness <= 0)
        {
            return default(GustPatterns) with { Mean = mean };
        }

        var carries = GroundWind.CarriesAt(open, ground);
        return WindGusts.At(Seed, Math.Max(0, altitude), time.Gusts, carries, carries, mean, spread * (Math.Min(3, Gustiness) * WindGusts.ShareAt(time.Rate)));
    }

    private sealed class Described(AtmosphereDesc desc) : IAtmosphere
    {
        public AtmosphereDesc Desc => desc;

        public double Density(double altitude) => desc.Density(altitude);
    }
}
