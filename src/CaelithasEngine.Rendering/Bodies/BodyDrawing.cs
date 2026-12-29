using System.Collections.Immutable;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Bodies;

/// <summary>Draws the generated body the first View is at, as <c>game.BodyDrawing</c>
/// (<see cref="BodyDrawingFeatures.UseBodyDrawing"/>): its ground, sea and air.</summary>
/// <remarks>
/// <para>
/// A body in <c>game.Bodies</c> appears with its first shape. Its coarse map takes that shape's place as soon as it is made,
/// and exact ground takes the map's place where the View is, each over <see cref="TerrainOptions.ChangeSeconds"/>. A body
/// that is removed is gone in the next Frame, and with it the memory it took. One that replaces another on the same radius
/// and with the same sea grows out of it.
/// </para>
/// <para>
/// <b>One body at a time,</b> as a terrain takes some 295 MB on the GPU, and 331 with a sea: the one that looks largest from the <b>first</b>
/// View's camera. The other Views show that one too. The rest isn't drawn yet, and a body appears within 100 radii and
/// goes beyond 125. Going from one body to another frees the one and adds the other, for which the GPU goes idle.
/// </para>
/// <para>
/// It gets ready as soon as a body with a place is in the list, also while it is off: a graphics driver that hasn't seen the
/// shaders before takes seconds. What only changing ground needs is made on a thread of its own, and no body is drawn before
/// that (<see cref="IsReady"/>). What every terrain needs is made in that Frame, unless the renderer has drawn one before: a
/// game without any other terrain adds its first body behind a loading Screen.
/// </para>
/// <para>
/// It draws bodies whose <see cref="BodyPlace.Frames"/> are <see cref="Renderer.Frames"/>, at the start of each rendered
/// Frame, after all other Frame Systems that run before the renderer. All members belong to the main thread.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // In a Frame System, before the camera is placed. The camera rides along while the ground changes:
/// if (game.BodyDrawing.Terrain is { } terrain) { walker.Surface = terrain.Surface; }
/// </code>
/// </example>
public sealed class BodyDrawing : IDisposable
{
    // Higher up nobody lands soon.
    private const double AskingHeight = 1_000_000;

    // The least a body is drawn at: its radius over the distance to its centre.
    private const double LeastSize = 0.01;

    // Another body has to look this much larger than the one drawn, so that the way between two switches once.
    private const double Larger = 1.25;

    private readonly Renderer _renderer;
    private readonly BodyList _bodies;
    private readonly GroundWant[] _wants = new GroundWant[GroundAhead.MostWants];
    private int _wanted;
    private bool _isLow;

    // Whether the ground drawn, or being faded to, is the body's own coarse map or what became of it, so that its steps follow.
    private bool _isMapped;
    private double3 _eye;
    private long? _seenAt;
    private double3 _velocity;
    private BodyScatterPlacer? _placer;

    internal BodyDrawing(Renderer renderer, BodyList bodies) => (_renderer, _bodies) = (renderer, bodies);

    /// <summary>What each body looks like, asked once when it begins to be drawn; <see cref="BodyLook.Of"/> at first.</summary>
    public Func<Body, BodyLook> Look
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = BodyLook.Of;

    /// <summary>Whether it draws. Turn it off for a game that shows bodies its own way (<see cref="Renderer.AddTerrain"/>): what
    /// was drawn is taken away, its memory too.</summary>
    public bool IsOn { get; set; } = true;

    /// <summary>Whether it can draw a body as soon as one is near. False at first, and for some seconds more after a body with a
    /// place joined the list where the graphics driver has to compile the shaders. Wait for it before cutting to a body, or
    /// there is no ground until then.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Whether it asks for the body's exact ground where the first View is and where it is going
    /// (<see cref="GroundAhead"/>), once it is lower than 1,000 km. Turn it off where the game asks itself
    /// (<see cref="BodyGround.Want"/>), such as for a player who isn't at the camera: only one of the two may.</summary>
    public bool AsksForGround { get; set; } = true;

    /// <summary>The body drawn; null while there is none.</summary>
    public Body? Body { get; private set; }

    /// <summary>Its ground and sea.</summary>
    public TerrainInstance? Terrain { get; private set; }

    /// <summary>Its Atmosphere, an empty one for a body without air; null only where its look has no
    /// <see cref="BodyLook.Air"/>.</summary>
    public AtmosphereInstance? Atmosphere { get; private set; }

    /// <summary>What lies and grows on the body drawn: its look's (<see cref="BodyLook.Scatter"/>) until set. Another list, such as
    /// for another Quality, is placed anew.</summary>
    public ImmutableArray<BodyScatter> Scatter
    {
        get;
        set => field = value.IsDefault ? [] : value;
    } = [];

