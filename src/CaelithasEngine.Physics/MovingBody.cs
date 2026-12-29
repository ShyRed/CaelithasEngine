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

    // The share of its speed that Jolt hears of. Whoever it pushes stays a millimetre or two inside it, and is pushed in every step. With all of it
    // they only just touch, and by rounding there was a step without a push about once a second, a hitch in the picture.
    private const float Told = 0.98f;

    private readonly PhysicsScene _scene;
    private readonly BodyInterface _bodies;
    private double3 _place;
    private double3 _from;
    private double3 _target;
    private floatQuat _turn;
    private floatQuat _fromTurn;
    private floatQuat _targetTurn;
    private bool _moves;

    internal MovingBody(PhysicsScene scene, BodyInterface bodies, uint? body, double3 place, floatQuat turn, (PhysicsDescription Description, float Scale) shape)
    {
        (_scene, _bodies, Body, Shape) = (scene, bodies, body, shape);
        (_place, _from, _target) = (place, place, place);
        (_turn, _fromTurn, _targetTurn) = (turn, turn, turn);
    }

    /// <summary>Where it is after the last step.</summary>
    public UniversePosition Position => new(_scene.Origin.Frame, _place);

    // Null for content without colliders.
    internal uint? Body { get; }

    internal (PhysicsDescription Description, float Scale) Shape { get; }

    /// <summary>Where it is to be once the next <see cref="PhysicsScene.Advance"/> or <see cref="PhysicsScene.Step"/> is over.
    /// Without a new place it stands still from then on.</summary>
    /// <remarks>Each step puts it where it is at the step's own time on the way there, so it goes as evenly as it is told to at any Frame
    /// rate. After an Advance it may be short of the place by what it goes in less than a step.</remarks>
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
    /// <param name="part">How far the step's time is on the way to where it is to be, above 0 and up to 1.</param>
    /// <param name="steps">How many steps the whole way takes.</param>
    [HotPath]
    internal void Begin(double part, double steps)
    {
        if ((_target - _from).Length() > FarthestStep * Math.Max(1, steps))
        {
            (_from, _fromTurn) = (_target, _targetTurn);
        }

        var place = part < 1 ? _from + ((_target - _from) * part) : _target;
        var turn = part < 1 && _fromTurn != _targetTurn ? Axes.Between(_fromTurn, _targetTurn, (float)part) : _targetTurn;
        var way = place - _place;
        var moves = way != default || turn != _turn;
        (_place, _turn) = (place, turn);
        if (way.Length() > FarthestStep)
        {
            Put();
            moves = false;
        }

        // The step after its last one tells Jolt that it stands.
        if (Body is { } body && (moves || _moves))
        {
            _bodies.MoveKinematic(body, _scene.ToLocal(_place), _turn, StepSeconds / Told);
        }

        _moves = moves;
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

    /// <summary>After the last step: from here it goes to the next place it is told.</summary>
    [HotPath]
    internal void Arrive() => (_from, _fromTurn) = (_target, _targetTurn);

    private void Put()
    {
        if (Body is { } body)
        {
            _bodies.SetPositionAndRotation(body, _scene.ToLocal(_place), _turn, Activation.DontActivate);
        }
    }
}
