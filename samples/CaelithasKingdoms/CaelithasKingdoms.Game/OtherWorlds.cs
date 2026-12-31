using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Lookouts;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.UI.Bodies;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// A world the player has asked for. It is made from then on, whatever the player does meanwhile.
internal sealed class OtherWorld(string name, int place, Body body)
{
    // For the log and the player.
    public string Name => name;

    // Where it is: the index of a body of the Star System, or beyond those a place on the orbit of the menu's planets.
    public int Place => place;

    public Body Body => body;

    // What it was asked for by: a run's choice, or one of the player's menu.
    public WorldChoice? Choice { get; init; }

    public BodyChoice? Planet { get; init; }

    // Why nobody can go there; null while somebody may.
    public string? Failure { get; set; }

    // Where the player lands or landed; null until somebody goes there.
    public Lookout? Landing { get; set; }

    // Where the sun stood when that was looked for.
    public double3 LandingSun { get; set; }

    // Looks for it, on the ground it had when the search began, as a world that rested in between has another, and for the sun of then.
    public (LookoutSearch Search, BodyGround Ground, double3 Sun, long Began, bool IsSecond)? Search { get; set; }

    public GroundWork? Making { get; set; }

    // The ground of its map, for standing the camera on until the terrain is there. Made on another thread, as it takes some
    // tens of milliseconds.
    public CoarseSurface? Coarse { get; set; }

    // Its ground's colour, made with it.
    public WorldKind Kind { get; set; }

    // Its gravity in m/s², made with its ground too, as the report it comes from takes some 20 ms.
    public double Pull { get; set; }
}

// The other worlds of one morning, in the home's frames: the last few asked for stay, so that a second visit makes nothing.
// Owned by the main thread.
internal sealed class OtherWorlds(GameContext game, DawnWorld home, ReferenceFrames frames, FrameId system, FrameId homeInertial)
{
    // Each holds some tens of megabytes of maps.
    public const int Most = 4;

    // The waits kept, the last ones: a player may ask all day.
    private const int MostWaits = 64;

    // Universe seconds after which the light should be good at a landing place still: five minutes of play.
    private const double LightFor = 5 * 60 * DawnScene.DefaultRate;

    // A search takes the sun of the last full quarter hour of Universe Time since the morning began. A place next in rank may win for a tenth of a degree, so
    // how long a world took to load, a second more or less, chose where the player landed.
    private const long Quarter = 15 * 60 * UniverseTime.MicrosecondsPerSecond;

    // How far the sun may leave the heights a search asks for before a place found then won't do any more: so that one found at the edge
    // doesn't fall out again while the picture goes dark.
    private const double Leeway = 5 * Math.PI / 180;

    private readonly List<OtherWorld> _worlds = [];
    private readonly List<WorldWait> _waits = [];

    // The planets of moons that were asked for: a frame each, which moves with the planet.
    private readonly Dictionary<int, FrameId> _planets = [];

    private UniverseTime _now;

    // How long each world asked for took, in the order they were asked for.
    public IReadOnlyList<WorldWait> Waits => _waits;

    // The one asked for last.
    public OtherWorld? Last => _worlds.Count > 0 ? _worlds[^1] : null;

    // Asks for a world, or moves it to the front if it is there. The one the player is on and the one they go to aren't given up.
    public OtherWorld Ask(WorldChoice choice, OtherWorld? on = null, OtherWorld? going = null)
    {
        if (_worlds.Find(world => world.Choice == choice) is { } there)
        {
            return ToFront(there, on);
        }

        var recipe = choice.Recipe(home.System, home.Recipe.Galaxy.Seed);

        // Two worlds can't be in one place.
        if (_worlds.Find(world => world.Place == choice.Body) is { } old)
        {
            if (old == on || old == going)
            {
                throw new InvalidOperationException($"The player is on world {old.Name} or on the way there, in whose place {choice} would be. Go home first.");
            }

            Remove(old);
        }

        MakeRoom(on, going);
        var parent = home.System.Bodies[choice.Body].Parent;
        var place = BodyPlace.Of(home.System, choice.Body, frames, parent < 0 ? system : parent == home.System.Home ? homeInertial : PlanetOf(parent));
        return Add(new OtherWorld(choice.ToString(), choice.Body, game.Bodies.Add(recipe, place)) { Choice = choice });
    }

