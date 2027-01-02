using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Gameplay.Movement;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Trees;
using CaelithasEngine.Rendering.Bodies;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// The player's body: ground, trunks, rocks and walls stop it, it jumps, slides, wades and floats (docs/design/characters.md). It carries the
// morning's Ground Camera along, so all that asks where the player is asks that one as before. Whoever puts the Ground Camera elsewhere,
// such as a Camera Stop or a landing, need not say so: the body goes there with the next Frame.
//
// A scene of its own for each world and each placing of what stands on it. Another thread makes it, while the player
// walks as a camera; from then on it is the main thread's. A Frame allocates nothing but for a Surface Chunk that comes.
internal sealed partial class PlayerBody(GameContext game, ILogger logger) : IDisposable
{
    // On Earth and at home, in m/s².
    public const double HomePull = 9.81;

    // Stones from here on are in the way, by their diameter in metres: over smaller ones one steps.
    private const float SmallestStone = 0.7f;

    // How far the Ground Camera may be from where the body left it, in metres along the ground: only rounding.
    private const double SamePlace = 0.001;

    // Creatures that stand are in the player's way, and not in their own: they have a body of another kind for that.
    private static LayerMask Creatures => Layers.Custom(0);

    // The sea's ice is as slippery as a lake's.
    private static readonly GroundFriction s_onWorlds = GroundFriction.Default.With(Planets.SeaIce, GroundFriction.Default["water ice"]);

    private static readonly CharacterSettings s_person = new() { CollidesWith = Layers.Default | Creatures };

    private PhysicsScene? _scene;
    private GroundColliders? _ground;
    private Character? _character;
    private EyeCamera? _eyes;
    private FollowCamera? _behind;
    private object? _standsFor;

    // The scene while another thread makes it; null once it is here.
    private Task<Made>? _coming;
    private double _radius;
    private HomeStructures? _structures;
    private Func<SampleWood?>? _wood;
    private readonly List<StaticBody> _logs = [];
    private int _woodVersion;
    private int _built;
    private readonly MovingBody?[] _walkers = new MovingBody?[WalkerRules.Most + WalkerRules.MostHinds + WalkerRules.MostHorses];
    private LongBody? _rides;
    private double3 _direction;
    private double3 _heading;
    private double _pitch;

    // For the log: the steps the scene took for the main thread, the longest of them and which it was, those over a millisecond, how far
    // the player came, and how often their ground wasn't there any more.
    private TimeSpan _longest;
    private int _frames;
    private int _longestAt;
    private int _long;
    private int _lapses;
    private double _way;
    private bool _wasReady;

    // Whether the player can stand on their own feet where they are: its ground and all that stands on it are made. Until then
    // they walk as a camera does, through everything, rather than wait.
    // Not before the first Follow either, which puts them somewhere.
    public bool IsReady => (_rides?.Position ?? _character?.Position) is { } at && _ground!.StateAt(at) == GroundState.Exact;

    // Whether something carries them, and their own body is out of the scene meanwhile.
    public bool IsRiding => _rides is not null;

    public Footing Footing => _character?.Footing ?? Footing.Air;

    // Whether they slide on where they no longer want to, as on ice: they stand then, and make no steps.
    public bool IsGliding => _character is { IsSlipping: true } body && double3.Dot(body.Input.Move, body.Velocity) <= 0;

    // Whether they slide down what is too steep to stand on.
    public bool IsOnSteep => _character is { Footing: Footing.Steep };

    // Whether they float.
    public bool IsAfloat => _character is { Footing: Footing.Liquid };

    // Whether nothing carries the player: in a leap or a fall.
    public bool IsInAir => _character is { Footing: Footing.Air };

    // The camera behind the player; null while it stands at their eyes.
    public FollowCamera? Behind => _behind is { Reach: > 0 } ? _behind : null;

    // Where the player's feet are to be seen and what carries them, in the body-fixed frame. Without a body nobody stands anywhere.
    public FootPlace Feet => _character is { } body ? new FootPlace(body.ViewPosition.Offset, body.GroundNormal, body.Footing is Footing.Ground or Footing.Steep) : _rides is { } mount ? new FootPlace(mount.ViewPosition.Offset, mount.Up, true) : default;

    // How far below their feet what carries them is, in metres: their body is round below, and touches a slope beside them. Of a wall they only touch, nothing is.
    public double Under => _character is { } body && Feet is { IsCarried: true } feet && double3.Dot(feet.Normal, body.Up) is > TravellerMoves.LeastUp and var level ? s_person.Radius * ((1 / level) - 1) : 0;

