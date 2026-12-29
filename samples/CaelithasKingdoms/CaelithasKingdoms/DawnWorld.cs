using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Clouds;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Galaxy;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Systems;

namespace CaelithasKingdoms;

/// <summary>The sample's Recipe for its first morning: the Galaxy, the home star, what the Star System must have, and the ground.</summary>
/// <remarks>
/// The Star System Brief pins a moon about 5 degrees across with our moon's 27.3-day sidereal month over a 24-hour day
/// (ADR 0023); physics derives everything else. The Rise Search then picks where on the home body, at
/// <see cref="LatitudeDegrees"/>, the moon rises at least <see cref="MoonriseLead"/> before the sun. The star and the
/// terrain's Seed were chosen once, by trying candidates: a Sun-like star whose search finds a waning crescent, and a
/// Seed that puts that place on open land with a clear view east (<c>docs/design/sample-game.md</c>).
/// </remarks>
public sealed record DawnRecipe
{
    /// <summary>The sample's morning.</summary>
    public static DawnRecipe Sample { get; } = new();

    /// <summary>The Galaxy: a Milky Way-like spiral.</summary>
    public GalaxyRecipe Galaxy { get; init; } = new(Seed.From(42), GalaxyShape.MilkyWay);

    /// <summary>The home star: a main-sequence star of 1.08 solar masses near the Sun's place in the Galaxy.</summary>
    public StarId Star { get; init; } = new(new long3(3341, 1, 12), 67_108_867);

    /// <summary>What the Star System must have: a habitable home and the pinned moon and day.</summary>
    public SystemBrief Brief { get; init; } = new()
    {
        HabitableHome = true,
        MoonAngularSize = 5 * Math.PI / 180,
        MoonPeriod = 2_360_591_500_000,
        HomeDayLength = 86_400_000_000,
    };

    /// <summary>Where the morning is: the Rise Search's latitude.</summary>
    public double LatitudeDegrees { get; init; } = 40;

    /// <summary>How long before sunrise the moon rises at the least, in microseconds: 3 hours.</summary>
    public long MoonriseLead { get; init; } = 3 * Hour;

    /// <summary>How long before moonrise the player starts, in microseconds: 30 minutes.</summary>
    public long StartBeforeMoonrise { get; init; } = Hour / 2;

    /// <summary>
    /// How much of the moon's physical light to keep (ADR 0023): 0.0002, tuned by eye on the local GPU. Low on the
    /// horizon at night exposure, the whole physical light clips the disc to one blob; at this fraction the lit crescent
    /// stays bright and the earthshine on the rest of the disc stays faint.
    /// </summary>
    public double Moonlight { get; init; } = 0.0002;

    /// <summary>The ground's Recipe; its radius is the home body's.</summary>
    public TerrainRecipe Terrain { get; init; } = new() { Seed = new Seed(47), ContinentOctaves = 3, DetailOctaves = 10, DetailHeight = 5_000 };

    /// <summary>How the Star System's axes sit in the Galaxy's, so the galaxy's band crosses the morning sky.</summary>
    public doubleQuat SystemTilt { get; init; } = new(0.6235, 0.0733, 0.5769, 0.5226);

    /// <summary>
    /// The morning's mean wind speed in m/s: 7, a moderate breeze (Beaufort 4: leaves and small branches in constant
    /// motion), which sways the crowns visibly from the Close stop to the Edge. <c>--wind</c> replaces it for a run.
    /// </summary>
    /// <remarks>
    /// A stand-in until weather exists: ADR 0030's <c>Weather.At(position, time)</c> will give the wind, and this and
    /// <see cref="WindGusts"/> and <see cref="WindAzimuthDegrees"/> go.
    /// </remarks>
    public double WindSpeed { get; init; } = 7;

    /// <summary>The morning's clouds: fair-weather cumulus over about 30% of the sky (between 2 and 3 oktas), bases at 1,200 m.</summary>
    /// <remarks>A stand-in until weather exists, as <see cref="WindSpeed"/>: the Weather Map will give coverage and type.</remarks>
    public CloudRecipe Clouds { get; init; } = CloudRecipe.FairWeather with { Seed = new Seed(53), Coverage = 0.3, Type = 0.3 };

    /// <summary>How much the wind gusts, 0 (steady) to 1: 0.35, gusts to about 1.35 times the mean, as a breeze has.</summary>
    public double WindGusts { get; init; } = 0.35;

    /// <summary>Where the wind blows towards, in degrees clockwise from north: 75, a west-south-westerly, the mid-latitude prevailing wind.</summary>
    public double WindAzimuthDegrees { get; init; } = 75;

    internal const long Hour = 3_600_000_000L;
}

