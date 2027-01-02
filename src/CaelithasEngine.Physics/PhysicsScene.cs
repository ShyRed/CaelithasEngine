using System.Runtime.InteropServices;
using Brutal.JoltApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shape = Brutal.JoltApi.Shape;

namespace CaelithasEngine.Physics;

/// <summary>How a <see cref="PhysicsScene"/> runs.</summary>
public sealed record PhysicsSceneOptions
{
    /// <summary>The most bodies at once: Surface Chunks and everything from <see cref="PhysicsScene.AddStatic"/> and
    /// <see cref="PhysicsScene.AddMoving"/>.</summary>
    public int MaxBodies { get; init; } = 16_384;

    /// <summary>The scene moves its origin to its Characters once they are this far from it, in metres. Null where a Zone
    /// decides that and <see cref="PhysicsScene.Shift"/> follows it.</summary>
    /// <remarks>Jolt reckons in single precision, so far from the origin steps get coarse.</remarks>
    public double? RecentreDistance { get; init; } = 1_000;

    /// <summary>The most steps one <see cref="PhysicsScene.Advance"/> takes after a hitch; what is left of the time is
    /// dropped.</summary>
    public int MaxCatchUp { get; init; } = 5;
}

/// <summary>Where Characters walk and things are in their way: one for each Zone, with an origin of its own nearby.</summary>
/// <remarks>
/// <para>
/// Optional like every part of it: nothing makes a scene unless a game does, and what isn't added costs nothing. It takes
/// ground (<see cref="AddGround(IExactGround, GenerationPool, GroundColliderOptions)"/>), fixed things (<see cref="AddStatic"/>), things
/// that go where the game says (<see cref="AddMoving"/>) and Characters (<see cref="AddCharacter"/>).
/// </para>
/// <para>
/// All positions are Universe Positions in the frame of <see cref="Origin"/>. With ground that is the body's own, whose
/// origin is the body's centre.
/// </para>
/// <para>
/// It steps at a fixed <see cref="StepsPerSecond"/>, so what happens doesn't depend on the Frame rate. A game that draws
/// calls <see cref="Advance"/> each Frame, and an Authority <see cref="Step"/> as often as fits its Tick.
/// </para>
/// <para>
/// A scene is one Zone: its Characters are within some kilometres of each other. Farther from the origin than
/// <see cref="FarFromOrigin"/> single precision makes steps coarse, and no origin serves two groups that far apart. Give each a scene
/// of its own, as a Zone splits. The scene warns once.
/// </para>
/// <para>One thread owns a scene and everything in it. A step allocates nothing.</para>
/// </remarks>
/// <example>
/// <code>
/// using var scene = new PhysicsScene(spawn, Gravity.OnSurface(radius: 6_371_000, acceleration: 9.81));
/// scene.AddGround(body.Ground, game.Generation);
/// scene.AddStatic(rock.Physics, rockPosition, rockRotation, Layers.Solid);
/// var player = scene.AddCharacter(spawn);
///
/// // Each Frame:
/// player.Input = new CharacterInput { Move = ahead, Run = isRunning, Jump = wasPressed };
/// scene.Advance(elapsed);
/// Show(player.ViewPosition);
/// </code>
/// </example>
public sealed partial class PhysicsScene : IDisposable
{
    /// <summary>The fixed rate of steps.</summary>
    public const int StepsPerSecond = 60;

    /// <summary>How far from the origin, in metres, steps are still fine enough: a Zone splits before.</summary>
    public const double FarFromOrigin = 4_000;

    private readonly PhysicsSceneOptions _options;
    private readonly ILogger _logger;
    private readonly ObjectLayers _layers;
    private readonly PhysicsSystem _system;
    private readonly BodyInterface _bodies;
    private readonly TempAllocatorImplWithMallocFallback _temp;
    private readonly BroadPhaseLayerFilter _anyTree;
    private readonly BodyFilter _anyBody;
    private readonly ShapeFilter _anyShape;
    private readonly List<Character> _characters = [];
    private readonly List<LongBody> _longBodies = [];
    private readonly Dictionary<StaticBody, Placed> _statics = [];
    private readonly List<MovingBody> _moving = [];
    private readonly Dictionary<(PhysicsDescription Description, float Scale), SharedShape> _shapes = [];

