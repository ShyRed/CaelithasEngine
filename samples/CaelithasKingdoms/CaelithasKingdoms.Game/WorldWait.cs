using System.Text.Json;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasKingdoms.Game;

// How long a player waits for a world, in seconds since it was asked for; -1 for what hasn't come. --measure writes them
// (docs/design/sample-worlds.md, "How long a player waits"). isAgain: it was there already, so this is a second visit.
internal sealed class WorldWait(OtherWorld world, long asked, bool isAgain)
{
    // Frames in a row for the ground to count: the first ones after a landing still know of the place before.
    private const int StillFrames = 3;

    private readonly List<BodyStageRun> _stages = [];
    private readonly (string Name, string Seed) _is = (world.Name, world.Body.Recipe.Seed.ToString());

    // Let go of once the wait is over: it holds maps.
    private OtherWorld? _world = world;

    // The Bake's stages before those of this wait: a second visit has none of its own while the maps are still there.
    private int _seen = world.Body.Bake?.Runs.Count ?? 0;
    private int _still;
    private int _bakeStages;
    private double _before;

    // Null once the wait is over.
    public OtherWorld? World => _world;

    public long Asked => asked;

    // The whole of it can be seen, coarsely.
    public double Shape { get; private set; } = -1;

    // Its coarse map is there and laid out.
    public double CoarseMap { get; private set; } = -1;

    // The player could go there: its map is laid out, and it is known where to land.
    public double LandingPlace { get; private set; } = -1;

    // The player sees it, once the picture has opened again, and stands on it.
    public double Arrived { get; private set; } = -1;

    public double Landed { get; private set; } = -1;

    // Of the way there: the time the picture took to close and open, which it would take with the world ready too.
    public double Curtain { get; private set; }

    // Exact ground is drawn under them, once they stand there.
    public double Ground { get; private set; } = -1;

    // The world is given up. What hasn't come never will.
    public void End() => _world = null;

    // Once a Frame. canLand: whether the player could go there now; isMoving: whether the picture closes or opens for it; isSeen:
    // whether they are there and see it; hasLanded: and stand on its ground; isExact: and that is exact and all there.
    public void Watch(double seconds, bool canLand, bool isMoving, bool isSeen, bool hasLanded, bool isExact)
    {
        if (_world is not { Body.Bake: { } bake } world)
        {
            return;
        }

        _bakeStages = bake.Stages;
        Shape = First(Shape, bake.Shape is not null, seconds);
        CoarseMap = First(CoarseMap, OtherWorlds.IsLaidOut(world), seconds);
        LandingPlace = First(LandingPlace, canLand, seconds);
        Curtain += isMoving && Arrived < 0 ? seconds - _before : 0;
        _before = seconds;
        Arrived = First(Arrived, isSeen, seconds);
        Landed = First(Landed, isSeen && hasLanded, seconds);
        _still = isSeen && hasLanded && isExact ? _still + 1 : 0;
        Ground = First(Ground, _still >= StillFrames, seconds);

        // Kept here, as a body lets go of them with its maps. Then it counts from the first stage again.
        _seen = Math.Min(_seen, bake.Runs.Count);
        for (; _seen < bake.Runs.Count; _seen++)
        {
            _stages.Add(bake.Runs[_seen]);
        }

        if (Ground >= 0)
        {
            End();
        }
    }

    public void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject();
        json.WriteString("name"u8, _is.Name);
        json.WriteString("seed"u8, _is.Seed);
        json.WriteBoolean("again"u8, isAgain);
        json.WriteNumber("shapeSeconds"u8, Shape);
        json.WriteNumber("coarseMapSeconds"u8, CoarseMap);
        json.WriteNumber("landingPlaceSeconds"u8, LandingPlace);
        json.WriteNumber("arrivedSeconds"u8, Arrived);
        json.WriteNumber("landedSeconds"u8, Landed);
        json.WriteNumber("curtainSeconds"u8, Curtain);
        json.WriteNumber("groundSeconds"u8, Ground);
        json.WriteNumber("groundAfterLandingSeconds"u8, Ground >= 0 ? Ground - Landed : -1);

        // How many the body's Bake has, on its two maps together.
        json.WriteNumber("bakeStages"u8, _bakeStages);

        // Those of this wait: none for a second visit, unless the maps were let go in between.
        json.WriteStartArray("stages"u8);
        foreach (var stage in _stages)
        {
            json.WriteStartObject();
            json.WriteString("stage"u8, stage.Stage);
            json.WriteNumber("size"u8, stage.Size);
            json.WriteBoolean("fromCache"u8, stage.Run.IsFromCache);
            json.WriteNumber("seconds"u8, stage.Run.Time.TotalSeconds);
            json.WriteNumber("longestStretchMs"u8, stage.Run.LongestStretch.TotalMilliseconds);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static double First(double before, bool isThere, double seconds) => before < 0 && isThere ? seconds : before;
}
