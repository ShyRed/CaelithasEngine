using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Physics;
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
// A scene of its own for each world and each placing of what stands on it. Owned by the main thread; a Frame allocates nothing but for a
// Surface Chunk that comes.
internal sealed partial class PlayerBody(GameContext game, ILogger logger) : IDisposable
{
    // On Earth and at home, in m/s².
    public const double HomePull = 9.81;

    // Stones from here on are in the way, by their diameter in metres: over smaller ones one steps.
    private const float SmallestStone = 0.7f;

    // How far the Ground Camera may be from where the body left it, as a share of the body's radius and as a cosine: rounding.
    private const double SamePlace = 1e-12;

    private static readonly CharacterSettings s_person = new();

    private PhysicsScene? _scene;
    private GroundColliders? _ground;
    private Character? _character;
    private EyeCamera? _eyes;
    private object? _standsFor;
    private double _radius;
    private HomeStructures? _structures;
    private int _built;
    private double3 _direction;
    private double3 _heading;
    private double _pitch;

    // For the log: how long the scene held the main thread at most in one Frame, and in how many it was asked.
    private TimeSpan _longest;
    private int _frames;

    // Whether the player can stand on their own feet where they are: its ground and all that stands on it are made. Until then
    // they walk as a camera does, through everything, rather than wait.
    // Not before the first Follow either, which puts them somewhere.
    public bool IsReady => _character is { } body && _ground!.StateAt(body.Position) == GroundState.Exact;

    public Footing Footing => _character?.Footing ?? Footing.Air;

    // What it moves with, seen from the player: x to the right and y ahead, in m/s.
    public double2 Velocity => _character is { } body && _eyes is { } eyes
        ? new double2(double3.Dot(body.Velocity, double3.Cross(eyes.Heading, eyes.Up)), double3.Dot(body.Velocity, eyes.Heading))
        : default;

    // Whether the scene is for something else than this: another world, or trees placed anew.
    public bool IsFor(object? what) => _scene is not null && ReferenceEquals(_standsFor, what);

    // Home: its ground is exact from the start. forest: what stands there as it is drawn, so nobody runs into a tree they don't see.
    public void EnterHome(object what, FrameId frame, ISurface ground, in QualityLevel quality, HomeStructures? structures, in UniversePosition model)
    {
        var forest = ForestRecipe.Sample;
        var scatter = new ScatterGenerator().Generate(forest.Scatter(ground.Radius, quality.Density, quality.Mantle), new GenContext(new GenScratch(0)));
        var trees = forest.Trees;
        var source = new ScatterColliders(
            scatter,
            [
                new("trees", [.. trees.Select(Trunk)]),
                new("young-trees", [Trunk(trees[forest.YoungTree])]),
                new("rocks", [.. forest.Rocks.Select(Rock)]),
            ],
            logger);
        Enter(what, frame, ground.Radius, HomePull);
        _ground = _scene!.AddGround(ground, game.Generation, new GroundColliderOptions { Sources = [source] });
        _structures = structures;

        // The model by the start, an avocado as tall as a child.
        _scene.AddStatic(new PhysicsDescription(0, default, capsules: [new CapsuleCollider(new Vector3(0, 0.4f, 0), new Vector3(0, 0.8f, 0), 0.4f)]), model);
    }

    // Another world: ground that is made around the player, and the stones that are drawn.
    public void EnterWorld(object what, FrameId frame, IExactGround ground, double pull, ReadOnlySpan<BodyScatter> stones, ReadOnlySpan<StoneRecipe> recipes)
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
                    var placed = new ScatterGenerator().Generate(new ScatterRecipe(scatter.Seed, ground.Radius, scatter.Layers), new GenContext(new GenScratch(0)));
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

        Enter(what, frame, ground.Radius, pull);
        _ground = _scene!.AddGround(ground, game.Generation, new GroundColliderOptions { Sources = sources });
    }

    public void Leave()
    {
        if (_frames > 0)
        {
            LogLeft(logger, _frames, _longest.TotalMilliseconds, _ground?.Count ?? 0);
            (_frames, _longest) = (0, default);
        }

        _scene?.Dispose();
        (_scene, _ground, _character, _eyes, _standsFor, _structures, _built) = (null, null, null, null, null, null, 0);
    }

    public void Dispose() => Leave();

    // The Frame's step while the body can't stand yet: it only keeps to where the player is, so that its ground is made there.
    public void Follow(GroundCamera walker)
    {
        GoWhere(walker);
        Advance(0);
        TakeStructure();
    }

    // The player's own step. move: x right and y ahead. mouse: in pixels. stick: −1 to 1. turn: to the right, in radians, for a run that pans.
    public void Frame(GroundCamera walker, float2 move, bool runs, bool jumps, float2 mouse, float2 stick, double turn, LookSettings look, double seconds)
    {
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
        body.Input = new CharacterInput { Move = eyes.WayOf(move), Run = runs, Jump = jumps };
        Advance(seconds);
        eyes.Follow(body.ViewPosition, body.Up, body.Footing == Footing.Ground ? body.GroundNormal : null, seconds);

        var eye = eyes.Camera.Position.Offset;
        walker.StandAt(eye, eyes.Heading);
        walker.Pitch = eyes.Pitch;
        walker.EyeHeight = Math.Max(0.05, eye.Length() - _radius - walker.StandHeight);
        (_direction, _heading, _pitch) = (walker.Direction, walker.Heading, walker.Pitch);
    }

    private static Func<GenContext, PhysicsDescription> Trunk(TreeRecipe tree)
    {
        // Limbs would stop a head that sees only leaves.
        var trunk = tree with { Colliders = TreeColliders.Trunk };
        return context => new TreeColliderGenerator().Generate(trunk, context);
    }

    private static Func<GenContext, PhysicsDescription> Rock(RockRecipe rock) => context => new RockColliderGenerator().Generate(rock, context);

    private void Enter(object what, FrameId frame, double radius, double pull)
    {
        Leave();
        (_standsFor, _radius) = (what, radius);
        _scene = new PhysicsScene(new UniversePosition(frame, new double3(0, 0, radius)), Gravity.OnSurface(radius, pull), logger: logger);
        _direction = default;
    }

    private void Advance(double seconds)
    {
        var start = game.Time.GetTimestamp();
        _scene!.Advance(TimeSpan.FromSeconds(seconds));
        var took = game.Time.GetElapsedTime(start);
        _longest = took > _longest ? took : _longest;
        _frames++;
    }

    [LoggerMessage(1, LogLevel.Information, "The player's body took {Frames} Frames here, at most {Longest:F3} ms of the main thread in one, and leaves {Chunks} Surface Chunks")]
    private static partial void LogLeft(ILogger logger, int frames, double longest, int chunks);

    // Goes where the Ground Camera is, if somebody moved it: at rest, feet on the ground or, in deep water, as deep as it floats.
    private void GoWhere(GroundCamera walker)
    {
        var isThere = _character is not null && (walker.Direction - _direction).LengthSquared() < SamePlace;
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
        }

        // Made with the player's next own step: who only follows needs none.
        _eyes = null;
        (_direction, _heading, _pitch) = (walker.Direction, walker.Heading, walker.Pitch);
    }

    // The wall and the tower as their pieces are made, one a Frame.
    private void TakeStructure()
    {
        if (_structures is { } built && _built < built.Pieces)
        {
            var (colliders, at, turn) = built.CollidersOf(_built++);
            _scene!.AddStatic(colliders, new UniversePosition(_scene.Origin.Frame, at), turn);
        }
    }
}
