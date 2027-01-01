using Brutal.Numerics;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Physics;

// What it looks out for by itself. Each step it looks along one way, so a step costs the same however much is in the way: the way it is told first, then ways
// ever farther off to either side, until one is open.
public sealed partial class LongBody
{
    // How far apart the ways are at most, in radians: a right angle has six.
    private const double Apart = Math.PI / 12;

    // How far it looks at least, in metres ahead of its front, for how many seconds, and how many times the way it needs to stop.
    private const double LooksAhead = 2.5;
    private const double LooksSeconds = 1.5;
    private const double LooksStops = 1.5;

    // It looks in parts of at least this length, in metres, and of at most so many.
    private const double Part = 0.8;
    private const int MostParts = 16;

    // The share of its braking it counts on, so that it stops a little before it has to.
    private const double Counts = 0.7;

    // The room it leaves where there isn't enough for its gap, as a share of that; and how much more the way it is told needs to be open again.
    private const double Squeezes = 0.2;
    private const double Surely = 0.15;

    // How far off the way it is told it goes, to the left, and how far that is open ahead of it, in metres.
    private double _aside;
    private double _open;

    // The side it looks at first: the one it went round last.
    private int _side = 1;

    // The way it looks along next, whether it makes do with less room, and the best of this round.
    private int _look;
    private bool _squeezes;
    private (double Aside, double Open, double Worth) _best;

    // The best with all of its gap, for when less doesn't open any either.
    private (double Aside, double Open, double Worth) _wide;

    // For how long it may not get round before it steps back, in seconds, and for how long it has to turn freely before it goes on.
    private const double Blocked = 0.5;
    private const double Free = 0.25;

    // Turning slower than this, in radians a second, is no turning.
    private const double Creeps = 0.15;

    // How far it still steps back, in metres, for as long as it can't turn, and for how many steps it couldn't, or could again.
    private double _back;
    private int _blocked;
    private int _free;

    private void ForgetWay() => (_aside, _open, _look, _squeezes, _best, _wide, _back, _blocked, _free) = (0, 0, 0, false, default, default, 0, 0, 0);

    // Between two walls the way out may be behind it, where it never looks: told to go round and held from turning, it steps back, turning as far as it can, until there is room.
    private void SeeWhetherItTurns(double3 from, double3 faced)
    {
        if (_settings.Will <= 0 || _settings.BackSpeed <= 0 || _input.Speed <= 0)
        {
            return;
        }

        var told = Level(_input.Way) ?? _heading;
        var turned = DetMath.Atan2(double3.Dot(double3.Cross(faced, _heading), _up), double3.Dot(faced, _heading));
        var isHeld = Math.Abs(Off(told)) > FarOff && Math.Abs(turned) < Creeps * StepSeconds;
        if (_back > 0)
        {
            _free = isHeld ? 0 : _free + 1;
            var went = -double3.Dot(Place - from, _heading);
            _blocked = went < 1e-4 ? _blocked + 1 : 0;
            _back = _free * StepSeconds > Free || _blocked * StepSeconds > Free ? 0 : _back - Math.Max(went, 0);
            _blocked = _back > 0 ? _blocked : 0;
            return;
        }

        _blocked = isHeld && Math.Abs(_speed) < Stands ? _blocked + 1 : 0;
        if (_blocked * StepSeconds >= Blocked)
        {
            (_back, _blocked, _free) = (_settings.Length, 0, 0);
        }
    }

    // Which way to go, and how fast at most, so that it can stop where that ends.
    private (double3 Way, double Most) Choose()
    {
        var told = Level(_input.Way) ?? _heading;
        if (_settings.Will <= 0 || _input.Speed <= 0)
        {
            ForgetWay();
            return (told, double.PositiveInfinity);
        }

        _open -= Math.Abs(_speed) * StepSeconds;
        Look(told);
        return (_aside == 0 ? told : Turned(told, _aside), Math.Sqrt(2 * Counts * _settings.Braking * Math.Max(_open, 0)));
    }

