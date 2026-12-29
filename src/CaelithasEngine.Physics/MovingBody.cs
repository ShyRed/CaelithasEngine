using Brutal.JoltApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Physics;

/// <summary>Something that goes where the game says, stops Characters and pushes them out of its way: a creature, a gate, a cart. From
/// <see cref="PhysicsScene.AddMoving"/>.</summary>
/// <remarks>
/// <para>
/// Nothing stops it or pushes it back: what it may not run into is the game's to say. Its speed follows from where it is told to go, and
/// a Character in its way goes as fast as the part that touches them. Between it and a wall they are squeezed: they stay out of the
/// wall, and once it is half through them they come out on its other side. A gate that should wait for them is the game's to stop.
/// </para>
/// <para>
/// It carries nobody: who stands on it stays where they are while it goes away below them. Owned by the scene's thread.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var gate = scene.AddMoving(leaf, hinge, closed);
///
/// // Each Frame, before the scene advances:
/// gate.MoveTo(hinge, TurnAt(time));
/// scene.Advance(elapsed);
/// </code>
/// </example>
public sealed class MovingBody
{
    /// <summary>How far it goes in one step at most, in metres. Told to go farther it is put there at once, and pushes nobody on the
    /// way.</summary>
    public const double FarthestStep = 1;

    private const float StepSeconds = 1f / PhysicsScene.StepsPerSecond;

    private readonly PhysicsScene _scene;
    private readonly BodyInterface _bodies;
    private double3 _place;
    private double3 _target;
    private floatQuat _turn;
    private floatQuat _targetTurn;
    private bool _moves;

    internal MovingBody(PhysicsScene scene, BodyInterface bodies, uint? body, double3 place, floatQuat turn, (PhysicsDescription Description, float Scale) shape)
    {
        (_scene, _bodies, Body, Shape) = (scene, bodies, body, shape);
        (_place, _target, _turn, _targetTurn) = (place, place, turn, turn);
    }

    /// <summary>Where it is after the last step.</summary>
    public UniversePosition Position => new(_scene.Origin.Frame, _place);

    // Null for content without colliders.
    internal uint? Body { get; }

    internal (PhysicsDescription Description, float Scale) Shape { get; }

    /// <summary>Where it is to be after the steps of the next <see cref="PhysicsScene.Advance"/> or
    /// <see cref="PhysicsScene.Step"/>. Without a new place it stands still from then on.</summary>
    /// <param name="position">Where its own origin is to be.</param>
    /// <param name="rotation">How it is to be turned; as it was last told when null.</param>
    /// <exception cref="ArgumentException">The position is in another frame than the scene.</exception>
    [HotPath]
    public void MoveTo(in UniversePosition position, doubleQuat? rotation = null)
    {
        _target = _scene.PlaceOf(position);
        _targetTurn = rotation is { } turn ? Axes.ToFloat(turn) : _targetTurn;
    }

    /// <summary>Puts it where it is seen from the scene's new origin.</summary>
    internal void Replace()
    {
        if (Body is { } body)
        {
            _bodies.SetPosition(body, _scene.ToLocal(_place), Activation.DontActivate);
        }
    }

    /// <summary>Before the Characters' step: tells Jolt how fast it goes, so that they are pushed along.</summary>
    /// <param name="left">How many steps, with this one, it has to get where it is to be.</param>
    [HotPath]
    internal void Begin(int left)
    {
        var way = _target - _place;
        var moves = way != default || _turn != _targetTurn;
        if (moves && way.Length() > FarthestStep * left)
        {
            (_place, _turn) = (_target, _targetTurn);
            Put();
            moves = false;
        }

        if (Body is not { } body || (!moves && !_moves))
        {
            (_place, _turn) = (_target, _targetTurn);
            return;
        }

        // The step after its last one tells Jolt that it stands.
        _moves = moves;
        _place = left == 1 ? _target : _place + (way / left);
        _turn = left == 1 ? _targetTurn : Axes.Between(_turn, _targetTurn, 1f / left);
        _bodies.MoveKinematic(body, _scene.ToLocal(_place), _turn, StepSeconds);
    }

    /// <summary>After it: puts it there.</summary>
    [HotPath]
    internal void End()
    {
        if (_moves)
        {
            Put();
        }
    }

    private void Put()
    {
        if (Body is { } body)
        {
            _bodies.SetPositionAndRotation(body, _scene.ToLocal(_place), _turn, Activation.DontActivate);
        }
    }
}
