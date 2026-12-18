namespace CaelithasKingdoms.Game;

// Where a wait for the exposure to hold still stands: --settle's and each measuring segment's.
internal enum Stillness
{
    // The exposure is still moving.
    Moving,

    // Its mean over half a second moved under Rate EV a second, twice in a row.
    Still,

    // It did not within GiveUpSeconds: the wait goes on without it, and says so.
    GaveUp,
}

// Whether the exposure holds still, by the game's clock rather than by Frames, so any Frame rate settles alike. The EV is
// averaged over half-second windows, which a noisy meter (dappled light under a windy canopy) averages out, and it is
// still once two windows in a row each moved under 0.01 EV a second from the one before. Adaptation nears its target
// exponentially with a time constant of at most 1.5 s (ExposureMeter.Adapt), so that leaves it within about 0.015 EV of
// it, 1% of brightness. A meter that never holds still gives up after 30 s, so a slow GPU's run never hangs on it: a
// bound of 0.0001 EV a Frame held at 4 Frames a second but not on an integrated GPU at 64 ms a Frame inside the forest.
// Allocates nothing.
internal struct ExposureSettle
{
    public const double Rate = 0.01;
    public const double Window = 0.5;
    public const int StillWindows = 2;
    public const double GiveUpSeconds = 30;

    private double _sum;
    private int _count;
    private double _windowSeconds;
    private double _last;
    private bool _hasLast;
    private int _still;
    private double _waited;

    // Game seconds it has waited so far.
    public readonly double Waited => _waited;

    // Starts again, as when streaming starts again.
    public void Reset() => this = default;

    // One Frame: the exposure's EV now, and the game seconds since the last Frame.
    public Stillness Step(double ev, double seconds)
    {
        seconds = double.IsFinite(seconds) && seconds > 0 ? seconds : 0;
        _waited += seconds;
        _sum += ev;
        _count++;
        _windowSeconds += seconds;
        if (_windowSeconds >= Window)
        {
            var mean = _sum / _count;
            _still = _hasLast && Math.Abs(mean - _last) <= Rate * _windowSeconds ? _still + 1 : 0;
            (_last, _hasLast, _sum, _count, _windowSeconds) = (mean, true, 0, 0, 0);
        }

        return _still >= StillWindows ? Stillness.Still
            : _waited >= GiveUpSeconds ? Stillness.GaveUp
            : Stillness.Moving;
    }
}
