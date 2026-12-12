using Brutal.Numerics;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Rails;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One <see cref="KeplerSolver.Solve"/> per operation over 1,024 mean anomalies and eccentricities from 0 to 0.999, a
/// quarter of them within a milliradian of periapsis, where high eccentricities are hardest. Budget: 200 ns per body
/// (M2 slice 4).
/// </summary>
internal sealed class KeplerSolve : Benchmark
{
    private const int Inputs = 1024;

    private double[] _meanAnomaly = [];
    private double[] _eccentricity = [];
    private double _sum;

    public override string Name => "Universe.Kepler";

    public override int OperationsPerInvoke => Inputs;

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        _meanAnomaly = new double[Inputs];
        _eccentricity = new double[Inputs];
        for (var i = 0; i < Inputs; i++)
        {
            _meanAnomaly[i] = i % 4 == 0 ? random.NextDouble() * 1e-3 : random.NextDouble() * 2 * Math.PI;
            _eccentricity[i] = random.NextDouble() * KeplerSolver.MaxBoundEccentricity;
        }
    }

    public override void Invoke()
    {
        var sum = 0.0;
        for (var i = 0; i < Inputs; i++)
        {
            sum += KeplerSolver.Solve(_meanAnomaly[i], _eccentricity[i]);
        }

        _sum += sum;
    }
}

/// <summary>
/// One Tick of Rails for 1,024 bodies: each <see cref="Orbit.PositionAt"/>, the solve and the turn into the parent's
/// axes, at the next Tick's Universe Time. Eccentricities from 0 to 0.3, as planets and moons have. Reported per body.
/// </summary>
internal sealed class OrbitPositions : Benchmark
{
    private const int Bodies = 1024;

    private Orbit[] _orbits = [];
    private double3 _sum;
    private long _time;

    public override string Name => "Universe.OrbitPosition";

    public override int OperationsPerInvoke => Bodies;

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        _orbits = new Orbit[Bodies];
        for (var i = 0; i < Bodies; i++)
        {
            var elements = new OrbitElements
            {
                Eccentricity = random.NextDouble() * 0.3,
                Inclination = random.NextDouble() * 0.2,
                AscendingNode = random.NextDouble() * 2 * Math.PI,
                ArgumentOfPeriapsis = random.NextDouble() * 2 * Math.PI,
                MeanAnomalyAtEpoch = random.NextDouble() * 2 * Math.PI,
            };
            _orbits[i] = Orbit.Physical(2e30, 6e24, 5e10 + (random.NextDouble() * 5e12), elements);
        }
    }

    public override void Invoke()
    {
        var now = new UniverseTime(_time += 33_333);
        var sum = default(double3);
        for (var i = 0; i < _orbits.Length; i++)
        {
            sum += _orbits[i].PositionAt(now);
        }

        _sum += sum;
    }
}

/// <summary>
/// One rise search on an Earth-like home body: a moonrise 45 minutes before sunrise at latitude 40°, within 60 days, for
/// the sample's pinned moon (about 5° across, 27.3-day period). Authoring-time work, measured so its cost stays known.
/// </summary>
internal sealed class RiseSearchOnce : Benchmark
{
    private HomeSky _sky;
    private double _sum;

    public override string Name => "Universe.RiseSearch";

    public override void Setup(BenchContext context)
    {
        const double degree = Math.PI / 180;
        const long day = 86_400_000_000;
        var home = Orbit.Physical(1.988_47e30, 5.972_2e24, 1.495_978_707e11, default);
        var siderealDay = (long)((Int128)day * home.PeriodMicroseconds / (home.PeriodMicroseconds + day));
        var moon = Orbit.Pinned(1.7374e6 / Math.Tan(2.5 * degree), 2_360_591_500_000, new OrbitElements { Eccentricity = 0.0549, Inclination = 5.145 * degree, MeanAnomalyAtEpoch = 3 });
        _sky = new HomeSky
        {
            Orbit = home,
            Spin = Spin.FromOrbit(home, 23.44 * degree, siderealDay, 0),
            Radius = 6.371e6,
            SunRadius = 6.957e8,
            MoonOrbit = moon,
            MoonRadius = 1.7374e6,
            Refraction = HomeSky.StandardRefraction,
        };
    }

    public override void Invoke()
    {
        _sky.TryFindMoonriseBeforeSunrise(40, 2_700_000_000, UniverseTime.Epoch, 60 * 86_400_000_000L, out var plan);
        _sum += plan.LongitudeDegrees;
    }
}
