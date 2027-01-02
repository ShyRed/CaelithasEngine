using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// What the player sees of themselves from behind: a traveller (docs/plans/m4-person.md). Made only once somebody looks from behind. They
// turn to where the player walks, not to where they look. Owned by the main thread; a Frame of theirs allocates nothing.
internal sealed partial class PlayerFigure(GameContext game, PersonClothes clothes) : IDisposable
{
    // How quickly they turn: a quarter turn takes about a third of a second. At once, the feet left behind would pull the body down.
    public const double TurnPull = 10;

    // The same while they slide: who braces themself doesn't spin round.
    private const double SlidingTurnPull = 6;

    // And while they swim: a quarter turn takes about a second.
    private const double SwimmingTurnPull = 3.5;

    // What of its weight a cloak has in water, and how long it takes to get wet and to hang again, in seconds.
    private const double WeightInWater = 0.12;
    private const double Soaks = 0.6;

    // About as wide as a boot.
    private const float FootRadius = 0.12f;

    // How long the arm takes to go up with a torch.
    private const double ArmSeconds = 0.4;

    // How long hands that hang relaxed take to close to the loose fists of a runner, and to open again.
    private const double FistSeconds = 0.5;

    // How long fingers take to go over to those of a leap, and back.
    private const double HandsSeconds = 0.2;

    private static readonly HumanRecipe Traveller = HumanRecipe.From(height: 1.74f, Seed.From(7)) with { Male = 0.8f };

    // The speeds their recorded walk and run are played at as they are, in m/s; between and beyond them they are mixed and stretched.
    private const float WalkPace = 1.4f;
    private const float RunPace = 3;

    // Closed for a moment every few seconds. Upper lids do nearly all of it.
    private static readonly Clip Blink = Lids(new ClipDraft("blink", seconds: 4.3, isLoop: true), "left", "right");

    private const double Gravity = 9.81;

    // Half of the wind, as the tower's banner takes it: at a brisk 7 m/s real wool would stand out level.
    private const double Sheltered = 0.5;

    private readonly ILogger _logger = game.Logging.CreateLogger("CaelithasKingdoms.Figure");
    private Handle<ClipFile> _walk;
    private Handle<ClipFile> _run;
    private Handle<ClipFile> _leap;
    private Handle<ClipFile> _fall;
    private Handle<ClipFile> _land;
    private Handle<ClipFile> _ahead;
    private Handle<ClipFile> _still;
    private Human? _human;

    // How they go, while another thread fits the clips to their body; null before and after.
    private Task<TravellerMoves>? _fitting;
    private TravellerMoves? _moves;
    private CloakBundle? _cloak;
    private SwingingChains? _hangs;
    private Mesh? _cloakMesh;
    private Material[]? _cloakMaterials;
    private MeshInstance? _cloakShown;
    private int _bones;
    private BoneNames? _names;
    private PoseLayer? _fingers;
    private Clip? _hands;
    private double _fist;
    private PoseLayer? _arm;
    private TorchHand? _hand;
    private bool _holdsTorch;
    private RestMovements? _sits;
    private PoseLayers? _layers;
    private GenerationScheduler? _scheduler;
    private MeshBundle? _made;
    private DawnScene? _scene;
    private Mesh? _mesh;
    private MeshInstance? _shown;
    private int _level;
    private bool _isDrawn;
    private double3 _heading;
    private double _turning;
    private double _wet;

    // Whether they wear their cloak: without it nothing of it is moved or drawn.
    public bool WearsCloak { get; set; } = true;

    // Which way they face.
    public double3 Heading => _heading;

    // Whether they can be seen.
    public bool IsMade => _moves is not null && _cloak is not null && (_mesh is not null || (_made is not null && !_isDrawn));

    // Whether they carry a torch: the arm goes up for it, and comes down again.
    public bool HoldsTorch
    {
        get => _holdsTorch;
        set
        {
            if (_holdsTorch == value)
            {
                return;
            }

            _holdsTorch = value;
            if (value)
            {
                _arm?.Play(_hand!.Arm, ArmSeconds);
            }
            else
            {
                _arm?.Stop(ArmSeconds);
            }
        }
    }

    // Where the torch in their hand burns and which way it points, about the middle of the world as their pose is; null while nobody sees them.
    public (double3 Flame, double3 Way)? Torch => _shown is null || _moves is null ? null : _hand!.Hold(_moves.Pose);

