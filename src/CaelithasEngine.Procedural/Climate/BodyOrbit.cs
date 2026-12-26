using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Stars;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>What a body's place in its Star System means for its Climate: how much light it gets, and when.</summary>
/// <remarks>
/// It holds no instant: the same Bake serves every year, and <see cref="BodyClimate.SeasonAt"/> tells the time of year from the
/// Rails. A moon has the light and the year of the planet it goes round.
/// </remarks>
/// <example>
/// <code>
/// var recipe = new BodyRecipe { Seed = seed, Radius = body.Radius, Mass = body.Mass, Orbit = BodyOrbit.Of(system, index) };
/// </code>
/// </example>
[Deterministic]
public readonly record struct BodyOrbit : IRecipe
{
    /// <summary>Creates Earth's; change it with <c>with</c>.</summary>
    public BodyOrbit()
    {
    }

    /// <summary>The star's light at the orbit's mean distance, in W/m².</summary>
    public double Light { get; init; } = 1_361;

    /// <summary>The light at the inner edge of the star's Habitable Zone, in W/m²: with more a sea boils away.</summary>
    public double MostLight { get; init; } = 1_413;

    /// <summary>The light at the outer edge of the star's Habitable Zone, in W/m²: with less no greenhouse of carbon dioxide
    /// keeps a sea open.</summary>
    public double LeastLight { get; init; } = 477;

    /// <summary>The orbit's eccentricity, 0 to 0.999.</summary>
    public double Eccentricity { get; init; } = 0.0167;

    /// <summary>The angle between the pole and the orbit's normal, in radians, 0 to π. Above π/2 the body turns
    /// backwards.</summary>
    public double Tilt { get; init; } = 23.44 * Math.PI / 180;

    /// <summary>The angle along the orbit from periapsis to midsummer in the north, in radians.</summary>
    public double Midsummer { get; init; } = 167.1 * Math.PI / 180;

    /// <summary>The sidereal day, in seconds.</summary>
    public double Day { get; init; } = 86_164;

    /// <summary>The year, in seconds.</summary>
    public double Year { get; init; } = 31_558_150;

    /// <summary>The solar day against the year: 1 or more when the star hardly moves in the sky, as on a body that keeps one
    /// face to it.</summary>
    internal double DayOfYear
    {
        get
        {
            var turns = (Year / Day) - (Tilt > Math.PI / 2 ? -1 : 1);
            return Math.Abs(turns) < 1 ? 1 : 1 / Math.Abs(turns);
        }
    }

    /// <summary>The orbit of a body of a generated Star System.</summary>
    /// <param name="system">The Star System.</param>
    /// <param name="body">The body's index in <see cref="StarSystem.Bodies"/>.</param>
    public static BodyOrbit Of(StarSystem system, int body)
    {
        ArgumentNullException.ThrowIfNull(system);
        var around = AroundStar(system, body);
        var turn = Rotation.Normalize(system.Bodies[body].Spin.Pole);
        var pole = new double3(
            2 * ((turn.X * turn.Z) + (turn.W * turn.Y)), 2 * ((turn.Y * turn.Z) - (turn.W * turn.X)), 1 - (2 * ((turn.X * turn.X) + (turn.Y * turn.Y))));
        var away = TowardsPeriapsis(around.Elements);
        var ahead = double3.Cross(around.Normal, away);

        // The pole leans towards the star at midsummer, so away from where the body stands.
        var (alongAway, alongAhead) = (-double3.Dot(pole, away), -double3.Dot(pole, ahead));
        var lean = Math.Sqrt((alongAway * alongAway) + (alongAhead * alongAhead));
        var zone = system.HabitableZone;
        return new BodyOrbit
        {
            Light = LightAt(system.Star, around.SemiMajorAxis),
            MostLight = LightAt(system.Star, zone.Inner),
            LeastLight = LightAt(system.Star, zone.Outer),
            Eccentricity = around.Elements.Eccentricity,
            Tilt = DetMath.Atan2(lean, double3.Dot(pole, around.Normal)),
            Midsummer = lean > 1e-9 ? DetMath.Atan2(alongAhead, alongAway) : 0,
            Day = system.Bodies[body].Spin.PeriodMicroseconds / 1e6,
            Year = around.PeriodMicroseconds / 1e6,
        };
    }

    /// <summary>The orbit that carries a body round its star: its own, or for a moon its planet's.</summary>
    /// <param name="system">The Star System.</param>
    /// <param name="body">The body's index in <see cref="StarSystem.Bodies"/>.</param>
    public static Orbit AroundStar(StarSystem system, int body)
    {
        ArgumentNullException.ThrowIfNull(system);
        while (system.Bodies[body].Parent >= 0)
        {
            body = system.Bodies[body].Parent;
        }

        return system.Bodies[body].Orbit;
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Light);
        writer.Write(MostLight);
        writer.Write(LeastLight);
        writer.Write(Eccentricity);
        writer.Write(Tilt);
        writer.Write(Midsummer);
        writer.Write(Day);
        writer.Write(Year);
    }

    internal BodyOrbit Nearest(string name) =>
        double.IsFinite(Midsummer) && Day > 0 && double.IsFinite(Day) && Year > 0 && double.IsFinite(Year)
            ? this with
            {
                Light = BodyRecipe.Within(name, nameof(Light), Light, 0, 1e9),
                MostLight = BodyRecipe.Within(name, nameof(MostLight), MostLight, 0, 1e9),
                LeastLight = BodyRecipe.Within(name, nameof(LeastLight), LeastLight, 0, 1e9),
                Eccentricity = BodyRecipe.Within(name, nameof(Eccentricity), Eccentricity, 0, KeplerSolver.MaxBoundEccentricity),
                Tilt = BodyRecipe.Within(name, nameof(Tilt), Tilt, 0, Math.PI),
            }
            : throw new ArgumentOutOfRangeException(name, this, "Expected a day and a year above 0 seconds, and a finite angle for midsummer.");

    // A star that burnt out gives no light, and has no Habitable Zone to be at the edge of.
    private static double LightAt(in Star star, double distance) =>
        star.Luminosity > 0 && distance > 0 ? star.Luminosity / (4 * Math.PI * distance * distance) : 0;

    private static double3 TowardsPeriapsis(in OrbitElements elements)
    {
        var (sinNode, cosNode) = (DetMath.Sin(elements.AscendingNode), DetMath.Cos(elements.AscendingNode));
        var (sinLean, cosLean) = (DetMath.Sin(elements.Inclination), DetMath.Cos(elements.Inclination));
        var (sin, cos) = (DetMath.Sin(elements.ArgumentOfPeriapsis), DetMath.Cos(elements.ArgumentOfPeriapsis));
        return new double3((cosNode * cos) - (sinNode * sin * cosLean), (sinNode * cos) + (cosNode * sin * cosLean), sin * sinLean);
    }
}
