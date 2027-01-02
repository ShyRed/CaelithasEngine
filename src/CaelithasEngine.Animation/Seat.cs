using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

/// <summary>A place to sit: on a thing such as a bench, or on a bone of another body such as a horse's back. Where one faces, how one sits, where hands and feet go, and where one gets off.</summary>
/// <remarks>
/// Data alone, and no rule: who may sit there, and what that lets them do, is the game's to say. Any thread may read it, and any number of <see cref="Seated"/> may be made of one. All its places are in metres in
/// the axes of what it is on: a thing's own, or those of a body at rest, from the joint of the bone. Its Y is the way up from the seat.
/// </remarks>
/// <example>
/// <code>
/// // A plank 7 cm thick with its middle at the thing's origin, and a wall behind it: off to the front, else to the left.
/// var bench = new Seat(new Vector3(0, 0.035f, 0)) { Exits = [SeatExit.Ahead, new SeatExit(new Vector3(0.9f, 0, 0), Vector3.UnitX)] };
///
/// // A saddle, with stirrups and reins.
/// var saddle = new Seat("trunk 2", at) { Hands = [leftRein, rightRein], Feet = [leftStirrup, rightStirrup], Exits = [left, right] };
/// </code>
/// </example>
public sealed record Seat
{
    // How far a palm's middle is over the rein that comes in at the lower edge of its fist, in metres.
    private const float AboveRein = 0.045f;

    /// <summary>A seat on a thing.</summary>
    /// <param name="at">Where one sits: the seat's top under the middle of the hips.</param>
    /// <param name="facing">Which way one faces, at right angles to the thing's Y; null for its Z.</param>
    public Seat(Vector3 at, Vector3? facing = null) => (At, Facing) = (at, facing ?? Vector3.UnitZ);

    /// <summary>A seat on a bone of another body.</summary>
    /// <param name="bone">The bone's name.</param>
    /// <param name="at">Where one sits, from that bone's joint, in the body's axes at rest.</param>
    /// <param name="facing">Which way one faces, in the same axes; null for ahead.</param>
    public Seat(string bone, Vector3 at, Vector3? facing = null)
        : this(at, facing)
    {
        ArgumentException.ThrowIfNullOrEmpty(bone);
        Bone = bone;
    }

    /// <summary>
    /// A rider's seat on a saddle: upright, the balls of the feet in the stirrups and the hands at the reins, where its <see cref="TackPlan"/> has them, a back that gives, and hands that go along with what the reins are buckled to. One gets on and off over the back (<see cref="SeatOver"/>) at the left, or else at the right;
    /// on a saddle without stirrups there is nothing to step into, and where one gets on is the game's to add.
    /// </summary>
    /// <param name="tack">The tack.</param>
    /// <param name="seat">Which of its seats (<see cref="TackBundle.Seats"/>), for a back that carries two.</param>
    /// <exception cref="ArgumentOutOfRangeException">It has no such seat: nobody sits on a pack saddle.</exception>
    /// <example>
    /// <code>
    /// // Only at the right, from a block of half a metre.
    /// var seat = Seat.Of(tack);
    /// seat = seat with { Exits = [seat.Exits[1] with { At = seat.Exits[1].At + new Vector3(0, 0.5f, 0) }] };
    /// </code>
    /// </example>
    public static Seat Of(TackBundle tack, int seat = 0)
    {
        ArgumentNullException.ThrowIfNull(tack);
        if (seat < 0 || seat >= tack.Seats.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(seat), seat, $"This tack has {tack.Seats.Length} seats, counted from 0.");
        }

        var at = tack.Seats[seat];
        var joint = tack.Skeleton.Bones[tack.Names.IndexOf(at.Bone)].Position.X;
        return new Seat(at.Bone, at.At)
        {
            Chest = 0, Pelvis = 0, Ball = 0.06f, Give = new SeatGive(), Hands = [.. at.Hands.Select(Hand)], Feet = at.Feet, Exits = at.Feet.IsEmpty ? [SeatExit.Ahead] : [Side(1), Side(-1)],
        };

        // The palms face each other, a little down.
        SeatHold Hand(Vector3 hand, int index)
        {
            var side = index == 0 ? 1 : -1;
            var hold = new SeatHold(hand + new Vector3(0, AboveRein, 0), new Vector3(-side, -0.2f, 0));
            foreach (var line in tack.Lines)
            {
                if (line.Seat == seat && !line.IsStirrup && (line.Side == side || line.Side == 0))
                {
                    var first = tack.Names.IndexOf(line.Bones[0]);
                    var on = tack.Skeleton.Bones[first].Parent;
                    return hold with { Pull = new SeatPull(on, tack.Skeleton.Bones[first].Position - tack.Skeleton.Bones[on].Position) };
                }
            }

            return hold;
        }