    // The same for a planet of the player's menu, which has a place of its own along one orbit (Planets). One that failed is made
    // again.
    public OtherWorld Ask(BodyChoice planet, OtherWorld? on = null, OtherWorld? going = null)
    {
        if (Find(planet) is { } there)
        {
            if (there.Failure is null || there == on || there == going)
            {
                return ToFront(there, on);
            }

            Remove(there);
        }

        MakeRoom(on, going);
        var along = 1;
        while (_worlds.Exists(world => world.Place == home.System.Bodies.Length + along))
        {
            along++;
        }

        var place = BodyPlace.Of(home.System, Planets.OrbitOf, frames, system);
        place = place with { Orbit = Planets.Along(place.Orbit, along) };
        place = PlanetTag.Of(planet)?.At(place) ?? place;
        return Add(new OtherWorld(planet.Name, home.System.Bodies.Length + along, game.Bodies.Add(planet.Recipe, place)) { Planet = planet });
    }

    // The one made for a planet of the menu. Allocates nothing.
    public OtherWorld? Find(BodyChoice planet)
    {
        foreach (var world in _worlds)
        {
            if (world.Planet == planet)
            {
                return world;
            }
        }

        return null;
    }

    // Once a Frame: what has come of the worlds waited for. seen: the one the player is on and sees; moving: the one the picture
    // closes or opens for. Allocates only where a stage has ended.
    public void Watch(OtherWorld? seen, OtherWorld? moving, bool hasLanded, bool isExact)
    {
        var now = game.Time.GetTimestamp();
        foreach (var wait in _waits)
        {
            if (wait.World is { } world)
            {
                wait.Watch(game.Time.GetElapsedTime(wait.Asked, now).TotalSeconds, IsLaidOut(world) && IsLandingLit(world), world == moving, world == seen, hasLanded, isExact);
            }
        }
    }

    private OtherWorld ToFront(OtherWorld world, OtherWorld? on)
    {
        _worlds.Remove(world);
        _worlds.Add(world);

        // Nobody waits for the one they are on.
        if (world != on)
        {
            Await(world, isAgain: true);
        }

        return world;
    }

    private OtherWorld Add(OtherWorld world)
    {
        _worlds.Add(world);
        Await(world, isAgain: false);
        return world;
    }

    // Asked twice before the player is there, as the menu does to pick one and to go there, it is one wait. One they have been to and
    // left before its ground was exact is a new one, or the time away would count.
    private void Await(OtherWorld world, bool isAgain)
    {
        if (_waits.Find(wait => wait.World == world) is { } open)
        {
            if (open.Arrived < 0)
            {
                return;
            }

            open.End();
        }

        if (_waits.Count == MostWaits)
        {
            _waits.RemoveAt(0);
        }

        _waits.Add(new WorldWait(world, game.Time.GetTimestamp(), isAgain));
    }

    // Whether it has a landing place, and by day still.
    private bool IsLandingLit(OtherWorld world)
    {
        if (world.Landing is not { } landing)
        {
            return false;
        }

        // Just found, it is the best there is for this sun, even where no land is lit. Later it has to be lit still, and for as long as a
        // new one would be.
        var sun = SunFrom(world.Body);
        return IsNear(sun, world.LandingSun) || (IsLit(sun) && IsLit(SunFrom(world.Body, LightFor)));

        bool IsLit(double3 from)
        {
            var (wishes, high) = (WishesOf(world), Math.Asin(Math.Clamp(double3.Dot(landing.Place, from), -1, 1)));
            return high >= wishes.LowestLight - Leeway && high <= wishes.HighestLight + Leeway;
        }
    }

    private static bool IsNear(double3 sun, double3 before) => double3.Dot(sun, before) > Math.Cos(Leeway);

    // What the planet's name promises; nothing special for one that promises nothing.
    private static LookoutWishes WishesOf(OtherWorld world) => PlanetTag.Of(world.Planet)?.Wishes ?? LookoutWishes.Default;

