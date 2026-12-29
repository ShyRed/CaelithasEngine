using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Effects;

// What one part of a running Effect remembers while its particles live: where the Effect was, how strong it was, and two sums of the
// wind there. Drift is the wind added up; Pull is the same fading at the part's Drag, so that between a birth and now they give
// exactly how far the wind took a particle, whatever it did meanwhile (EffectParticles.At).
//
// It keeps a moment only where the line from the last one to now no longer passes within Slack of what was in between. A birth reads
// that line, so what lives moves by at most twice that when a moment is added. Where all is steady it keeps one. Nothing is allocated
// after the constructor. Owned by the main thread.
internal sealed class EffectMemory
{
    // The moments a draw reads at most, now included. A hand that swings at 25 m/s² for 5 s needs some 30, and gusts and a strength that
    // change all the while as many again; with 32 what lives jumped by up to 20 cm there, or was gone at once. One that stands still
    // keeps few.
    public const int MaxMoments = 64;

    // Frames held back between the last moment and now.
    private const int MaxPending = 32;

    // A part of the strength there is, as a particle's fade goes by its ratio: where it is near the edge of the share, this much is less
    // than a tenth of its fade, for a weak Effect as for a strong one. Under a thousandth hardly any particle shows.
    private const double StrengthSlack = 0.008;
    private const double LeastStrength = 0.001;

    private readonly bool _streams;
    private readonly double _life;
    private readonly double _drag;
    private readonly double _slack;

    // How much of the path and of the wind its particles show: what they don't takes no moments.
    private readonly double _pathShare;
    private readonly double _windShare;
    private readonly Moment[] _kept;
    private readonly Moment[] _pending;
    private int _keptCount;
    private int _pendingCount;
    private Moment _now;

    public EffectMemory(EffectPart part)
    {
        _streams = part.Births.Kind == BirthKind.PerSecond;
        _life = Math.Max(part.Life.From, part.Life.To);
        _drag = DragOf(part);

        // A tenth of the particle's width at most, and never less than a centimetre: finer nobody sees.
        _slack = Math.Clamp(0.1 * part.Width.Max, 0.01, 1);
        (_pathShare, _windShare) = (1 - part.Motion.Follow, _drag > 0 ? Math.Abs(part.Motion.Wind) : 0);
        _pending = _streams ? new Moment[MaxPending] : [];
        _kept = new Moment[_streams ? MaxMoments - 1 : 1];
    }

    public int Count => _keptCount + 1;

    // Air so thin takes nothing along within a particle's life, and Pull, the wind over the drag, would outgrow what a float holds.
    public static float DragOf(EffectPart part) => part.Motion.Drag < 0.01f ? 0 : part.Motion.Drag;

    // Begins anew, as if this wind had always blown: Pull's limit. Without drag the wind takes nothing along, and both sums go alike.
    [HotPath]
    public void Start(double3 place, double3 wind, double strength)
    {
        _now = new Moment(0, place, default, _drag > 0 ? wind * (1 / _drag) : default, strength);
        _kept[0] = _now;
        (_keptCount, _pendingCount) = (1, 0);
    }

    // Goes on by some seconds: the Effect is there now, and between the last call and this the wind blew like this.
    [HotPath]
    public void Advance(double seconds, double3 place, double3 wind, double strength)
    {
        if (!(seconds > 0))
        {
            _now = _now with { Place = place };
            return;
        }

        // Pull' = wind - drag Pull, exactly for a steady wind over the step.
        var x = _drag * seconds;
        var next = new Moment(
            _now.Time + seconds, place, _now.Drift + (wind * seconds),
            (_now.Pull * Math.Exp(-x)) + (wind * (x > 1e-6 ? (1 - Math.Exp(-x)) / _drag : seconds)), strength);
        if (_streams)
        {
            _pending[_pendingCount++] = _now;
            if (_pendingCount == MaxPending || !LineFits(next))
            {
                Keep(_now);
                _pendingCount = 0;
            }

            // Moments no living particle was born after.
            var gone = 0;
            while (gone + 1 < _keptCount && _kept[gone + 1].Time <= next.Time - _life)
            {
                gone++;
            }

            if (gone > 0)
            {
                Array.Copy(_kept, gone, _kept, 0, _keptCount - gone);
                _keptCount -= gone;
            }
        }

        _now = next;
    }