        SeatExit Side(float side)
        {
            return new SeatExit(On(at.On.Stand), new Vector3(-side, 0, 0.45f)) { Over = new SeatOver(at.On.Clear, at.On.Wide) { Holds = [new SeatHold(On(at.On.Ahead)), new SeatHold(On(at.On.Front))] } };

            Vector3 On(Vector3 left) => left with { X = ((left.X + joint) * side) - joint };
        }
    }

    /// <summary>The bone it is on; null on a thing.</summary>
    public string? Bone { get; }

    /// <summary>Where one sits: the seat's top under the middle of the hips.</summary>
    public Vector3 At { get; }

    /// <summary>Which way one faces.</summary>
    public Vector3 Facing { get; }

    /// <summary>How back, arms and head are held on it, by a clip that is played from its beginning; hips and legs are the seat's. Null, the default, for as they are when standing, with the hands on the thighs.</summary>
    public Clip? Pose { get; init; }

    /// <summary>How far the chest leans ahead, in radians: 0.2 for somebody at ease, 0 upright.</summary>
    public float Chest { get; init; } = 0.2f;

    /// <summary>How far the pelvis is rolled back, in radians: 0.3 for somebody at ease, 0 for a rider.</summary>
    public float Pelvis { get; init; } = 0.3f;

    /// <summary>What the hands hold, the left one first. Empty, the default, for hands that lie on the thighs, or go by <see cref="Pose"/> if there is one.</summary>
    public ImmutableArray<SeatHold> Hands { get; init; } = [];

    /// <summary>Where the soles go, one for each leg of the body: stirrups, a footrest. Empty, the default, for feet that stay where they stand, stand on the ground before the seat, or hang where they don't reach it.</summary>
    public ImmutableArray<Vector3> Feet { get; init; } = [];

    /// <summary>How far ahead of its middle a sole stands on its place of <see cref="Feet"/>, in metres for a grown person: 0, the default, or 0.06 for the ball of the foot, as in a stirrup.</summary>
    public float Ball { get; init; }

    /// <summary>Where one gets on and off, the best first. <see cref="SeatExit.Ahead"/> alone by default.</summary>
    public ImmutableArray<SeatExit> Exits { get; init; } = [SeatExit.Ahead];

    /// <summary>How the pelvis goes along as the seat tips ahead and back.</summary>
    public SeatFollow Pitch { get; init; } = new(0.75f, 0.12f);

    /// <summary>How it goes along as the seat tips to a side.</summary>
    public SeatFollow Roll { get; init; } = new(0.75f, 0.12f);

    /// <summary>How the back gives as the seat goes up and down, as a horse's does at a trot; null, the default, for hips and head that go with it stiffly.</summary>
    public SeatGive? Give { get; init; }

    /// <summary>How one sits down and gets up.</summary>
    public SeatMoves Moves { get; init; } = new();
}

/// <summary>What a hand holds on a <see cref="Seat"/>.</summary>
/// <param name="At">Where the palm goes.</param>
/// <param name="Facing">Which way the palm faces there; null leaves it to how the arm bends.</param>
public readonly record struct SeatHold(Vector3 At, Vector3? Facing = null)
{
    /// <summary>What it goes along with, such as a horse's mouth that pulls at a rein; null, the default, for a hand that keeps its place on the seat.</summary>
    public SeatPull? Pull { get; init; }
}

/// <summary>Takes a hand along with a place on the body that carries the seat, by how far that place is off where it is at rest, as seen from the seat: a rein then stays as long as it is, and neither jerks nor sags.</summary>
/// <param name="Bone">The bone, by its number in that body.</param>
/// <param name="At">The place, from the bone's joint, in the body's axes at rest.</param>
/// <param name="Share">How much of its way the hand goes along, from 0 to 1.</param>
/// <param name="Most">How far it goes at most, in metres: a head that grazes is not followed.</param>
public readonly record struct SeatPull(int Bone, Vector3 At, float Share = 0.7f, float Most = 0.12f);

/// <summary>How somebody gives as their seat goes up and down: the trunk hangs on it as a weight on a spring. As the seat comes up the pelvis rolls back, as it drops it comes ahead again, and the chest leans against that and against the seat's own pushes, so that the head stays over the hips and goes on evenly.</summary>
/// <param name="Rate">How often a second the spring would swing by itself. Lower is softer.</param>
/// <param name="Damping">How soon that dies out: 1 is at once, without swinging past.</param>
/// <param name="Roll">How far the pelvis rolls for each metre that the trunk lags behind, in radians.</param>
/// <param name="Steady">How much of the seat's pushes ahead and back the head stays out of, from 0 to 1. A steady push, as it sets off, still tips it a little.</param>
/// <param name="Lift">How far the hips leave their place or sink in at most, in metres: clothes and a saddle give by so much.</param>
public sealed record SeatGive(float Rate = 1.2f, float Damping = 0.7f, float Roll = 7, float Lift = 0.008f, float Steady = 1);

