using System.Collections;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The generated Orbital Bodies of a game, as <c>game.Bodies</c> (<see cref="BodyFeatures.UseBodies"/>): adds,
/// replaces and removes them while the game runs.</summary>
/// <remarks>
/// <para>
/// Adding returns at once. The body is made in the background, first a rough shape, then its coarse map, and exact ground
/// where somebody asks for it. The finished work comes in once a Frame on a client and once a Tick on a server without
/// one. All members belong to that thread: the main thread, or the Authority's.
/// </para>
/// <para>
/// Removing cancels what is being made, at its next pause point, and frees the memory. What was finished stays in the Asset
/// Cache, so the same body comes back quickly.
/// </para>
/// <para>
/// <b>Hundreds of bodies fit.</b> A body's maps and ground take some 40 MB. Once all of them pass
/// <see cref="MemoryBytes"/>, what nobody has wanted for longest goes: regions of exact ground first, then whole maps. Each
/// body keeps the heights of its first shape, 0.1 MB. Say which bodies matter with <see cref="Want"/>.
/// </para>
/// <para>
/// A generated Star System stays as it is: a body added to it is the game's, and pulls at nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var desert = game.Bodies.Add(BodyRecipe.Desert with { Seed = Seed.From(7) }, place);
/// if (desert.Ground is { } ground) { /* ask for Nodes, stand on them */ }
///
/// desert = game.Bodies.Replace(desert, desert.Recipe with { Rainfall = 1 });   // the dry one stays until this can be seen
/// game.Bodies.Remove(desert);                                                  // before that, only calls the change off
///
/// game.Bodies.Want(desert);      // each Frame or Tick that somebody is on it or on the way: brings its map back if it rests
/// game.Bodies.MoveTo(now);       // once a Frame or Tick, before frames.Update(now)
/// </code>
/// </example>
public sealed class BodyList : IReadOnlyList<Body>, IDisposable
{
    internal const long ClientMemory = 256L << 20;

    // Room for 32 players each on a body of their own.
    internal const long ServerMemory = 3L << 29;

    private readonly BodyBakes _bakes;
    private readonly BodyRegions _regions;
    private readonly TimeProvider _time;
    private readonly List<Body> _bodies = [];

    // Bodies in _bodies whose Replacement is being made.
    private readonly List<Body> _replaced = [];
    private UniverseTime _now;
    private bool _disposed;

    /// <summary>A list of its own, for a tool or a test. A game calls <see cref="BodyFeatures.UseBodies"/>.</summary>
    /// <param name="pool">The threads to use, such as <c>game.Generation</c>.</param>
    /// <param name="cache">Keeps what is finished, such as <c>game.Assets.Cache</c>. Without one, a body added again starts
    /// over.</param>
    /// <param name="logger">Hears of what fails; nobody when null.</param>
    /// <param name="time">Measures how long ground was unwanted; the system clock when null.</param>
    /// <param name="isDrawn">Whether the ground is drawn here, not only stood on (<see cref="BodyRegions.IsDrawn"/>).</param>
    public BodyList(GenerationPool pool, AssetCache? cache = null, ILogger? logger = null, TimeProvider? time = null, bool isDrawn = false)
        : this(new BodyBakes(pool, cache, logger, time), new BodyRegions(pool, cache, logger, time) { IsDrawn = isDrawn }, time)
    {
    }

    internal BodyList(BodyBakes bakes, BodyRegions regions, TimeProvider? time) => (_bakes, _regions, _time) = (bakes, regions, time ?? TimeProvider.System);

