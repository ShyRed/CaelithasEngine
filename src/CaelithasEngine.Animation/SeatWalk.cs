using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation;

/// <summary>Takes somebody to a <see cref="Seat"/> and onto it, and off again: they walk to one of its exits, turn there with steps until they face as they should, and sit down once they stand still, or get on.</summary>
/// <remarks>
/// It moves nobody. It says which way the body is to go and to face in this Frame, and the game walks and turns it as it does by a player's keys. Who may sit there, and which key it takes, is the game's. Where the seat is may change
/// at any time. Owned by one thread; a Frame allocates nothing.
/// </remarks>
/// <example>
/// <code>
/// var walk = new SeatWalk(seated);
/// if (input.Pressed(Use) &amp;&amp; isNear) { walk.Begin(walk.Nearest(feet, benchAt, benchAxes, ground)); }
///
/// // Each Frame, before the body moves:
/// var goes = walk.Frame(feet, heading, benchAt, benchAxes, seconds, ground);
/// player.Input = new CharacterInput { Move = goes ?? eyes.WayOf(input.Value(Move)) };
///
/// // And once its pose stands:
/// walk.Look(pose, seconds);
/// </code>
/// </example>
public sealed class SeatWalk
{
    // How near they come to the place, in metres, and from how far off they slow down.
    private const double There = 0.035;

    // To get over a back they needn't be there to the centimetre: the rest goes along with the first foot (Rider).
    private const double ThereBesideABack = 0.1;
    private const double Slows = 0.3;

    // How far they may still be turned from the way they face there, as a cosine, and for how long their feet have to be still first: they take a last step to be side by side.
    private const double Turned = 0.995;
    private const double Stands = 0.1;

    // To get over a back they needn't be quite round: the rest of the turn goes along with the first foot.
    private const double NearlyTurned = 0.97;

    // How long a turn may take before they get on as they stand, in seconds.
    private const double Turning = 3;

    private readonly double3[] _feet = new double3[2];
    private Doing _doing;
    private double _time;
    private double _still;
    private double3 _place;
    private double3 _faces;
    private int _exit;

    /// <summary>For somebody who stands.</summary>
    /// <param name="seated">Their way onto the seat from its exits on.</param>
    public SeatWalk(Seated seated)
    {
        ArgumentNullException.ThrowIfNull(seated);
        Seated = seated;
    }

    private enum Doing
    {
        Nothing,
        Walks,
        Turns,
        Sits,
    }

    /// <summary>Their way onto the seat.</summary>
    public Seated Seated { get; }

    /// <summary>How long they try to get there, in seconds, before they give up: something may be in the way.</summary>
    public double Patience { get; init; } = 5;

    /// <summary>Whether it has them: they walk there, turn, sit, or get up.</summary>
    public bool IsBusy => _doing != Doing.Nothing;

    /// <summary>Whether they still walk or turn: until then they may just go elsewhere (<see cref="Stop"/>).</summary>
    public bool IsOnTheWay => _doing is Doing.Walks or Doing.Turns;

    /// <summary>Which way they are to face; null for where they walk.</summary>
    public double3? Faces => _doing is Doing.Turns or Doing.Sits ? _faces : null;

    /// <summary>The exit that is nearest to somebody, of those they can get on by (<see cref="Seated.Reaches"/>).</summary>
    /// <param name="feet">Where they stand, from the body's centre in the body-fixed frame, in metres.</param>
    /// <param name="place">Where the seat's thing is, as in <see cref="Seated.Stand"/>.</param>
    /// <param name="axes">The turn from the thing's axes to that frame's.</param>
    /// <param name="ground">The ground they stand on; null for the height that an exit itself has.</param>
    /// <returns>Its number, or -1 if they reach none.</returns>
    public int Nearest(double3 feet, double3 place, doubleQuat axes, ISurface? ground = null)
    {
        var (best, far) = (-1, double.MaxValue);
        for (var exit = 0; exit < Seated.Seat.Exits.Length; exit++)
        {
            var off = (Seated.Stand(exit, place, axes, ground).Place - feet).Length();
            if (off < far && Seated.Reaches(exit, place, axes, ground))
            {
                (best, far) = (exit, off);
            }
        }

        return best;
    }