    // walker: where the player is. ground: exact, for the feet. feet: where their body stands or flies, and on what. velocity: how they move, in m/s, with a leap or a fall in it. isInAir: whether nothing carries them.
    // seat: where they sit down, ride, or walk to do so; null for nowhere. isSeen: false while one looks from their own eyes. glides: whether they slide on where they no longer want to, without a step.
    // isSteep: whether they slide down what is too steep to stand on. under: how far below their feet what carries them is, in metres. isAfloat: whether they float.
    [HotPath]
    public void Frame(GroundCamera walker, ISurface ground, in FootPlace feet, double3 velocity, bool isInAir, FrameId frame, double seconds, PlayerSeat? seat = null, bool isSeen = true, bool glides = false, bool isSteep = false, double under = 0, bool isAfloat = false)
    {
        Make();
        if (_moves is not { } moves)
        {
            return;
        }

        if (seat is { IsFitted: false })
        {
            seat.Fit(moves.Pose.Skeleton, _names!);
        }

        var stands = seat?.StandsOn ?? feet;
        var up = seat?.StandsOn is { } on ? on.Position * (1 / on.Position.Length()) : walker.Direction;
        // Only its level part says where to: what is left of a leap on the spot is rounding, and points anywhere.
        // Who floats goes by how they move through the water: one that carries them turns nobody round.
        var swims = Swim.Of(ground, stands.Position, velocity, isAfloat);
        var along = swims.Through - (up * double3.Dot(swims.Through, up));
        var speed = along.Length();
        var wanted = seat?.Faces ?? (moves.IsSliding ? moves.Faces(up, _heading, along) : speed > 0.1 ? along * (1 / speed) : _heading);
        _heading -= up * double3.Dot(_heading, up);
        _heading = _heading.Length() > 0.1 ? _heading * (1 / _heading.Length()) : walker.Heading;
        var left = wanted == default ? 0 : Math.Atan2(double3.Dot(double3.Cross(_heading, wanted), up), double3.Dot(_heading, wanted));

        // A spring that doesn't swing past. A long Frame counts as a short one, or it would.
        var step = Math.Min(seconds, 0.05);
        var pull = seat?.TurnPull ?? (moves.IsSliding ? SlidingTurnPull : moves.IsSwimming ? SwimmingTurnPull : TurnPull);
        _turning += ((pull * pull * left) - (2 * pull * _turning)) * step;
        var turn = _turning * step;
        var (sin, cos) = Math.SinCos(turn);
        _heading = (_heading * cos) + (double3.Cross(up, _heading) * sin);
        moves.Frame(ground, new CreatureMotion(up, _heading, glides ? 0 : double3.Dot(along, _heading), seconds > 0 ? turn / seconds : 0) { Slides = glides ? along : default }, stands, double3.Dot(velocity, up), isInAir, seconds, isSteep || glides ? new Slide(velocity, under, isSteep) : default, swims);
        if (seat is { IsBusy: true })
        {
            var (often, pose) = (seat.AtEase, moves.Pose);
            _sits!.Stand(pose, seconds * seat.Share, often);
            _sits.Apply(pose, seconds, often);
            seat.Apply(pose, seconds);
        }

        CloseHands(moves, seat is { HasHands: true }, speed, seconds);
        _layers!.Apply(moves.Pose, seconds);
        if (WearsCloak)
        {
            if (seat is null)
            {
                PlayerSeat.Clear(_hangs!);
            }
            else
            {
                seat.Lay(_hangs!);
            }

            // In water it weighs little, and no wind gets at it: what it goes through holds it back instead.
            _wet = Math.Clamp(_wet + ((moves.IsSwimming ? 1 : -1) * seconds / Soaks), 0, 1);
            _hangs!.Apply(moves.Pose, up * (-Gravity * (1 - ((1 - WeightInWater) * _wet))), game.Rendering.WindAt(new UniversePosition(frame, moves.Pose.Origin)) * (Sheltered * (1 - _wet)), seconds);
        }

        if (isSeen)
        {
            Show(moves, frame);
        }
        else
        {
            Hide();
        }
    }

    // The faster they go, the more their hands close. A leap, a fall and a landing bend the fingers themselves, and so does who holds reins: these give way to them.
    private void CloseHands(TravellerMoves moves, bool isHolding, double speed, double seconds)
    {
        var fist = Math.Clamp((speed - WalkPace) / (RunPace - WalkPace), 0, 1);
        _fist += Math.Clamp(fist - _fist, -seconds / FistSeconds, seconds / FistSeconds);
        var gives = moves.BendsFingers || isHolding;
        if (gives != _fingers!.Clip is null)
        {
            if (gives)
            {
                _fingers.Stop(HandsSeconds);
            }
            else
            {
                _fingers.Play(_hands!, HandsSeconds);
            }
        }

        _fingers.Time = _fist;
    }