    // In ticks of TimeSpan times steps a second, so that no rate drifts.
    private long _accumulated;
    private ulong _placed;
    private bool _isUnsorted;
    private bool _hasWarned;
    private bool _isDisposed;

    /// <summary>Makes an empty scene.</summary>
    /// <param name="origin">Where its origin is: near whoever will be in it, such as the Zone's.</param>
    /// <param name="gravity">What pulls.</param>
    /// <param name="options">How it runs; the defaults when null.</param>
    /// <param name="logger">Hears of ground that can't be made and of Characters too far apart; nobody when null.</param>
    /// <exception cref="ArgumentException">The origin is in a Galaxy or the Universe root, where a scene has no
    /// place.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is outside what makes sense.</exception>
    public PhysicsScene(UniversePosition origin, Gravity gravity, PhysicsSceneOptions? options = null, ILogger? logger = null)
    {
        _options = options ?? new PhysicsSceneOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.MaxBodies, nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.MaxCatchUp, nameof(options));
        if (_options.RecentreDistance is { } distance && !(distance > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(options), distance, "The scene recentres itself after a distance above 0, or never when it is null.");
        }

        if (origin.Sector != default)
        {
            throw new ArgumentException($"{origin} is in a Sector. Give a position in a body's frame, a Star System or a Zone.", nameof(origin));
        }