    private void Look(double3 told)
    {
        var most = _settings.Will * Math.PI / 2;
        var steps = (int)Math.Ceiling(most / Apart);
        var aside = _look == 0 ? 0 : most * ((_look + 1) / 2) / steps * (_look % 2 == 1 ? _side : -_side);
        var gap = (_squeezes ? Squeezes * _settings.Gap : _settings.Gap) + (_look == 0 && _aside != 0 ? Surely : 0);
        var far = Math.Max(LooksAhead, Math.Max(LooksSeconds * _speed, LooksStops * _speed * _speed / (2 * _settings.Braking)));
        var open = OpenAlong(aside == 0 ? told : Turned(told, aside), far, gap);
        if (open >= far)
        {
            Take(aside, far);
            (_look, _squeezes, _best) = (0, false, default);
            return;
        }

        // Rather a way that ends near the one it is told than one a little longer.
        var worth = open * (1 - (0.5 * Math.Abs(aside) / (Math.PI / 2)));
        _best = worth > _best.Worth ? (aside, open, worth) : _best;
        if (++_look <= 2 * steps)
        {
            return;
        }

        if (_squeezes)
        {
            Take(_wide.Aside, _wide.Open);
        }

        (_look, _squeezes, _wide, _best) = (0, !_squeezes, _best, default);
    }

    private void Take(double aside, double open)
    {
        (_aside, _open) = (aside, open);
        _side = aside == 0 ? _side : Math.Sign(aside);
    }

    // How far a way is open, in metres from its front: along the bend it takes to get there and then straight on, over ground it can stand on.
    private double OpenAlong(double3 way, double far, double gap)
    {
        var front = (_settings.Length / 2) + _settings.Ahead;
        var (whole, off) = (front + far, Off(way));
        var part = Math.Max(Part, whole / MostParts);

        // From standing it turns first.
        var speed = Math.Max(Math.Abs(_speed), Rolls);
        var bend = Math.Abs(_speed) < Stands && Math.Abs(off) > FarOff && _settings.SpotTurn > 0 ? 0 : speed / FastestTurn(speed);
        var arc = Math.Abs(off) * bend;
        var outwards = Left * Math.Sign(off);
        var slope = Steepest;
        var reach = _settings.StepHeight + (part * slope) + 0.1;

        // Its own width is free where it is; the room beside it need not be.
        var radius = 0.9 * _settings.Radius;
        var (from, height) = (Place, 0.0);
        for (var gone = 0.0; gone < whole;)
        {
            var next = Math.Min(gone + part, whole);
            var to = Place + (next <= arc
                ? (_heading * (bend * DetMath.Sin(next / bend))) + (outwards * (bend * (1 - DetMath.Cos(next / bend))))
                : arc > 0
                    ? (_heading * (bend * DetMath.Sin(arc / bend))) + (outwards * (bend * (1 - DetMath.Cos(arc / bend)))) + (way * (next - arc))
                    : way * next);
            var ground = _scene.FeelDown(to + (_up * height), _up, reach, reach, Foot, _filter);
            if (ground is not { } rise || Math.Abs(rise) > slope * part || IsTooDeep(to + (_up * (height + rise))))
            {
                return gone - front;
            }

            height += rise;
            to += _up * height;
            var over = _up * (_settings.StepHeight + radius + 0.02);
            if (_scene.MeetsBall(from + over, to - from, radius, _filter) is { } share)
            {
                return gone + (share * (next - gone)) + _settings.Radius - front;
            }

            (from, gone, radius) = (to, next, _settings.Radius + gap);
        }

        return far;
    }

    private bool IsTooDeep(double3 ground)
    {
        if (_scene.Ground is not { } body || float.IsPositiveInfinity(_settings.WadeDepth))
        {
            return false;
        }

        var depth = body.LiquidAt(ground).DepthAt(ground.Length() - body.Radius);
        return depth > _settings.WadeDepth && depth > _stand.Depth;
    }
}