    /// <summary>Whether all of <see cref="Scatter"/> in reach is placed and drawn. True while there is none, from high up, and where no exact
    /// ground is coming.</summary>
    public bool IsScatterSettled =>
        Scatter.IsEmpty || Body is not { } body || (_placer?.IsSettled(AsksForGround) ?? (!_isLow || !AsksForGround || HasNoGround(body)));

    // Instances of Scatter that are placed.
    internal long ScatterInstances => _placer?.Instances ?? 0;

    /// <summary>Whether the body's ground is as good as it gets here: made from its coarse map, exact where
    /// <see cref="AsksForGround"/> asked for it, and at rest. What can't be made isn't waited for. False while no body is
    /// drawn.</summary>
    /// <remarks>Its Surface Chunks may still stream in (<see cref="TerrainInstance.Stats"/>).</remarks>
    public bool IsSettled =>
        Body is { Bake: not null, Ground: var ground } && Terrain is { IsChanging: false }
        && (_isMapped ? !AsksForGround || !_isLow || (ground is not null && IsDrawnExact(ground)) : HasNoGround(Body));

    // At the start of a rendered Frame, before anything of it is prepared. Allocates nothing while the body stays and its ground
    // doesn't change.
    [HotPath]
    internal void Advance(TimeProvider time)
    {
        IsReady = IsReady || (HasPlacedBody() && _renderer.PrepareChangingTerrain());
        var view = _renderer.FirstView;
        var frames = _renderer.Frames;
        var eye = default(double3);
        var body = IsOn && IsReady && view is not null && frames is not null ? Find(view.Camera.Position, frames, out eye) : null;
        if (!ReferenceEquals(body, Body) || (body is null && Terrain is not null))
        {
            GoTo(body);
        }

        if (body is null || !ReferenceEquals(body, Body) || Terrain is not { } terrain)
        {
            return;
        }

        // Its maps stay, or come back if they rest. After a Frame of many seconds they may have gone: what is drawn stays until then.
        _bodies.Want(body);
        _isMapped &= body.Ground is not null;
        Follow(view!, eye, time);
        Want(body);
        Place(body, terrain);
        if (terrain.IsChanging)
        {
            return;
        }

        if (_isMapped)
        {
            if (body.Ground!.TryStep(out var step))
            {
                terrain.ChangeTo(step);
            }
        }
        else if (body.Ground?.Drawn is { } map)
        {
            GoToMap(terrain, map);
        }
    }

    // The renderer ends it before itself: placing runs on threads that outlive both.
    void IDisposable.Dispose()
    {
        _placer?.Dispose();
        _placer = null;
    }

    // On exact ground alone. Ground made again for a body whose maps had gone is another, with the same bits.
    private void Place(Body body, TerrainInstance terrain)
    {
        if (_placer is not null && (!ReferenceEquals(_placer.Ground, body.Ground) || _placer.Scatters != Scatter))
        {
            _placer.Dispose();
            _placer = null;
        }

        if (_placer is null && !Scatter.IsEmpty && _isLow && body.Ground is { } ground)
        {
            _placer = new BodyScatterPlacer(_renderer, _renderer.Generation, ground, new UniversePosition(body.Frame, default), Scatter);
        }

        _placer?.Advance(_eye, terrain.Surface);
    }

    private bool HasPlacedBody()
    {
        foreach (var body in _bodies)
        {
            if (body.Place is not null)
            {
                return true;
            }
        }

        return false;
    }

    private Body? Find(in UniversePosition camera, ReferenceFrames frames, out double3 eye)
    {
        var (found, largest) = ((Body?)null, LeastSize);
        eye = default;
        if (!frames.Contains(camera.Frame))
        {
            // A View of its own, such as a menu's: it needs no way to any body.
            return null;
        }

        foreach (var body in _bodies)
        {
            if (!ReferenceEquals(body.Place?.Frames, frames) || !frames.Contains(body.Frame) || !(CanDraw(body) || IsInItsPlace(body)))
            {
                continue;
            }

            var position = frames.Convert(camera, body.Frame).Offset;
            var size = body.Recipe.Radius / Math.Max(position.Length(), 1) * (ReferenceEquals(body, Body) || IsInItsPlace(body) ? Larger : 1);
            if (size > largest)
            {
                (found, largest, eye) = (body, size, position);
            }
        }

        return found;
    }

    // Once its map is there, a body that isn't drawn yet waits the moment until that is laid out, so that one from the Asset
    // Cache doesn't show its first shape for a blink.
    private bool CanDraw(Body body) =>
        ReferenceEquals(body, Body) || body.Ground?.Drawn is not null
        || (body.Bake is { Shape: not null, Coarse: var map } && (map is null || HasNoMap(body)));

