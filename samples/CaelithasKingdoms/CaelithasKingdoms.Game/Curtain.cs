namespace CaelithasKingdoms.Game;

// A cut to another place: the picture goes black, the change is made, and it opens once the place is there. Without it one sees
// empty sky, then coarse ground, and for two Frames ground without its light.
internal struct Curtain
{
    private const double Falls = 0.25;
    private const double Rises = 0.4;

    // Frames in the dark at least: the exposure's meter is read two Frames late, and the shadows' cascades take four turns.
    private const int LeastFrames = 8;

    // The most seconds it waits for the place.
    private const double Longest = 2;

    private Action? _change;
    private double _seconds;
    private int _frames;
    private Phase _phase;

    private enum Phase
    {
        Open,
        Falling,
        Down,
        Rising,
    }

    public readonly bool IsOpen => _phase == Phase.Open;

    // In the dark the exposure may jump to where it belongs.
    public readonly bool IsDown => _phase == Phase.Down;

    // 0 open to 1 black.
    public float Black { get; private set; }

    public static Curtain Before(Action change) => new() { _change = change, _phase = Phase.Falling };

    // Once a Frame. isThere: whether what the change showed is there.
    public void Advance(double delta, bool isThere)
    {
        switch (_phase)
        {
            case Phase.Falling:
                if (Black >= 1)
                {
                    // A black Frame has been drawn.
                    (_phase, _seconds, _frames) = (Phase.Down, 0, 0);
                    _change!();
                    _change = null;
                    return;
                }

                Black = (float)Math.Min(1, Black + (delta / Falls));
                break;
            case Phase.Down:
                _seconds += delta;
                _frames++;
                if (_frames >= LeastFrames && (isThere || _seconds >= Longest))
                {
                    _phase = Phase.Rising;
                }

                break;
            case Phase.Rising:
                Black = (float)Math.Max(0, Black - (delta / Rises));
                _phase = Black > 0 ? Phase.Rising : Phase.Open;
                break;
        }
    }
}