    // Asks for the body with the first call. Before it is seen too, so that it is there once the camera has come behind.
    public void Make()
    {
        if (_scheduler is null)
        {
            _scheduler = new GenerationScheduler(
                new GenerationOptions { Band = GenerationBand.Assets, ScratchBytes = 64 << 20 }, game.Assets.Cache, logger: _logger, pool: game.Generation);
            (_walk, _run) = (game.Assets.Load<ClipFile>("people/walk.easy.clip"), game.Assets.Load<ClipFile>("people/run.easy.clip"));
            (_leap, _fall, _land) = (game.Assets.Load<ClipFile>("people/jump.leap.clip"), game.Assets.Load<ClipFile>("people/jump.fall.clip"), game.Assets.Load<ClipFile>("people/jump.land.clip"));
            (_ahead, _still) = (game.Assets.Load<ClipFile>("people/swim.ahead.clip"), game.Assets.Load<ClipFile>("people/swim.still.clip"));
            var sink = new Sink(this);
            var dressed = new HumanMeshRecipe(Traveller, HumanLook.InHood);
            _scheduler.Add(new HumanGenerator(), sink).Request(Traveller, 0, out _);
            _scheduler.Add(new HumanMeshGenerator(), sink).Request(dressed, 0, out _);
            _scheduler.Add(new CloakGenerator(), sink).Request(new CloakRecipe(dressed, Cloak.Traveller), 0, out _);
        }

        if (_made is null || _human is null || _cloak is null)
        {
            _scheduler.Integrate();
        }

        if (_moves is null && _human is { } human && _cloak is { } hung)
        {
            Fit(human, hung);
        }

        _scene ??= game.Services.TryGet<DawnScene>(out var scene) ? scene : null;
        var level = _scene is null ? 0 : QualityLevel.Of(_scene.DrawnGraphics).PersonLevel;
        _isDrawn = level < MeshBundle.LevelCount;
        if (_isDrawn && (_mesh is null || level != _level) && clothes.Wool is { } wool && clothes.HangingWool is { } hanging && clothes.Leather is { } leather && _made is { } bundle && _cloak is { } cloak)
        {
            Hide();
            _mesh?.Dispose();
            _cloakMesh?.Dispose();

            // By HumanMeshGenerator's slots: cloth, eyes, leather.
            (_mesh, _level) = (game.Rendering.CreateMesh(bundle, [wool, clothes.Eyes, leather], finestLevel: level), level);
            _cloakMaterials ??= [hanging, new Material { Roughness = 0.35f, Metallic = 1, DoubleSided = true }];
            _cloakMesh = game.Rendering.CreateMesh(cloak.Mesh, _cloakMaterials, finestLevel: level);
        }
    }

    // Not drawn from now on.
    public void Hide()
    {
        if (_shown is { } shown)
        {
            game.Rendering.RemoveMesh(shown);
            _shown = null;
        }

        TakeOff();
    }

    private void TakeOff()
    {
        if (_cloakShown is { } cloak)
        {
            game.Rendering.RemoveMesh(cloak);
            _cloakShown = null;
        }
    }

    public void Dispose()
    {
        Hide();
        _scheduler?.Dispose();
    }

    private void Show(TravellerMoves moves, FrameId frame)
    {
        if (_mesh is null || !_isDrawn)
        {
            Hide();
            return;
        }

        var place = new UniversePosition(frame, moves.Pose.Origin);
        _shown ??= game.Rendering.AddMesh(_mesh, place);
        (_shown.Position, _shown.Rotation) = (place, moves.Pose.Axes);
        _shown.SetPose(moves.Pose.Bones[.._bones]);
        _shown.DetailBias = _scene is null ? 0 : QualityLevel.Of(_scene.DrawnGraphics).FigureBias;
        if (WearsCloak)
        {
            _cloakShown ??= game.Rendering.AddMesh(_cloakMesh!, place);
            (_cloakShown.Position, _cloakShown.Rotation) = (place, moves.Pose.Axes);
            _cloakShown.SetPose(moves.Pose.Bones);
            _cloakShown.DetailBias = _shown.DetailBias;
        }
        else
        {
            TakeOff();
        }

        foreach (ref readonly var foot in moves.Feet)
        {
            if (foot.IsDown)
            {
                game.Rendering.GrassContacts.TryAdd(new GrassContact(new UniversePosition(frame, foot.Position), default, FootRadius));
            }
        }
    }

    // Both hands, relaxed at 0 s and loose fists at 1 s: how fast they go says when.
    private static Clip Hands(Human human)
    {
        var draft = new ClipDraft("hands", seconds: 1);
        foreach (var isLeft in (bool[])[true, false])
        {
            HandPose.Relaxed.AddTo(draft, 0, human.Skeleton, human.Names, isLeft);
            HandPose.LooseFist.AddTo(draft, 1, human.Skeleton, human.Names, isLeft);
        }

        return draft.Build();
    }

