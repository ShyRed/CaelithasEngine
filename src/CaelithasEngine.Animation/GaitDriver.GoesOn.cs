using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation;

// How a gait takes a body over that did something else: from where its feet are, and in the middle of a stride if it moves.
public sealed partial class GaitDriver
{
    // How many moments of a stride are looked at for the one to go on with.
    private const int Moments = 48;

    // What a foot in the air counts at a moment when it should stand, or one on the ground when it should be about to land, as a share of the way it goes back while it stands.
    private const double OutOfPlace = 0.3;

    // Up to which share of its swing a foot on the ground can still take that step: it lifts at once, and lands when its time comes.
    private const double StillSteps = 0.6;

    // From which height over the ground on, as a share of the leg's length, a foot is in the air.
    private const double InAir = 0.08;

    private Pose? _from;

    // For how long a body that stands still leaves its feet where they are, in seconds.
    private double _stays;

    // Whether this is the first Frame after that.
    private bool _begins;

    /// <summary>The next <see cref="Advance"/> goes on from how the body is in a pose, as after a fall or a seat, and not from where this gait left it.</summary>
    /// <remarks>Feet near the ground stay where they are, and a body that moves goes on in the middle of the stride that fits them best. <see cref="BodyStates{T}"/> carries the rest over.</remarks>
    /// <param name="pose">The pose, such as <see cref="Pose"/> itself as something else has changed it. It is read by the next <see cref="Advance"/>.</param>
    /// <param name="stays">How long a body that stands still leaves its feet where they are before it puts them side by side, in seconds: until it is up again after a landing, say. One that sets off doesn't wait.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stays"/> is negative or not finite.</exception>
    public void GoOnFrom(Pose pose, double stays = 0)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!(stays >= 0 && double.IsFinite(stays)))
        {
            throw new ArgumentOutOfRangeException(nameof(stays), stays, "Feet stay for 0 seconds or more.");
        }

        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("The pose is another skeleton's.", nameof(pose));
        }

        (_from, _stays) = (pose, stays);
    }

    // Where a foot of the pose is, and how high over the ground.
    private (double3 Place, double Height) FootOf(Pose pose, int leg, double radius, ISurface ground)
    {
        var (sole, foot) = (_skeleton.Legs[leg].Sole, _skeleton.Legs[leg].Hoof < 0 ? _skeleton.Legs[leg].Foot : _skeleton.Legs[leg].Hoof);
        var place = pose.Place(foot, sole - _skeleton.Bones[foot].Position, Quaternion.Identity).Position;
        return (place, place.Length() - radius - ground.Sample(Unit(place)).Height);
    }

    // Stands the feet where the pose has them, and finds the moment of the stride that is most like that. Those too far off for a leg stand at rest.
    private void GoOn(Pose pose, ISurface ground, in CreatureMotion motion, in BodyFrame body)
    {
        Span<double> ahead = stackalloc double[_feet.Length];
        Span<bool> isUp = stackalloc bool[_feet.Length];
        for (var i = 0; i < _feet.Length; i++)
        {
            var (place, height) = FootOf(pose, i, ground.Radius, ground);
            var way = body.In(place) - new double3(_skeleton.Legs[i].Sole.X, 0, _skeleton.Legs[i].Sole.Z);
            way = new double3(way.X, 0, way.Z);
            var length = _legs.Length(i);
            (ahead[i], isUp[i]) = (way.Z, height > InAir * length);
            if (way.Length() < 0.7 * length)
            {
                var (at, normal) = OnGround(ground, place);
                _feet[i] = _feet[i] with { Place = at, Normal = normal, From = at, FromNormal = normal, To = at, ToNormal = normal };
            }
        }

        _begins = true;
        var speed = Math.Abs(WholeWay(motion).Speed);
        if (Way(motion) < 0.1 * _gaits[0].Speed)
        {
            return;
        }

        _walked = 1.5;
        if (_clips is not null)
        {
            MixBySpeed(speed, 0);
        }
        else
        {
            while (_next + 1 < _gaits.Length && speed > _gaits[_next].Until)
            {
                _next++;
            }

            _over = _next;
            Mix();
            _gait.Phases.CopyTo(_phases, 0);
        }

        var goesBack = _gait.Duty * Stride(motion) * Math.Sign(motion.Speed);
        var least = double.PositiveInfinity;
        for (var moment = 0; moment < Moments; moment++)
        {
            var (phase, apart) = (moment / (double)Moments, 0.0);
            for (var i = 0; i < _feet.Length; i++)
            {
                var share = Wrap(phase - _phases[i]);
                var swung = (share - _gait.Duty) / (1 - _gait.Duty);
                var at = swung > 0 ? Smooth(swung) - 0.5 : 0.5 - (share / _gait.Duty);
                var off = ahead[i] - (goesBack * (at - Trails()));
                apart += (off * off) + ((isUp[i] ? swung > 0 : swung < StillSteps) ? 0 : goesBack * goesBack * OutOfPlace * OutOfPlace);
            }

            (_phase, least) = apart < least ? (phase, apart) : (_phase, least);
        }

        for (var i = 0; i < _feet.Length; i++)
        {
            var swung = (Wrap(_phase - _phases[i]) - _gait.Duty) / (1 - _gait.Duty);
            if (swung is > 0 and < StillSteps)
            {
                _feet[i] = _feet[i] with { IsDown = false, Swung = 0, Pace = 1 / ((1 - swung) * (1 - _gait.Duty)) };
            }
        }

        _activity = Math.Min(1.3, Way(motion) / Stride(motion) * _gait.Stride / _gait.Speed);
    }
}
