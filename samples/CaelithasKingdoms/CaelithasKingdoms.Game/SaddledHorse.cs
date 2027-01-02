using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Physics;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// The horse that waits saddled by the tower: a Long Body in the player's Physics Scene (docs/design/long-bodies.md), so that trees, rocks, the wall and the tower are in its way as they are in theirs, and the horse by its clips where that is.
// It goes as it is told (Input), by whoever rides it or by a run, and stays where it was left. Owned by the main thread; a Frame allocates nothing once it is made.
internal sealed class SaddledHorse(GameContext game, WholeHorse horse, PersonClothes clothes, double3 place, double3 heading) : IDisposable
{
    // A hoof lays the grass flat where it stands. Legs and belly only part it, in a lane narrower than the horse.
    private const float HoofRadius = 0.11f;

    // One that stands for a while treads about: round each hoof more of it lies.
    private const float StandsRadius = 0.24f;
    private const float LaneRadius = 0.28f;
    private const float Parts = 0.3f;

    // As wide as its barrel, for who walks into it.
    private const float Barrel = 0.3f;
    private static readonly LongBodySettings s_body = new() { Will = 0.7f };
    public static readonly PhysicsDescription Solid = new(0, default, capsules: [new CapsuleCollider(new Vector3(0, 0.95f, -0.55f), new Vector3(0, 0.95f, 0.75f), Barrel)]);

    private readonly HorseTack _tack = new(game, clothes, horse.Kind);
    private Task<GaitDriver>? _fitting;
    private GaitDriver? _driver;
    private SwingingChains? _loose;
    private HorseShown? _shown;
    private TackShown? _wears;
    private MovingBody? _solid;
    private double3 _place = place;
    private double3 _heading = heading;

    // Whether the scene is stepped in this Frame, and whether it was before the last pose: the body keeps its speed when nobody steps it, and the horse would go on the spot.
    private bool _isStepped;
    private bool _goes;

    public WholeHorse Kind => horse;

    public HorseTack Tack => _tack;

    // Whether it can be seen.
    public bool IsMade => horse.IsReady && _tack.IsReady && _driver is not null;

    // Whether it stands in the player's scene too.
    public bool IsReady => IsMade && Body is { Footing: Footing.Ground };

    public LongBody? Body { get; private set; }

    public Pose Pose => _driver!.Pose;

    // Its reins and stirrups.
    public SwingingChains Lines => _wears!.Lines;

    // Where it is to be seen, from the body's centre, and which way it faces.
    public double3 Place => Body?.ViewPosition.Offset ?? _place;

    public double3 Heading => Body?.ViewHeading ?? _heading;

    public double Speed => _goes ? Body?.Speed ?? 0 : 0;

    // Whether it stands in who walks. Not while somebody sits on it, who would be inside.
    public bool IsSolid { get; set; } = true;

    // Each Frame before the scene's step: makes it, and puts it into the player's scene, a new one too.
    public void Prepare(PlayerBody player, ISurface ground)
    {
        Make();
        _isStepped = true;
        if (Body is null || !player.Has(Body))
        {
            (_solid, Body) = (null, player.AddHorse(_place * ((ground.Radius + ground.Sample(_place * (1 / _place.Length())).Height + 0.05) / _place.Length()), _heading, s_body));
        }

        if (!IsSolid && _solid is not null)
        {
            player.TakeSolid(_solid);
            _solid = null;
        }
        else if (IsSolid && Body is { } body)
        {
            _solid = player.PutSolid(_solid, Solid, body.Position, body.Rotation);
        }
    }

    // Goes somewhere at once.
    public void PutAt(double3 at, double3 faces)
    {
        (_place, _heading) = (at, faces);
        if (Body is { } body)
        {
            body.Teleport(new UniversePosition(body.Position.Frame, at), faces);
        }
    }

    // After the scene's step: its pose by its clips where its body is.
    [HotPath]
    public void Advance(ISurface ground, double seconds)
    {
        (_goes, _isStepped) = (_isStepped, false);
        if (!IsMade)
        {
            return;
        }

        (_place, _heading) = (Place, Heading);

        // Told to stand where the ground doesn't hold it, it sets its hooves and slides.
        var glides = Body is { IsSlipping: true } body && Math.Abs(body.Input.Speed) < 0.3;
        _driver!.Advance(ground, new CreatureMotion(_place * (1 / _place.Length()), _heading, glides ? 0 : Speed, _goes ? Body?.TurnRate ?? 0 : 0) { Slides = glides ? _heading * Speed : default }, seconds);
        _wears ??= _tack.Show(horse.Animal!.Skeleton.Bones.Length);
    }

    // And after the pose of who sits on it, or its reins lag behind their hands. gravity: how hard it is pulled there, in m/s². bias: how much later it goes over to coarser Detail Levels (HorseShown.DetailBias).
    [HotPath]
    public void Show(FrameId frame, double3 gravity, float bias, double seconds)
    {
        if (!IsMade || _wears is null)
        {
            return;
        }

        var at = new UniversePosition(frame, Pose.Origin);
        var wind = game.Rendering.WindAt(at);
        _loose?.Apply(Pose, gravity, wind, seconds);
        var shown = _shown ??= horse.Show();
        shown.DetailBias = bias;
        shown.Put(at, Pose);
        _wears.Put(at, Pose, gravity, wind, seconds);
        if (Speed > 0.3)
        {
            game.Rendering.GrassContacts.TryAdd(new GrassContact(new UniversePosition(frame, _place), _heading * Speed, LaneRadius, Parts));
        }

        foreach (ref readonly var hoof in _driver!.Feet)
        {
            if (hoof.IsDown)
            {
                game.Rendering.GrassContacts.TryAdd(new GrassContact(new UniversePosition(frame, hoof.Position), default, Speed > 0.3 ? HoofRadius : StandsRadius));
            }
        }
    }

    public void Dispose()
    {
        _shown?.Dispose();
        _wears?.Dispose();
        _tack.Dispose();
        (_shown, _wears, Body) = (null, null, null);
    }

    private void Make()
    {
        horse.Make();
        _tack.Make();
        _fitting ??= horse.Drive();
        if (_driver is null && _fitting is { IsCompleted: true } && horse.Swing(horse.Kind.Recipe.Seed) is { } loose)
        {
            (_driver, _loose) = (_fitting.GetAwaiter().GetResult(), loose);
        }
    }
}