        (Origin, Gravity, _logger) = (origin, gravity, logger ?? NullLogger.Instance);
        JoltLibrary.EnsureStarted();
        _layers = new ObjectLayers();
        _system = PhysicsSystem.Create();
        _layers.Init(_system, _options.MaxBodies);
        _bodies = _system.GetBodyInterfaceNoLock();
        _temp = TempAllocatorImplWithMallocFallback.Create(1 << 20);
        _anyTree = BroadPhaseLayerFilter.Create();
        _anyBody = BodyFilter.Create();
        _anyShape = ShapeFilter.Create();
    }

    /// <summary>The scene's origin, which moves with whoever is in it (<see cref="PhysicsSceneOptions.RecentreDistance"/>).
    /// Its frame never changes.</summary>
    public UniversePosition Origin { get; private set; }

    /// <summary>What pulls in it.</summary>
    public Gravity Gravity { get; set; }

    /// <summary>The ground it was given, or null.</summary>
    public GroundColliders? Ground { get; private set; }

    /// <summary>Everybody in it, in the order they came.</summary>
    public ReadOnlySpan<Character> Characters => CollectionsMarshal.AsSpan(_characters);

    /// <summary>Every Long Body in it, in the order they came.</summary>
    public ReadOnlySpan<LongBody> LongBodies => CollectionsMarshal.AsSpan(_longBodies);

    internal PhysicsSystem Jolt => _system;

    internal ObjectLayers ObjectLayers => _layers;

    // How far the time is between the last two steps, 0 to 1.
    internal double Blend { get; private set; } = 1;

    /// <summary>Gives the scene the ground of the body it is on: a mesh for each Surface Chunk around its
    /// Characters.</summary>
    /// <param name="ground">The body's exact ground.</param>
    /// <param name="pool">Builds the meshes: <c>game.Generation</c>.</param>
    /// <param name="options">How far around a Character there is ground; the defaults when null.</param>
    /// <exception cref="InvalidOperationException">It has ground already. Make a scene for each body.</exception>
    public GroundColliders AddGround(IExactGround ground, GenerationPool pool, GroundColliderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(pool);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (Ground is not null)
        {
            throw new InvalidOperationException("This Physics Scene has ground already. Make a scene for each Orbital Body.");
        }

        return Ground = new GroundColliders(this, ground, pool, options ?? new GroundColliderOptions(), _logger);
    }

    /// <summary><inheritdoc cref="AddGround(IExactGround, GenerationPool, GroundColliderOptions)" path="/summary"/></summary>
    /// <param name="surface">A Surface that is final everywhere, such as a terrain Generator's.</param>
    /// <param name="pool">Builds the meshes: <c>game.Generation</c>.</param>
    /// <param name="options">How far around a Character there is ground; the defaults when null.</param>
    /// <exception cref="ArgumentException">The Surface is only for looking at. Give the body's exact ground.</exception>
    /// <exception cref="InvalidOperationException">It has ground already. Make a scene for each body.</exception>
    public GroundColliders AddGround(ISurface surface, GenerationPool pool, GroundColliderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if (surface.IsForLookingOnly)
        {
            throw new ArgumentException("This Surface is only for looking at, as finer ground takes its place later. Give the body's IExactGround.", nameof(surface));
        }

        return AddGround(new WholeGround(surface), pool, options);
    }

    /// <summary>Puts something fixed in the scene, with the colliders its Generator gave it.</summary>
    /// <remarks>The same description at the same scale is made into a shape once, however often it stands here. Content
    /// without colliders is fine: it gets <see cref="StaticBody.None"/>.</remarks>
    /// <param name="description">The colliders, such as a mesh's or a tree's.</param>
    /// <param name="position">Where its own origin is.</param>
    /// <param name="rotation">How it is turned; not at all by default.</param>
    /// <param name="layers">The layers it is on; <see cref="Layers.Solid"/> when null.</param>
    /// <param name="scale">Its size against the description's.</param>
    /// <exception cref="ArgumentOutOfRangeException">The scale isn't above 0.</exception>
    /// <exception cref="InvalidOperationException">The scene is full (<see cref="PhysicsSceneOptions.MaxBodies"/>).</exception>
    public StaticBody AddStatic(PhysicsDescription description, in UniversePosition position, doubleQuat? rotation = null, LayerMask? layers = null, float scale = 1)
    {
        var place = PlaceOf(position);
        if (Place(description, place, TurnOf(rotation), layers, scale, MotionType.Static) is not { } body)
        {
            return StaticBody.None;
        }

        var handle = new StaticBody(++_placed);
        _statics.Add(handle, new Placed(body, place, (description, scale)));
        return handle;
    }

    /// <summary>Puts something in the scene that goes where the game says (<see cref="MovingBody.MoveTo"/>), such as a creature or a
    /// gate: it stops Characters and pushes them aside.</summary>
    /// <remarks>Shapes are shared as for <see cref="AddStatic"/>. Content without colliders is fine: nothing meets it.</remarks>
    /// <param name="description">The colliders, about its own origin.</param>
    /// <param name="position">Where its own origin is.</param>
    /// <param name="rotation">How it is turned; not at all by default.</param>
    /// <param name="layers">The layers it is on; <see cref="Layers.Solid"/> when null.</param>
    /// <param name="scale">Its size against the description's.</param>
    /// <exception cref="ArgumentOutOfRangeException">The scale isn't above 0.</exception>
    /// <exception cref="InvalidOperationException">The scene is full (<see cref="PhysicsSceneOptions.MaxBodies"/>).</exception>
    public MovingBody AddMoving(PhysicsDescription description, in UniversePosition position, doubleQuat? rotation = null, LayerMask? layers = null, float scale = 1)
    {
        var (place, turn) = (PlaceOf(position), TurnOf(rotation));
        var body = Place(description, place, turn, layers, scale, MotionType.Kinematic);
        var moving = new MovingBody(this, _bodies, body, place, turn, (description, scale));
        _moving.Add(moving);
        return moving;
    }

    /// <summary>Takes something that moves out again. It can't be used after it.</summary>
    /// <returns>False when it isn't in the scene.</returns>
    public bool Remove(MovingBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!_moving.Remove(body))
        {
            return false;
        }

        if (body.Body is { } made)
        {
            DestroyBody(made, body.Shape);
        }

        return true;
    }

    /// <summary>Takes something fixed out again.</summary>
    /// <returns>False when it isn't in the scene any more, or is <see cref="StaticBody.None"/>.</returns>
    public bool Remove(StaticBody body)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!_statics.Remove(body, out var placed))
        {
            return false;
        }

        DestroyBody(placed.Body, placed.Shape);
        return true;
    }

    /// <summary>Puts somebody in the scene who walks.</summary>
    /// <param name="position">Where their feet are.</param>
    /// <param name="settings">Their size and what they can do; the defaults when null.</param>
    /// <exception cref="ArgumentOutOfRangeException">A setting is outside what makes sense.</exception>
    public Character AddCharacter(in UniversePosition position, CharacterSettings? settings = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        var character = new Character(this, PlaceOf(position), settings ?? new CharacterSettings());
        _characters.Add(character);
        return character;
    }

    /// <summary>Whether somebody fits in at a place without standing in a trunk, a rock or a wall: ask before a start, a landing or
    /// a teleport, and try another place if not. Who is put into something is pushed out over some steps.</summary>
    /// <remarks>The ground doesn't count. What stands on it does only once it is there (<see cref="GroundColliders.StateAt"/>). It makes a
    /// Character for the question, so it isn't for every Frame.</remarks>
    /// <param name="position">Where their feet would be.</param>
    /// <param name="settings">Their size and what stops them; the defaults when null.</param>
    /// <exception cref="ArgumentException">The position is in another frame than the scene.</exception>
    public bool HasRoom(in UniversePosition position, CharacterSettings? settings = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        settings ??= new CharacterSettings();
        var asked = new Character(this, PlaceOf(position), settings with { CollidesWith = settings.CollidesWith.Except(Layers.Ground) });
        try
        {
            return !asked.IsInsideSomething();
        }
        finally
        {
            asked.Dispose();
        }
    }

    /// <summary>The nearest place to one where somebody has room, that one first: for who gets off or out of something beside a wall or among rocks, or comes into a room that is full.</summary>
    /// <remarks>It is on the ground or on what lies there, up or down by half their height at most, and never behind a wall: the way there from where they are is free. It looks at some 60 places, so it isn't for every Frame.</remarks>
    /// <param name="position">Where their feet would rather be.</param>
    /// <param name="from">Where the middle of their body is now, such as on the saddle.</param>
    /// <param name="reach">How far from the place it may be, in metres.</param>
    /// <param name="settings">Their size and what stops them; the defaults when null.</param>
    /// <returns>Where their feet can be, or null where there is no room.</returns>
    /// <exception cref="ArgumentException">A position is in another frame than the scene.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The reach isn't from 0 to 5 m.</exception>
    public UniversePosition? RoomNear(in UniversePosition position, in UniversePosition from, double reach, CharacterSettings? settings = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!(reach is >= 0 and <= 5))
        {
            throw new ArgumentOutOfRangeException(nameof(reach), reach, "Room is looked for up to 5 m away.");
        }

        settings ??= new CharacterSettings();
        var (wanted, middle) = (PlaceOf(position), PlaceOf(from));
        var pull = Gravity.At(wanted);
        var up = pull.Length() > 0 ? pull * (-1 / pull.Length()) : new double3(0, 1, 0);
        var right = double3.Normalize(double3.Cross(up, Math.Abs(up.Y) < 0.9 ? new double3(0, 1, 0) : new double3(1, 0, 0)));
        var ahead = double3.Cross(right, up);
        var filter = FilterOf(settings.CollidesWith);
        var asked = new Character(this, wanted, settings with { CollidesWith = settings.CollidesWith.Except(Layers.Ground) });
        try
        {
            const double Apart = 0.25;
            const int Sides = 12;
            for (var aside = 0.0; aside <= reach + 1e-9; aside += Apart)
            {
                for (var i = 0; i < (aside == 0 ? 1 : Sides); i++)
                {
                    var (sin, cos) = Math.SinCos(i * 2 * Math.PI / Sides);
                    var there = wanted + (((right * cos) + (ahead * sin)) * aside);
                    if (FeelDown(there, up, settings.Height / 2, settings.Height / 2, 0.08f, filter) is not { } rise)
                    {
                        continue;
                    }

                    there += up * (rise + 0.02);
                    var way = there + (up * (settings.Height * 0.6)) - middle;
                    asked.Teleport(new UniversePosition(Origin.Frame, there));
                    if (!asked.IsInsideSomething() && MeetsBall(middle, way, 0.1, filter) is null)
                    {
                        return new UniversePosition(Origin.Frame, there);
                    }
                }
            }

            return null;
        }
        finally
        {
            asked.Dispose();
        }
    }

    /// <summary>Takes somebody out of the scene. They can't be used after it.</summary>
    /// <returns>False when they aren't in it.</returns>
    public bool Remove(Character character)
    {
        ArgumentNullException.ThrowIfNull(character);
        if (!_characters.Remove(character))
        {
            return false;
        }

        character.Dispose();
        Ground?.LookAgain();
        return true;
    }

    /// <summary>Puts something long in the scene that is steered, such as a horse or a hand cart.</summary>
    /// <param name="position">The ground in the middle between its feet.</param>
    /// <param name="heading">Which way it faces, of any length; only the part along the ground counts.</param>
    /// <param name="settings">Its size and how it goes; the defaults when null.</param>
    /// <exception cref="ArgumentException">The position is in another frame than the scene, or the heading points straight up or down.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A setting is outside what makes sense.</exception>
    public LongBody AddLongBody(in UniversePosition position, double3 heading, LongBodySettings? settings = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        var body = new LongBody(this, PlaceOf(position), heading, settings ?? new LongBodySettings());
        _longBodies.Add(body);
        return body;
    }

    /// <summary>Whether something long fits in at a place without standing in a trunk, a rock or a wall, as
    /// <see cref="HasRoom(in UniversePosition, CharacterSettings)"/> says for a Character.</summary>
    /// <param name="position">Where the middle between its feet would be.</param>
    /// <param name="heading">Which way it would face.</param>
    /// <param name="settings">Its size and what stops it; the defaults when null.</param>
    /// <exception cref="ArgumentException">The position is in another frame than the scene, or the heading points straight up or down.</exception>
    public bool HasRoom(in UniversePosition position, double3 heading, LongBodySettings? settings = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        settings ??= new LongBodySettings();
        var asked = new LongBody(this, PlaceOf(position), heading, settings with { CollidesWith = settings.CollidesWith.Except(Layers.Ground) });
        try
        {
            return !asked.IsInsideSomething();
        }
        finally
        {
            asked.Dispose();
        }
    }

    /// <summary>Takes something long out of the scene. It can't be used after it.</summary>
    /// <returns>False when it isn't in it.</returns>
    public bool Remove(LongBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!_longBodies.Remove(body))
        {
            return false;
        }

        body.Dispose();
        Ground?.LookAgain();
        return true;
    }

    /// <summary>Takes the steps that are due after some time, for a game that draws. Characters are then seen between the last
    /// two (<see cref="Character.ViewPosition"/>).</summary>
    /// <param name="elapsed">The time since the last call, such as the Frame's.</param>
    /// <returns>How many steps it took, 0 to <see cref="PhysicsSceneOptions.MaxCatchUp"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The time is negative.</exception>
    [HotPath]
    public int Advance(TimeSpan elapsed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        Begin();
        var before = _accumulated;
        var time = Math.Min(elapsed.Ticks, TimeSpan.TicksPerHour) * StepsPerSecond;
        _accumulated += time;
        var due = _accumulated / TimeSpan.TicksPerSecond;
        _accumulated -= due * TimeSpan.TicksPerSecond;
        var most = Math.Min(due, _options.MaxCatchUp);
        for (var i = 1; i <= most; i++)
        {
            // After a hitch the steps there are share all of the way.
            StepOnce(most < due ? i / (double)most : ((i * TimeSpan.TicksPerSecond) - before) / (double)time, time / (double)TimeSpan.TicksPerSecond);
        }

        due = most;
        Arrive();

        Blend = _accumulated / (double)TimeSpan.TicksPerSecond;
        return (int)due;
    }

    /// <summary>Takes one step of 1/<see cref="StepsPerSecond"/> s, for an Authority.</summary>
    [HotPath]
    public void Step()
    {
        Begin();
        StepOnce(part: 1, steps: 1);
        Arrive();
        Blend = 1;
    }

    /// <summary>Moves the origin; everything keeps its Universe Position. For a Zone that rebased: hand on
    /// <see cref="ZoneEvent.Shift"/>.</summary>
    /// <param name="by">How far, in the scene's frame.</param>
    [HotPath]
    public void Shift(double3 by)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        Origin = Origin with { Offset = Origin.Offset + by };
        Ground?.Replace(_bodies);
        foreach (var placed in _statics.Values)
        {
            _bodies.SetPosition(placed.Body, ToLocal(placed.Position), Activation.DontActivate);
        }

        foreach (var moving in _moving)
        {
            moving.Replace();
        }

        foreach (var character in _characters)
        {
            character.Replace();
        }

        foreach (var body in _longBodies)
        {
            body.Replace();
        }

        _isUnsorted = true;
    }

    /// <summary>Ends the scene and everything in it.</summary>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        Ground?.Dispose();
        foreach (var character in _characters)
        {
            character.Dispose();
        }

        _characters.Clear();
        foreach (var body in _longBodies)
        {
            body.Dispose();
        }

        _longBodies.Clear();
        _system.Dispose();
        foreach (var shared in _shapes.Values)
        {
            shared.Shape.Dispose();
        }

        _shapes.Clear();
        _statics.Clear();
        _moving.Clear();
        EndQueries();
        _anyShape.Dispose();
        _anyBody.Dispose();
        _anyTree.Dispose();
        _temp.Dispose();
        _layers.Dispose();
    }

    internal float3 ToLocal(double3 place) => Axes.ToFloat(place - Origin.Offset);

    // Whether the ground there is made; also without any, where nobody waits for it.
    internal bool HasGroundAt(double3 place) => Ground is not { } ground || ground.Carries(place);

    internal double3 PlaceOf(in UniversePosition position) => position.Frame == Origin.Frame
        ? position.Offset
        : throw new ArgumentException($"{position} is in another frame than this Physics Scene, which is in {Origin.Frame}. Convert it first (ReferenceFrames.Convert).", nameof(position));

    internal uint CreateStatic(Shape shape, double3 place, floatQuat rotation, LayerMask layers) => Create(shape, place, rotation, layers, MotionType.Static);

    private static floatQuat TurnOf(doubleQuat? rotation) => rotation is { } turn ? Axes.ToFloat(turn) : floatQuat.Identity;

    // A body of a description's colliders, whose shape all that are alike share; null without any.
    private uint? Place(PhysicsDescription description, double3 place, floatQuat turn, LayerMask? layers, float scale, MotionType motion)
    {
        ArgumentNullException.ThrowIfNull(description);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!(scale > 0 && float.IsFinite(scale)))
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "A scale is a finite number above 0.");
        }

        var key = (description, scale);
        if (!_shapes.TryGetValue(key, out var shared))
        {
            if (ColliderShapes.Build(description, scale) is not { } shape)
            {
                return null;
            }

            shared = new SharedShape(shape);
            _shapes.Add(key, shared);
        }

        try
        {
            var body = Create(shared.Shape, place, turn, layers ?? Layers.Solid, motion);
            shared.Users++;
            return body;
        }
        finally
        {
            Forget(key, shared);
        }
    }

    private uint Create(Shape shape, double3 place, floatQuat rotation, LayerMask layers, MotionType motion)
    {
        using var settings = BodyCreationSettings.Create(shape, ToLocal(place), rotation, motion, _layers.Of(layers, LayerMask.None, motion != MotionType.Static));
        var body = _bodies.CreateAndAddBody(settings, Activation.DontActivate);
        if (body == uint.MaxValue)
        {
            throw new InvalidOperationException($"This Physics Scene is full with {_options.MaxBodies} bodies. Raise PhysicsSceneOptions.MaxBodies, or remove what is far from everybody.");
        }

        _isUnsorted = true;
        return body;
    }

    internal void DestroyBody(uint body)
    {
        _bodies.RemoveBody(body);
        _bodies.DestroyBody(body);
    }

    private void DestroyBody(uint body, (PhysicsDescription Description, float Scale) shape)
    {
        DestroyBody(body);
        var shared = _shapes[shape];
        shared.Users--;
        Forget(shape, shared);
    }

    [HotPath]
    internal void Move(CharacterVirtual character, DefaultObjectLayerFilter filter, float seconds, in CharacterVirtual.ExtendedUpdateSettings settings) =>
        character.ExtendedUpdate(seconds, float3.Zero, in settings, _anyTree, filter, _anyBody, _anyShape, _temp);

    [HotPath]
    internal bool Stick(CharacterVirtual character, DefaultObjectLayerFilter filter, float3 down) =>
        character.StickToFloor(down, _anyTree, filter, _anyBody, _anyShape, _temp);

    internal void Refresh(CharacterVirtual character, DefaultObjectLayerFilter filter) =>
        character.RefreshContacts(_anyTree, filter, _anyBody, _anyShape, _temp);

    // Whether a body is the ground's and nothing that stands on it.
    [HotPath]
    internal bool IsGround(uint body) => _layers.On(_bodies.GetObjectLayer(body)) == Layers.Ground;

    // Whether a character is deeper in something fixed than so much, in metres, as of its last contacts.
    [HotPath]
    internal bool IsInsideFixed(CharacterVirtual character, float depth)
    {
        foreach (ref readonly var contact in character.GetActiveContacts())
        {
            if (contact.Distance < -depth && _bodies.GetMotionType(contact.BodyB) == MotionType.Static)
            {
                return true;
            }
        }

        return false;
    }

    // How deep a character's shape would be in something at a place of the scene's own and turned so, in metres, and which way that has to give: below 0 it is that far off, and
    // it is 2 cm where nothing is that near.
    [HotPath]
    internal float DepthOf(CharacterVirtual character, float3 place, floatQuat turn, Shape shape, DefaultObjectLayerFilter filter, out float3 axis)
    {
        if (character.CheckCollisionClosest(place, turn, float3.Zero, 0, shape, place, out var hit, _anyTree, filter, _anyBody, _anyShape))
        {
            axis = hit.PenetrationAxis;
            return hit.PenetrationDepth;
        }

        axis = default;
        return -character.GetCharacterPadding();
    }

    // Lets a shape go that nobody uses.
    private void Forget((PhysicsDescription Description, float Scale) key, SharedShape shared)
    {
        if (shared.Users == 0)
        {
            shared.Shape.Dispose();
            _shapes.Remove(key);
        }
    }

    private void Begin()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        Recentre();
        WarnOfFar();
        Ground?.Update();
        if (_isUnsorted)
        {
            // Bodies come one at a time, and a tree grown that way is slow to search until it is made anew.
            _isUnsorted = false;
            _system.OptimizeBroadPhase();
        }

        foreach (var character in _characters)
        {
            character.LandingSpeed = 0;
        }
    }

    private void Recentre()
    {
        if (_options.RecentreDistance is not { } distance || _characters.Count + _longBodies.Count == 0)
        {
            return;
        }

        var sum = default(double3);
        foreach (var character in _characters)
        {
            sum += character.Place - Origin.Offset;
        }

        foreach (var body in _longBodies)
        {
            sum += body.Place - Origin.Offset;
        }

        var middle = sum / (_characters.Count + _longBodies.Count);
        if (middle.Length() >= distance)
        {
            Shift(middle);
        }
    }

    private void WarnOfFar()
    {
        foreach (var character in _characters)
        {
            WarnOfFar(character.Place);
        }

        foreach (var body in _longBodies)
        {
            WarnOfFar(body.Place);
        }
    }

    private void WarnOfFar(double3 place)
    {
        var distance = double3.Distance(place, Origin.Offset);
        if (!_hasWarned && distance > FarFromOrigin)
        {
            _hasWarned = true;
            LogFar(_logger, distance / 1_000);
        }
    }

    [LoggerMessage(1, LogLevel.Warning, "A Character is {Kilometres:F1} km from its Physics Scene's origin, where steps get coarse. Characters that far apart need a scene each, as Zones split")]
    private static partial void LogFar(ILogger logger, double kilometres);

    // part: how far this step's time is on the way to where what moves is to be, which takes so many steps in all.
    private void StepOnce(double part, double steps)
    {
        foreach (var moving in _moving)
        {
            moving.Begin(part, steps);
        }

        foreach (var character in _characters)
        {
            character.Step();
        }

        foreach (var body in _longBodies)
        {
            body.Step();
        }

        foreach (var moving in _moving)
        {
            moving.End();
        }
    }

    private void Arrive()
    {
        foreach (var moving in _moving)
        {
            moving.Arrive();
        }
    }

    private readonly record struct Placed(uint Body, double3 Position, (PhysicsDescription Description, float Scale) Shape);

    private sealed class SharedShape(Shape shape)
    {
        public Shape Shape { get; } = shape;

        public int Users { get; set; }
    }
}
