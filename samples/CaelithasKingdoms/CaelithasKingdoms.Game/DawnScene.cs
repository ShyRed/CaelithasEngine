using System.Collections.Immutable;
using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Settings;
using CaelithasEngine.Gameplay.Movement;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Procedural.Lookouts;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Procedural.Wood;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Bodies;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.UI;
using CaelithasEngine.UI.Bodies;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Galaxy;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// The first morning: Play puts the player on the home body before dawn, at the Rise Search's place and time
// (DawnWorld), and walks the ground by Actions while Universe Time runs. Choices from docs/research/dawn-sample.md:
// Universe Time at 20x, time warp a toggle to 300x (60x once the sun is within 6 degrees of the horizon), eased in
// log-rate over a second; walking at 1.4 m/s, 3 m/s running, eased in and out; turning at 90 degrees a second; no head
// bob; the ground's height followed with a 0.12 s time constant; a 65-degree vertical field of view. The forest
// (ForestRecipe) grows on the hill to the west, above the meadow the morning starts in. Owned by the main thread; a
// Frame on the ground allocates nothing once the forest's Assets exist.
internal sealed class DawnScene : IFrameSystem, IDisposable
{
    // Universe Time: seconds of it per real second.
    public const double DefaultRate = 20;
    public const double WarpRate = 300;
    public const double TwilightWarpRate = 60;

    // The sky's tuning, by eye on the local GPU (docs/plans/m2-slices-sky.md, slice 20): stars at 10 and the galaxy's
    // glow at 20 times their physical light, so the night sky reads; the moon's multiplier is the Recipe's.
    public const double Starlight = 10;
    public const double GalaxyGlow = 20;

    // How deep the model's foot sits in the ground, in metres.
    private const double ModelSink = 0.1;

    private const double Degree = Math.PI / 180;
    private const string Soil = "terrain/brown-mud/brown_mud";
    private const string StonyGrass = "terrain/aerial-grass-rock/aerial_grass_rock";
    private const string Rock = "terrain/rock-face/rock_face";

    // The morning's exposure in Anime: the Landscape's, but held near the open light's while a cloud's shadow darkens the
    // land, as Anime's tone curve has almost no shoulder and would show the sunlit clouds as flat white.
    private static readonly ImmutableArray<ExposureCompensation> AnimeExposure = [new(-5, -1.5), new(-2, -1.9), new(0, -0.3)];
    private static readonly ImmutableArray<ExposureCompensation> AnimeLowSunExposure = [.. AnimeExposure, new(2, -1.75)];

    private const double TwilightAltitude = -6 * Degree;

    // The mist (docs/design/mist.md): the sun's altitudes it is least and most at, what it scatters a metre over open ground
    // at most, and under crowns at noon and at dawn, how deep it lies in metres, and the seconds its base takes to follow.
    private const double MistNoon = 45 * Degree;
    private const double MistDawn = 10 * Degree;
    private const double MistOpen = 0.001;
    private const double MistUnderCrowns = 0.0025;
    private const double MistUnderCrownsAtDawn = 0.007;
    private const double MistDepth = 12;
    private const double MistEase = 8;
    private const double WalkSpeed = 1.4;
    private const double RunSpeed = 3.0;
    private const double SpeedUp = 0.15;
    private const double SlowDown = 0.10;
    private const double TurnRate = 90 * Degree;
    private const double PitchRate = 60 * Degree;
    private const double TurnEase = 0.2;
    private const double MaxPitch = 85 * Degree;
    private const double GroundEase = 0.12;
    private const float FeetRadius = 0.45f;

    // Higher than this the player flies or looks down from somewhere, and has no body.
    private const double TallestEye = 2.5;

    // How far the eyes come down as the player sits on the bench, in metres: as far as their hips.
    private const double SitsLower = 0.5;

    // How much farther behind a rider the camera stands than behind somebody on foot: 5 m for 3.5.
    private const double FartherOnHorse = 1.5;

    // How far round to the right it stands there, in degrees. Straight behind, by the maintainer's choice: to a side one sees more of the horse, but steers worse. A run that looks for faults asks for an angle (--behind 3.5:18).
    private const double RoundOnHorse = 0;

    private const long Minute = 60_000_000;

    // The sun at the home, as an Atmosphere has it unless set.
    private const double EarthLux = 128_000;

    // In bar: below it a world counts as airless, as for its look (BodyLook.Of).
    public const double LeastAir = 0.02;

    // The meadow grass's colour seen from far.
    public static readonly float3 Meadow = new(0.105f, 0.185f, 0.033f);

    // The way down to a planet of the menu.
    private const double DescentSeconds = 20;

    // A Frame moves the walk, the warp's ease and Universe Time by at most this, so a hitch is a short jump.
    private const double MaxFrameTime = 0.25;

    private readonly GameContext _game;
    private readonly PauseScreen _pause;
    private readonly PlayerBody _player;
    private readonly PersonClothes _clothes;
    private HomeHorses? _horses;
    private readonly PlayerFigure _figure;
    private WalkedGround? _walked;

    // The body of a --body run and, once Play asked for it, what became of it: made once, and kept for the next Play.
    private readonly BodyOption? _bodyOption;
    private GeneratedBody? _generated;
    private DawnWorld? _world;

    // The other worlds of this morning, the one the player is on, and where they stood at home.
    private OtherWorlds? _worlds;
    private WorldPatterns? _patterns;
    private MadeGrounds? _grounds;
    private OtherWorld? _away;
    private WalkMark _athome;
    private Trip? _trip;
    private TerrainOptions? _groundOptions;

    // The ground's material as High has it, and as Low does (GroundOf).
    private TerrainMaterial? _fullGround;
    private TerrainMaterial? _evenGround;
    private bool _groundComes;
    private DirectionalLight _menuLight;
    private Wind _menuWind;
    private Wind _wind;

    // The first morning's wind, or a run's, for whoever asks for the air at a place, and the seconds its gusts have passed in. Once the body's weather is made that
    // takes its place, with the same gusts.
    private SteadyWind? _air;
    private WeatherOnItsWay? _weather;
    private double _gustSeconds;

    // When Renderer.Wind was last set, by both clocks.
    private double _windSeconds;
    private UniverseTime _windNow;
    private double? _windSpeed;
    private ReferenceFrames? _frames;

    // Of the body the player is on; the home's own.
    private FrameId _body;
    private FrameId _home;
    private FrameId _system;
    private FrameId _galaxy;
    private GroundCamera? _walker;
    private View? _view;
    private TerrainInstance? _terrain;
    private SwingingGround? _swing;
    private AtmosphereInstance? _atmosphere;
    private MeshInstance? _model;
    private UniversePosition _modelPosition;
    private doubleQuat _modelRotation;
    private double3 _startDirection;
    private double3 _startHeading;
    private Forest? _forest;
    private readonly bool _hasStructures;
    private HomeWallPlace? _wallPlace;
    private HomeTowerPlace? _towerPlace;
    private HomeStructures? _structures;
    private readonly bool _hasGuard;
    private HomeGuard? _guardPlace;
    private TowerGuard? _guard;
    private BenchSeat? _bench;
    private SaddledHorse? _saddled;
    private SaddleSeat? _saddle;

    // Whether that horse stands on the world the player is on, and not at home: only in a run that puts it there.
    private bool _isHorseAway;
    private FlatMap? _map;

    // Whether the player is to use what is near in their next step, without the key.
    private bool _uses;
    private SampleWood? _wood;

    // The other world's stones, and what they are for.
    private ImmutableArray<BodyScatter> _stones = [];
    private (OtherWorld? World, StoneQuality Quality) _stonesFor;
    private SettingsSection<KingdomsGraphics>? _graphics;
    private SettingsSection<KingdomsControls>? _controls;
    private (KingdomsControls? From, LookSettings Look) _look = (null, new LookSettings());
    private StarQuery? _starQuery;
    private bool _starsSet;
    private SkyBrightness _menuBrightness;
    private double _homeSun;

    // Where the player wants to go, and the curtain that is down for a moment at each cut there.
    private readonly Cuts _cuts;

    // What runs in a tour (--tour), by the seconds since it began.
    private Tour? _tour;
    private long _now;
    private double _fraction;
    private double _logRate;
    private bool _warp;
    private double2 _velocity;
    private double2 _turn;
    private double _ground;
    private Effect? _torch;
    private Effect? _campfire;
    private SampleEffects? _effects;
    private OtherWorld? _dustOf;
    private double _mistBase;
    private double _mistGround = double.NaN;
    private double _sunAltitude;

    // What trees and grass stand on: the ground as generated, never the drawn one, which may be on its way elsewhere.
    private ISurface? _placedOn;

    // The ground when it last stood still, for the log of a run that makes it anew.
    private ISurface? _rested;
    private double _eyeHeight = CameraStop.EyeHeight;
    private Descent? _descent;
    private Request _request;

    public DawnScene(GameContext game, RunSettings run, BodyOption? body, bool hasStructures, bool hasGuard)
    {
        _bodyOption = body;
        _hasStructures = hasStructures && body is null;
        _hasGuard = hasGuard && _hasStructures;
        _game = game;
        RunSettings = run;
        _pause = new PauseScreen(game, this);
        _player = new PlayerBody(game, game.Logging.CreateLogger("CaelithasKingdoms.Player"));
        _clothes = new PersonClothes(game);
        _figure = new PlayerFigure(game, _clothes);
        _cuts = new Cuts(CanCut, Cut);
    }

    // Whether the player has a body, which things stop and water carries. A Scripted Run has none unless it asks (--on-foot): it goes
    // through trees as every measurement before it did, or the numbers wouldn't compare.
    public bool HasBody { get => field || !_game.ScriptedRun.IsActive; set; }

    // Whether that body stands, slides, leaps or floats now, with its ground and what is on it made.
    public bool IsOnFoot { get; private set; }

    // How far behind the player a Scripted Run looks from, in metres (--behind): it has the player's eyes unless it asks, whatever the settings say.
    public double? RunBehind { get; set; }

    // And how far round to the right behind them or their horse, in degrees, in place of what one has who plays.
    public double? RunRound { get; set; }

    // A horse that goes by itself, in a run that asked for one (--ride); else null.
    public HorseRide? Ride { get; set; }

    public GameContext Game => _game;

    // What people's clothes, and a horse's tack, are made of.
    public PersonClothes Clothes => _clothes;

    // The horse that waits saddled by the tower, and can be ridden: there while somebody plays, and in a run that asks for it (--ride). Null without a tower.
    public SaddledHorse? Saddled => _saddled;

    // Puts it there. Once; then it is the same.
    public SaddledHorse? Saddle()
    {
        if (_saddled is null && _world is { } world && _towerPlace is { } tower)
        {
            // Beside the door towards the fallen corner, its side to whoever comes from the start: off the way in, and clear of guard, bench and fire.
            var (site, ground) = (tower.Site, world.Ground);
            var at = site.Origin + (site.X * -5.2) - (site.Z * 7.5);
            at *= 1 / at.Length();
            _saddled = new SaddledHorse(_game, Horses.Ridden(HomeTower.Sample.Ahead), _clothes, at * (ground.Radius + ground.Sample(at).Height), site.X);
            _saddle = new SaddleSeat(_saddled, _player, ground);
        }

        return _saddled;
    }

    // Puts it to the player's right, on whatever world they are, for a run (--ride beside). They can get on from where they stand.
    public SaddledHorse? SaddleBeside()
    {
        if (_saddled is null && _walker is { } walker)
        {
            var (ground, up) = (FeetGround(walker), walker.Direction);
            var at = (_player.Feet.Position * (1 / _player.Feet.Position.Length() * ground.Radius)) + (double3.Cross(walker.Heading, up) * 1.5);
            at *= 1 / at.Length();
            _saddled = new SaddledHorse(_game, Horses.Ridden(metres: 0), _clothes, at * (ground.Radius + ground.Sample(at).Height), walker.Heading);
            (_saddle, _isHorseAway) = (new SaddleSeat(_saddled, _player, ground), !IsAtHome);
        }

        return _saddled;
    }