    // Whether its coarse map is there and couldn't be laid out, as when memory ran out: then no Node of it can be made.
    private static bool HasNoMap(Body body) =>
        body.Ground is { Drawn: null } ground && ground.StateOf(CubeSphere.NodeAt(double3.UnitX, ground.CoarsestLevel)) == GroundState.Failed;

    // Whether there never will be ground from its coarse map.
    private static bool HasNoGround(Body body) => body.Bake is null or { State: BodyBakeState.Failed or BodyBakeState.Cancelled } || HasNoMap(body);

    // Whether it has replaced the body drawn. The frames too: those of another world may have the same ids.
    private bool IsInItsPlace(Body body) => Body is { IsRemoved: true } last && ReferenceEquals(last.Place!.Frames, body.Place!.Frames) && last.Frame == body.Frame;

    private void GoTo(Body? body)
    {
        var isInItsPlace = body is not null && IsInItsPlace(body);
        if (isInItsPlace && (Terrain is { IsChanging: true } || !CanDraw(body!)))
        {
            // The last one's ground is drawn until its step is over, as ending that here would jump, and the new one's is ready.
            return;
        }

        if (body is null)
        {
            Clear();
            return;
        }

        if (!isInItsPlace)
        {
            // Nobody has seen its ground yet, so what was made of it by now needs no fade.
            body.Ground?.TryStep(out _);
        }

        var look = Look(body) ?? throw new InvalidOperationException("BodyDrawing.Look gave no look for a body: return BodyLook.Of(body) for the usual one.");
        var options = look.Terrain with { CanChange = true };
        look.Material?.Validate();
        ISurface ground = body.Ground?.Drawn ?? (ISurface)new CoarseSurface(body.Bake!.Recipe, body.Bake.Shape!);
        if (isInItsPlace && Terrain is { } terrain && terrain.Options == options && WholeStep.IsPossible(terrain.Surface, ground))
        {
            // So the ground changes instead of being gone for some Frames.
            terrain.ChangeTo(new WholeStep(terrain.Surface, ground));
        }
        else
        {
            Clear();
            Terrain = _renderer.AddTerrain(ground, new UniversePosition(body.Frame, default), options);
        }

        Terrain!.Material = look.Material;
        Scatter = look.Scatter;
        Breathe(look, Terrain.Centre);
        _isMapped = body.Ground?.Drawn is not null;
        (_seenAt, _wanted) = (null, 0);
        Body = body;
    }

    // From the first shape.
    private void GoToMap(TerrainInstance terrain, ISurface map)
    {
        terrain.ChangeTo(new WholeStep(terrain.Surface, map));
        _isMapped = true;
    }

    private void Breathe(BodyLook look, UniversePosition centre)
    {
        if (look.Air is { } air && Atmosphere is { } there)
        {
            there.Description = air;
        }
        else if (look.Air is { } added)
        {
            Atmosphere = _renderer.AddAtmosphere(added, centre);
            Atmosphere.SunIlluminance = look.SunIlluminance;
        }
        else if (Atmosphere is { } gone)
        {
            _renderer.RemoveAtmosphere(gone);
            Atmosphere = null;
        }
    }

    private void Clear()
    {
        if (Terrain is { } terrain)
        {
            _renderer.RemoveTerrain(terrain);
        }

        if (Atmosphere is { } atmosphere)
        {
            _renderer.RemoveAtmosphere(atmosphere);
        }

        _placer?.Dispose();
        (_placer, Scatter) = (null, []);
        (Body, Terrain, Atmosphere, _isMapped, _isLow, _wanted) = (null, null, null, false, false, 0);
    }

    // How fast the eye goes over the ground, from where it was in the last Frame. A cut is no way.
    private void Follow(View view, double3 eye, TimeProvider time)
    {
        var now = time.GetTimestamp();
        if (_seenAt is not { } then || view.IsCut)
        {
            _velocity = default;
        }
        else if (now > then)
        {
            _velocity = (eye - _eye) * (1 / time.GetElapsedTime(then, now).TotalSeconds);
        }

        (_eye, _seenAt) = (eye, now);
    }

    private void Want(Body body)
    {
        _isLow = _eye.Length() - body.Recipe.Radius < AskingHeight;
        if (AsksForGround && _isLow && _eye.Length() > 0 && body.Ground is { } ground)
        {
            _wanted = new GroundAhead(_eye) { Velocity = _velocity }.Wants(ground, _wants);
            ground.Want(_wants.AsSpan(0, _wanted));
        }
    }

    // Every Node asked for is what is drawn; one that can't be made won't come.
    private bool IsDrawnExact(BodyGround ground)
    {
        foreach (var want in _wants.AsSpan(0, _wanted))
        {
            if (!ground.IsDrawnExact(want.Node) && ground.StateOf(want.Node) != GroundState.Failed)
            {
                return false;
            }
        }

        return true;
    }
}
