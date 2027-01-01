namespace CaelithasEngine.Animation;

// How far a body is lowered so that its legs reach: by the most they asked for lately, over a spring that doesn't swing past. Lowered at once by whichever leg is straight, it would bob with each step.
internal struct Lowering
{
    // How much of its leg's length a heel comes up at most before the body has to come down: 2 cm for a grown person.
    public const float MostHeel = 0.024f;

    private double _held;
    private double _speed;
    private bool _stands;

    public double Sunk { get; private set; }

    // The next one is a new beginning: as low as it has to be, at once.
    public void Reset() => _stands = false;

    // need: how far the legs are short now, in metres. settling: over how long that is evened out, in seconds. hurry: how many times as fast it goes once a leg is short by a centimetre, or its foot would slide. stays: how many times as long it stays down once nothing needs it.
    public void Advance(double need, double settling, double seconds, double hurry = 1, double stays = 1)
    {
        if (!_stands)
        {
            (_held, Sunk, _speed, _stands) = (need, need, 0, true);
            return;
        }

        _held = need > _held ? need : _held + ((need - _held) * (1 - Math.Exp(-seconds / (settling * stays))));
        var pull = 5 / settling * (1 + ((hurry - 1) * Math.Clamp((need - Sunk) / 0.01, 0, 1)));
        var left = Sunk - _held;
        var push = _speed + (left * pull);
        var fade = Math.Exp(-pull * seconds);
        (Sunk, _speed) = (Math.Max(0, _held + ((left + (push * seconds)) * fade)), (_speed - (push * pull * seconds)) * fade);
    }
}