    /// <summary>Begins to walk to an exit.</summary>
    /// <param name="exit">Which one.</param>
    /// <returns>False if it has them already.</returns>
    public bool Begin(int exit = 0)
    {
        if (IsBusy || exit < 0 || exit >= Seated.Seat.Exits.Length)
        {
            return false;
        }

        (_doing, _exit, _time, _still) = (Doing.Walks, exit, 0, 0);
        return true;
    }

    /// <summary>Lets them go elsewhere, as long as they are still on the way there. Who sits gets up by <see cref="Seated.GetUp"/>.</summary>
    /// <returns>Whether they were.</returns>
    public bool Stop()
    {
        if (!IsOnTheWay)
        {
            return false;
        }

        _doing = Doing.Nothing;
        return true;
    }

    /// <summary>Where they go in this Frame. They sit down or get on once they stand as they should.</summary>
    /// <param name="feet">Where they stand, from the body's centre in the body-fixed frame, in metres.</param>
    /// <param name="heading">Which way they face.</param>
    /// <param name="place">Where the seat's thing is, as in <see cref="Seated.Stand"/>.</param>
    /// <param name="axes">The turn from the thing's axes to that frame's.</param>
    /// <param name="seconds">The Frame's time.</param>
    /// <param name="ground">The ground they stand on; null for the height that an exit itself has.</param>
    /// <returns>The way, of length 1 for a walk and less to go slower, 0 to stand; null where it has nothing to say.</returns>
    [HotPath]
    public double3? Frame(double3 feet, double3 heading, double3 place, doubleQuat axes, double seconds, ISurface? ground = null)
    {
        _time += seconds;
        switch (_doing)
        {
            case Doing.Nothing:
                return null;
            case Doing.Walks:
                (_place, _faces) = Seated.Stand(_exit, place, axes, ground);
                var way = _place - feet;
                var up = feet * (1 / feet.Length());
                way -= up * double3.Dot(way, up);
                var left = way.Length();
                if (left < (Seated.Seat.Exits[_exit].Over is null ? There : ThereBesideABack))
                {
                    (_doing, _time, _still) = (Doing.Turns, 0, 0);
                    return default(double3);
                }

                if (_time > Patience)
                {
                    _doing = Doing.Nothing;
                    return null;
                }

                return way * (Math.Clamp(left / Slows, 0.12, 1) / left);
            case Doing.Turns:
                // Over a back a foot goes up from wherever it is, in its last step too. Onto a bench both stay where they stand.
                var isOver = Seated.Seat.Exits[_exit].Over is not null;
                if ((double3.Dot(heading, _faces) > (isOver ? NearlyTurned : Turned) && (isOver || _still > Stands)) || _time > Turning)
                {
                    _doing = Seated.SitDown(_exit) ? Doing.Sits : Doing.Nothing;
                }

                return default(double3);
            default:
                if (!Seated.IsActive)
                {
                    _doing = Doing.Nothing;
                    return null;
                }

                _faces = Seated.Stand(Seated.Exit, place, axes, ground).Heading;
                return default(double3);
        }
    }

    /// <summary>Looks whether their feet are still, as they turn. Before <see cref="Seated"/> itself.</summary>
    /// <param name="pose">Their pose, as they stand.</param>
    /// <param name="seconds">The Frame's time.</param>
    [HotPath]
    public void Look(Pose pose, double seconds)
    {
        ArgumentNullException.ThrowIfNull(pose);
        _still += seconds;
        for (var i = 0; i < _feet.Length && i < pose.Skeleton.Legs.Length && _doing == Doing.Turns; i++)
        {
            var foot = pose.Place(pose.Skeleton.Legs[i].Foot, default, Quaternion.Identity).Position;
            (_still, _feet[i]) = ((foot - _feet[i]).Length() < 0.001 ? _still : 0, foot);
        }
    }
}