/// <summary>Where one stands before sitting down and after getting up.</summary>
/// <param name="At">The place between the feet; null for right before the seat, as far from it as the legs of whoever sits there want it.</param>
/// <param name="Facing">Which way one faces there; null for as on the seat.</param>
public readonly record struct SeatExit(Vector3? At, Vector3? Facing = null)
{
    /// <summary>Right before the seat, with the back to it: the feet stay where they are.</summary>
    public static SeatExit Ahead => default;

    /// <summary>How one gets on here with a leg over the back, as onto a horse; null, the default, for sitting down from before the seat. Such an exit has a place beside the seat (<see cref="At"/>), and the seat places for the feet (<see cref="Seat.Feet"/>).</summary>
    public SeatOver? Over { get; init; }
}

/// <summary>A way onto what one sits astride, a horse, a dragon or a machine: one foot goes where it will be on the seat, up beside the back until that leg is straight, the other leg over what is behind the seat, and down. Off is the same way back.</summary>
/// <remarks>Nobody needs to type it in for a saddle: <see cref="Seat.Of(TackBundle, int)"/> has it from the tack, measured.</remarks>
/// <param name="Clear">How high what the leg passes behind the seat is over the seat's top, in metres: a croup, a cantle, a pack.</param>
/// <param name="Wide">How far out the side reaches beside the seat, from its middle, in metres.</param>
public sealed record SeatOver(float Clear, float Wide)
{
    /// <summary>What the hands hold on the way: the one of the side one gets on by first, such as a mane, then the other one, such as a pommel. Empty for none.</summary>
    public ImmutableArray<SeatHold> Holds { get; init; } = [];
}

/// <summary>How a pelvis goes along with a seat that tips; the back takes up what it does, and the head stays upright.</summary>
/// <param name="Share">How much of it, from 0 to 1.</param>
/// <param name="Seconds">How long it lags behind.</param>
public readonly record struct SeatFollow(float Share, float Seconds);

/// <summary>How somebody sits down and gets up. The numbers are a grown person's (docs/design/seats.md); a child is quicker.</summary>
public sealed record SeatMoves
{
    /// <summary>How long sitting down takes, in seconds, until the back is upright again.</summary>
    public float Down { get; init; } = 1.9f;

    /// <summary>How long getting up takes, in seconds, from the first lean ahead.</summary>
    public float Up { get; init; } = 1.8f;

    /// <summary>How far the trunk leans ahead on the way down, in radians, onto a seat as high as the knees. It leans further for a lower one.</summary>
    public float LeanDown { get; init; } = 0.6f;

    /// <summary>The same on the way up, before the hips leave the seat.</summary>
    public float LeanUp { get; init; } = 0.75f;

    /// <summary>How one gets on with a leg over the back (<see cref="SeatExit.Over"/>).</summary>
    public SeatClimb Over { get; init; } = new();

    /// <summary>How long getting off by that way takes, in seconds.</summary>
    public float Back { get; init; } = 2.8f;
}

/// <summary>How somebody gets onto a back with a leg over it: how long each part takes, in seconds, and how far the leg bends. The numbers are read off a film of riders (docs/research/riding.md); a heavy or an old one takes longer, and over a wide back the knee bends less.</summary>
public sealed record SeatClimb
{
    /// <summary>How long the near foot takes into its iron, the hands to their holds.</summary>
    public float Step { get; init; } = 0.75f;

    /// <summary>How long they spring up until they stand in the iron.</summary>
    public float Spring { get; init; } = 0.65f;

    /// <summary>How long the other leg takes over the back: the knee first, then the shank, the foot last.</summary>
    public float Swing { get; init; } = 0.5f;

    /// <summary>How long it comes down the far side, until they sit.</summary>
    public float Fall { get; init; } = 0.35f;

    /// <summary>How long its foot feels for its iron, as the hands take the reins.</summary>
    public float Find { get; init; } = 0.8f;

    /// <summary>How far the knee is bent as it comes over, in radians from straight; it is the most of the whole way.</summary>
    public float Bend { get; init; } = 1.7f;

    /// <summary>How long all of it takes.</summary>
    public float Seconds => Step + Spring + Swing + Fall + Find;
}

/// <summary>Whether there is room for somebody to stand, as of <c>PhysicsScene.HasRoom</c>.</summary>
/// <param name="place">Where they would stand, from the body's centre in the body-fixed frame, in metres.</param>
/// <param name="heading">Which way they would face.</param>
public delegate bool ExitRoom(Brutal.Numerics.double3 place, Brutal.Numerics.double3 heading);