    private static Clip Lids(ClipDraft draft, params ReadOnlySpan<string> sides)
    {
        foreach (var side in sides)
        {
            foreach (var (lid, closed) in ((string, float)[])[("UpperLid", 0.62f), ("LowerLid", -0.12f)])
            {
                draft.Turn(side + lid, 0, Quaternion.Identity).Turn(side + lid, 4, Quaternion.Identity)
                    .Turn(side + lid, 4.08, Quaternion.CreateFromAxisAngle(Vector3.UnitX, closed)).Turn(side + lid, 4.22, Quaternion.Identity);
            }
        }

        return draft.Build();
    }

    // Once their bones, the cloak's behind them and the recorded strides are there, how they go: fitted on another thread, as it takes longer than a Frame has to spare. Once for the one figure there is; more of them would go
    // through the Generation pool, as all else that is made does.
    private void Fit(Human human, CloakBundle cloak)
    {
        if (_fitting is null)
        {
            if (IsDone(_walk) && IsDone(_run) && IsDone(_leap) && IsDone(_fall) && IsDone(_land) && IsDone(_ahead) && IsDone(_still))
            {
                var (walk, run, leap, fall, land, ahead, still) = (Read(_walk), Read(_run), Read(_leap), Read(_fall), Read(_land), Read(_ahead), Read(_still));
                _fitting = Task.Run(() => new TravellerMoves(cloak.Skeleton, cloak.Names, DriverOf(human, cloak, walk, run), leap, fall, land, ahead, still));
            }
        }
        else if (_fitting.IsCompleted)
        {
            Take(human, cloak, _fitting.GetAwaiter().GetResult());
            _fitting = null;
        }
    }

    private static bool IsDone(Handle<ClipFile> clip) => clip.IsReady || clip.HasFailed;

    private static ClipFile? Read(Handle<ClipFile> clip) => clip.IsReady ? clip.Value : null;

    // By recorded strides, which leave the cloak's bones alone, or by their own calculated walk where those can't be had.
    private GaitDriver DriverOf(Human human, CloakBundle cloak, ClipFile? walk, ClipFile? run)
    {
        if (walk is not null && run is not null)
        {
            try
            {
                return new GaitDriver(cloak.Skeleton, new StrideClips(cloak.Skeleton, cloak.Names).Add(WalkPace, walk).Add(RunPace, run));
            }
            catch (ArgumentException exception)
            {
                LogUnfit(_logger, exception);
            }
        }

        return new GaitDriver(cloak.Skeleton, human.Gait);
    }

    [LoggerMessage(1, LogLevel.Warning, "The traveller's walk and run don't fit their body; they go by a calculated walk")]
    private static partial void LogUnfit(ILogger logger, Exception exception);

    // How they blink, their fingers, the arm for a torch and what hangs on them, over how they go.
    private void Take(Human human, CloakBundle cloak, TravellerMoves moves)
    {
        _bones = human.Skeleton.Bones.Length;
        (_moves, _names) = (moves, cloak.Names);
        _sits = new RestMovements(cloak.Skeleton, cloak.Names, BenchSeat.Rest, Traveller.Seed) { IsStanding = false };
        _layers = new PoseLayers(cloak.Skeleton, cloak.Names);
        _hangs = new SwingingChains(cloak.Skeleton, cloak.Names, ChainPlan.Of(cloak) with { Things = PlayerSeat.Things }, Traveller.Seed);
        _layers.Add(HumanoidBones.LeftUpperLid, HumanoidBones.LeftLowerLid, HumanoidBones.RightUpperLid, HumanoidBones.RightLowerLid).Play(Blink);
        _fingers = _layers.Add(HandPose.Fingers);
        _fingers.Play(_hands = Hands(human), fade: 0);
        _fingers.Speed = 0;
        _arm = _layers.Add(HumanoidBones.RightUpperArm);
        _hand = new TorchHand(human);
        if (_holdsTorch)
        {
            _arm.Play(_hand.Arm, fade: 0);
        }
    }

    // Both are made by workers: the first Human of a run unpacks the base body, which no Frame should wait for.
    private sealed class Sink(PlayerFigure figure) : IGenerationSink<HumanRecipe, Human>, IGenerationSink<HumanMeshRecipe, MeshBundle>, IGenerationSink<CloakRecipe, CloakBundle>
    {
        public void Integrate(UInt128 key, in HumanRecipe recipe, Human output) => figure._human = output;

        public void Integrate(UInt128 key, in HumanMeshRecipe recipe, MeshBundle output) => figure._made = output;

        public void Integrate(UInt128 key, in CloakRecipe recipe, CloakBundle output) => figure._cloak = output;
    }
}