    // The ground that horse goes on; null while the player is elsewhere.
    private ISurface? HorseGround => _saddled is null || _isHorseAway == IsAtHome ? null : _isHorseAway ? FeetGround(_walker!) : _world!.Ground;

    // Where the player is: on the saddle, on the bench, on their feet, or null on the way.
    public string? SitsOn => _player.IsRiding ? "saddle" : _bench is { IsSitting: true } ? "bench" : _saddle is { IsBusy: true } || _bench is { IsBusy: true } ? null : "feet";

    // A step from the horse's left side, on the map around the start.
    public double2? BesideHorse
    {
        get
        {
            if (_saddled is not { } horse || _world is not { } world)
            {
                return null;
            }

            _map ??= new FlatMap(world.Point, world.Ground.Radius);
            var beside = horse.Place + (double3.Cross(horse.Place / horse.Place.Length(), horse.Heading) * 1.3);
            return _map.PlaceAt(beside / beside.Length());
        }
    }

    // Puts the horse where a run's ride begins.
    public void BeginRide() => Ride!.Begin(_saddled!, _world!.Point, _world.Ground);

    // Where a tour sends the player on foot, on the map around the start; null for where they want.
    public double2? WalksTo { get; set; }

    // The home's horses, for all that show one. Made when somebody first wants them.
    public HomeHorses Horses => _horses ??= new HomeHorses(_game);

    // Whether the traveller seen from behind wears their cloak (--cloak).
    public bool WearsCloak { get => _figure.WearsCloak; set => _figure.WearsCloak = value; }

    // The same for whoever plays; null for the eyes.
    private double? BehindMetres => _game.ScriptedRun.IsActive ? RunBehind : Controls.Value is { IsCameraBehind: true, CameraDistance: var metres } ? metres : null;

    // Whether the figure that is seen from behind has every stone.
    public bool IsFigureMade => _figure.IsMade;

    // How the player looks around, and how wide.
    public SettingsSection<KingdomsControls> Controls => _controls ??= _game.Settings.Section(KingdomsControlsJson.Default.KingdomsControls);

    // In radians, from bottom to top. Every Scripted Run has the same.
    private double FieldOfView => Degree * (_game.ScriptedRun.IsActive
        ? KingdomsControls.DefaultFieldOfView
        : KingdomsControls.Within(Controls.Value.FieldOfViewDegrees, KingdomsControls.LeastFieldOfView, KingdomsControls.MostFieldOfView, KingdomsControls.DefaultFieldOfView));

    // The world the player is on; null at home.
    public OtherWorld? Away => _away;

    // How long the worlds asked for took; none at home alone.
    public IReadOnlyList<WorldWait> Waits => _worlds?.Waits ?? [];

    // The planet of the menu that was asked for last; null once a run asked for another world.
    public OtherWorld? LastPlanet => _worlds?.Last is { Planet: not null } last ? last : null;

    // The one they go to as soon as it is ready.
    public OtherWorld? Going => _cuts.Wish?.World;

    // The Screen the pause Screen's Main menu returns to.
    public IScreen? Menu { get; set; }

    // Whether the morning is on: from Play until the pause Screen's Main menu.
    public bool IsActive => _world is not null;

    // Whether Play was asked for and the morning is not on yet: for a Frame, or while a --body run's body is made.
    public bool IsStarting => _request == Request.Play;

    // Whether the ground is a generated body's, for looking only (--body): nothing is placed on it.
    public bool IsOnBody => _bodyOption is not null;

    // Whether the player is at home, with its forest, grass and clouds: not on another world, nor on a --body run's body.
    public bool IsAtHome => !IsOnBody && _away is null;

    // Whether the player waits for the world they go to, or the curtain of a cut is still down.
    public bool IsGoing => _cuts.Wish is not null || !_cuts.IsOpen;

    // Whether what they wait for is the making of the world, which takes as long as the machine needs, and not the curtain, which
    // goes by the game's clock.
    public bool IsWaitingForWorld => _cuts is { Wish.Kind: WishKind.World, IsOpen: true };

    // The seconds each step of the home's swinging ground fades (--ground swing:2), before Play; null for ground that stays.
    public double? SwingSeconds { get; set; }

    // Whether a generated body's exact ground is held back (--ground); before Play too, which asks for the coast's.
    public bool IsGroundHeld
    {
        get;
        set
        {
            field = value;
            if (IsOnBody)
            {
                _game.BodyDrawing.AsksForGround = !value;
            }
        }
    }

    public DawnWorld? World => _world;

    // Universe Time now.
    public UniverseTime Now => new(_now);

    // Seconds of Universe Time per real second, now: eased towards the target.
    public double Rate => Math.Exp(_logRate);

    // Whether a Scripted Run holds Universe Time still (--settle).
    public bool IsHeld { get; set; }

    // Whether Universe Time stands still for good (--time hold), so that two runs show a place at the same sun however long a
    // world takes to be made.
    public bool IsTimeHeld { get; set; }

    // Whether a Scripted Run holds the player still, whatever the Actions say: a measurement settles at its Walk Mark.
    public bool IsWalkHeld { get; set; }

    // How fast a held walk goes, in m/s, in place of walking and running: a measurement's segment crosses ground faster than
    // it streams on foot (Pace=40). Null for the player's own.
    public double? Pace { get; set; }

    // Whether the player's feet press the grass: a measurement's segment compares the walk without (Feet=false).
    public bool PressesGrass { get; set; } = true;

    // Whether the ground is still to come only because it fades: a wait on the game's clock.
    public bool IsGroundFading => Terrain is { IsChanging: true, Stats.Requested: 0 };

    // Whether streaming is quiet: no Surface Chunk requested or integrated, the ground textures and the model resident,
    // the ground at rest and the forest, if any, settled. --settle and a measurement's settle wait for a few such Frames in a row.
    public bool IsStreamedIn => Terrain is { } terrain && terrain.Stats is { Requested: 0, Integrated: 0 } && !terrain.IsChanging && (IsAtHome || _game.BodyDrawing.IsSettled) && IsResident() && Forest is null or { Readiness: Readiness.Settled } && (!IsAtHome || (_structures is null or { IsWhole: true } && _guard is null or { IsWhole: true })) && _wood is null or { IsWhole: true } && (IsAtHome || _game.BodyDrawing.IsScatterSettled);

    // Whether rough ground has all its Light Tiles: for pictures and measurements, which wait for it as well. A player never does.
    public bool IsLit => Terrain is not { Stats.LightTilesRequested: > 0 };

    // A generated body's comes a Frame after Play, when the renderer first draws the body.
    public TerrainInstance? Terrain =>
        IsAtHome ? _terrain
        : _away is null || ReferenceEquals(_game.BodyDrawing.Body, _away.Body) ? _game.BodyDrawing.Terrain
        : null; // still the world's the player has just left

    // The home's, while the player is there.
    public Forest? Forest => IsAtHome ? _forest : null;

    public View? View => _view;

    // The sample's graphics settings: the Shading Preset and the Graphics Quality.
    public SettingsSection<KingdomsGraphics> Graphics => _graphics ??= _game.Settings.Section(KingdomsGraphicsJson.Default.KingdomsGraphics);

    // The Quality while the player has chosen none (AutomaticQuality), set as the game is built.
    public GraphicsQuality AutomaticQuality { get; set; } = GraphicsQuality.High;

    // The graphics settings the morning draws with: the player's, with the automatic Quality where they chose none.
    public KingdomsGraphics DrawnGraphics => Graphics.Value.Quality is null ? Graphics.Value with { Quality = AutomaticQuality } : Graphics.Value;

    // The settings the command line names for the whole run (--settings).
    public RunSettings RunSettings { get; }

    // What the forest was placed with.
    public QualityLevel PlacedQuality { get; private set; }

    public Handle<Mesh> ModelMesh { get; private set; }

    public bool HasStars => _starsSet;

    private enum Request
    {
        None,
        Play,
        Menu,
    }

    // Play, from the main menu: the next Frame starts the morning. Screens draw while the Frame records, so the scene
    // changes only at the start of this Frame System's own Frame.
    public void RequestPlay() => _request = Request.Play;

    // Main menu, from the pause Screen: the next Frame ends the morning and shows the main menu.
    public void RequestMenu() => _request = Request.Menu;

    // Generates the morning and puts the player there. Closes every Screen. False while a --body run's body is still
    // made, or the renderer isn't ready for it: ask again next Frame.
    private bool TryStart()
    {
        if (IsActive)
        {
            return true;
        }

        if (_bodyOption is { } option)
        {
            _generated ??= AddBody(option);
            if (!_generated.IsThere || !_game.BodyDrawing.IsReady)
            {
                return false;
            }
        }

        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var ground = (ISurface?)_generated?.Coarse() ?? world.Ground;
        _placedOn = world.Ground;
        var renderer = _game.Rendering;
        _menuLight = renderer.Light;
        _menuWind = renderer.Wind;
        var recipe = world.Recipe;
        ReferenceFrames frames;
        if (_generated is { } there)
        {
            (frames, _galaxy, _body) = (there.Body.Place!.Frames, there.Galaxy, there.Body.Frame);
        }
        else
        {
            frames = new ReferenceFrames();
            _system = AddSystem(frames, world, out _galaxy);
            var inertial = frames.Add(FrameKind.BodyInertial, _system, FramePlacement.At(world.Sky.Orbit.PositionAt(world.Start)));
            _body = _home = frames.AddBodyFixed(inertial, world.Sky.Spin);
            _worlds = new OtherWorlds(_game, world, frames, _system, inertial);
            _patterns ??= new WorldPatterns(_game);
            _grounds ??= new MadeGrounds(_game);
        }

        frames.Update(world.Start);
        renderer.Frames = frames;
        _frames = frames;

        var centre = new UniversePosition(_body, default);
        // The default 8 px error, or less in short windows: selection stops refining above the eye once the projection
        // scale falls below about 50 per pixel of error (docs/design/terrain-rendering.md, "Level of detail and pool
        // size"), so keep it at 60 or more.
        var scale = Math.Max(1, renderer.OutputExtent.Y) / 2.0 / Math.Tan(FieldOfView / 2);
        var pixelError = Math.Min(8, scale / 60);
        var options = new TerrainOptions { PoolSlots = 2048, PixelError = pixelError, HighReach = 2, CanChange = SwingSeconds is not null, ChangeSeconds = SwingSeconds ?? 2 };
        (_groundOptions, _fullGround, _evenGround) = (options, null, null);
        var material = GroundOf(QualityLevel.Of(DrawnGraphics));

        // At home nothing of the other worlds is drawn: from there the moon is a disc in the sky.
        _game.BodyDrawing.IsOn = IsOnBody;
        if (IsOnBody)
        {
            // The renderer draws it once the View is there. No clouds: they are made for the ground around the start, and
            // mountains reach into them.
            _game.BodyDrawing.Look = _ => new BodyLook { Terrain = options, Material = material, Air = world.Atmosphere };
        }
        else
        {
            _terrain = renderer.AddTerrain(ground, centre, options);
            _terrain.Material = material;
            _atmosphere = renderer.AddAtmosphere(world.Atmosphere, centre);

            // A summer morning's fair-weather cumulus (docs/research/nature-cumulus.md, "Reference Set").
            _atmosphere.Clouds = recipe.Clouds;
        }

        // Facing where the moon will rise.
        _startDirection = world.Point / world.Point.Length();
        _startHeading = world.StartHeading;
        _swing = _generated is null && SwingSeconds is not null ? new SwingingGround(ground, _startDirection) : null;
        _walker = new GroundCamera(ground, centre, _startDirection, _startHeading) { Pitch = CameraStop.Meadow.Pitch * Degree };
        _eyeHeight = CameraStop.Meadow.Height;
        _walker.Camera.VerticalFieldOfView = FieldOfView;
        _ground = _walker.StandHeight;
        _view = renderer.AddView(_walker.Camera);
        (_wallPlace, _towerPlace) = _hasStructures ? (HomeWall.Sample.On(world.Ground, _startDirection), HomeTower.Sample.On(world.Ground, _startDirection)) : (null, null);
        _guardPlace = _hasGuard ? HomeGuard.On(world.Ground, _towerPlace!) : null;
        ApplyGraphics();
        Effects.Start(_body);
        if (_wallPlace is not null && _towerPlace is not null)
        {
            _structures = new HomeStructures(renderer, _game.Assets.Cache, _game.Generation, _body, QualityLevel.Of(DrawnGraphics).BuildingLevel, _game.Logging.CreateLogger("CaelithasKingdoms.Structures"));
            _structures.Add(_wallPlace);
            _structures.Add(_towerPlace);
            _structures.Hang(_towerPlace, HomeBanner.Sample);
            // Their body goes on standing before the bench while they sit: it holds the place they get up to, however near the fire lies.
            _bench = new BenchSeat(_towerPlace.Bench, world.Ground, (at, _) => _player.HasRoom(at) || (at - _player.Feet.Position).Length() < 0.2);
            _guard = _guardPlace is { } place ? new TowerGuard(_game, _clothes, _body, place, world.Ground) : null;
            if (!_game.ScriptedRun.IsActive)
            {
                Saddle();
            }
        }

        if (!IsOnBody)
        {
            PlaceModel(world);
        }

        var objects = renderer.SkyObjects;
        _menuBrightness = objects.Brightness;
        _homeSun = objects.SunAngularRadius;
        objects.Brightness = new SkyBrightness(recipe.Moonlight, Starlight, GalaxyGlow);
        renderer.Exposure = new Exposure(-4);

        // A worker builds the Galaxy's sky and queries it once from the home star into this Play's own StarQuery; the
        // main thread hands it over. Main menu drops the query without waiting, and a later Play starts its own.
        _starsSet = false;
        var query = new StarQuery(recipe.Galaxy, new UniversePosition(_galaxy, world.Star.Id.Sector, world.Star.Offset));
        _starQuery = query;
        new Thread(query.Run) { IsBackground = true, Name = "Dawn stars", Priority = ThreadPriority.BelowNormal }.Start();

        _now = world.Start.Microseconds;
        _fraction = 0;
        _logRate = Math.Log(DefaultRate);
        _warp = false;
        _velocity = default;
        _turn = default;
        _world = world;
        ApplyWind();
        // The Screens read the devices themselves; the morning's Actions come from the on-foot map while it plays.
        _game.Client.Input.Push(KingdomsActions.OnFoot);
        _game.Ui.Close();
        if (IsOnBody)
        {
            GoTo(_bodyOption is { IsShape: true } ? CameraStop.Orbit : CameraStop.Coast);
        }

        UpdateSky();
        return true;
    }