    // How the player moves, in m/s, in the body-fixed frame.
    public double3 WayVelocity => _character?.Velocity ?? default;

    // How far the player came with their feet on the ground in the last Frame, in metres: none in a leap, on a slide or afloat.
    public double Stepped { get; private set; }

    // What it moves with, seen from the player: x to the right and y ahead, in m/s.
    public double2 Velocity => _character is { } body && _eyes is { } eyes
        ? new double2(double3.Dot(body.Velocity, double3.Cross(eyes.Heading, eyes.Up)), double3.Dot(body.Velocity, eyes.Heading))
        : default;

    // Whether the scene is for something else than this: another world, or trees placed anew.
    public bool IsFor(object what) => ReferenceEquals(_standsFor, what);

    // Home: its ground is exact from the start. forest: what stands there as it is drawn, so nobody runs into a tree they don't see.
    public void EnterHome(object what, FrameId frame, ISurface ground, in QualityLevel quality, HomeStructures? structures, UniversePosition model, Func<SampleWood?>? wood = null, UniversePosition? guard = null)
    {
        var (radius, density, mantle) = (ground.Radius, quality.Density, quality.Mantle);
        Enter(what, radius, () =>
        {
            var options = new GroundColliderOptions { Sources = [Forest(radius, density, mantle)] };
            var scene = Scene(frame, radius, HomePull);

            // The model by the start, an avocado as tall as a child.
            scene.AddStatic(new PhysicsDescription(0, default, capsules: [new CapsuleCollider(new Vector3(0, 0.4f, 0), new Vector3(0, 0.8f, 0), 0.4f)]), model);
            if (guard is { } stands)
            {
                // Upright without a turn: its axis is the way up. As wide as shoulders.
                var way = stands.Offset / stands.Offset.Length();
                var up = new Vector3((float)way.X, (float)way.Y, (float)way.Z);
                scene.AddStatic(new PhysicsDescription(0, default, capsules: [new CapsuleCollider(up * 0.28f, up * 1.62f, 0.28f)]), stands);
            }

            return new Made(scene, scene.AddGround(ground, game.Generation, options));
        });
        (_structures, _wood) = (structures, wood);
    }

    // Another world: ground that is made around the player, and the stones that are drawn. kind: what their Recipes come from. pull: in m/s²,
    // or null to work it out from the Recipe, which takes some 20 ms more.
    public void EnterWorld(object what, FrameId frame, IExactGround ground, BodyRecipe recipe, ImmutableArray<BodyScatter> stones, WorldKind kind, double? pull)
    {
        var radius = ground.Radius;
        Enter(what, radius, () =>
        {
            var options = new GroundColliderOptions { Friction = s_onWorlds, Sources = stones.IsEmpty ? [] : Stones(radius, stones, WorldStones.On(kind, recipe.Seed)) };
            var scene = Scene(frame, radius, pull ?? recipe.Check().Gravity);
            return new Made(scene, scene.AddGround(ground, game.Generation, options));
        });
    }

