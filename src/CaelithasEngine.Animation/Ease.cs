using System.Numerics;

namespace CaelithasEngine.Animation;

// What is left of a way, and how it dies out: a curve of the fifth degree that begins at the length and speed there were and ends with neither (Bollo, "Inertialization", GDC 2018).
internal readonly struct Ease
{
    private readonly double _left;
    private readonly double _speed;
    private readonly double _pull;
    private readonly double _seconds;

    // left: how far it still is, above 0. speed: how fast that changes.
    public Ease(double left, double speed, double seconds)
    {
        // A speed away from the target would swing past, so it counts as none; one towards it may shorten the time.
        speed = Math.Min(speed, 0);
        seconds = speed < 0 ? Math.Min(seconds, -5 * left / speed) : seconds;
        (_left, _speed, _seconds) = (left, speed, seconds);
        _pull = seconds > 0 ? Math.Max(((-8 * speed * seconds) - (20 * left)) / (seconds * seconds), 0) : 0;
    }

    public bool HasEnded(double t) => !(t < _seconds);

    public double At(double t)
    {
        if (HasEnded(t))
        {
            return 0;
        }

        var s = _seconds;
        var (s2, s3) = (s * s, s * s * s);
        var a = -((_pull * s2) + (6 * _speed * s) + (12 * _left)) / (2 * s3 * s2);
        var b = ((3 * _pull * s2) + (16 * _speed * s) + (30 * _left)) / (2 * s2 * s2);
        var c = -((3 * _pull * s2) + (12 * _speed * s) + (20 * _left)) / (2 * s3);
        return ((((((((a * t) + b) * t) + c) * t) + (_pull / 2)) * t) + _speed) * t + _left;
    }
}

// A turn that dies out: about an axis, by an angle.
internal readonly struct TurnEase
{
    private readonly Vector3 _axis;
    private readonly Ease _angle;

    private TurnEase(Vector3 axis, in Ease angle) => (_axis, _angle) = (axis, angle);

    // From the turn there was to the target; before: the turn a Frame earlier, for the speed.
    public static TurnEase From(Quaternion last, Quaternion before, double seconds, Quaternion target, double fade)
    {
        var back = Quaternion.Conjugate(target);
        var (axis, angle) = Split(last * back);
        if (angle < 1e-6 || fade <= 0)
        {
            return default;
        }

        var past = before * back;
        var earlier = 2 * Math.Atan2(Vector3.Dot(new Vector3(past.X, past.Y, past.Z), axis), past.W);
        earlier = earlier > Math.PI ? earlier - (2 * Math.PI) : earlier < -Math.PI ? earlier + (2 * Math.PI) : earlier;
        return new TurnEase(axis, new Ease(angle, seconds > 0 ? (angle - earlier) / seconds : 0, fade));
    }

    public Quaternion At(double t) => _angle.HasEnded(t) ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(_axis, (float)_angle.At(t));

    private static (Vector3 Axis, double Angle) Split(Quaternion turn)
    {
        turn = turn.W < 0 ? -turn : turn;
        var axis = new Vector3(turn.X, turn.Y, turn.Z);
        var length = axis.Length();
        return length < 1e-7f ? (Vector3.UnitX, 0) : (axis / length, 2 * Math.Atan2(length, turn.W));
    }
}

// A way that dies out: along a line, by a length.
internal readonly struct WayEase
{
    private readonly Vector3 _along;
    private readonly Ease _length;

    private WayEase(Vector3 along, in Ease length) => (_along, _length) = (along, length);

    // From the place there was to the target; before: the place a Frame earlier, for the speed.
    public static WayEase From(Vector3 last, Vector3 before, double seconds, Vector3 target, double fade)
    {
        var way = last - target;
        var length = way.Length();
        if (length < 1e-6f || fade <= 0)
        {
            return default;
        }

        way /= length;
        return new WayEase(way, new Ease(length, seconds > 0 ? Vector3.Dot(last - before, way) / seconds : 0, fade));
    }

    public Vector3 At(double t) => _along * (float)_length.At(t);
}

// A number on its way to another one, which may move meanwhile: it never jumps, nor does its speed, and it doesn't swing past.
internal struct Glide(double value)
{
    private double _speed;

    public double Value { get; private set; } = value;

    public void Push(double speed) => _speed += speed;

    // pull: how quickly, a second; most of the way takes 4 over it. Worked out exactly, so that it is the same at any Frame rate.
    public void Advance(double target, double pull, double seconds)
    {
        var left = Value - target;
        var push = _speed + (left * pull);
        var fade = Math.Exp(-pull * seconds);
        (Value, _speed) = (target + ((left + (push * seconds)) * fade), (_speed - (push * pull * seconds)) * fade);
    }
}
