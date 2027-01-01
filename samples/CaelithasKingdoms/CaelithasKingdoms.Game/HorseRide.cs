using System.Globalization;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Gameplay.Movement;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// One place of a ride, on the map around the start, and how fast the horse goes on the way there, in m/s.
internal readonly record struct RidePlace(double2 At, float Speed);

// A horse without a rider that goes along a list of places by a Long Body (docs/design/long-bodies.md): only for a run that asks for one with --ride. It is in the player's Physics Scene, so trees, rocks, the wall
// and the tower are in its way as they are in theirs. Owned by the main thread; a Frame allocates nothing once it is made.
internal sealed class HorseRide(GameContext game, RidePlace[] places) : IDisposable
{
    // A sturdy horse as the maintainer chose it, and what its body takes up.
    private const float Height = 1.5f;
    private static readonly AnimalRecipe Horse = AnimalRecipe.From(AnimalPlan.BlackForestHorse, Height, Seed.From(3));
    private static readonly LongBodySettings Body = new() { Will = 0.7f };

    // The speeds its clips are played at as they are, in m/s.
    private const float Walk = 1.5f;
    private const float Trot = 3.3f;
    private const float Canter = 4.5f;

    // It is at a place once it is this near, in metres: a canter's bend is 7 m wide.
    private const double IsNear = 4;

    private const float HoofRadius = 0.1f;

    private readonly Handle<ClipFile>[] _clips =
    [
        game.Assets.Load<ClipFile>("animals/horse-walk.easy.clip"), game.Assets.Load<ClipFile>("animals/horse-trot.easy.clip"), game.Assets.Load<ClipFile>("animals/horse-canter.easy.clip"),
    ];

    private GenerationScheduler? _scheduler;
    private Animal? _animal;
    private MeshBundle? _bundle;
    private MaterialTextures? _hair;
    private Task<GaitDriver>? _fitting;
    private GaitDriver? _driver;
    private SwingingChains? _loose;
    private Mesh? _mesh;
    private MeshInstance? _shown;
    private LongBody? _body;
    private FlatMap? _map;
    private double3 _looksAt;
    private double3 _behind;
    private int _next = 1;

    // Whether it is made and stands at its first place.
    public bool IsReady => _mesh is not null && _driver is not null && _body is { Footing: Footing.Ground };

    // Whether it goes: until then it stands at its first place.
    public bool Goes { get; set; }

    // From where one looks at it: how far round from straight behind it, in radians to its left, how far off and how high, in metres; null for the player's own view.
    public (double Round, double Off, double Up)? Watch { get; set; }

    public Camera Camera { get; } = new();

    // Before the scene's step: where to next. middle: what the places are around.
    public void Steer(PlayerBody player, double3 middle, ISurface ground)
    {
        Make();
        _map ??= new FlatMap(middle, ground.Radius);
        if (_body is null || !player.Has(_body))
        {
            var (from, to) = (_map.DirectionAt(places[0].At), _map.DirectionAt(places[1].At));
            _body = player.AddHorse(from * (ground.Radius + ground.Sample(from).Height + 0.05), to - from, Body);
            (_next, _behind) = (1, default);
            return;
        }

        if (!Goes || _next >= places.Length)
        {
            _body.Input = default;
            return;
        }

        var goal = _map.DirectionAt(places[_next].At) * _body.Position.Offset.Length();
        _body.Input = new LongBodyInput { Way = goal - _body.Position.Offset, Speed = places[_next].Speed };
        _next += double3.Distance(goal, _body.Position.Offset) < IsNear ? 1 : 0;
    }

    // After it: the horse by its clips where its body is, and the camera that watches it.
    [HotPath]
    public void Show(FrameId frame, ISurface ground, double fieldOfView, double seconds)
    {
        if (_body is not { } body || _driver is not { } driver || _mesh is null)
        {
            return;
        }

        var place = body.ViewPosition.Offset;
        driver.Advance(ground, new CreatureMotion(place * (1 / place.Length()), body.ViewHeading, body.Speed, body.TurnRate), seconds);
        var at = new UniversePosition(frame, driver.Pose.Origin);
        _loose?.Apply(driver.Pose, default, game.Rendering.WindAt(at), seconds);
        _shown ??= game.Rendering.AddMesh(_mesh, at);
        (_shown.Position, _shown.Rotation) = (at, driver.Pose.Axes);
        _shown.SetPose(driver.Pose.Bones);
        foreach (ref readonly var hoof in driver.Feet)
        {
            if (hoof.IsDown)
            {
                game.Rendering.GrassContacts.TryAdd(new GrassContact(new UniversePosition(frame, hoof.Position), default, HoofRadius));
            }
        }

        if (Watch is { } watch)
        {
            Look(body, watch, frame, fieldOfView, seconds);
        }
    }

