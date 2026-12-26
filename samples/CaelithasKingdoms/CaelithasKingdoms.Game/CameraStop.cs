namespace CaelithasKingdoms.Game;

// The camera stops of the morning (docs/plans/nature-foundation-sessions.md, "Camera stops"): named poses the
// approval sheets and measurements reach with --stop, so every session sees the same places at the same sun. Each
// counts from the start's place and heading: face Azimuth (degrees clockwise from north; none keeps the start's
// heading, towards the moonrise), then go Metres ahead along the ground and face Look if set, at MinutesAfterSunrise of
// the morning. The eye is Height metres above the ground or the sea there, looking Pitch degrees above the horizon.
internal readonly record struct CameraStop(
    string Name, double? Azimuth, double Metres, double? Look = null, double Height = CameraStop.EyeHeight, double Pitch = 8,
    int Minutes = CameraStop.MinutesAfterSunrise)
{
    // A standing player's.
    public const double EyeHeight = 1.7;

    // The walk's sun angle, the one every approval sheet since N2a used.
    public const int MinutesAfterSunrise = 150;

    // Open ground with the forest's edge ahead: slice 23's start still.
    public static readonly CameraStop Meadow = new("meadow", null, 0);

    // Facing the forest's hill to the west-south-west from the start: slice 23's forest-edge still.
    public static readonly CameraStop Edge = new("edge", 255, 0);

    // Into the forest, looking along the slope.
    public static readonly CameraStop Interior = new("interior", 255, 100);

    // Close to Leaf Clusters and trunks, as N9c's and N5d's sheets reached it.
    public static readonly CameraStop Close = new("close", 255, 120);

    // On the beach of the nearest sea, a few metres short of the water, looking out over open water to the horizon.
    public static readonly CameraStop Coast = new("coast", 55, 1_470, 65);

    // 400 km above the coast stop, looking straight down: 906 x 510 km at 16:9. Up in the picture is towards the sun, along
    // the picture's short side, which keeps the sun's glint, 546 km away, off all but its edge.
    public static readonly CameraStop Orbit = new("orbit", 55, 1_470, 101, 400_000, -90);

    // On a body of a --body run, where BodyPlaces finds the place and the heading, coast and orbit too: the middle of a
    // continent, low land before the steepest mountain front, and most of a hemisphere, near noon so that it is lit.
    public static readonly CameraStop Inland = new("inland", null, 0);
    public static readonly CameraStop Belt = new("belt", null, 0);
    public static readonly CameraStop Globe = new("globe", null, 0, null, 7_000_000, -90, 6 * 60);

    // Where the player lands on another world (--world, --go). Orbit and globe are over that place there, and none of the three
    // moves Universe Time.
    public static readonly CameraStop Land = new("land", null, 0);

    // Whether a run without --body has it on another world, and at home.
    public (bool World, bool Home) Is => (Name is "land" or "orbit" or "globe", Name is not ("land" or "globe"));

    public static CameraStop Parse(string value, bool isOnBody = false) => isOnBody ? ParseOnBody(value) : value switch
    {
        "meadow" => Meadow,
        "edge" => Edge,
        "interior" => Interior,
        "close" => Close,
        "coast" => Coast,
        "orbit" => Orbit,
        "land" => Land,
        "globe" => Globe,
        _ => throw new ArgumentException($"--stop needs a camera stop, meadow, edge, interior, close, coast or orbit, or on another world land, orbit or globe, not '{value}'.{(value is "inland" or "belt" ? " That one needs --body." : "")}", nameof(value)),
    };

    private static CameraStop ParseOnBody(string value) => value switch
    {
        "coast" => Coast,
        "inland" => Inland,
        "belt" => Belt,
        "orbit" => Orbit,
        "globe" => Globe,
        _ => throw new ArgumentException($"With --body, --stop needs coast, inland, belt, orbit or globe, not '{value}'.", nameof(value)),
    };
}