/// <summary>A <see cref="DawnRecipe"/>'s generated Universe: the Star System, the home's sky and ground, and the morning's place and times.</summary>
/// <remarks>Generating takes some milliseconds on the calling thread; the terrain builds its Surface Chunks later, as it is drawn.</remarks>
/// <example>
/// <code>
/// var world = DawnWorld.Generate(DawnRecipe.Sample);
/// var sun = world.Sky.At(SkyBody.Sun, world.Point, world.Start);
/// </code>
/// </example>
public sealed class DawnWorld
{
    private DawnWorld(DawnRecipe recipe, GalaxyStar star, StarSystem system, HomeSky sky, RisePlan plan, TerrainSurface ground)
    {
        Recipe = recipe;
        Star = star;
        System = system;
        Sky = sky;
        Plan = plan;
        Ground = ground;
        Point = sky.SurfacePoint(plan.LatitudeDegrees, plan.LongitudeDegrees);
        Start = new UniverseTime(plan.Moonrise.Microseconds - recipe.StartBeforeMoonrise);
        Atmosphere = AtmosphereDesc.Earth with { GroundRadius = sky.Radius, TopRadius = sky.Radius + AtmosphereDesc.Earth.Thickness };

        // HomeSky's east and north there, by exact arithmetic: the walkers go round the model.
        var up = Point / Point.Length();
        var east = new double3(-up.Y, up.X, 0);
        east /= east.Length();
        var azimuth = sky.At(SkyBody.Moon, Point, plan.Moonrise).Azimuth;
        StartHeading = (east * DetMath.Sin(azimuth)) + (double3.Cross(up, east) * DetMath.Cos(azimuth));
        var model = up + (StartHeading * (ModelDistance / ground.Radius));
        ModelDirection = model / model.Length();
    }

    // The model stands this many metres ahead of the start, past the few metres the Scripted Run walks.
    private const double ModelDistance = 10;

    /// <summary>The Recipe it came from.</summary>
    public DawnRecipe Recipe { get; }

    /// <summary>The home star, with its place in the Galaxy.</summary>
    public GalaxyStar Star { get; }

    /// <summary>The generated Star System.</summary>
    public StarSystem System { get; }

    /// <summary>The home body's sky: the sun and moon from its surface.</summary>
    public HomeSky Sky { get; }

    /// <summary>The Rise Search's answer: the place, the moonrise and the sunrise.</summary>
    public RisePlan Plan { get; }

    /// <summary>The home body's terrain Surface, at its radius.</summary>
    public TerrainSurface Ground { get; }

    /// <summary>An Earth-like Atmosphere on the home body's radius.</summary>
    public AtmosphereDesc Atmosphere { get; }

    /// <summary>The place on the reference sphere, in the home body's body-fixed frame.</summary>
    public double3 Point { get; }

    /// <summary>Which way the player faces at the start, along the ground: where the moon will rise.</summary>
    public double3 StartHeading { get; }

    /// <summary>Where the morning's one model stands, ten metres ahead of the start: a unit direction in the body-fixed frame.</summary>
    public double3 ModelDirection { get; }

    /// <summary>When the morning starts: <see cref="DawnRecipe.StartBeforeMoonrise"/> before moonrise.</summary>
    public UniverseTime Start { get; }

    /// <summary>Generates the Star System and the ground, and runs the Rise Search.</summary>
    /// <exception cref="ArgumentException">The Recipe's star is not in its Galaxy.</exception>
    /// <exception cref="InvalidOperationException">The Star System's moon never rises <see cref="DawnRecipe.MoonriseLead"/> before the sun at that latitude within 60 days.</exception>
    public static DawnWorld Generate(DawnRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        if (!GalaxyGenerator.TryGetStar(recipe.Galaxy, recipe.Star, out var star))
        {
            throw new ArgumentException($"The Galaxy has no star {recipe.Star}. Pick one from a Galaxy Sector's stars.", nameof(recipe));
        }

        var context = new GenContext(new GenScratch(0));
        var system = new StarSystemGenerator().Generate(new StarSystemRecipe(recipe.Galaxy.Seed, recipe.Star, recipe.Brief), context);
        var sky = system.HomeSky(HomeSky.StandardRefraction);
        if (!sky.TryFindMoonriseBeforeSunrise(recipe.LatitudeDegrees, recipe.MoonriseLead, default, 60 * 24 * DawnRecipe.Hour, out var plan))
        {
            throw new InvalidOperationException(
                $"The moon of {recipe.Star} never rises {recipe.MoonriseLead / DawnRecipe.Hour} h before the sun at {recipe.LatitudeDegrees} degrees within 60 days. Try another star or latitude.");
        }

        var ground = new TerrainGenerator().Generate(recipe.Terrain with { Radius = sky.Radius }, context);
        return new DawnWorld(recipe, star, system, sky, plan, ground);
    }
}
