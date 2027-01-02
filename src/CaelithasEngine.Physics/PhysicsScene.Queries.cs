using Brutal.JoltApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Physics;

public sealed partial class PhysicsScene
{
    // Made with the first question. The ball has a radius of 1 m and is scaled.
    private readonly Dictionary<LayerMask, DefaultObjectLayerFilter> _asked = [];
    private SphereShape? _ball;
    private ShapeCastSettings? _casting;

    /// <summary>Sends a ball along a straight way and says what it meets first: for a camera that keeps out of walls, for aiming, or to
    /// see whether an arm reaches something.</summary>
    /// <remarks>
    /// <para>It meets what is in the scene now: ground only where it is made (<see cref="GroundColliders.StateAt"/>), and no
    /// <see cref="Character"/>, which has no body.</para>
    /// <para>For the scene's own thread. It allocates nothing after the first call for the same layers.</para>
    /// </remarks>
    /// <param name="from">Where the ball's middle begins.</param>
    /// <param name="way">Which way and how far, in metres, in the scene's frame.</param>
    /// <param name="radius">The ball's, in metres, above 0.</param>
    /// <param name="layers">What it can meet; <see cref="Layers.Default"/> when null.</param>
    /// <returns>What it met, or null when it came all the way.</returns>
    /// <exception cref="ArgumentException">The position is in another frame than the scene, or the way isn't finite.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The radius isn't a finite number above 0.</exception>
    /// <example>
    /// <code>
    /// var hit = scene.CastSphere(eye, ahead * 2, radius: 0.1, Layers.Solid);
    /// if (hit is { } wall) { Touch(wall.Position); }
    /// </code>
    /// </example>
    [HotPath]
    public CastHit? CastSphere(in UniversePosition from, double3 way, double radius, LayerMask? layers = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        var length = way.Length();
        if (!double.IsFinite(length))
        {
            throw new ArgumentException($"A ball's way is finite, not {way}.", nameof(way));
        }

        if (!(radius > 0 && double.IsFinite(radius)))
        {
            throw new ArgumentOutOfRangeException(nameof(radius), radius, "A ball's radius is a finite number of metres above 0, such as 0.2.");
        }

        var start = ToLocal(PlaceOf(from));
        var filter = FilterOf(layers ?? Layers.Default);
        if (!Cast(start, Axes.ToFloat(way), (float)radius, filter, out var hit))
        {
            return null;
        }

        var axis = Axes.ToDouble(hit.PenetrationAxis);
        var deep = axis.Length();
        var normal = deep > 1e-9 ? axis * (-1 / deep) : length > 0 ? way * (-1 / length) : new double3(0, 1, 0);
        return new CastHit(hit.Fraction * length, Origin with { Offset = Origin.Offset + Axes.ToDouble(start + hit.ContactPointOn2) }, normal, _layers.On(_bodies.GetObjectLayer(hit.BodyID2)));
    }

    // Lets a ball down on what is below a place, from a height above it to a depth below it. How high that is over the place, or null for nothing.
    [HotPath]
    internal double? FeelDown(double3 place, double3 up, double above, double below, float radius, DefaultObjectLayerFilter filter) =>
        Cast(ToLocal(place + (up * (above + radius))), Axes.ToFloat(up * -(above + below)), radius, filter, out var hit)
            ? above - (hit.Fraction * (above + below))
            : null;

    // Whether that is the ground's own, and not something that stands on it.
    [HotPath]
    internal bool IsGroundBelow(double3 place, double3 up, double above, double below, float radius, DefaultObjectLayerFilter filter) =>
        Cast(ToLocal(place + (up * (above + radius))), Axes.ToFloat(up * -(above + below)), radius, filter, out var hit) && IsGround(hit.BodyID2);

    // The share of its way that a ball comes, or null for all of it.
    [HotPath]
    internal double? MeetsBall(double3 from, double3 way, double radius, DefaultObjectLayerFilter filter) =>
        Cast(ToLocal(from), Axes.ToFloat(way), (float)radius, filter, out var hit) ? hit.Fraction : null;

    [HotPath]
    private bool Cast(float3 start, float3 way, float radius, DefaultObjectLayerFilter filter, out ShapeCastResult hit)
    {
        var ball = _ball ??= SphereShape.Create(1);
        var casting = _casting ??= MakeCasting();
        var scale = new float3(radius, radius, radius);
        var place = float4x4.CreateTranslation(start);

        // Without its bounds a cast meets nothing: in C++ its constructor works them out.
        var cast = new RShapeCast
        {
            Shape = ball,
            Scale = scale,
            CenterOfMassStart = place,
            Direction = way,
            ShapeWorldBounds = ball.GetWorldSpaceBounds(in place, scale),
        };

        // Hits are given from the ball's start: single precision is finest near 0.
        return _system.GetNarrowPhaseQueryNoLock().CastShapeClosest(in cast, casting, start, out hit, _anyTree, filter, _anyBody, _anyShape);
    }

    private static ShapeCastSettings MakeCasting()
    {
        // Ground is a skin without an inside: whoever begins below it meets it from there. And who begins inside a trunk is in it, also on
        // the way out, which Jolt passes over by itself.
        var casting = ShapeCastSettings.Create();
        casting.SetBackFaceMode(BackFaceMode.CollideWithBackFaces);
        return casting;
    }

    private DefaultObjectLayerFilter FilterOf(LayerMask layers)
    {
        if (!_asked.TryGetValue(layers, out var filter))
        {
            filter = _layers.Filter(_layers.Of(LayerMask.None, layers));
            _asked.Add(layers, filter);
        }

        return filter;
    }

    private void EndQueries()
    {
        foreach (var filter in _asked.Values)
        {
            filter.Dispose();
        }

        _asked.Clear();
        _casting?.Dispose();
        _ball?.Dispose();
    }
}