    public void Dispose()
    {
        if (_shown is { } shown)
        {
            game.Rendering.RemoveMesh(shown);
        }

        _mesh?.Dispose();
        _scheduler?.Dispose();
        (_shown, _mesh, _scheduler, _body) = (null, null, null, null);
    }

    // Comes round after the horse softly, and looks at its withers.
    private void Look(LongBody body, (double Round, double Off, double Up) watch, FrameId frame, double fieldOfView, double seconds)
    {
        var (up, place) = (body.Up, body.ViewPosition.Offset);
        var (sin, cos) = Math.SinCos(watch.Round);
        var back = body.ViewHeading * -1;
        var wanted = (back * cos) - (double3.Cross(up, back) * sin);
        var withers = place + (up * (0.7 * Height));
        var isFirst = _behind == default;
        var part = 1 - Math.Exp(-seconds / 0.7);
        _behind = isFirst ? wanted : _behind + ((wanted - _behind) * part);
        _behind *= 1 / _behind.Length();
        _looksAt = isFirst ? withers : withers + ((_looksAt - withers) * Math.Exp(-seconds / 0.15));
        var eye = _looksAt + (_behind * watch.Off) + (up * (watch.Up - (0.7 * Height)));
        var ahead = _looksAt - eye;
        Camera.Position = new UniversePosition(frame, eye);
        Camera.Orientation = Along(ahead * (1 / ahead.Length()), up);
        Camera.VerticalFieldOfView = fieldOfView;
    }