    // As --stop at: takes it: latitude, longitude and which way it looks, in degrees.
    private static string PlaceOf(in Lookout landing)
    {
        var (up, way) = (landing.Place, landing.Heading);
        var east = new double3(-up.Y, up.X, 0) / Math.Sqrt((up.X * up.X) + (up.Y * up.Y));
        var azimuth = Math.Atan2(double3.Dot(way, east), double3.Dot(way, double3.Cross(up, east))) * 180 / Math.PI;
        return string.Create(CultureInfo.InvariantCulture, $"at:{Math.Asin(up.Z) * 180 / Math.PI:F5},{Math.Atan2(up.Y, up.X) * 180 / Math.PI:F5},{(azimuth + 360) % 360:F0}");
    }

    private void MakeRoom(OtherWorld? on, OtherWorld? going)
    {
        while (_worlds.Count >= Most && _worlds.Find(world => world != on && world != going) is { } oldest)
        {
            Remove(oldest);
        }
    }

    // Once a Frame, before the frames are updated. Allocates nothing.
    public void MoveTo(UniverseTime now)
    {
        _now = now;
        if (_worlds.Count == 0)
        {
            return;
        }

        foreach (var (planet, frame) in _planets)
        {
            frames.Place(frame, FramePlacement.At(home.System.Bodies[planet].Orbit.PositionAt(now)));
        }

        game.Bodies.MoveTo(now);
    }

    // The direction from a world's centre to the sun, in the world's own axes, which turn.
    public double3 SunFrom(Body body)
    {
        var sun = frames.Between(system, body.Frame).Apply(default);
        return sun / sun.Length();
    }

    // The same some seconds later: the world has turned meanwhile, and hardly moved.
    public double3 SunFrom(Body body, double secondsLater)
    {
        var (sun, spin) = (SunFrom(body), body.Place!.Spin);
        var turned = spin.MeridianAt(new UniverseTime(_now.Microseconds + (long)(secondsLater * UniverseTime.MicrosecondsPerSecond))) - spin.MeridianAt(_now);
        var (cosine, sine) = (Math.Cos(turned), Math.Sin(turned));
        return new double3((sun.X * cosine) + (sun.Y * sine), (sun.Y * cosine) - (sun.X * sine), sun.Z);
    }

    // How bright the sun is there now, in lux: Earth's for as many watts. And its angular radius.
    public (double Lux, double Radius) SunAt(Body body)
    {
        const double EarthLux = 128_000;
        const double EarthLight = 1_361;
        var (star, distance) = (home.System.Star, frames.Between(system, body.Frame).Apply(default).Length());
        return (EarthLux / EarthLight * star.Luminosity / (4 * Math.PI * distance * distance), Math.Asin(star.Radius / distance));
    }

    // Once a Frame: the worlds the player is on, goes to and asked for last keep their maps, or get them back. Allocates nothing.
    public void Want(OtherWorld? on, OtherWorld? going)
    {
        foreach (var world in _worlds)
        {
            if (world == on || world == going || world == Last)
            {
                game.Bodies.Want(world.Body);
            }
        }
    }

    // Looks for the landing places of the menu's planets that have none yet. Allocates only where a search begins.
    public void FindLandings()
    {
        foreach (var world in _worlds)
        {
            if (world is { Planet: not null, Landing: null, Failure: null })
            {
                TryLand(world, out _);
            }
        }
    }

