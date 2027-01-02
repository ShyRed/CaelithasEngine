using System.Globalization;

namespace CaelithasKingdoms.Game;

// The camera stops of the morning (docs/plans/nature-foundation-sessions.md, "Camera stops"): named poses the
// approval sheets and measurements reach with --stop, so every session sees the same places at the same sun. Each
// counts from the start's place and heading: face Azimuth (degrees clockwise from north; none keeps the start's
// heading, towards the moonrise), then go Metres ahead along the ground and face Look if set, at MinutesAfterSunrise of
// the morning. The eye is Height metres above the ground or the sea there, looking Pitch degrees above the horizon.
internal readonly record struct CameraStop(
    string Name, double? Azimuth, double Metres, double? Look = null, double Height = CameraStop.EyeHeight, double Pitch = 8,
    int Minutes = CameraStop.MinutesAfterSunrise, (double Latitude, double Longitude) Place = default)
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

    // 12 km from a steep volcano that stands free (VolcanoViews).
    public static readonly CameraStop Volcano = new("volcano", null, 0);
    public static readonly CameraStop Globe = new("globe", null, 0, null, 7_000_000, -90, 6 * 60);

    // On the bank of a wide river, of a brook, and of a river between high mountains. Only once the ground there has its rivers.
    public static readonly CameraStop River = new("river", null, 0, Pitch: 0);
    public static readonly CameraStop Brook = new("brook", null, 0, Pitch: -3);
    public static readonly CameraStop Valley = new("valley", null, 0, Pitch: 4);

    // Where the player lands on another world (--world, --go). Orbit and globe are over that place there, and none of the three
    // moves Universe Time.
    public static readonly CameraStop Land = new("land", null, 0);

    // Whether a run without --body has it on another world, and at home.
    public (bool World, bool Home) Is => (Name is "land" or "orbit" or "globe" or "at", Name is not ("land" or "globe" or "at"));

    // A name, or a name with other minutes after sunrise: meadow:360. A place (at:) has its minutes among its own numbers.
    public static CameraStop Parse(string value, bool isOnBody = false)
    {
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0 || value.StartsWith(AtPlace, StringComparison.Ordinal) || value.StartsWith(Way, StringComparison.Ordinal))
        {
            return isOnBody ? ParseOnBody(value) : ParseAtHome(value);
        }

        return int.TryParse(value.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes <= 24 * 60
            ? Parse(value[..colon], isOnBody) with { Minutes = minutes }
            : throw new ArgumentException($"--stop takes minutes after sunrise after the colon, 0 to 1440, such as --stop meadow:360, not '{value}'.", nameof(value));
    }

    private static CameraStop ParseAtHome(string value) => value switch
    {
        "meadow" => Meadow,
        "edge" => Edge,
        "interior" => Interior,
        "close" => Close,
        "coast" => Coast,
        "orbit" => Orbit,
        "land" => Land,
        "globe" => Globe,
        _ when value.StartsWith(Way, StringComparison.Ordinal) => ParseWay(value),
        _ when value.StartsWith(AtPlace, StringComparison.Ordinal) => ParsePlace(value),
        _ => throw new ArgumentException($"--stop needs a camera stop, meadow, edge, interior, close, coast or orbit, a way from the start such as {Way}54,70,54,1.7,0, or on another world land, orbit, globe or a place such as {AtPlace}-12.5,40,270, not '{value}'.{(value is "inland" or "belt" ? " That one needs --body." : "")}", nameof(value)),
    };

    private static CameraStop ParseOnBody(string value) => value switch
    {
        "coast" => Coast,
        "inland" => Inland,
        "belt" => Belt,
        "volcano" => Volcano,
        "orbit" => Orbit,
        "globe" => Globe,
        "river" => River,
        "brook" => Brook,
        "valley" => Valley,
        _ when value.StartsWith(AtPlace, StringComparison.Ordinal) => ParsePlace(value),
        _ => throw new ArgumentException($"With --body, --stop needs coast, inland, belt, volcano, river, brook, valley, orbit, globe or a place such as {AtPlace}-12.5,40,270, not '{value}'.", nameof(value)),
    };

    private const string AtPlace = "at:";
    private const string Way = "way:";

    // Metres from which on down a descent's view tips from the ground below to where it ends.
    public const double LowestPlaceToTip = 2_000;

    // A place for --descend to end at: lower than where its view tips.
    public static CameraStop ParseLanding(string value) =>
        value.StartsWith(AtPlace, StringComparison.Ordinal) && ParsePlace(value) is { Height: > 0 and < LowestPlaceToTip } place
            ? place
            : throw new ArgumentException($"--descend takes a place after its seconds, less than {LowestPlaceToTip} m up, such as --descend 20,{AtPlace}-12.5,40,270,500,-30, not '{value}'.", nameof(value));

    // way:<azimuth>,<metres>[,<look>[,<height>[,<pitch>[,<minutes>]]]], in degrees, metres and minutes after sunrise: so far from the home's start, for what stands there.
    private static CameraStop ParseWay(string value)
    {
        var parts = value[Way.Length..].Split(',');
        Span<double> numbers = [0, 0, double.NaN, EyeHeight, 0, MinutesAfterSunrise];
        for (var k = 0; k < parts.Length; k++)
        {
            if (parts.Length is < 2 or > 6 || !double.TryParse(parts[k], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[k]) || !(Math.Abs(numbers[k]) <= 1e5))
            {
                throw new ArgumentException($"--stop {Way} needs an azimuth in degrees and metres from the start, then if wanted which way to look, height in metres, pitch and minutes after sunrise, such as {Way}54,70,54,1.7,0,60, not '{value}'.", nameof(value));
            }
        }

        return new CameraStop("way", numbers[0], numbers[1], double.IsNaN(numbers[2]) ? null : numbers[2], numbers[3], numbers[4], (int)numbers[5]);
    }

    // at:<latitude>,<longitude>,<azimuth>[,<height>[,<pitch>[,<minutes>]]], in degrees, metres and minutes after sunrise there:
    // the same place on another ground.
    private static CameraStop ParsePlace(string value)
    {
        var parts = value[AtPlace.Length..].Split(',');
        var numbers = new double[6];
        (numbers[3], numbers[4], numbers[5]) = (EyeHeight, 0, MinutesAfterSunrise);
        for (var k = 0; k < parts.Length; k++)
        {
            if (parts.Length is < 3 or > 6 || !double.TryParse(parts[k], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[k]) || !(Math.Abs(numbers[k]) <= 1e8))
            {
                throw new ArgumentException($"--stop {AtPlace} needs latitude, longitude and azimuth in degrees, then if wanted height in metres, pitch and minutes after sunrise, such as {AtPlace}-12.5,40,270,1.7,5,60, not '{value}'.", nameof(value));
            }
        }

        return new CameraStop("at", numbers[2], 0, null, numbers[3], numbers[4], (int)numbers[5], Place: (numbers[0], numbers[1]));
    }
}
