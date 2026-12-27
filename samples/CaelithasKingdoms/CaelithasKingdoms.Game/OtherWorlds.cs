using System.Diagnostics.CodeAnalysis;
using Brutal.Numerics;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// A world the player has asked for. It is made from then on, whatever the player does meanwhile.
internal sealed class OtherWorld(WorldChoice choice, Body body)
{
    public WorldChoice Choice => choice;

    public Body Body => body;

    // Where the player lands or landed; null until somebody goes there.
    public Landing? Landing { get; set; }

    public LandingWork? Search { get; set; }

    // The ground of its map, for standing the camera on until the terrain is there. Made by the search, as it takes some tens
    // of milliseconds.
    public CoarseSurface? Coarse { get; set; }

    // Its ground's colour, found with the landing place.
    public WorldTint Tint { get; set; }
}

// The other worlds of one morning, in the home's frames: the last few asked for stay, so that a second visit makes nothing.
// Owned by the main thread.
internal sealed class OtherWorlds(GameContext game, DawnWorld home, ReferenceFrames frames, FrameId system, FrameId homeInertial)
{
    // Each holds some tens of megabytes of maps.
    public const int Most = 4;

    private readonly List<OtherWorld> _worlds = [];

    // The planets of moons that were asked for: a frame each, which moves with the planet.
    private readonly Dictionary<int, FrameId> _planets = [];

    // The one asked for last.
    public OtherWorld? Last => _worlds.Count > 0 ? _worlds[^1] : null;

    // Asks for a world, or moves it to the front if it is there. The one the player is on and the one they go to aren't given up.
    public OtherWorld Ask(WorldChoice choice, OtherWorld? on = null, OtherWorld? going = null)
    {
        if (_worlds.Find(world => world.Choice == choice) is { } there)
        {
            _worlds.Remove(there);
            _worlds.Add(there);
            return there;
        }

        var recipe = choice.Recipe(home.System, home.Recipe.Galaxy.Seed);

        // Two worlds can't be in one place.
        if (_worlds.Find(world => world.Choice.Body == choice.Body) is { } old)
        {
            if (old == on || old == going)
            {
                throw new InvalidOperationException($"The player is on world {old.Choice} or on the way there, in whose place {choice} would be. Go home first.");
            }

            Remove(old);
        }

        while (_worlds.Count >= Most && _worlds.Find(world => world != on && world != going) is { } oldest)
        {
            Remove(oldest);
        }

        var parent = home.System.Bodies[choice.Body].Parent;
        var place = BodyPlace.Of(home.System, choice.Body, frames, parent < 0 ? system : parent == home.System.Home ? homeInertial : PlanetOf(parent));
        var world = new OtherWorld(choice, game.Bodies.Add(recipe, place));
        _worlds.Add(world);
        return world;
    }

    // Once a Frame, before the frames are updated. Allocates nothing.
    public void MoveTo(UniverseTime now)
    {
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

    // How bright the sun is there now, in lux: Earth's for as many watts. And its angular radius.
    public (double Lux, double Radius) SunAt(Body body)
    {
        const double EarthLux = 128_000;
        const double EarthLight = 1_361;
        var (star, distance) = (home.System.Star, frames.Between(system, body.Frame).Apply(default).Length());
        return (EarthLux / EarthLight * star.Luminosity / (4 * Math.PI * distance * distance), Math.Asin(star.Radius / distance));
    }

    // Whether the player can go there: its map is laid out and a landing place found, for which it starts to look.
    public bool TryLand(OtherWorld world, [NotNullWhen(true)] out Landing? landing)
    {
        // One from an earlier visit may lie in the night by now.
        landing = world.Landing is { } there && LandingSearch.IsStillDay(there.Direction, SunFrom(world.Body)) ? there : null;
        if (landing is not null)
        {
            return true;
        }

        var bake = world.Body.Bake!;
        if (world.Body.Ground?.Drawn is null)
        {
            return bake.State is BodyBakeState.Failed or BodyBakeState.Cancelled || CantBeLaidOut(world.Body)
                ? throw new InvalidOperationException($"World {world.Choice} could not be made: it ended {bake.State} at stage {bake.Stage}. The log says why.")
                : false;
        }

        world.Search ??= LandingWork.Start(world, SunFrom(world.Body));
        if (!world.Search.IsDone)
        {
            return false;
        }

        (landing, world.Landing, world.Coarse) = (world.Search.Result, world.Search.Result, world.Search.Ground);
        (world.Tint, world.Search) = (world.Search.Tint, null);
        return true;
    }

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

// Looks for the landing place on a thread of its own; the main thread reads the rest only after it sees IsDone.
internal sealed class LandingWork
{
    private volatile bool _done;
    private Landing _result;
    private Exception? _failure;

    public CoarseSurface? Ground { get; private set; }

    public WorldTint Tint { get; private set; }

    public bool IsDone => _done;

    public Landing Result => _failure is null ? _result : throw new InvalidOperationException("No landing place could be looked for on this world.", _failure);

    public static LandingWork Start(OtherWorld world, double3 sun)
    {
        var work = new LandingWork();
        var bake = world.Body.Bake!;
        var (map, recipe, ground, pressure) = (bake.Coarse!, bake.Recipe, world.Coarse, world.Body.Pressure);
        new Thread(() => work.Run(map, recipe, ground, pressure, sun)) { IsBackground = true, Name = "Landing search", Priority = ThreadPriority.BelowNormal }.Start();
        return work;
    }

    private void Run(BodyMap map, BodyRecipe recipe, CoarseSurface? ground, double pressure, double3 sun)
    {
        try
        {
            Ground = ground ?? new CoarseSurface(recipe, map);
            _result = LandingSearch.Find(map, Ground, sun);
            Tint = WorldTint.Of(map, recipe, pressure, DawnScene.Meadow);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _failure = exception;
        }
        finally
        {
            _done = true;
        }
    }
}