    // Whether the player can go there: its map is laid out and a landing place found, for which it starts to look. If that will never
    // be, its Failure says why.
    public bool TryLand(OtherWorld world, [NotNullWhen(true)] out Lookout? landing)
    {
        // One from an earlier visit may lie in the night by now.
        landing = IsLandingLit(world) ? world.Landing : null;
        if (landing is not null)
        {
            // Not before its ground is back, if its maps were let go.
            return IsLaidOut(world);
        }

        if (world.Failure is not null)
        {
            return false;
        }

        var bake = world.Body.Bake!;
        if (world.Body.Ground is not { } ground || CantBeLaidOut(world.Body))
        {
            if (bake.State is BodyBakeState.Failed or BodyBakeState.Cancelled || CantBeLaidOut(world.Body))
            {
                world.Failure = $"World {world.Name} could not be made: it ended {bake.State} at stage {bake.Stage}. The log says why.";
            }

            return false;
        }

        if (world.Coarse is null)
        {
            world.Making ??= GroundWork.Start(world);
        }

        var sun = SunFrom(world.Body);
        if (world.Search is not { } search || search.Ground != ground)
        {
            world.Search = search = (SearchFor(world, ground), ground, sun, game.Time.GetTimestamp(), IsSecond: false);
        }

        if (!search.Search.Step() || world.Making is { IsDone: false })
        {
            return false;
        }

        if ((search.Search.Failure ?? world.Making?.Failure) is { } failure)
        {
            (world.Failure, world.Search, world.Making) = ($"No landing place could be looked for on world {world.Name}: {failure.Message}", null, null);
            return false;
        }

        if (world.Making is { } made)
        {
            (world.Coarse, world.Kind, world.Pull, world.Making) = (made.Ground, made.Kind, made.Pull, null);
        }

        (world.Landing, world.LandingSun) = (search.Search.Found[0], search.Sun);
        if (!IsLandingLit(world))
        {
            // With Universe Time at its fastest the sun moves on while a search runs. One is never broken off for that, and the second one's place
            // is taken as it is, or a slow machine would look for ever.
            if (!search.IsSecond)
            {
                world.Landing = null;
                world.Search = (SearchFor(world, ground), ground, sun, search.Began, IsSecond: true);
                return false;
            }

            world.LandingSun = sun;
        }

        (landing, world.Search) = (world.Landing, null);
        DawnFeature.LogLanding(game.Logging.CreateLogger("CaelithasKingdoms.Dawn"), world.Name, game.Time.GetElapsedTime(search.Began).TotalSeconds, search.Search.Tried, PlaceOf(landing!.Value), landing.Value.IsAsWished, landing.Value.Sight);
        return IsLaidOut(world);
    }

    private LookoutSearch SearchFor(OtherWorld world, BodyGround ground)
    {
        var since = (double)((_now.Microseconds - home.Start.Microseconds) % Quarter) / UniverseTime.MicrosecondsPerSecond;
        return new LookoutSearch(ground, WishesOf(world), SunFrom(world.Body, -since), SunFrom(world.Body, LightFor - since));
    }

    public static bool IsLaidOut(OtherWorld world) => world.Body.Ground?.Drawn is not null;

    // Whether a body's map is there and no ground can be made from it, as when memory ran out: then no Node of it can.
    public static bool CantBeLaidOut(Body body) =>
        body.Ground is { Drawn: null } ground && ground.StateOf(CubeSphere.NodeAt(double3.UnitX, ground.CoarsestLevel)) == GroundState.Failed;

    // The morning ends, and its frames with it.
    public void Clear()
    {
        foreach (var world in _worlds)
        {
            game.Bodies.Remove(world.Body);
        }

        _worlds.Clear();
        _planets.Clear();
    }

    private void Remove(OtherWorld world)
    {
        _waits.Find(wait => wait.World == world)?.End();
        game.Bodies.Remove(world.Body);
        _worlds.Remove(world);
    }

    private FrameId PlanetOf(int planet)
    {
        if (!_planets.TryGetValue(planet, out var frame))
        {
            frame = frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(home.System.Bodies[planet].Orbit.PositionAt(default)));
            _planets.Add(planet, frame);
        }

        return frame;
    }
}

// Makes the ground of a world's map and its colour on a thread of its own; the main thread reads the rest only after it sees IsDone.
internal sealed class GroundWork
{
    private volatile bool _done;

    public CoarseSurface? Ground { get; private set; }

    public WorldKind Kind { get; private set; }

    public double Pull { get; private set; }

    public bool IsDone => _done;

    public Exception? Failure { get; private set; }

    public static GroundWork Start(OtherWorld world)
    {
        var work = new GroundWork();
        var bake = world.Body.Bake!;
        var (map, recipe, pressure) = (bake.Coarse!, bake.Recipe, world.Body.Pressure);
        new Thread(() => work.Run(map, recipe, pressure)) { IsBackground = true, Name = "Ground of another world", Priority = ThreadPriority.BelowNormal }.Start();
        return work;
    }

    private void Run(BodyMap map, BodyRecipe recipe, double pressure)
    {
        try
        {
            (Ground, Kind) = (new CoarseSurface(recipe, map), WorldKinds.Of(map, recipe, pressure));
            Pull = recipe.Check().Gravity;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Failure = exception;
        }
        finally
        {
            _done = true;
        }
    }
}