    // The moments from the oldest to now, about an origin. Returns how many.
    [HotPath]
    public int Write(Span<EffectMoment> into, double3 origin)
    {
        for (var i = 0; i < _keptCount; i++)
        {
            into[i] = Seen(_kept[i], origin);
        }

        into[_keptCount] = Seen(_now, origin);
        return Count;
    }

    // The Effect goes on in another Reference Frame: what is remembered is told in its axes.
    public void Move(in FrameTransform to)
    {
        for (var i = 0; i < _keptCount; i++)
        {
            _kept[i] = Moved(_kept[i], to);
        }

        for (var i = 0; i < _pendingCount; i++)
        {
            _pending[i] = Moved(_pending[i], to);
        }

        _now = Moved(_now, to);
    }

    // How far the path and the wind took a living particle from where the Effect is now, at most.
    [HotPath]
    public double Reach()
    {
        var most = 0.0;
        for (var i = 0; i < _keptCount; i++)
        {
            ref readonly var moment = ref _kept[i];
            var path = (moment.Place - _now.Place).Length() * _pathShare;
            var wind = ((moment.Drift - _now.Drift).Length() + moment.Pull.Length() + _now.Pull.Length()) * _windShare;
            most = Math.Max(most, path + wind);
        }

        return most;
    }

    // How far a particle born this long ago is from where the Effect is now by the Effect's path and the wind.
    [HotPath]
    public double3 Since(double age)
    {
        var at = _keptCount - 1;
        while (at > 0 && _now.Time - _kept[at].Time < age)
        {
            at--;
        }

        ref readonly var from = ref _kept[at];
        var to = at + 1 < _keptCount ? _kept[at + 1] : _now;
        var along = Math.Clamp((_now.Time - age - from.Time) / Math.Max(to.Time - from.Time, 1e-6), 0, 1);
        var place = from.Place + ((to.Place - from.Place) * along) - _now.Place;
        var wind = _now.Drift - from.Drift - ((to.Drift - from.Drift) * along) - _now.Pull + ((from.Pull + ((to.Pull - from.Pull) * along)) * Math.Exp(-_drag * age));
        return (place * _pathShare) + (wind * _windShare);
    }

    private static Moment Moved(in Moment moment, in FrameTransform to) => moment with
    {
        Place = to.Apply(moment.Place), Drift = to.ApplyDirection(moment.Drift), Pull = to.ApplyDirection(moment.Pull),
    };

    private EffectMoment Seen(in Moment moment, double3 origin) => new(
        Single(moment.Place - origin), (float)(_now.Time - moment.Time), Single(moment.Drift - _now.Drift), (float)moment.Strength, Single(moment.Pull));

    private static Vector3 Single(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    private bool LineFits(in Moment next)
    {
        ref readonly var from = ref _kept[_keptCount - 1];
        for (var i = 0; i < _pendingCount; i++)
        {
            if (Off(from, _pending[i], next) > 1)
            {
                return false;
            }
        }

        return true;
    }

    // How far a moment lies off the line between two others, in Slacks.
    private double Off(in Moment from, in Moment between, in Moment to)
    {
        var along = (between.Time - from.Time) / (to.Time - from.Time);
        var place = from.Place + ((to.Place - from.Place) * along) - between.Place;
        var drift = from.Drift + ((to.Drift - from.Drift) * along) - between.Drift;
        var pull = from.Pull + ((to.Pull - from.Pull) * along) - between.Pull;
        var strength = from.Strength + ((to.Strength - from.Strength) * along) - between.Strength;
        return Math.Max(((place.Length() * _pathShare) + ((drift.Length() + pull.Length()) * _windShare)) / _slack, Math.Abs(strength) / (StrengthSlack * Math.Max(between.Strength, LeastStrength)));
    }

    // A full memory gives up the moment that lies nearest to the line between its neighbours.
    private void Keep(in Moment moment)
    {
        if (_keptCount == _kept.Length)
        {
            var (least, at) = (double.MaxValue, 1);
            for (var i = 1; i + 1 < _keptCount; i++)
            {
                var off = Off(_kept[i - 1], _kept[i], _kept[i + 1]);
                if (off < least)
                {
                    (least, at) = (off, i);
                }
            }

            Array.Copy(_kept, at + 1, _kept, at, _keptCount - at - 1);
            _keptCount--;
        }

        _kept[_keptCount++] = moment;
    }

    private readonly record struct Moment(double Time, double3 Place, double3 Drift, double3 Pull, double Strength);
}
