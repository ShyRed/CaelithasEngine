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

    /// <summary>A rider's seat on a saddle: upright, the soles in the stirrups and the hands at the reins, where its <see cref="TackPlan"/> has them. Where one gets on and off is the game's to add.</summary>
    /// <param name="tack">The tack.</param>
    /// <param name="seat">Which of its seats (<see cref="TackBundle.Seats"/>), for a back that carries two.</param>
    /// <exception cref="ArgumentOutOfRangeException">It has no such seat: nobody sits on a pack saddle.</exception>
    /// <example>
    /// <code>
    /// var seat = Seat.Of(tack) with { Exits = [new SeatExit(new Vector3(0.9f, 0, 0), Vector3.UnitX)] };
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
        return new Seat(at.Bone, at.At) { Chest = 0, Pelvis = 0, Hands = [.. at.Hands.Select(static hand => new SeatHold(hand))], Feet = at.Feet };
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

    /// <summary>Where one gets on and off, the best first. <see cref="SeatExit.Ahead"/> alone by default.</summary>
    public ImmutableArray<SeatExit> Exits { get; init; } = [SeatExit.Ahead];

    /// <summary>How the pelvis goes along as the seat tips ahead and back.</summary>
    public SeatFollow Pitch { get; init; } = new(0.75f, 0.12f);

    /// <summary>How it goes along as the seat tips to a side.</summary>
    public SeatFollow Roll { get; init; } = new(0.75f, 0.12f);

    /// <summary>How one sits down and gets up.</summary>
    public SeatMoves Moves { get; init; } = new();
}

/// <summary>What a hand holds on a <see cref="Seat"/>.</summary>
/// <param name="At">Where the palm goes.</param>
/// <param name="Facing">Which way the palm faces there; null leaves it to how the arm bends.</param>
public readonly record struct SeatHold(Vector3 At, Vector3? Facing = null);

/// <summary>Where one stands before sitting down and after getting up.</summary>
/// <param name="At">The place between the feet; null for right before the seat, as far from it as the legs of whoever sits there want it.</param>
/// <param name="Facing">Which way one faces there; null for as on the seat.</param>
public readonly record struct SeatExit(Vector3? At, Vector3? Facing = null)
{
    /// <summary>Right before the seat, with the back to it: the feet stay where they are.</summary>
    public static SeatExit Ahead => default;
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
}

/// <summary>Whether there is room for somebody to stand, as of <c>PhysicsScene.HasRoom</c>.</summary>
/// <param name="place">Where they would stand, from the body's centre in the body-fixed frame, in metres.</param>
/// <param name="heading">Which way they would face.</param>
public delegate bool ExitRoom(Brutal.Numerics.double3 place, Brutal.Numerics.double3 heading);