    public void Leave()
    {
        if (_frames > 0)
        {
            LogLeft(logger, _frames, _way, _longest.TotalMilliseconds, _longestAt, _long, _lapses, _ground?.Count ?? 0);
            (_frames, _way, _longest, _longestAt, _long, _lapses, _wasReady) = (0, 0, default, 0, 0, 0, false);
        }

        // One that nobody takes any more ends as soon as it is made.
        _coming?.ContinueWith(static made => made.Result.Scene.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        _scene?.Dispose();
        Array.Clear(_walkers);
        _rides = null;
        (_scene, _ground, _character, _eyes, _behind, _standsFor, _structures, _built, _coming) = (null, null, null, null, null, null, null, 0, null);
        (_wood, _woodVersion) = (null, 0);
        _logs.Clear();
    }

    public void Dispose() => Leave();

    // Where a stone walker is drawn now: there it stops the player, and pushes them if it comes at them. By the Frame after, which it is
    // behind by a centimetre or two. A new scene gets them with their next Frame.
    public void PutWalker(int walker, PhysicsDescription trunk, in UniversePosition place, doubleQuat turn)
    {
        if (_scene is null)
        {
            return;
        }

        if (_walkers[walker] is { } moving)
        {
            moving.MoveTo(place, turn);
        }
        else
        {
            _walkers[walker] = _scene.AddMoving(trunk, place, turn);
        }
    }

    // Whether somebody has room to stand at a place, in the body-fixed frame.
    public bool HasRoom(double3 place) => _scene is { } scene && scene.HasRoom(new UniversePosition(scene.Origin.Frame, place), s_person);

    // The nearest place to one where they have room, for who is on something now. from: the middle of their body there.
    public double3? RoomNear(double3 place, double3 from, double reach) =>
        _scene is { } scene ? scene.RoomNear(new UniversePosition(scene.Origin.Frame, place), new UniversePosition(scene.Origin.Frame, from), reach, s_person)?.Offset : null;

    // A horse in the same scene, so that what is in the player's way is in its way. It goes with the scene: a new one needs a new horse.
    public LongBody? AddHorse(double3 place, double3 heading, LongBodySettings settings) =>
        _scene?.AddLongBody(new UniversePosition(_scene.Origin.Frame, place), heading, settings);

    public bool Has(LongBody horse) => _scene is { } scene && scene.LongBodies.Contains(horse);

    // Something a creature that stands is for who walks into it: put there, or moved.
    public MovingBody PutSolid(MovingBody? solid, PhysicsDescription description, in UniversePosition place, doubleQuat turn)
    {
        if (solid is null)
        {
            return _scene!.AddMoving(description, place, turn, Creatures);
        }

        solid.MoveTo(place, turn);
        return solid;
    }

    public void TakeSolid(MovingBody solid) => _scene?.Remove(solid);

    // How hard everything is pulled at a place, in m/s².
    public double3 PullAt(double3 place) => _scene?.Gravity.At(place) ?? default;

    // Takes the player's body out of the scene, as they sit on something that goes.
    public void GetOn(LongBody mount)
    {
        if (_character is { } body)
        {
            _scene!.Remove(body);
        }

        (_character, _rides) = (null, mount);
    }

    // And puts it back. place: where there is room for it.
    public void GetOff(double3 place)
    {
        _character ??= _scene!.AddCharacter(new UniversePosition(_scene.Origin.Frame, place), s_person);
        _rides = null;
    }

    // None is drawn any more.
    public void TakeWalkers()
    {
        for (var i = 0; i < _walkers.Length; i++)
        {
            if (_walkers[i] is { } moving)
            {
                _scene!.Remove(moving);
                _walkers[i] = null;
            }
        }
    }

    // The Frame's step while the body can't stand yet: it only keeps to where the player is, so that its ground is made there.
    public void Follow(GroundCamera walker)
    {
        if (_coming is { IsCompleted: true } coming)
        {
            _coming = null;
            (_scene, _ground) = coming.GetAwaiter().GetResult();
        }

        if (_scene is null)
        {
            return;
        }

        (_lapses, _wasReady) = (_lapses + (_wasReady ? 1 : 0), false);
        GoWhere(walker);
        Advance(0);
        TakeStructure();
    }

    // The player's own step. move: x right and y ahead. mouse: in pixels. stick: −1 to 1. turn: to the right, in radians, for a run that pans.
    // behind: how far behind the player the camera stands, in metres; null for their eyes. goes: where to in place of move, as CharacterInput has it, while something else walks them. carries: how far their eyes are from where they would be as they stand, as of who sits or gets on. round: as for GoOnMount.
    public void Frame(GroundCamera walker, float2 move, bool runs, bool jumps, float2 mouse, float2 stick, double turn, LookSettings look, double? behind, double seconds, double3? goes = null, double3 carries = default, double round = 0)
    {
        _wasReady = true;
        GoWhere(walker);
        TakeStructure();
        var body = _character!;
        var eyes = _eyes ??= new EyeCamera(body.Position, walker.Direction, walker.Heading) { Pitch = walker.Pitch };
        if (!ReferenceEquals(eyes.Look, look))
        {
            eyes.Look = look;
        }

        eyes.LookBy(mouse, stick, seconds);
        eyes.Turn(turn, 0);
        body.Input = goes is { } way ? new CharacterInput { Move = way } : new CharacterInput { Move = eyes.WayOf(move), Run = runs, Jump = jumps };
        Advance(seconds);
        var feet = body.ViewPosition;
        eyes.Follow(feet with { Offset = feet.Offset + carries }, body.Up, carries == default && body.Footing == Footing.Ground ? body.GroundNormal : null, seconds);
        StandBehind(eyes, walker, behind, seconds, round);
        var went = See(eyes, walker);
        Stepped = body.Footing == Footing.Ground && carries == default && !IsGliding ? went : 0;
    }

    // Begins a Frame of somebody who rides: they look round, and the way their keys mean is WayOf. False if somebody moved the Ground Camera elsewhere: then they don't ride any more.
    public bool LookFromMount(GroundCamera walker, float2 mouse, float2 stick, double turn, LookSettings look, double seconds)
    {
        if (_rides is null || _eyes is not { } eyes || (walker.Direction - _direction).Length() * _radius > SamePlace || walker.Heading != _heading)
        {
            _rides = null;
            return false;
        }

        _wasReady = true;
        TakeStructure();
        eyes.Look = ReferenceEquals(eyes.Look, look) ? eyes.Look : look;
        eyes.LookBy(mouse, stick, seconds);
        eyes.Turn(turn, 0);
        return true;
    }

    // Which way the player means by where they look, or as they went while they look around freely.
    public double3 WayOf(float2 move, SightSteering sight, bool looksFreely) => _rides is { } mount && _eyes is { } eyes ? sight.WayOf(move, eyes.Heading, mount.ViewHeading, eyes.Up, looksFreely) : default;

    // And ends it. round: how far round to the right the camera stands, in radians: the scene's step, and the view from the saddle, which comes round behind a mount that goes once nobody looks elsewhere.
    public void GoOnMount(GroundCamera walker, SaddleSeat seat, double? behind, double round, double seconds)
    {
        Advance(seconds);
        if (_rides is { } mount && _eyes is { } eyes)
        {
            if (Math.Abs(mount.Speed) > 0.3 || seat.Sight.IsFree)
            {
                eyes.ComeRound(mount.ViewHeading, seconds, after: seat.Sight.ComesAfter(1.5), takes: seat.Sight.ComesBack ? 0.5 : 0.8);
            }

            eyes.Follow(new UniversePosition(mount.Position.Frame, seat.OnSaddle), mount.Up, null, seconds);
            StandBehind(eyes, walker, behind, seconds, round);
            See(eyes, walker);
        }

        Stepped = 0;
    }

    // Takes the Ground Camera along to the eyes. Returns how far they went.
    private double See(EyeCamera eyes, GroundCamera walker)
    {
        var eye = eyes.Camera.Position.Offset;
        walker.StandAt(eye, eyes.Heading);
        var went = (walker.Direction - _direction).Length() * _radius;
        _way += went;
        walker.Pitch = eyes.Pitch;
        walker.EyeHeight = Math.Max(0.05, eye.Length() - _radius - walker.StandHeight);
        (_direction, _heading, _pitch) = (walker.Direction, walker.Heading, walker.Pitch);
        return went;
    }

    // Asks for nothing in the way while the player looks from their eyes. What is in the way is what stops the player; ground never waits.
    private void StandBehind(EyeCamera eyes, GroundCamera walker, double? distance, double seconds, double round = 0)
    {
        eyes.Camera.VerticalFieldOfView = walker.Camera.VerticalFieldOfView;
        var behind = _behind ??= new FollowCamera(eyes)
        {
            Cast = (in from, way, radius) => _scene?.CastSphere(from, way, radius) is { } hit ? new CameraObstacle(hit.Distance, MayPass: hit.Layers != Layers.Ground) : null,
        };
        behind.IsBehind = distance is not null;
        behind.Distance = distance ?? behind.Distance;
        behind.Round += (round - behind.Round) * (1 - Math.Exp(-seconds / 0.5));
        behind.Update(seconds);
    }

    private static Func<GenContext, PhysicsDescription> Trunk(TreeRecipe tree)
    {
        // Limbs would stop a head that sees only leaves.
        var trunk = tree with { Colliders = TreeColliders.Trunk };
        return context => new TreeColliderGenerator().Generate(trunk, context);
    }

    private static Func<GenContext, PhysicsDescription> Rock(RockRecipe rock) => context => new RockColliderGenerator().Generate(rock, context);

    // The forest's trunks and rocks.
    private ScatterColliders Forest(double radius, double density, bool mantle)
    {
        var forest = ForestRecipe.Sample;
        var trees = forest.Trees;
        return new ScatterColliders(
            new ScatterGenerator().Generate(forest.Scatter(radius, density, mantle), new GenContext(new GenScratch(0))),
            [
                new("trees", [.. trees.Select(Trunk)]),
                new("young-trees", [Trunk(trees[forest.YoungTree])]),
                new("rocks", [.. forest.Rocks.Select(Rock)]),
            ],
            logger);
    }

    private List<IGroundColliderSource> Stones(double radius, ImmutableArray<BodyScatter> stones, ImmutableArray<StoneRecipe> recipes)
    {
        var sources = new List<IGroundColliderSource>();
        foreach (var scatter in stones)
        {
            // Each drawn Scatter holds some of a stone Recipe's layers, and shares its Seed.
            foreach (var recipe in recipes)
            {
                if (recipe.Seed == scatter.Seed)
                {
                    var rocks = recipe.Rocks();
                    var placed = new ScatterGenerator().Generate(new ScatterRecipe(scatter.Seed, radius, scatter.Layers), new GenContext(new GenScratch(0)));
                    ScatterColliderLayer[] layers =
                    [
                        .. scatter.Layers.Where(layer => layer.MaxScale >= SmallestStone)
                            .Select(layer => new ScatterColliderLayer(layer.Name, [.. rocks.Select(Rock)]) { SmallestScale = SmallestStone }),
                    ];
                    if (layers.Length > 0)
                    {
                        sources.Add(new ScatterColliders(placed, layers, logger));
                    }

                    break;
                }
            }
        }

        return sources;
    }

    // Leaves what was. The new scene is made on another thread, which takes some 15 ms, and is the main thread's from the next Follow on.
    private void Enter(object what, double radius, Func<Made> make)
    {
        Leave();
        (_standsFor, _radius, _coming) = (what, radius, Task.Run(make));
    }

    private PhysicsScene Scene(FrameId frame, double radius, double pull) =>
        new(new UniversePosition(frame, new double3(0, 0, radius)), Gravity.OnSurface(radius, pull), logger: logger);

    private void Advance(double seconds)
    {
        var start = game.Time.GetTimestamp();
        _scene!.Advance(TimeSpan.FromSeconds(seconds));
        var took = game.Time.GetElapsedTime(start);
        _frames++;
        _long += took.TotalMilliseconds > 1 ? 1 : 0;
        (_longest, _longestAt) = took > _longest ? (took, _frames) : (_longest, _longestAt);
    }

    [LoggerMessage(1, LogLevel.Information, "The player's body took {Frames} Frames here over {Way:F0} m, at most {Longest:F3} ms of the main thread in one, the {LongestAt}., and over 1 ms in {Long}. Its ground was gone {Lapses} times, and it leaves {Chunks} Surface Chunks")]
    private static partial void LogLeft(ILogger logger, int frames, double way, double longest, int longestAt, int @long, int lapses, int chunks);

    // Goes where the Ground Camera is, if somebody moved it: at rest, feet on the ground or, in deep water, as deep as it floats.
    private void GoWhere(GroundCamera walker)
    {
        // Whoever rides is taken along.
        if (_rides is not null)
        {
            return;
        }

        var isThere = _character is not null && (walker.Direction - _direction).Length() * _radius < SamePlace;
        if (isThere && walker.Heading == _heading && walker.Pitch == _pitch)
        {
            return;
        }

        var frame = _scene!.Origin.Frame;
        if (!isThere)
        {
            var depth = walker.StandHeight - walker.GroundHeight;
            var feet = walker.StandHeight - Math.Min(depth, 0.72 * s_person.Height);
            var place = new UniversePosition(frame, walker.Direction * (_radius + feet + 0.05));
            if (_character is null)
            {
                _character = _scene.AddCharacter(place, s_person);
            }
            else
            {
                _character.Teleport(place);
            }

            _direction = walker.Direction;
        }

        // Made with the player's next own step: who only follows needs none.
        (_eyes, _behind) = (null, null);
        (_heading, _pitch) = (walker.Heading, walker.Pitch);
    }

    // The wall and the tower as their pieces are made, one a Frame.
    private void TakeStructure()
    {
        if (_structures is { } built && _built < built.Pieces)
        {
            var (colliders, at, turn) = built.CollidersOf(_built++);
            _scene!.AddStatic(colliders, new UniversePosition(_scene.Origin.Frame, at), turn);
        }

        TakeWood();
    }

    // The logs that lie, anew when a pile is laid or taken away and all of it is made.
    private void TakeWood()
    {
        if (_wood?.Invoke() is not { IsWhole: true } wood || wood.Version == _woodVersion)
        {
            return;
        }

        _woodVersion = wood.Version;
        foreach (var log in _logs)
        {
            _scene!.Remove(log);
        }

        _logs.Clear();
        for (var i = 0; i < wood.Lying; i++)
        {
            if (wood.CollidersOf(i) is { } log)
            {
                _logs.Add(_scene!.AddStatic(log.Colliders, new UniversePosition(_scene.Origin.Frame, log.At), log.Turn));
            }
        }
    }

    private readonly record struct Made(PhysicsScene Scene, GroundColliders Ground);
}