    // Asks for the --body run's body, in the home's place.
    private GeneratedBody AddBody(BodyOption option)
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var frames = new ReferenceFrames();
        var system = AddSystem(frames, world, out var galaxy);
        _game.Bodies.MoveTo(world.Start);
        return new GeneratedBody(_game, option, new BodyPlace { Frames = frames, Around = system, Orbit = world.Sky.Orbit, Spin = world.Sky.Spin }, world.Sky.Radius, galaxy);
    }

    private static FrameId AddSystem(ReferenceFrames frames, DawnWorld world, out FrameId galaxy)
    {
        galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        return frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(world.Star.Id.Sector, world.Star.Offset, Rotation.Normalize(world.Recipe.SystemTilt)));
    }

    // Loads the model and picks its place.
    private void PlaceModel(DawnWorld world)
    {
        // One model from the Pack on the ground ahead: the avocado, scaled up to stand 1.2 m tall, its round foot a
        // little in the ground so it stands on the slope rather than touching it at one point. It joins the renderer
        // once its mesh is resident (AddModel): scaled up, the fallback cube a checkout without a cooked Pack shows, or
        // any View shows until the mesh streams in, would stand 20 m tall and shade the meadow (#212).
        var spot = world.ModelDirection;
        var height = world.Ground.Sample(spot).Height - ModelSink;
        ModelMesh = _game.Assets.Load<Mesh>("props/avocado/avocado.mesh");
        _modelPosition = new UniversePosition(_body, spot * (world.Ground.Radius + height));
        _modelRotation = Turn(new double3(0, 1, 0), spot);
    }

    // Takes the morning out of the renderer.
    private void Stop()
    {
        if (_world is null)
        {
            return;
        }

        _game.Client.Input.Pop(KingdomsActions.OnFoot);

        var renderer = _game.Rendering;
        renderer.RemoveView(_view!);
        if (_terrain is not null)
        {
            renderer.RemoveTerrain(_terrain);
            renderer.RemoveAtmosphere(_atmosphere!);
        }

        if (_model is not null)
        {
            renderer.RemoveMesh(_model);
        }

        EndRide();
        _player.Leave();
        _figure.Hide();
        IsOnFoot = false;
        _bench = null;
        _forest?.Dispose();
        _structures?.Dispose();
        _guard?.Dispose();
        _guard = null;
        _wood?.Dispose();
        (_forest, _structures, _wood) = (null, null, null);
        renderer.SkyObjects.ClearStars();
        renderer.SkyObjects.Moon = null;
        renderer.SkyObjects.Brightness = _menuBrightness;
        renderer.SkyObjects.SunAngularRadius = _homeSun;
        renderer.AutoExposure = null;
        renderer.Exposure = Exposure.Daylight;
        renderer.Light = _menuLight;
        (renderer.Wind, renderer.Air) = (_menuWind, null);
        _weather = null;
        renderer.Frames = null;
        _worlds?.Clear();
        (_worlds, _away, _trip, _tour, _descent, IsHeld) = (null, null, null, null, null, false);
        _cuts.Clear();
        _game.Ui.Curtain = 0;
        (_world, _frames, _walker, _view, _terrain, _atmosphere, _model, _starQuery, _rested) = (null, null, null, null, null, null, null, null, null);
    }

    public void Frame(in FrameContext frame)
    {
        var request = _request;
        _request = Request.None;
        if (request == Request.Play)
        {
            _request = TryStart() ? Request.None : Request.Play;
        }
        else if (request == Request.Menu)
        {
            Stop();
            _game.Ui.Close();
            _game.Ui.Show(Menu!);
        }

        // In menus and while paused the Generation pool takes every core but the owners' (docs/design/progressive-content.md).
        if (_world is null)
        {
            _game.Generation.Boosted = true;
            return;
        }

        var ui = _game.Ui;
        var input = frame.Input;
        var seconds = Math.Min(frame.Delta.TotalSeconds, MaxFrameTime);
        var playing = ui.Current is null;
        _gustSeconds += seconds;
        if (input.Pressed(KingdomsActions.Pause))
        {
            // Escape and Start are also the kit's Back: from Settings they return here, and only on the pause Screen
            // itself does the press resume.
            if (playing)
            {
                ui.Show(_pause);
                playing = false;
            }
            else if (ReferenceEquals(ui.Current, _pause))
            {
                ui.Close();
                playing = true;
            }
        }

        _tour = _tour?.Advance(this, frame.Delta.TotalSeconds);
        _worlds?.Want(_away, Going);

        // The planets of the menu get their landing places at once, so that they are ready when the player says go.
        _worlds?.FindLandings();
        var isRicher = _patterns?.Arrive() == true;
        isRicher |= _grounds?.Arrive() == true;
        if (isRicher && _away is { } waiting && Terrain is { } onIt)
        {
            onIt.Material = MaterialOf(waiting, QualityLevel.Of(DrawnGraphics));
        }

        if (_cuts.Wish is { World.Failure: { } failure } failed)
        {
            _cuts.Forget();
            if (failed.IsRun)
            {
                throw new InvalidOperationException(failure);
            }

            DawnFeature.LogFailed(_game.Logging.CreateLogger("CaelithasKingdoms.Dawn"), failure);
        }

        var (wasOpen, wasDown) = (_cuts.IsOpen, _cuts.IsDown);
        _cuts.Advance(frame.Delta.TotalSeconds, IsShown);
        ui.Curtain = _cuts.Black;
        if (wasOpen && !_cuts.IsOpen && !playing)
        {
            // The player leaves: a Screen would stay over the black.
            ui.Close();
        }

        if (wasDown != _cuts.IsDown)
        {
            SetExposure();
        }

        // Any Screen over the morning (the pause Screen, Settings) pauses it: the pool takes every core but the owners'.
        _game.Generation.Boosted = !playing;

        // Under a Screen too: the ground goes on changing there, and the eye must stay over it.
        FollowGround();
        ChangeGround();
        if (playing && !_game.ScriptedRun.IsActive)
        {
            // Never in a run: it would take the mouse of whoever works at the machine. A Screen and Alt+Tab let go of it by themselves.
            _game.Rendering.MainWindow.IsMouseHeld = true;
        }

        if (playing)
        {
            if (input.Pressed(KingdomsActions.TimeWarp))
            {
                _warp = !_warp;
            }

            if (_descent is { } descent)
            {
                // Not behind the black: the player sees all of the way.
                if (!_cuts.IsDown)
                {
                    Descend(ref descent, frame.Delta.TotalSeconds);
                    _descent = descent.Part < 1 ? descent : null;
                }
            }
            else if (!IsWalkHeld)
            {
                IsOnFoot = WalkOnFoot(input, seconds);
                if (!IsOnFoot)
                {
                    LookByMouse(input.Value(KingdomsActions.MouseLook));
                    Walk(input.Value(KingdomsActions.Move), input.Held(KingdomsActions.Sprint), input.Value(KingdomsActions.Look), seconds);
                }
            }

            Advance(seconds);
            ShowFigure(seconds);
        }

        UpdateSky();
        AddModel();
        _structures?.Frame(playing ? frame.Delta.TotalSeconds : 0, _walker?.Camera.Position.Offset ?? default);
        _guard?.Frame(_walker?.Camera.Position.Offset ?? default, QualityLevel.Of(DrawnGraphics).PersonLevel, playing ? frame.Delta.TotalSeconds : 0);
        _wood?.Frame();
        if (PressesGrass && IsAtHome)
        {
            PressGrass(playing && !IsWalkHeld);
            CarryTorch();
        }

        if (!ReferenceEquals(_dustOf, _away))
        {
            _dustOf = _away;
            Effects.Arrive(_away, _away is { } there && _groundOptions is not null ? WorldGrounds.Of(there.Kind, GroundOf(QualityLevel.Of(DrawnGraphics))) : null);
        }

        if (Effects.IsShowing)
        {
            Effects.Show(frame.Delta.TotalSeconds, _walker!.Surface, GroundAhead(Effects.Ahead), _walker!.Direction);
        }

        _worlds?.Watch(_cuts.IsOpen ? _away : null, _cuts.Moving, hasLanded: _descent is null && _eyeHeight < 10, isExact: IsShown && IsGroundExact());
        Forest?.Frame(_walker!.Direction);
        if (_trip is { } trip)
        {
            _trip = Watch(trip, frame.Delta.TotalSeconds);
        }
    }

    // Applies the graphics settings to the morning: the Shading Preset to its View, the post passes and the exposure, the
    // Graphics Quality to the rendering settings and, when it changed or placeForest asks, to the forest, which is placed
    // again.
    public void ApplyGraphics(bool placeForest = false)
    {
        var graphics = DrawnGraphics;
        var renderer = _game.Rendering;
        var preset = graphics.Shading == Shading.Anime ? ShadingPreset.Anime : ShadingPreset.Photoreal;
        renderer.PostEffects = preset.PostEffects;
        var quality = QualityLevel.Of(graphics);
        _game.RunLog.SetFact("Graphics Quality", $"{graphics.Quality}, {graphics.Shading}");
        var settings = RunSettings.Over(quality.Apply(renderer.Settings));
        if (settings != renderer.Settings)
        {
            renderer.Settings = settings;
        }

        if (_view is null)
        {
            return;
        }

        _view!.ShadingPreset = preset;
        _structures?.FinestLevel = quality.BuildingLevel;
        SetExposure();
        if (!IsAtHome)
        {
            // Another world's ground hides its textures' repeat by the Quality's own way.
            if (_away is { } away && Terrain is { } ground)
            {
                ground.Material = MaterialOf(away, quality);
                _game.BodyDrawing.Scatter = StonesOf(away, quality);
            }

            return;
        }

        if (_forest is null || placeForest || !PlacedQuality.PlacesSameForest(quality))
        {
            _forest?.Dispose();
            var centre = new UniversePosition(_home, default);
            _forest = new Forest(
                renderer, _game.Assets.Cache, _game.Generation, _placedOn!, centre, ForestRecipe.Sample, quality, FieldOfView, _game.Time,
                _game.Logging.CreateLogger("CaelithasKingdoms.Forest"), _wallPlace is null || _towerPlace is null ? [] : [.. _wallPlace.Strips, .. _towerPlace.Strips, .. _guardPlace?.Strips ?? []]);
            PlacedQuality = quality;
            // The far forest starts where this Quality's trees end.
            _terrain?.Material = GroundOf(quality) with { FarField = FarField(quality) };
        }
    }

    // The ground with its layers. A Quality without hexagons takes the even copies, whose repeat draws no grid (assets/cook.settings.json); mud's relief
    // draws none. Each is loaded with the first Quality that asks. Until it is there in full the ground wears what it wore (ChangeGround), as ground
    // without its textures is one plain colour.
    private TerrainMaterial GroundOf(in QualityLevel quality)
    {
        var (wanted, other) = quality.HexTiling ? (_fullGround ??= Layered(isEven: false), _evenGround) : (_evenGround ??= Layered(isEven: true), _fullGround);
        _groundComes = other is not null && !IsThere(wanted);
        return _groundComes ? other! : wanted;

        TerrainMaterial Layered(bool isEven) => new()
        {
            Shore = Layer(Soil, isEven),
            Flat = Layer(StonyGrass, isEven, hasEvenRelief: isEven),
            Steep = Layer(Rock, isEven, hasEvenRelief: isEven),

            // The meadow grass's colour seen from far, the Grass Field's meadow kind (grass.slang's KindColors): the
            // ground under and past the blades, and to the horizon past the Grass Fields (N6c).
            Sward = Meadow,
        };
    }

    // After a change of Quality while playing: the ground takes its new layers once they are there. Nothing that is drawn asks for them until then.
    private void ChangeGround()
    {
        if (!_groundComes)
        {
            return;
        }

        var quality = QualityLevel.Of(DrawnGraphics);
        var coming = quality.HexTiling ? _fullGround! : _evenGround!;
        foreach (var layer in (ReadOnlySpan<TerrainLayer>)[coming.Shore, coming.Flat, coming.Steep])
        {
            Want(layer.Colour);
            Want(layer.Normal);
        }

        if (!IsThere(coming))
        {
            return;
        }

        if (IsAtHome)
        {
            _terrain?.Material = GroundOf(quality) with { FarField = FarField(quality) };
        }
        else if (_away is { } away && Terrain is { } ground)
        {
            ground.Material = MaterialOf(away, quality);
        }

        _groundComes = false;

        void Want(Handle<Texture> texture)
        {
            if (texture.IsReady)
            {
                _game.Rendering.Streaming.Want(texture.Value, float.MaxValue);
            }
        }
    }

    private static bool IsThere(TerrainMaterial material)
    {
        foreach (var layer in (ReadOnlySpan<TerrainLayer>)[material.Shore, material.Flat, material.Steep])
        {
            if (!Settled(layer.Colour) || !Settled(layer.Normal))
            {
                return false;
            }
        }

        return true;
    }

    // Another world's ground. Nothing grows there that would hide its textures' repeat, so they are read through hexagons where the Quality
    // does, and patches vary all of it from where the home's begin. Without hexagons the patches begin near by, in place of what repeats:
    // smaller ones, so that a hillside never lies in a single one, and nearest on ground of one colour, whose repeat shows most.
    private TerrainMaterial MaterialOf(OtherWorld world, in QualityLevel quality)
    {
        var far = new TerrainFarField { Seed = ForestRecipe.Sample.Seed.Derive("far-field"), VariesBareGround = true };
        if (world.Kind != WorldKind.Green)
        {
            // Around each class's own colour, a meadow a little warmer where it is bright, as dust is.
            far = far with { Dry = new float3(0.545f, 0.53f, 0.515f), Wet = new float3(0.46f, 0.47f, 0.485f), Brightness = 0.22f };
            far = quality.HexTiling ? far with { Brightness = PlanetTag.Of(world.Planet)?.Patches ?? far.Brightness } : far with { PatchesFrom = 14, PatchSize = 90 };
        }
        else if (!quality.HexTiling)
        {
            // Between dry and wet by less than half as much as the home's.
            far = far with { PatchesFrom = 40, PatchSize = 70, Dry = new float3(0.1514f, 0.1785f, 0.0504f), Wet = new float3(0.1141f, 0.1794f, 0.0437f), Brightness = 0.2f };
        }

        _grounds!.Want(world.Body.Recipe, world.Kind, fine: quality.HexTiling);
        var ground = GroundOf(quality);
        return ground with { Classes = _patterns!.On(_grounds.On(WorldGrounds.Of(world.Kind, ground))), FarField = far, HexTiled = true };
    }

    // Another world's stones (WorldStones). The same list while neither world nor Quality changes, as another is placed anew.
    private ImmutableArray<BodyScatter> StonesOf(OtherWorld world, in QualityLevel quality)
    {
        if (_stonesFor != (world, quality.Stones))
        {
            var stones = WorldStones.On(world.Kind, world.Body.Recipe.Seed);
            var (reach, smallest, end) = quality.Stones;
            _stones = reach > 0 ? [.. stones.SelectMany(recipe => StoneScatter.Of(recipe, end, reach, smallest))] : [];
            _stonesFor = (world, quality.Stones);

            // Other stones stand in the way too.
            _player.Leave();
        }

        return _stones;
    }

    // How the exposure follows the light where the player is.
    private void SetExposure()
    {
        _game.Rendering.AutoExposure = AutoExposure.Landscape with
        {
            MinEv100 = -4,

            // Other worlds may be all snow or pale rock, and nearer to their sun: as much more as it is brighter.
            MaxEv100 = _away is { } away ? 16 + Math.Max(0, Math.Log2(_worlds!.SunAt(away.Body).Lux / EarthLux)) : 15,

            // Without air shadows are black, and counted in they would turn a grey moon white in low light: the brighter half counts.
            LowPercentile = _away is { Kind: WorldKind.Airless } ? 0.5 : AutoExposure.Landscape.LowPercentile,

            // Behind the curtain it goes where it belongs at once.
            LightAdaptationSpeed = _cuts.IsDown ? 1_000 : AutoExposure.Landscape.LightAdaptationSpeed,
            DarkAdaptationSpeed = _cuts.IsDown ? 1_000 : AutoExposure.Landscape.DarkAdaptationSpeed,

            // Who looks away from a fire sees the night again after some 4 s.
            DarkAdaptationTopSpeed = _cuts.IsDown ? null : 3,
            CompensationCurve = DrawnGraphics.Shading == Shading.Anime ? AnimeExposure : AutoExposure.Landscape.CompensationCurve,
            LowSunCurve = DrawnGraphics.Shading == Shading.Anime ? AnimeLowSunExposure : AutoExposure.Landscape.LowSunCurve,
        };
    }

    // Whether the ground around the player's feet is exact, and drawn so. Ground that can't be made isn't.
    private bool IsGroundExact() =>
        _game.BodyDrawing is { IsSettled: true, Body.Ground: { } ground } && new GroundAhead(_walker!.Direction * ground.Radius).StateIn(ground) == GroundState.Exact;

    // Whether the place after a cut can be shown: its ground is streamed in and whole.
    private bool IsShown => Terrain is { Stats: { Requested: 0, Integrated: 0, Drawn: > 0 }, IsChanging: false };

    // The meadow and the forest past the drawn grass and trees: the forest by the trees' own Scatter masks (ForestRecipe).
    private static TerrainFarField FarField(in QualityLevel quality) => new()
    {
        Seed = ForestRecipe.Sample.Seed.Derive("far-field"),
        Forest = new TerrainForest
        {
            MinAltitude = ForestRecipe.Sample.TreeLine,
            MaxAltitude = ForestRecipe.Sample.TreeTop,
            MaxSlope = ForestRecipe.TreeMaxSlope * Degree,
            Reach = quality.Reach,
        },
    };

    /// <summary>How fast the Ground Camera turns right on its own, in degrees a second, as a held look would: for clips that pan slowly (<c>--turn</c>), whatever the reduced-motion setting; 0, the default, for none.</summary>
    public double TurnDegrees { get; set; }

    /// <summary>
    /// The wind's speed in m/s, in place of <see cref="DawnRecipe.WindSpeed"/> and of all weather: 0 for still air, null for the
    /// recipe's and the weather's. Applies at once while the morning runs, else when it starts.
    /// </summary>
    public double? WindSpeed
    {
        get => _windSpeed;
        set
        {
            _windSpeed = value;
            if (IsActive)
            {
                ApplyWind();
            }
        }
    }

    // The morning's wind: the recipe's, or a run's speed in its place (0: still air), blowing along the ground at the
    // start point, in the body's frame, so it keeps its direction however the player turns.
    internal static Wind MorningWind(DawnRecipe recipe, double3 point, FrameId body, double? speed)
    {
        var chosen = speed ?? recipe.WindSpeed;
        return chosen > 0
            ? new Wind(body, Horizontal(point, 0, recipe.WindAzimuthDegrees * Degree), (float)chosen, (float)recipe.WindGusts)
            : Wind.Still;
    }

    // The renderer's wind follows in UpdateSky, still under the player's reduced motion.
    private void ApplyWind()
    {
        _wind = MorningWind(_world!.Recipe, _world.Point, IsOnBody ? _body : _home, _windSpeed);
        var blows = _wind.Speed > 0;
        var gusts = BodyWeather.GustSeedOf(_generated?.Body.Recipe.Seed ?? _world.Recipe.WeatherSeed);
        _air = blows ? new SteadyWind(_world.Atmosphere) { Mean = _wind.Direction * (_wind.Speed / _wind.Direction.Length()), Seed = gusts } : null;
        SetWind();
    }

    // Whether the weather is there, or none is on its way.
    public bool IsWeatherMade => _weather?.IsDone ?? true;

    // Has the body's weather made: the home's over a small map of its own, a --body run's over its Body Map once that has its rain.
    private void MakeWeather()
    {
        if (_weather is not null || _windSpeed is not null || _world is not { Recipe.Weather: { } recipe } world)
        {
            return;
        }

        if (_generated is null)
        {
            _weather = new WeatherOnItsWay(world.MakeWeather);
        }
        else if (_generated.Body.Bake is { Coarse: { } map } bake)
        {
            // Its coasts and slopes are those that the player sees.
            var own = new WeatherRecipe();
            var weather = recipe with { AroundStar = BodyOrbit.AroundStar(world.System, world.System.Home), Spin = world.Sky.Spin, Breezes = own.Breezes, SlopeWinds = own.SlopeWinds, Thermals = own.Thermals };
            _weather = new WeatherOnItsWay(() => new BodyWeather(map, bake.Recipe, weather));
        }
    }

    // The weather's wind for all that has one for the whole picture, such as the trees. They gust by the recipe's share where no front adds any.
    internal static Wind WeatherWind(DawnRecipe recipe, BodyWeather weather, double3 direction, FrameId body, UniverseTime now)
    {
        var here = weather.At(direction, height: 0, now);
        return new Wind(body, here.Wind, (float)here.Wind.Length(), (float)Math.Min(1, recipe.WindGusts * here.Gusts / BodyWeather.PlainGusts));
    }

    // Swaying foliage fills the screen: reduced motion stills it, as it stills the stars.
    private void SetWind()
    {
        MakeWeather();
        var renderer = _game.Rendering;
        var gusts = new UniverseTime((long)(_gustSeconds * UniverseTime.MicrosecondsPerSecond));
        var now = Now;
        var weather = _windSpeed is null ? _weather?.Weather : null;
        if (weather is not null)
        {
            // At once after a jump in time, as at a stop of a run, else slowly.
            var goal = WeatherWind(_world!.Recipe, weather, _walker!.Direction, _wind.Frame, now);
            _wind = Math.Abs(now - _windNow) > 2 * Minute ? goal : _wind.Towards(goal, _gustSeconds - _windSeconds);
        }

        (_windSeconds, _windNow) = (_gustSeconds, now);
        renderer.Wind = _game.Ui.ReducedMotion ? Wind.Still : _wind;

        // A wind that is the same all day has its gusts at real pace. The weather's are asked for at the ordinary pace while the day is warped too, or there would be none
        // from 60 times on and the grass would stand bent and still. What carries them then is the wind of now and no longer that of their minute's middle, so they drift
        // a little faster or slower while the wind turns.
        renderer.Air = _game.Ui.ReducedMotion ? null
            : weather is not null ? new AirField(_wind.Frame, weather, new WindTime(now, gusts, Math.Min(Rate, DefaultRate)))
            : _air is not null ? new AirField(_wind.Frame, _air, WindTime.AtRealPace(gusts))
            : null;
    }

    // Turns the player to face an azimuth in degrees, clockwise from north, and to look that many degrees above the horizon if set.
    public void Face(double azimuth, double? pitch = null)
    {
        var walker = _walker!;
        var up = walker.Direction;
        var east = Normalize(new double3(-up.Y, up.X, 0));
        var north = Cross(up, east);
        var heading = walker.Heading;
        var now = Math.Atan2(double3.Dot(heading, east), double3.Dot(heading, north));
        walker.Turn(now - (azimuth * Degree));
        walker.Pitch = pitch * Degree ?? walker.Pitch;
        _turn = default;
    }

    // Puts the player at a camera stop at once: back to the start's place and heading, turned and moved as the stop
    // says, at rest, with Universe Time at the stop's minutes after sunrise and no warp. The camera cuts, so TAA's
    // history starts again; a --settle after it waits for what streams in around the new place. Allocates a Ground
    // Camera: a Scripted Run step's, never a measured Frame's.
    public void GoTo(in CameraStop stop)
    {
        if (!IsOnBody && !(_away is null ? stop.Is.Home : stop.Is.World))
        {
            throw new InvalidOperationException(_away is null ? $"The stop {stop.Name} needs another world: --world and --go first." : $"On another world there are the stops land, orbit, globe and at, not {stop.Name}: --home first.");
        }

        var (direction, heading) = _away is not null && stop.Name == "at" ? BodyPlaces.At(stop)
            : _away is { Landing: { } landing } ? (landing.Place, landing.Heading)
            : _generated is { } body ? body.Find(stop, _startDirection)
            : (_startDirection, _startHeading);
        if (_generated is not null)
        {
            var (east, north) = (double3.Dot(heading, Normalize(new double3(-direction.Y, direction.X, 0))), heading.Z / Math.Sqrt(1 - (direction.Z * direction.Z)));
            _game.RunLog.SetFact($"Stop {stop.Name}", string.Create(CultureInfo.InvariantCulture, $"at:{Math.Asin(direction.Z) / Degree:F6},{Math.Atan2(direction.Y, direction.X) / Degree:F6},{Math.Atan2(east, north) / Degree:F1}"));
        }

        var walker = new GroundCamera(_walker!.Surface, _walker.Centre, direction, heading) { Pitch = stop.Pitch * Degree };
        _eyeHeight = HeightOf(stop);
        walker.Camera.VerticalFieldOfView = FieldOfView;
        _walker = walker;
        _view!.Camera = walker.Camera;
        _view.Cut();
        if (!IsAtHome)
        {
            Move(0);
        }
        else
        {
            if (stop.Azimuth is { } azimuth)
            {
                Face(azimuth);
            }

            Move(stop.Metres);
            if (stop.Look is { } look)
            {
                Face(look);
            }
        }

        (_velocity, _turn, _warp, _fraction, _logRate) = (default, default, false, 0, Math.Log(DefaultRate));

        // On another world Universe Time goes on: the home's does too.
        if (_away is null)
        {
            _now = Sunrise(direction).Microseconds + (stop.Minutes * Minute);
        }
        else if (stop.Name == "at")
        {
            // But a place a run names has its hour as well.
            _now += (MinutesToSunrise(_away.Body, direction) + stop.Minutes) * Minute;
        }

        UpdateSky();
    }

    // From a small world the same height would show nothing but sky around a ball.
    private double HeightOf(in CameraStop stop) => _away is { Body.Recipe.Radius: var radius }
        ? Math.Min(stop.Height, stop.Name == "globe" ? 1.1 * radius : 0.3 * radius)
        : stop.Height;

    // The morning's sunrise; on a generated body, whose stops lie anywhere, the first one there after the morning's start.
    private UniverseTime Sunrise(double3 direction)
    {
        var world = _world!;
        if (!IsOnBody)
        {
            return world.Plan.Sunrise;
        }

        return world.Sky.TryFindRise(SkyBody.Sun, direction * world.Sky.Radius, world.Start, 48 * 60 * Minute, out var rise)
            ? rise
            : throw new InvalidOperationException("The sun doesn't rise at this stop within two days.");
    }

    // Until the sun next rises over a place of another world.
    private int MinutesToSunrise(Body body, double3 direction)
    {
        const int Most = 60 * 24 * 40;
        var wasUp = true;
        for (var minute = 0; minute < Most; minute++)
        {
            var isUp = double3.Dot(_worlds!.SunFrom(body, 60.0 * minute), direction) > 0;
            if (isUp && !wasUp)
            {
                return minute;
            }

            wasUp = isUp;
        }

        throw new InvalidOperationException("The sun doesn't rise at this stop within forty days.");
    }

    // Asks for another world of the home's Star System (--world), which is made from now on while the player walks on.
    public void Ask(WorldChoice choice)
    {
        if (_worlds is null)
        {
            throw new InvalidOperationException("--world needs the home: run it without --body.");
        }

        var world = _worlds.Ask(choice, _away, _cuts.Wish?.World);
        DawnFeature.LogAsked(_game.Logging.CreateLogger("CaelithasKingdoms.Dawn"), world.Name, world.Body.Bake!.State);
    }

    // The same for a planet of the player's menu. Whoever picks another no longer waits for the one they wanted to go to: it may not
    // even be in the menu's list any more.
    public OtherWorld Ask(BodyChoice planet)
    {
        if (Going is { } going && going.Planet != planet)
        {
            Stay();
        }

        var world = _worlds!.Ask(planet, _away, Going);
        DawnFeature.LogAsked(_game.Logging.CreateLogger("CaelithasKingdoms.Dawn"), world.Name, world.Body.Bake!.State);
        return world;
    }

    // How far it is. Allocates nothing.
    public BodyTrip TripTo(BodyChoice planet)
    {
        if (_worlds?.Find(planet) is not { Body.Bake: { } bake } world)
        {
            return default;
        }

        var state = world.Failure is not null ? BodyTripState.Failed
            : world == Going ? BodyTripState.Leaving
            : world == _away ? BodyTripState.Here
            : world.Landing is not null && OtherWorlds.IsLaidOut(world) && _game.BodyDrawing.IsReady ? BodyTripState.Ready
            : BodyTripState.Making;
        return state == BodyTripState.Making ? new BodyTrip(state, bake.StagesDone, bake.Stages) : new BodyTrip(state);
    }

    // Goes to a planet of the menu, and down to its ground.
    public void Go(BodyChoice planet)
    {
        var world = Ask(planet);
        Want(new Wish(WishKind.World, world), isThere: world == _away);
    }

    // Calls off what the player wanted.
    public void Stay() => _cuts.Forget();

    // Goes to the world asked for last, as soon as it is ready: a cut to its orbit, over where the player will land.
    public void Go()
    {
        var world = _worlds?.Last ?? throw new InvalidOperationException("--go needs a world: --world 5 first.");
        Want(new Wish(WishKind.World, world, IsRun: true), isThere: world == _away);
    }

    // A wish to be where the player is calls off what they wanted before. While a cut is on its way it is kept all the same, as that
    // may take them elsewhere first.
    private void Want(Wish wish, bool isThere)
    {
        if (isThere && _cuts.IsOpen)
        {
            _cuts.Forget();
        }
        else
        {
            _cuts.Want(wish);
        }
    }

    // Whether a cut may close what shows. Not Settings or what is opened from there: the player would lose what they are at, and
    // their settings are saved only once they are back on the pause Screen.
    internal static bool MayLeave(IScreen? shown) => shown is null or PauseScreen or BodyScreen;

    // Whether a wish can be carried out now.
    private bool CanCut(Wish wish) => MayLeave(_game.Ui.Current) && CanDo(wish);

    private bool CanDo(Wish wish) => wish is not { Kind: WishKind.World, World: { } world } || (_worlds!.TryLand(world, out _) && _game.BodyDrawing.IsReady);

    // The cut itself, in the dark.
    private void Cut(Wish wish)
    {
        switch (wish)
        {
            case { Kind: WishKind.World, World: { } world } when world != _away && _worlds!.TryLand(world, out var landing):
                Arrive(world, landing.Value);
                if (!wish.IsRun)
                {
                    Descend(DescentSeconds);
                }

                break;
            case { Kind: WishKind.Home } when _away is not null:
                ComeHome();
                break;
            case { Kind: WishKind.Land } when _away is not null:
                (_descent, IsHeld) = (null, false);
                GoTo(CameraStop.Land);
                break;
        }
    }

    // The cut there. What the home has stays as it is, hidden, so that the way back is one too.
    private void Arrive(OtherWorld world, in Lookout landing)
    {
        if (_descent is not null)
        {
            // The way down ends here, and whoever comes home stands on the ground again.
            (_descent, IsHeld, _eyeHeight) = (null, false, CameraStop.EyeHeight);
            _walker!.Pitch = CameraStop.Coast.Pitch * Degree;
        }

        if (_away is null)
        {
            _athome = MarkWalk();
        }

        StartTrip($"world {world.Name}");
        var renderer = _game.Rendering;
        (_away, _body) = (world, world.Body.Frame);
        _terrain!.Visible = false;
        _structures?.Visible = false;
        _guard?.Visible = false;
        _wood?.Dispose();
        _wood = null;
        if (_model is not null)
        {
            // It joins again on the way back (AddModel).
            renderer.RemoveMesh(_model);
            _model = null;
        }

        // Asked for when the body begins to be drawn, maybe after the Quality changed, so the material is worked out only then.
        var lux = _worlds!.SunAt(world.Body).Lux;
        _game.BodyDrawing.Look = body => BodyLook.Of(body) with { Terrain = _groundOptions!, Material = MaterialOf(world, QualityLevel.Of(DrawnGraphics)), Scatter = StonesOf(world, QualityLevel.Of(DrawnGraphics)), SunIlluminance = lux };
        _game.BodyDrawing.IsOn = true;
        _walker = new GroundCamera(world.Coarse!, new UniversePosition(_body, default), landing.Place, landing.Heading);
        ApplyGraphics();
        DawnFeature.LogArrived(_game.Logging.CreateLogger("CaelithasKingdoms.Dawn"), world.Name);
        GoTo(CameraStop.Orbit);
    }


    // Starts a tour and goes on, so that a --record or --measure after it takes it in.
    public void Start(Tour tour) => _tour = tour;

    // What a trip costs, for the log: its slowest Frame in the first second, the GPU's memory before and after, and how long
    // until all of the place is there. The Frame that makes the change is counted by the next one's delta.
    private void StartTrip(string to) => _trip = new Trip(to, 0, 0, _game.Rendering.Gpu.MemoryBudget().UsedBytes);

    private Trip? Watch(in Trip trip, double delta)
    {
        const double Longest = 60;
        var next = trip with { Seconds = trip.Seconds + delta, Slowest = trip.Seconds < 1 ? Math.Max(trip.Slowest, delta) : trip.Slowest };
        if (next.Seconds < 1 || (!IsStreamedIn && next.Seconds < Longest))
        {
            return next;
        }

        DawnFeature.LogTrip(
            _game.Logging.CreateLogger("CaelithasKingdoms.Dawn"), next.To, next.Slowest * 1000, next.Seconds, next.Memory >> 20, _game.Rendering.Gpu.MemoryBudget().UsedBytes >> 20, _game.Rendering.Gpu.MemoryBudget().BudgetBytes >> 20);
        return null;
    }

    private readonly record struct Trip(string To, double Seconds, double Slowest, ulong Memory);

    // Back to where the player stood at home. Universe Time has gone on.
    public void GoHome()
    {
        Want(new Wish(WishKind.Home), isThere: _away is null);
    }

    // To the ground of the world the player is on, at once.
    public void Land()
    {
        if (_away is null)
        {
            throw new InvalidOperationException("There is nowhere to land: --world and --go first.");
        }

        _cuts.Want(new Wish(WishKind.Land));
    }

    private void ComeHome()
    {
        StartTrip("home");
        _game.Rendering.SkyObjects.SunAngularRadius = _homeSun;
        (_away, _descent) = (null, null);
        _body = _home;
        _game.BodyDrawing.IsOn = false;
        _terrain!.Visible = true;
        _structures?.Visible = true;
        _guard?.Visible = true;
        _wood?.Dispose();
        _wood = null;
        IsHeld = false;
        var (now, fraction) = (_now, _fraction);
        _walker = new GroundCamera(_terrain.Surface, new UniversePosition(_home, default), _athome.Direction, _athome.Heading);
        ReturnTo(_athome with { Velocity = default, Turn = default, Now = now, Fraction = fraction });
        ApplyGraphics();
    }

    // Where the player stands, faces and is going, and Universe Time: what a measurement returns to before each segment.
    public WalkMark MarkWalk()
    {
        var walker = _walker!;
        return new WalkMark(walker.Direction, walker.Heading, walker.Pitch, _velocity, _turn, _ground - walker.StandHeight, _eyeHeight, _now, _fraction, _logRate, _warp);
    }

    // Puts the player and Universe Time back where MarkWalk found them, with the same pace, so a walk from here repeats
    // that one's path, sun and sky. The camera cuts, so TAA's history starts again. Allocates a Ground Camera: call it
    // between measured windows, never inside one.
    public void ReturnTo(in WalkMark mark)
    {
        var walker = new GroundCamera(_walker!.Surface, _walker.Centre, mark.Direction, mark.Heading) { Pitch = mark.Pitch };
        walker.Camera.VerticalFieldOfView = FieldOfView;
        _walker = walker;
        _view!.Camera = walker.Camera;
        _view.Cut();
        (_velocity, _turn, _ground, _eyeHeight, _now, _fraction, _logRate, _warp) = (mark.Velocity, mark.Turn, walker.StandHeight + mark.Lag, mark.EyeHeight, mark.Now, mark.Fraction, mark.LogRate, mark.Warp);
        walker.EyeHeight = Math.Max(0.5, _eyeHeight + _ground - walker.StandHeight);
        UpdateSky();
    }

    // Moves the player metres ahead along the ground at once, the eye at its height over the new ground, or higher by up.
    public void Move(double metres, double up = 0)
    {
        var walker = _walker!;
        _eyeHeight += up;
        walker.Walk(metres, 0);
        _ground = walker.StandHeight;
        walker.EyeHeight = _eyeHeight;
    }

    // Starts the way down from the orbit stop to the coast stop, or from as high over a place down to it, seconds long at any Frame rate, with Universe Time
    // held.
    public void Descend(double seconds, CameraStop? place = null)
    {
        GoTo(place is { } stop ? stop with { Height = CameraStop.Orbit.Height, Pitch = CameraStop.Orbit.Pitch } : CameraStop.Orbit);
        IsHeld = true;
        _descent = new Descent(seconds, place);
    }

    // One Frame of it: the height falls by the same share each second, and the view tips up to the coast stop's, or the place's, over the
    // last 2 km.
    private void Descend(ref Descent descent, double delta)
    {
        const double TipHeight = CameraStop.LowestPlaceToTip;
        var (from, to) = (CameraStop.Orbit with { Height = descent.Place is null ? HeightOf(CameraStop.Orbit) : CameraStop.Orbit.Height }, descent.Place ?? CameraStop.Coast);
        descent = descent with
        {
            Elapsed = descent.Elapsed + delta,
            Frames = descent.Frames + 1,
            Longest = Math.Max(descent.Longest, delta),
            Waiting = descent.Waiting + (Terrain is { Stats.Requested: > 0 } ? 1 : 0),
        };
        _eyeHeight = from.Height * Math.Pow(to.Height / from.Height, descent.Part);
        var tip = Math.Clamp(Math.Log(_eyeHeight / TipHeight) / Math.Log(to.Height / TipHeight), 0, 1);
        tip = tip * tip * (3 - (2 * tip));
        if (IsAtHome && descent.Place is null)
        {
            // A body's stops face where its places do, both the same way.
            Face(double.Lerp(from.Look!.Value, to.Look!.Value, tip));
        }

        _walker!.Pitch = double.Lerp(from.Pitch, to.Pitch, tip) * Degree;
        Move(0);
        if (descent.Part >= 1)
        {
            IsHeld = false;
            DawnFeature.LogDescent(_game.Logging.CreateLogger("CaelithasKingdoms.Dawn"), descent.Elapsed, descent.Frames, descent.Longest * 1000, descent.Waiting);
        }
    }

    public void Dispose()
    {
        EndRide();
        _horses?.Dispose();
        _player.Dispose();
        _figure.Dispose();
        _forest?.Dispose();
        _structures?.Dispose();
        _guard?.Dispose();
        _guard = null;
        _wood?.Dispose();
        _patterns?.Dispose();
        _grounds?.Dispose();
        _clothes.Dispose();
        (_forest, _structures, _wood) = (null, null, null);
    }

    // Universe Time goes on by so many seconds at once, held or not.
    public void JumpAhead(long seconds) => _now += seconds * UniverseTime.MicrosecondsPerSecond;

    // Universe Time, eased in log-rate towards its target over a second, and paused under a Screen or a held run.
    private void Advance(double seconds)
    {
        // A measurement's settle holds the rate too, so every window starts at the mark's.
        if (IsWalkHeld)
        {
            return;
        }

        var target = !_warp ? DefaultRate
            : _away is not null ? WarpRate
            : _world!.Sky.At(SkyBody.Sun, IsOnBody ? _walker!.Direction * _world.Sky.Radius : _world.Point, Now).Altitude > TwilightAltitude ? TwilightWarpRate
            : WarpRate;
        var step = Math.Log(WarpRate / DefaultRate) * seconds;
        _logRate += Math.Clamp(Math.Log(target) - _logRate, -step, step);
        if (IsHeld || IsTimeHeld)
        {
            return;
        }

        _fraction += seconds * Rate * UniverseTime.MicrosecondsPerSecond;
        var whole = Math.Floor(_fraction);
        _now += (long)whole;
        _fraction -= whole;
    }

    // Ground that changes takes the eye along, every Frame of a fade, so the feet neither sink in nor float.
    private void FollowGround()
    {
        var walker = _walker!;
        if (Terrain is not { } terrain)
        {
            return;
        }

        if (IsAtHome && _swing is { } swing && !IsHeld)
        {
            // Not while a run settles, which holds Universe Time and waits for the ground to rest.
            swing.Frame(terrain);
        }

        if (!terrain.IsChanging && ReferenceEquals(walker.Surface, terrain.Surface))
        {
            return;
        }

        var stood = walker.StandHeight;
        walker.Surface = terrain.Surface;
        _ground += walker.StandHeight - stood;
        if (_bodyOption is { IsFresh: true } && !terrain.IsChanging)
        {
            if (_rested is { } before)
            {
                LogMotion(before, terrain.Surface);
            }

            _rested = terrain.Surface;
        }
    }

    // How far a step that is over moved the ground in the picture, as if at once.
    private void LogMotion(ISurface before, ISurface after)
    {
        var walker = _walker!;
        var perRadian = Math.Max(1, _game.Rendering.OutputExtent.Y) / 2.0 / Math.Tan(FieldOfView / 2);
        var motion = GroundMotion.Of(before, after, Eye(before), Eye(after), perRadian);
        DawnFeature.LogGroundChanged(_game.Logging.CreateLogger("CaelithasKingdoms.Dawn"), walker.EyeHeight / 1000, motion.Metres, motion.Middle, motion.Most95, motion.Most);

        double3 Eye(ISurface ground) =>
            walker.Direction * (ground.Radius + Math.Max(ground.Sample(walker.Direction).Height, ground.SampleLiquid(walker.Direction).Level) + walker.EyeHeight);
    }

    // The controls' settings on the morning, while it is on.
    public void ApplyControls() => _walker?.Camera.VerticalFieldOfView = FieldOfView;

    // How mouse and stick turn, made again only when the player changed it.
    private LookSettings Look
    {
        get
        {
            var controls = Controls.Value;
            if (!ReferenceEquals(_look.From, controls))
            {
                _look = (controls, controls.ToLook());
            }

            return _look.Look;
        }
    }

    // The player's body, for what else is in its way.
    public PlayerBody Player => _player;

    // The player's own step with their body. False without one, high above the ground, and until the ground and what stands on it are
    // made: then they walk as the camera alone does, rather than wait.
    private bool WalkOnFoot(PlayerInput input, double seconds)
    {
        if (!HasBody || Pace is not null || _eyeHeight > TallestEye || !EnterBody())
        {
            return false;
        }

        SwitchView(input);
        var walker = _walker!;
        if (!_player.IsReady)
        {
            _player.Follow(walker);
            return false;
        }

        var move = input.Value(KingdomsActions.Move);
        var (uses, wants) = (input.Pressed(KingdomsActions.Interact) || _uses, (move.X * move.X) + (move.Y * move.Y) > 0.04);
        _uses = false;
        var under = HorseGround;
        var saddle = under is null ? null : _saddle;
        if (saddle is not null)
        {
            _saddled!.Prepare(_player, under!);
            saddle.HasOneHand = _figure.HoldsTorch;
        }

        var word = saddle is null ? default : Ride?.Word(_saddled!) ?? default;
        if (_player.IsRiding && saddle is not null)
        {
            if (WalkOnHorse(saddle, input, move, uses, word, seconds))
            {
                return true;
            }

            saddle.LetGo();
            _player.Follow(walker);
            return true;
        }

        var goes = Bench?.Frame(_player.Feet.Position, _figure.Heading, uses, wants, seconds);
        goes ??= saddle?.Frame(_player.Feet.Position, _figure.Heading, uses, wants, seconds);
        if (_player.IsRiding && saddle is not null)
        {
            // They are up, and their own body is out of the scene from now on.
            return WalkOnHorse(saddle, input, move, uses: false, word, seconds);
        }

        saddle?.Wait(word);
        goes ??= WayToWalk();
        var carries = saddle is { Share: > 0 } ? saddle.Carries(_player.Feet.Position) : walker.Direction * (-SitsLower * (Bench?.Share ?? 0));
        _player.Frame(
            walker, move, input.Held(KingdomsActions.Sprint), input.Pressed(KingdomsActions.Jump),
            input.Value(KingdomsActions.MouseLook), input.Value(KingdomsActions.Look), TurnDegrees * Degree * seconds, Look, BehindMetres, seconds, goes, carries, (RunRound ?? 0) * Degree);
        (_velocity, _turn, _ground) = (_player.Velocity, default, walker.StandHeight);
        if (_player.Stepped > 0)
        {
            Effects.Walk(_player.Stepped, Math.Sqrt((_velocity.X * _velocity.X) + (_velocity.Y * _velocity.Y)), walker.Surface, _body, walker.Direction);
        }

        UpdateMist(seconds);
        return true;
    }

    // A Frame on the saddled horse. word: what a run tells it, no speed for what the keys say. False once they don't ride any more, as somebody put the player elsewhere.
    private bool WalkOnHorse(SaddleSeat saddle, PlayerInput input, float2 move, bool uses, LongBodyInput word, double seconds)
    {
        var walker = _walker!;
        // On its way back the view isn't to be held up.
        var (mouse, look) = saddle.Sight.ComesBack ? (default, default) : (input.Value(KingdomsActions.MouseLook), input.Value(KingdomsActions.Look));
        if (!_player.LookFromMount(walker, mouse, look, TurnDegrees * Degree * seconds, Look, seconds))
        {
            return false;
        }

        // Ahead and aside is where to. Back is slower, and together with ahead the two keys are nothing: it goes on then.
        var (stick, slower) = (input.Value(KingdomsActions.Gait), input.Held(KingdomsActions.Slower));
        var tilt = Math.Sqrt((stick.X * stick.X) + (stick.Y * stick.Y));
        var way = _player.WayOf(tilt > 0.1 ? stick : new float2(move.X, slower && move.Y == 0 ? 1 : Math.Max(move.Y, 0)), saddle.Sight, input.Held(KingdomsActions.LookFreely));
        var pace = tilt > 0.1 ? saddle.PaceOf(tilt) : (int?)null;
        if (word.Speed > 0)
        {
            (way, pace) = (word.Way, saddle.PaceFor(word.Speed));
        }

        saddle.Steer(way, input.Pressed(KingdomsActions.Faster), input.Pressed(KingdomsActions.Slower), pace, uses);
        _player.GoOnMount(walker, saddle, BehindMetres * FartherOnHorse, (RunRound ?? RoundOnHorse) * Degree, seconds);
        (_velocity, _turn, _ground) = (_player.Velocity, default, walker.StandHeight);
        UpdateMist(seconds);
        return true;
    }

    private double3? WayToWalk()
    {
        if (WalksTo is not { } to || !IsAtHome)
        {
            return null;
        }

        _map ??= new FlatMap(_world!.Point, _world.Ground.Radius);
        var feet = _player.Feet.Position;
        var way = (_map.DirectionAt(to) * feet.Length()) - feet;
        // A doorway is hardly wider than they are.
        WalksTo = way.Length() < 0.12 ? null : to;
        return way * (Math.Min(1, way.Length()) / Math.Max(way.Length(), 1e-6));
    }

    // As if the key for using things went down, for a tour while a clip is recorded: between two clips time would go on unseen.
    public void Use() => _uses = true;

    // The bench by the tower's fire while the player is at home.
    private BenchSeat? Bench => IsAtHome ? _bench : null;

    // The player's key between their eyes and behind, and their wheel. The settings keep both for the next start.
    private void SwitchView(PlayerInput input)
    {
        var controls = Controls.Value;
        if (input.Pressed(KingdomsActions.SwitchView))
        {
            Controls.Value = controls = controls with { IsCameraBehind = !controls.IsCameraBehind };
        }

        var notches = input.Value(KingdomsActions.Zoom).Y;
        if (notches != 0 && controls.IsCameraBehind)
        {
            Controls.Value = controls with { CameraDistance = KingdomsControls.Within(controls.CameraDistance * MathF.Pow(1.15f, -notches), 1.5f, 6, 3.5f) };
        }
    }

    // From where the View looks: the player's eyes, or behind them, and then their figure is drawn. What asks where the player is asks the
    // Ground Camera as before.
    private void ShowFigure(double seconds)
    {
        var walker = _walker!;
        var behind = IsOnFoot ? _player.Behind : null;
        _view!.Camera = behind?.Camera ?? walker.Camera;
        var under = HorseGround;
        var horse = under is null ? null : _saddled;
        horse?.Advance(under!, seconds);
        if (Ride is { Watch: not null } ride && horse is not null)
        {
            ride.Look(horse, walker.Camera.Position.Frame, walker.Camera.VerticalFieldOfView, seconds);
            _view.Camera = ride.Camera;
        }

        PlayerSeat? seat = null;
        if (IsOnFoot)
        {
            seat = _saddle is { } saddle && horse is not null && (saddle.IsBusy || saddle.IsNear(_player.Feet.Position)) ? saddle
                : Bench is { } bench && (bench.IsBusy || bench.IsNear(_player.Feet.Position)) ? bench : null;
        }

        var isSeen = behind is { HidesBody: false } || (Ride?.Watch is not null && behind is not null);
        if (isSeen || seat is not null)
        {
            _figure.Frame(walker, FeetGround(walker), _player.Feet, _player.WayVelocity, _player.IsInAir, _view.Camera.Position.Frame, seconds, seat, isSeen, _player.IsGliding, _player.Slides, _player.IsAfloat);
        }
        else
        {
            _figure.Hide();
            if (IsOnFoot && BehindMetres is not null)
            {
                _figure.Make();
            }
        }

        // After who sits on it, whose hands have its reins.
        horse?.Show(_view.Camera.Position.Frame, _player.PullAt(horse.Place), QualityLevel.Of(DrawnGraphics).FigureBias, seconds);
    }

    private void EndRide()
    {
        Ride = null;
        WalksTo = null;
        _saddled?.Dispose();
        (_saddled, _saddle, _isHorseAway) = (null, null, false);
    }

    // At home what is drawn is exact. The same object as long as the world is, as feet take another for ground that changed.
    private ISurface FeetGround(GroundCamera walker)
    {
        if (IsAtHome || (_away?.Body ?? _generated?.Body) is not { Ground: { } ground })
        {
            return walker.Surface;
        }

        if (_walked is null || !_walked.IsOf(ground))
        {
            _walked = new WalkedGround(ground, walker.Surface);
        }

        return _walked;
    }

    // Gives the body the ground the player is on, and what stands there as it is drawn. False while there is none to stand on.
    private bool EnterBody()
    {
        if (IsAtHome)
        {
            if (_forest is null)
            {
                return false;
            }

            if (!_player.IsFor(_forest))
            {
                _player.EnterHome(_forest, _home, _world!.Ground, PlacedQuality, _structures, _modelPosition, () => _wood, _guard?.Place);
            }

            return true;
        }

        if ((_away?.Body ?? _generated?.Body) is not { Ground: { } ground } body)
        {
            return false;
        }

        if (!_player.IsFor(ground))
        {
            _player.EnterWorld(ground, _body, ground, body.Recipe, _away is null ? [] : _stones, _away?.Kind ?? default, _away?.Pull);
        }

        return true;
    }

    // The mouse on the camera alone.
    private void LookByMouse(float2 mouse)
    {
        if (mouse.X != 0 || mouse.Y != 0)
        {
            var (walker, look) = (_walker!, Look);
            walker.Turn(-mouse.X * look.MouseDegreesPerPixel * Degree);
            walker.Pitch = Math.Clamp(walker.Pitch - (mouse.Y * look.MouseDegreesPerPixel * (look.IsMouseInverted ? -1 : 1) * Degree), -MaxPitch, MaxPitch);
        }
    }

    // Walks and turns the Ground Camera, eased, and follows the ground's height.
    private void Walk(float2 move, bool run, float2 look, double seconds)
    {
        var speed = Pace ?? (run ? RunSpeed : WalkSpeed);
        var wanted = new double2(move.X, move.Y) * speed;
        var ease = wanted.X * wanted.X + (wanted.Y * wanted.Y) > 0 ? SpeedUp : SlowDown;
        _velocity += (wanted - _velocity) * (1 - Math.Exp(-seconds / ease));
        _turn += (new double2(look.X, look.Y) - _turn) * (1 - Math.Exp(-seconds / TurnEase));
        var walker = _walker!;
        if (Math.Abs(_turn.X) > 1e-4)
        {
            walker.Turn(-_turn.X * TurnRate * seconds);
        }

        if (TurnDegrees != 0)
        {
            walker.Turn(-TurnDegrees * Degree * seconds);
        }

        if (Math.Abs(_turn.Y) > 1e-4)
        {
            walker.Pitch = Math.Clamp(walker.Pitch + (_turn.Y * PitchRate * seconds), -MaxPitch, MaxPitch);
        }

        if (Math.Abs(_velocity.X) + Math.Abs(_velocity.Y) > 1e-4)
        {
            walker.Walk(_velocity.Y * seconds, _velocity.X * seconds);
            if (_eyeHeight < 3)
            {
                var speedNow = Math.Sqrt((_velocity.X * _velocity.X) + (_velocity.Y * _velocity.Y));
                Effects.Walk(speedNow * seconds, speedNow, walker.Surface, _body, walker.Direction);
            }
        }

        // The eye follows the height of the ground, or of the sea where that is higher, with a time constant, never below
        // half a metre over it.
        _ground += (walker.StandHeight - _ground) * (1 - Math.Exp(-seconds / GroundEase));
        walker.EyeHeight = Math.Max(0.5, _eyeHeight + _ground - walker.StandHeight);
        UpdateMist(seconds);
    }

    // The mist around the player: its base follows the ground they walk on, slowly, and at once where they were moved. It is
    // damp under the crowns all day; over open ground mist lies only while the sun is low.
    private void UpdateMist(double seconds)
    {
        if (_atmosphere is not { } air)
        {
            return;
        }

        var moved = double.IsNaN(_mistGround) || Math.Abs(_ground - _mistGround) > 1;
        _mistBase = moved ? _ground : _mistBase + ((_ground - _mistBase) * (1 - Math.Exp(-seconds / MistEase)));
        _mistGround = _ground;
        var low = Math.Clamp((MistNoon - _sunAltitude) / (MistNoon - MistDawn), 0, 1);
        low *= low * (3 - (2 * low));
        air.Mist = new MistLayer(MistOpen * low, MistDepth, _mistBase, MistUnderCrowns + ((MistUnderCrownsAtDawn - MistUnderCrowns) * low));
    }

    // The torch in the player's right hand, while it burns: a real one's 10 cd (docs/design/local-lights.md). In the hand of the figure while one sees it, else where the
    // hand would be before the player's eyes.
    private void CarryTorch()
    {
        if (_torch is { } torch)
        {
            var walker = _walker!;
            if (_figure.Torch is { } held)
            {
                (torch.Up, torch.Position) = (held.Way, new UniversePosition(_body, held.Flame));
                CutWood.Carry(held.Flame, held.Way, walker.Heading);
                return;
            }

            var right = Cross(walker.Heading, walker.Direction);
            var eye = walker.Direction * (walker.Surface.Radius + walker.StandHeight + walker.EyeHeight);
            torch.Up = SampleWood.TorchWay(walker.Direction, walker.Heading);
            var head = eye + (right * 0.4) + (walker.Heading * 0.6) - (walker.Direction * 0.2);
            torch.Position = new UniversePosition(_body, head);
            CutWood.Carry(head, torch.Up, walker.Heading);
        }
    }

    // Lights the torch, or puts it out.
    public void LightTorch(bool burns)
    {
        if (burns == _torch is not null)
        {
            return;
        }

        _figure.HoldsTorch = burns;
        if (_torch is { } old)
        {
            old.Stop();
            _torch = null;
            _wood?.Carry(null, default, default);
            return;
        }

        _torch = _game.Rendering.AddEffect(EffectRecipes.Torch, new UniversePosition(_body, default));
        CarryTorch();
    }

    // The campfire in the ruined tower, in place of any other; false without a tower.
    public bool LightTowerFire()
    {
        if (_towerPlace is null)
        {
            return false;
        }

        LightCampfire(0);

        // It burns in the corner of two high walls.
        LightFire(_towerPlace.Fire, wind: 0.3);
        return true;
    }

    // Moves the campfire this far to the player's right, if one burns.
    public void NudgeCampfire(double metres)
    {
        if (_campfire is { } fire)
        {
            var walker = _walker!;
            fire.Position = new UniversePosition(_body, fire.Position.Offset + (Cross(walker.Heading, walker.Direction) * metres));
        }
    }

    // A campfire on the ground this far ahead of the player, or with 0 none.
    public void LightCampfire(double ahead)
    {
        if (_campfire is { } old)
        {
            old.Stop();
            _campfire = null;
        }

        _wood?.TakeCampfire();

        if (ahead > 0)
        {
            LightFire(GroundAhead(ahead).Offset, wind: 1);
        }
    }

    private void LightFire(double3 ground, double wind)
    {
        // The flames stand on the ash.
        var foot = ground * (1 + (0.8 * SampleWood.BedHeight / ground.Length()));
        _campfire = _game.Rendering.AddEffect(Campfire, new UniversePosition(_body, foot));
        (_campfire.Up, _campfire.Wind) = (ground, wind);
        CutWood.LayCampfire(ground, _walker!.Surface, (ground - _walker.Camera.Position.Offset).Length());
        CutWood.Heat = 1;
    }

    // Puts out the campfire's flame, and leaves its coals this hot, 0 to 1. False where none burns.
    public bool LeaveEmbers(double heat)
    {
        if (_campfire is not { } fire)
        {
            return false;
        }

        fire.Stop();
        _campfire = null;
        CutWood.Heat = heat;
        if (heat > 0)
        {
            _campfire = _game.Rendering.AddEffect(Coals, fire.Position);
            (_campfire.Up, _campfire.Wind, _campfire.Strength) = (fire.Up, fire.Wind, EmberBedMaterials.GlowOf(heat) / EmberBedMaterials.GlowOf(1));
        }

        return true;
    }

    // A stack of firewood on the ground this far ahead of the player, across their way.
    public void LayFirewood(double ahead) => CutWood.LayStack(GroundAhead(ahead).Offset, _walker!.Heading, _walker.Surface, ahead);

    // The tower's banner in one of its patterns, or none.
    public void HangBanner(int? pattern)
    {
        if (_structures is { } structures && _towerPlace is { } tower)
        {
            structures.Hang(tower, pattern is { } which ? HomeBanner.Sample with { Pattern = which } : null);
        }
    }

    private SampleWood CutWood => _wood ??= new SampleWood(
        _game.Rendering, _game.Assets.Cache, _game.Generation, _body, QualityLevel.Of(DrawnGraphics).BuildingLevel, _game.Logging.CreateLogger("CaelithasKingdoms.Wood"));

    private static EffectRecipe Campfire { get; } = EffectRecipes.Campfire();
    private static EffectRecipe Coals { get; } = EffectRecipes.Embers();

    // Dust under the player's feet, and what a run asks to see.
    public SampleEffects Effects => _effects ??= new SampleEffects(_game.Rendering);

    // The ground this far ahead of the player, or under them.
    private UniversePosition GroundAhead(double metres)
    {
        var walker = _walker!;
        var there = walker.Direction + (walker.Heading * (metres / walker.Surface.Radius));
        there *= 1 / there.Length();
        return new UniversePosition(_body, there * (walker.Surface.Radius + walker.Surface.Sample(there).Height));
    }

    // The player's feet on the grass as one Grass Contact, until M4's characters press with their own: still while the
    // walk is.
    private void PressGrass(bool walks)
    {
        // By the camera, where the player has no body of their own; while they sit, ride or get on it is somewhere else than their feet, which press for themselves, as a horse's do.
        if (_player.IsRiding || _saddle is { Share: > 0 } || _bench is { Share: > 0 })
        {
            return;
        }

        var walker = _walker!;
        var feet = walker.Direction * (walker.Surface.Radius + walker.StandHeight);
        var velocity = walks ? (walker.Heading * _velocity.Y) + (Cross(walker.Heading, walker.Direction) * _velocity.X) : default;
        _game.Rendering.GrassContacts.TryAdd(new GrassContact(new UniversePosition(_body, feet), velocity, FeetRadius));
    }

    // The frames to Universe Time now; the sun's light and the moon from the home's sky; the stars once queried.
    private void UpdateSky()
    {
        var world = _world!;
        var now = Now;
        _worlds?.MoveTo(now);
        _frames!.Update(now);
        TakeStars();
        _game.Rendering.SkyObjects.Twinkle = _game.Ui.ReducedMotion ? 0 : SkyObjectLight.DefaultTwinkle;
        if (_away is { } away)
        {
            // The sun as its orbit has it: from where, how bright and how large. Stars don't twinkle without air.
            var (lux, radius) = _worlds!.SunAt(away.Body);
            _game.Rendering.Light = new DirectionalLight(_body, _worlds.SunFrom(away.Body), new float3(1), 0.05f);
            _game.Rendering.SkyObjects.SunAngularRadius = radius;
            if (ReferenceEquals(_game.BodyDrawing.Body, away.Body))
            {
                _game.BodyDrawing.Atmosphere!.SunIlluminance = lux;
            }

            if (away.Body.Pressure < LeastAir)
            {
                _game.Rendering.SkyObjects.Twinkle = 0;
            }

            _game.Rendering.SkyObjects.Moon = null;
            (_game.Rendering.Wind, _game.Rendering.Air) = (Wind.Still, null);
            return;
        }

        var point = _walker!.Direction * world.Sky.Radius;
        var sun = world.Sky.At(SkyBody.Sun, point, now);
        var moon = world.Sky.At(SkyBody.Moon, point, now);
        _sunAltitude = sun.Altitude;
        var renderer = _game.Rendering;
        renderer.Light = new DirectionalLight(_body, Horizontal(point, sun.Altitude, sun.Azimuth), new float3(1), 0.05f);
        var objects = renderer.SkyObjects;
        objects.Moon = new SkyMoon(_body, Horizontal(point, moon.Altitude, moon.Azimuth), moon.SemiDiameter)
        {
            HomeAngularRadius = Math.Asin(world.Sky.Radius / world.Sky.MoonOrbit.PositionAt(now).Length()),
        };

        SetWind();
    }

    // The stars once their worker has them, wherever the player is.
    private void TakeStars()
    {
        if (!_starsSet && _starQuery is { IsDone: true } query)
        {
            if (query.Failure is { } failure)
            {
                throw new InvalidOperationException("The morning's stars could not be queried from the Galaxy's sky.", failure);
            }

            _game.Rendering.SkyObjects.SetStars(query.Objects.AsSpan(0, query.Count), _galaxy);
            _starsSet = true;
        }
    }

    // One Play's stars: its worker builds the Galaxy's sky, queries it and sets IsDone last; the main thread reads the
    // rest only after it sees IsDone. A failure is kept for the main thread to throw, so it fails the Frame, not the process.
    private sealed class StarQuery(GalaxyRecipe galaxy, UniversePosition from)
    {
        private volatile bool _done;

        public SkyObject[] Objects { get; } = new SkyObject[GalaxySky.GlowTileCount + 16_000];

        public int Count { get; private set; }

        public Exception? Failure { get; private set; }

        public bool IsDone => _done;

        public void Run()
        {
            try
            {
                var counts = new GalaxySky(galaxy, SkyParameters.Physical).Query(from, Objects);
                Count = counts.Glow + counts.Stars;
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

    // The model joins the renderer once its mesh is resident on the GPU, wanted each Frame until then, as nothing draws
    // it to stream it in; a Frame earlier the Views would draw the unit fallback cube at the model's scale. A mesh that
    // failed to load leaves it out for good.
    private void AddModel()
    {
        if (!IsAtHome || _model is not null || !ModelMesh.IsReady)
        {
            return;
        }

        if (!ModelMesh.Value.IsResident)
        {
            _game.Rendering.Streaming.Want(ModelMesh.Value);
            return;
        }

        _model = _game.Rendering.AddMesh(ModelMesh, _modelPosition);
        _model.Rotation = _modelRotation;
        _model.Scale = 20;
        _model.Albedo = new float3(0.20f, 0.26f, 0.07f);
    }

    private bool IsResident()
    {
        if (_groundComes || !IsThere(Terrain!.Material!))
        {
            return false;
        }

        if (!IsAtHome && (_patterns is { IsAwaited: true } || _grounds is { IsAwaited: true }))
        {
            return false;
        }

        var model = ModelMesh;
        return !IsAtHome || model.HasFailed || (model.IsReady && model.Value.IsResident);
    }

    private static bool Settled(Handle<Texture> texture) => texture.HasFailed || (texture.IsReady && texture.Value.ResidentLevel == 0);

    private TerrainLayer Layer(string stem, bool isEven, bool hasEvenRelief = false) =>
        new(_game.Assets.Load<Texture>(stem + (isEven ? "_diff_1k.jpg.even.ktx2" : "_diff_1k.jpg.ktx2")), _game.Assets.Load<Texture>(stem + (hasEvenRelief ? "_nor_gl_1k.jpg.even.ktx2" : "_nor_gl_1k.jpg.ktx2")));

    // A direction at an altitude and azimuth from a point, in the body-fixed frame: HomeSky's east and north there.
    private static double3 Horizontal(double3 point, double altitude, double azimuth)
    {
        var up = point / point.Length();
        var east = Normalize(new double3(-up.Y, up.X, 0));
        var north = Cross(up, east);
        var flat = Math.Cos(altitude);
        return (east * (flat * Math.Sin(azimuth))) + (north * (flat * Math.Cos(azimuth))) + (up * Math.Sin(altitude));
    }

    // The shortest turn taking unit vector a onto unit vector b.
    private static doubleQuat Turn(double3 a, double3 b)
    {
        var axis = Cross(a, b);
        var w = 1 + double3.Dot(a, b);
        var length = Math.Sqrt((axis.X * axis.X) + (axis.Y * axis.Y) + (axis.Z * axis.Z) + (w * w));
        return new doubleQuat(axis.X / length, axis.Y / length, axis.Z / length, w / length);
    }

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Normalize(double3 v) => v / v.Length();
}

// A descent from the orbit stop under way (DawnScene.Descend): how long it takes, to which place if not the coast stop, how far it is, the longest Frame in
// seconds, and how many Frames had Surface Chunks still to come.
internal readonly record struct Descent(double Seconds, CameraStop? Place = null, double Elapsed = 0, int Frames = 0, double Longest = 0, int Waiting = 0)
{
    public double Part => Math.Min(1, Elapsed / Seconds);
}

// Where a walk stood, faced and was going, with Universe Time and its rate: DawnScene.MarkWalk and ReturnTo. Lag is how far
// the eased height was above the ground, which may have moved since.
internal readonly record struct WalkMark(
    double3 Direction, double3 Heading, double Pitch, double2 Velocity, double2 Turn, double Lag, double EyeHeight, long Now, double Fraction, double LogRate, bool Warp);
