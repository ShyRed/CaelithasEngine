using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// What the traveller's whole body does: goes, leaps, falls and lands (docs/design/sample-player.md). How high and how far they leap is the player's body's to say; this only poses them. One Frame allocates nothing.
internal sealed class TravellerMoves
{
    // From how fast up on somebody who leaves the ground has leapt, in m/s; else they walked off something.
    private const double Leaps = 1;

    // How far the ground is below them when they fall, in metres: less is a step down.
    private const double Falls = 0.3;

    // How long before they are on the ground they reach for it, in seconds, at the speed they have.
    private const double Reaches = 0.3;

    // From how fast on somebody who comes down goes straight on, in m/s. Feet that stood still for a landing would slide along with them.
    private const double GoesOn = 0.5;

    // The landing clip crouches to half its height in 0.1 s, and only that part of it is used: they go into it as fast as they come down and stop within Stops seconds, so the knees bend by some 70 degrees after a leap of theirs and by
    // 105 after a fall of 2 m. Gives: how many hip heights the clip's hips go down in a second.
    private const double Gives = 5;
    private const double Stops = 0.17;
    private const double Deepest = 0.09;

    // How long the way up takes, in seconds: at least, and for each m2/s2 they came down with. The clip has them back only in the pose that reaches for the ground, so they go its way for the first third alone, to push themselves up,
    // and then over into the gait, which stands. Their feet stay where they are until they are up.
    private const double StandsUp = 0.16;
    private const double StandsUpFrom = 0.017;
    private const double PushesUp = 0.33;

    private readonly GaitDriver _driver;
    private readonly BodyStates<Now> _states;
    private readonly BodyState<Now> _goes;
    private readonly BodyState<Now>? _reaches;
    private readonly BodyState<Now>? _lands;

    private RaisedGround? _ground;

    // How fast they came down in the last Frame with nothing under them, in m/s.
    private double _fell;

    // For how long they have been landing, in seconds.
    private double _landing;
    private readonly double _hips;

    // Without one of the three clips they go on by their gait in the air, as if they stood on the ground below.
    public TravellerMoves(Skeleton skeleton, BoneNames names, GaitDriver driver, ClipFile? leap, ClipFile? fall, ClipFile? land)
    {
        _driver = driver;
        _hips = skeleton.Bones[skeleton.Legs[0].Upper].Position.Y;
        _states = new BodyStates<Now>(skeleton, names);
        var goes = _goes = _states.Add("goes");
        if (leap is null || fall is null || land is null)
        {
            return;
        }

        // Reaching for the ground is how the landing begins: legs out, one ahead of the other.
        var down = Clip.From(land, "land", skeleton, names);
        var leaps = _states.Add("leaps", Clip.From(leap, "leap", skeleton, names));
        var falls = _states.Add("falls", Clip.From(fall, "fall", skeleton, names));
        _reaches = _states.Add("reaches", down);
        _lands = _states.Add("lands", down, standsOnGround: true);
        foreach (var stands in (ReadOnlySpan<BodyState<Now>>)[goes, _lands])
        {
            stands.To(leaps, static (in Now now) => now.IsInAir && now.Rises > Leaps, 0.12).To(falls, static (in Now now) => now.IsInAir && now.Height > Falls, 0.3);
        }

        foreach (var flies in (ReadOnlySpan<BodyState<Now>>)[leaps, falls, _reaches])
        {
            flies.To(goes, static (in Now now) => !now.IsInAir && now.Speed > GoesOn, 0.2).To(_lands, static (in Now now) => !now.IsInAir, 0.12);
        }

        foreach (var flies in (ReadOnlySpan<BodyState<Now>>)[leaps, falls])
        {
            flies.To(_reaches, static (in Now now) => now.Height < -now.Rises * Reaches, 0.2);
        }

        leaps.To(falls, fade: 0.25);
        _lands.To(goes, static (in Now now) => now.Speed > GoesOn, 0.25);
    }

    public Pose Pose => _driver.Pose;

    // Their feet on the ground, for the grass: none in the air.
    public ReadOnlySpan<FootContact> Feet => _states.TakesPose ? _driver.Feet : default;

    // Whether the clip of what they do bends their fingers; their gait leaves those as they are.
    public bool BendsFingers => !_states.TakesPose;

    // What they do now, for tests and the log.
    public string State => _states.Now.Name;

    // feet: where their body stands or flies, from the world's middle. rises: how fast they go up, in m/s. isInAir: whether nothing carries them.
    [HotPath]
    public void Frame(ISurface ground, in CreatureMotion motion, in FootPlace feet, double rises, bool isInAir, double seconds)
    {
        _ground = _ground is { } known && ReferenceEquals(known.Surface, ground) ? known : On(ground);
        var under = _ground.Under(feet, seconds);
        var height = feet.Position.Length();
        var (up, stays) = (StandsUp + (StandsUpFrom * _fell * _fell), 0.0);
        if (_states.Now == _lands && !isInAir && _landing + seconds > Stops + (PushesUp * up))
        {
            stays = 0.6 * up;
            _states.Go(_goes, (1 - PushesUp) * up);
        }

        var state = _states.Advance(new Now(isInAir, height - ground.Radius - under.Sample(feet.Position * (1 / height)).Height, rises, Math.Abs(motion.Speed)), seconds);
        if (state == _reaches)
        {
            _states.Time = 0;
        }
        else if (state == _lands)
        {
            // Already in this Frame, or the hips would stop for one.
            _landing = _states.HasChanged ? seconds : _landing + seconds;
            var (part, pushed) = (Math.Min(1, _landing / Stops), Math.Max(0, _landing - Stops) / up);
            _states.Time = Math.Min(Deepest, _fell / (Gives * _hips) * Stops / 2) * part * (2 - part) * (1 - (2 * pushed * pushed));
        }

        _fell = isInAir ? -rises : _fell;
        if (_states.TakesPose)
        {
            if (_states.HasChanged)
            {
                _driver.GoOnFrom(_driver.Pose, stays);
            }

            _driver.Advance(under, motion, seconds);
        }
        else
        {
            _driver.Pose.PutAt(feet.Position, motion.Heading);
        }

        _states.Apply(_driver.Pose, under);
    }

    // Only once for each world.
    private static RaisedGround On(ISurface ground) => new(ground);

    private readonly record struct Now(bool IsInAir, double Height, double Rises, double Speed);
}