    /// <summary>How much memory all bodies together may take before what nobody wants is let go: 256 MiB at first. What is wanted
    /// stays, even if that takes more.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Below 0.</exception>
    public long MemoryBytes
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    } = ClientMemory;

    /// <summary>How narrow a river may be to be drawn from far above, as a share of the distance between the points of the ground drawn there: fewer and only
    /// wide ones the higher it is, and none of those a grid is too coarse for at infinity. For bodies whose rivers aren't laid out yet. Nothing that is stood on or swum in changes by it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Not above 0.</exception>
    public double LeastFarRiver
    {
        get => _regions.LeastFarRiver;
        set
        {
            if (!(value > 0))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Expected a share above 0, such as 1.0 / 24.");
            }

            _regions.LeastFarRiver = value;
        }
    }

    /// <summary>The memory the bodies' maps and ground take now, near enough to plan by.</summary>
    public long UsedBytes
    {
        get
        {
            var bytes = 0L;
            foreach (var body in _bodies)
            {
                bytes += BytesOf(body) + (body.Replacement is { } replacement ? BytesOf(replacement) : 0);
            }

            return bytes;
        }
    }

    /// <summary>Bodies in the list. One that is to replace another counts once it does.</summary>
    public int Count => _bodies.Count;

    /// <inheritdoc/>
    public Body this[int index] => _bodies[index];

    /// <summary>Adds a body. Returns at once.</summary>
    /// <remarks>Whoever waits for it calls <see cref="Want"/> each Frame or Tick until it is there. Once all bodies pass
    /// <see cref="MemoryBytes"/>, one that nobody ever wanted rests as soon as its maps are made, before anybody has seen
    /// them.</remarks>
    /// <param name="recipe">What to make it from. Values outside their ranges are moved to the nearest end;
    /// <see cref="BodyRecipe.Check"/> tells beforehand.</param>
    /// <param name="place">Where it is. Null for a body that is only made: it has no frames, and nothing draws it.</param>
    /// <param name="priority">Higher is made sooner, among bodies only. <see cref="BodyBake.Priority"/> changes it.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value of the Recipe without a nearest one, such as NaN, or a priority that
    /// isn't a finite number.</exception>
    /// <exception cref="ArgumentException">The place hangs on a frame that is gone, or that no body can go round.</exception>
    /// <exception cref="ObjectDisposedException">The list is disposed.</exception>
    public Body Add(in BodyRecipe recipe, BodyPlace? place = null, float priority = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var bake = Request(recipe, place, priority);
        var (inertial, frame) = (default(FrameId), default(FrameId));
        if (place is not null)
        {
            try
            {
                inertial = place.Frames.Add(FrameKind.BodyInertial, place.Around, FramePlacement.At(place.Orbit.PositionAt(_now)));
                frame = place.Frames.AddBodyFixed(inertial, place.Spin);
            }
            catch
            {
                bake.Cancel();
                if (!inertial.IsNone)
                {
                    place.Frames.Remove(inertial);
                }

                throw;
            }
        }

        var body = new Body(bake, MadeOf(bake, recipe), place, inertial, frame);
        _bodies.Add(body);
        return body;
    }

    /// <summary>Puts a new body in another's place. The old one stays until the new one has its first shape; then it is
    /// removed, and the new one takes over its frames, so moons stay where they are.</summary>
    /// <remarks>Whoever stands on the old ground has to leave first: the new ground is another. If the new body fails before its
    /// first shape, the old one stays; later it is gone, and the new one stays as it is, without exact ground. A second
    /// replacement takes the place of the first.</remarks>
    /// <param name="body">The body to replace, or one that is to replace another itself.</param>
    /// <param name="recipe">What the new one is made from.</param>
    /// <param name="priority">As for <see cref="Add"/>.</param>
    /// <returns>The new body. It isn't in the list yet.</returns>
    /// <exception cref="ArgumentOutOfRangeException">As for <see cref="Add"/>.</exception>
    /// <exception cref="ArgumentException">The body to replace isn't in this list.</exception>
    /// <exception cref="ObjectDisposedException">The list is disposed.</exception>
    public Body Replace(Body body, in BodyRecipe recipe, float priority = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(body);
        body = ReplacedBy(body) ?? body;
        ThrowIfNotHere(body);
        var bake = Request(recipe, body.Place, priority);
        DropReplacement(body);
        var made = MadeOf(bake, recipe);
        body.Replacement = body.Place is null ? new Body(bake, made, null, default, default) : new Body(bake, made, body.Place, body.InertialFrame, body.Frame);
        _replaced.Add(body);
        return body.Replacement;
    }

    /// <summary>Says that a body matters now: somebody is on it, looks at it from near or goes there. Its maps stay for some seconds
    /// after, and if they rest they come back. Call it each Frame or Tick as long as it is so; it costs nothing.</summary>
    /// <remarks>Call it for a body somebody only waits for too: over the budget it may otherwise rest again and again and never get
    /// ready. Asking for its ground (<see cref="BodyGround.Want"/>) or reading it (<see cref="BodyGround.TryGround"/>) counts as
    /// well, and what draws a body calls this itself. How soon a
    /// resting body is back goes by its <see cref="BodyBake.Priority"/>: its maps from the Asset Cache within a tenth of a second, anew
    /// within some seconds, and its ground some tenths later. A removed body isn't wanted any more: nothing happens.</remarks>
    [HotPath]
    public void Want(Body body)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(body);
        var now = _time.GetTimestamp();
        body.LastWant = (now, _regions.Calls);

        // One that failed on its way back is tried again, but not each Frame.
        if (body.Bake is { State: BodyBakeState.Resting } bake && (!bake.HasFailed || _time.GetElapsedTime(body.ResumedAt, now) > _regions.Linger))
        {
            body.ResumedAt = now;
            _bakes.Resume(bake);
        }
    }

    /// <summary>Removes a body, and what was to replace it. What is being made for it stops at its next pause point. Its handle
    /// stays valid, and empty.</summary>
    /// <param name="body">A body in the list, or one that is to replace another: then only that is called off.</param>
    /// <exception cref="ArgumentException">The body isn't in this list, or a frame still lies in one of its own, such as a
    /// moon's or a Zone's: the message names it, and nothing has changed. Frames the game has removed already are no
    /// error.</exception>
    public void Remove(Body body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (ReplacedBy(body) is { } old)
        {
            DropReplacement(old);
            return;
        }

        ThrowIfNotHere(body);
        if (body.Place is { Frames: var frames })
        {
            // The game may have taken them down before, with a whole Star System.
            if (frames.Contains(body.Frame))
            {
                frames.Remove(body.InertialFrame, body.Frame);
            }
            else if (frames.Contains(body.InertialFrame))
            {
                frames.Remove(body.InertialFrame);
            }
        }

        DropReplacement(body);
        _bodies.Remove(body);
        Release(body);
    }

    /// <summary>Moves every body to where its orbit has it at a time. Call it once a Frame or Tick, before
    /// <see cref="ReferenceFrames.Update"/>. Allocates nothing.</summary>
    [HotPath]
    public void MoveTo(UniverseTime now)
    {
        _now = now;
        foreach (var body in _bodies)
        {
            if (body.Place is { } place && place.Frames.Contains(body.InertialFrame))
            {
                place.Frames.Place(body.InertialFrame, FramePlacement.At(place.Orbit.PositionAt(now)));
            }
        }
    }

    /// <summary>Takes in what was finished. The app calls it once a Frame or Tick; a list of one's own needs it called. Allocates
    /// nothing when nothing was, and prepares the ground of one body at most a call.</summary>
    /// <exception cref="ObjectDisposedException">The list is disposed.</exception>
    [HotPath]
    public void Integrate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _bakes.Integrate();
        for (var i = _replaced.Count - 1; i >= 0; i--)
        {
            var old = _replaced[i];
            var bake = old.Replacement!.Bake!;
            if (bake.Shape is not null)
            {
                Swap(old, old.Replacement);
                _replaced.RemoveAt(i);
            }
            else if (bake.State is BodyBakeState.Failed or BodyBakeState.Cancelled)
            {
                DropReplacement(old);
            }
        }

        // Before their ground is laid out: many bodies nobody wants may come from the cache at once.
        while (UsedBytes > MemoryBytes && RestOldest(isWantedOnce: false))
        {
        }

        foreach (var body in _bodies)
        {
            if (body.Ground is null && body.Bake is { Coarse: not null } bake)
            {
                body.Ground = _regions.New(bake);
                break;
            }
        }

        _regions.Integrate();
        if (UsedBytes > MemoryBytes && !_regions.EvictOldest())
        {
            while (UsedBytes > MemoryBytes && RestOldest(isWantedOnce: true))
            {
            }
        }
    }

    /// <summary>The bodies, in the order they were added; a replacement stands where the old one stood.</summary>
    public List<Body>.Enumerator GetEnumerator() => _bodies.GetEnumerator();

    /// <summary>Stops everything being made. The bodies' frames stay: they belong to the game.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var body in _replaced)
        {
            body.Replacement!.Clear();
        }

        foreach (var body in _bodies)
        {
            body.Clear();
        }

        _replaced.Clear();
        _bodies.Clear();
        _regions.Dispose();
        _bakes.Dispose();
    }

    private static long BytesOf(Body body) => (body.Bake?.Bytes ?? 0) + (body.Ground?.Bytes ?? 0);

    // The maps of the body nobody has wanted for longest, if any may go: one that nobody ever wanted at once, and any other some
    // seconds after.
    private bool RestOldest(bool isWantedOnce)
    {
        var (oldest, at) = ((Body?)null, long.MaxValue);
        foreach (var body in _bodies)
        {
            var wanted = body.Ground is { } ground && ground.LastWant.At > body.LastWant.At ? ground.LastWant : body.LastWant;
            if (body.Bake is { State: BodyBakeState.Done } && wanted.At < at && (wanted.At == 0 || (isWantedOnce && _regions.IsLeft(wanted))))
            {
                (oldest, at) = (body, wanted.At);
            }
        }

        if (oldest is null)
        {
            return false;
        }

        if (oldest.Ground is { } left)
        {
            _regions.Forget(left);
            oldest.Ground = null;
        }

        oldest.Bake!.Rest();
        return true;
    }

    IEnumerator<Body> IEnumerable<Body>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // The place's light and seasons are part of what is made, and so of its key.
    private BodyBake Request(in BodyRecipe recipe, BodyPlace? place, float priority) =>
        _bakes.Request(recipe with { Orbit = recipe.Orbit ?? place?.Seasons }, priority);

    private void Swap(Body old, Body replacement)
    {
        _bodies[_bodies.IndexOf(old)] = replacement;
        Release(old);
    }

    private void DropReplacement(Body body)
    {
        if (body.Replacement is { } replacement)
        {
            _replaced.Remove(body);
            body.Replacement = null;
            Release(replacement);
        }
    }

    private void Release(Body body)
    {
        body.Bake!.Cancel();
        if (body.Ground is { } ground)
        {
            _regions.Forget(ground);
        }

        body.Clear();
    }

    // Without the light its place gave it, which isn't the Recipe's.
    private static BodyRecipe MadeOf(BodyBake bake, in BodyRecipe asked) => asked.Orbit is null ? bake.Recipe with { Orbit = null } : bake.Recipe;

    // The body this one is to replace; null when it is none's replacement.
    private Body? ReplacedBy(Body body)
    {
        foreach (var old in _replaced)
        {
            if (ReferenceEquals(old.Replacement, body))
            {
                return old;
            }
        }

        return null;
    }

    private void ThrowIfNotHere(Body body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!_bodies.Contains(body))
        {
            throw new ArgumentException("This body isn't in this list: it was removed or replaced, or belongs to another list.", nameof(body));
        }
    }
}