    // A camera looks down its own −Z.
    private static doubleQuat Along(double3 ahead, double3 up)
    {
        var right = double3.Cross(ahead, up);
        right *= 1 / right.Length();
        var over = double3.Cross(right, ahead);
        var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            (float)right.X, (float)right.Y, (float)right.Z, 0,
            (float)over.X, (float)over.Y, (float)over.Z, 0,
            -(float)ahead.X, -(float)ahead.Y, -(float)ahead.Z, 0,
            0, 0, 0, 1));
        return new doubleQuat(turn.X, turn.Y, turn.Z, turn.W);
    }

    private void Make()
    {
        if (_scheduler is null)
        {
            _scheduler = new GenerationScheduler(
                new GenerationOptions { Band = GenerationBand.Assets, ScratchBytes = 64 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.Horse"), pool: game.Generation);
            var sink = new Sink(this);
            _scheduler.Add(new AnimalGenerator(), sink).Request(Horse, 0, out _);
            _scheduler.Add(new AnimalMeshGenerator(), sink).Request(new AnimalMeshRecipe(Horse, AnimalCoat.ChestnutPaleLegs), 0, out _);
            _scheduler.Add(new MaterialTextureGenerator(), sink, MaterialTextures.Codec).Request(MaterialRecipe.From(MaterialTemplate.SleekFur, Seed.From(63), 1024), 0, out _);
        }

        if (_mesh is not null && _driver is not null)
        {
            return;
        }

        _scheduler.Integrate();
        if (_driver is null && _animal is { } animal && Array.TrueForAll(_clips, static clip => clip.IsReady))
        {
            // Longer than a Frame has to spare.
            _fitting ??= Task.Run(() => new GaitDriver(
                animal.Skeleton, new StrideClips(animal.Skeleton, animal.Names).Add(Walk, _clips[0].Value).Add(Trot, _clips[1].Value).Add(Canter, _clips[2].Value)));
            if (_fitting.IsCompleted)
            {
                _driver = _fitting.GetAwaiter().GetResult();
                _loose = ChainPlan.Of(animal) is { } plan ? new SwingingChains(animal.Skeleton, animal.Names, plan, Horse.Seed) : null;
            }
        }

        if (_mesh is null && _bundle is { } bundle && _hair is { } hair)
        {
            // What colour it is comes with the mesh; the texture's own grey is made up for.
            var orm = game.Rendering.CreateTexture(hair.OcclusionRoughnessMetallic);
            _mesh = game.Rendering.CreateMesh(bundle, [new Material
            {
                BaseColor = new(1.4f, 1.4f, 1.4f, 1),
                BaseColorTexture = game.Rendering.CreateTexture(hair.Albedo),
                NormalTexture = game.Rendering.CreateTexture(hair.Normal),
                MetallicRoughnessTexture = orm,
                OcclusionTexture = orm,
                HeightScale = 0,
            }]);
        }
    }

    private sealed class Sink(HorseRide ride) : IGenerationSink<AnimalRecipe, Animal>, IGenerationSink<AnimalMeshRecipe, MeshBundle>, IGenerationSink<MaterialRecipe, MaterialTextures>
    {
        public void Integrate(UInt128 key, in AnimalRecipe recipe, Animal output) => ride._animal = output;

        public void Integrate(UInt128 key, in AnimalMeshRecipe recipe, MeshBundle output) => ride._bundle = output;

        public void Integrate(UInt128 key, in MaterialRecipe recipe, MaterialTextures output) => ride._hair = output;
    }
}

// --ride 80:12,60:30:3.3,45:50:4.5: a horse stands at the first place, a bearing in degrees from north over east and metres from the start, and waits. --ride go: it goes on to the others, each with how fast it goes
// there, in m/s. Needs --on-foot before it, as the player's Physics Scene is what it goes in.
internal sealed class RideStep : IScriptedStep
{
    private const string Example = "--ride 80:12,60:30:3.3,45:50:4.5";
    private readonly DawnScene _scene;
    private readonly RidePlace[]? _places;

    public RideStep(DawnScene scene, string value)
    {
        _scene = scene;
        if (value == "go")
        {
            return;
        }

        var parts = value.Split(',');
        _places = new RidePlace[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            Span<double> numbers = [0, 0, 1.5];
            var texts = parts[i].Split(':');
            var isRead = texts.Length is 2 or 3 && parts.Length > 1;
            for (var k = 0; k < texts.Length && isRead; k++)
            {
                isRead = double.TryParse(texts[k], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[k]) && double.IsFinite(numbers[k]);
            }

            if (!isRead || numbers[1] is < 0 or > 300 || numbers[2] is <= 0 or > 10)
            {
                throw new ArgumentException($"--ride needs two places or more, each a bearing in degrees, metres from the start up to 300 and, if wanted, m/s up to 10, such as {Example}, or go, not '{value}'.", nameof(value));
            }

            var (sin, cos) = Math.SinCos(numbers[0] * Math.PI / 180);
            _places[i] = new RidePlace(new double2(sin, cos) * numbers[1], (float)numbers[2]);
        }
    }

    public StepStatus Advance()
    {
        if (_scene is { IsActive: false, IsStarting: true })
        {
            return StepStatus.Waiting;
        }

        if (!_scene.IsOnFoot || !_scene.IsAtHome)
        {
            return StepStatus.Failed("--ride needs the player on their feet at home: --on-foot before it.");
        }

        if (_places is null)
        {
            if (_scene.Ride is not { } ride)
            {
                return StepStatus.Failed($"--ride go needs a horse first, such as {Example}.");
            }

            ride.Goes = true;
            return StepStatus.Done;
        }

        _scene.Ride ??= new HorseRide(_scene.Game, _places);
        return _scene.Ride.IsReady ? StepStatus.Done : StepStatus.Waiting;
    }
}

// --watch 40:6:1.8: looks at the ride's horse from 40 degrees to its left of straight behind it, 6 m off and 1.8 m up, and comes along; --watch off goes back to the player.
internal sealed class WatchStep : IScriptedStep
{
    private readonly DawnScene _scene;
    private readonly (double, double, double)? _watch;

    public WatchStep(DawnScene scene, string value)
    {
        _scene = scene;
        if (value == "off")
        {
            return;
        }

        var texts = value.Split(':');
        if (texts.Length != 3 || !double.TryParse(texts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var degrees) || !double.IsFinite(degrees)
            || !double.TryParse(texts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var off) || off is not (>= 1 and <= 100)
            || !double.TryParse(texts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var up) || up is not (>= 0 and <= 100))
        {
            throw new ArgumentException($"--watch needs degrees round from behind the horse, metres off and metres up, such as --watch 40:6:1.8, or off, not '{value}'.", nameof(value));
        }

        _watch = (degrees * Math.PI / 180, off, up);
    }

    public StepStatus Advance()
    {
        if (_scene.Ride is not { } ride)
        {
            return StepStatus.Failed("--watch needs a horse to look at: --ride before it.");
        }

        ride.Watch = _watch;
        _scene.View!.Cut();
        return StepStatus.Done;
    }
}
