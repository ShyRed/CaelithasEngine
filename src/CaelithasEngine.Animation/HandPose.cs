using System.Numerics;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

/// <summary>How a person's hand is held: relaxed, a loose fist, round a stick, or as a game has it.</summary>
/// <remarks>
/// <para>
/// Recordings of people mostly have no fingers, and a body's own at rest are however its mesh was made. A hand pose is counted from straight fingers and not from that rest, so it looks alike on every body whose fingers have the names
/// of <see cref="HumanoidBones"/>. A body with fewer fingers does the rest.
/// </para>
/// <para>It becomes part of a <see cref="Clip"/>, for one of the <see cref="PoseLayers"/> over a gait: alone, with an arm that carries something, or two of them with the way between.</para>
/// </remarks>
/// <example>
/// <code>
/// // Both hands relaxed at 0 s and loose fists at 1 s: a game sets the layer's time by how fast somebody goes.
/// var draft = new ClipDraft("hands", seconds: 1);
/// foreach (var isLeft in (bool[])[true, false])
/// {
///     HandPose.Relaxed.AddTo(draft, 0, human.Skeleton, human.Names, isLeft);
///     HandPose.LooseFist.AddTo(draft, 1, human.Skeleton, human.Names, isLeft);
/// }
///
/// PoseLayer hands = layers.Add(HandPose.Fingers);
/// hands.Play(draft.Build());
/// hands.Speed = 0;
/// hands.Time = howFast;
/// </code>
/// </example>
public sealed record HandPose
{
    // The joint before a fingertip has no bone behind it that says how far it is bent at rest. It bends along with the middle one, by about this much of it.
    private const float EndAlong = 0.5f;

    // By which share of a slant the fingers turn. The rest is in the hand.
    private const float FingersAlong = 0.6f;

    // How many spreads each lies off the middle finger, to the index finger's side.
    private static readonly (string Finger, int Off)[] Four = [("Index", 1), ("Middle", 0), ("Ring", -1), ("Little", -2)];

    /// <summary>The bones a hand pose turns, for a layer: both hands' fingers and thumbs with all that hangs on them.</summary>
    public static ReadOnlySpan<string> Fingers => s_fingers;

    private static readonly string[] s_fingers = [.. from side in (string[])["left", "right"] from bone in (string[])["ThumbMetacarpal", "IndexProximal", "MiddleProximal", "RingProximal", "LittleProximal"] select side + bone];

    /// <summary>A hand that hangs and does nothing, as measured on fifteen people whose arm hung down with the palm to the thigh.</summary>
    /// <remarks>Lee and others, "Relaxed hand postures": the index and middle finger are bent by 28 to 33 degrees at the knuckle, 26 to 30 at the middle joint and 13 before the tip. The thumb lies along the index finger.</remarks>
    public static HandPose Relaxed { get; } = new() { Knuckles = 0.53f, MiddleJoints = 0.49f, EndJoints = 0.23f, Spread = 0.09f, Thumb = new Vector3(0.9f, 0.2f, 0.4f), ThumbJoints = 0.15f };

    /// <summary>A fist that holds nothing, as of somebody who runs: the thumb lies straight on top of the index finger.</summary>
    public static HandPose LooseFist { get; } = new() { Knuckles = 0.95f, MiddleJoints = 1.2f, EndJoints = 0.6f, Thumb = new Vector3(0.95f, 0.25f, 0.2f), ThumbJoints = 0 };

    /// <summary>A fist closed round a stick as thick as a torch, the thumb over the fingers.</summary>
    public static HandPose Grip { get; } = new() { Knuckles = 0.67f, MiddleJoints = 1.45f, EndJoints = 1.3f, Thumb = new Vector3(0.66f, 0.15f, 0.74f), ThumbJoints = 0.2f };

    /// <summary>A fist closed round a pole of 3 to 4 cm that stands upright beside a raised forearm, as a guard holds a spear: the pole lies slantwise from between thumb and index finger down across the palm, so the wrist stays straight, and
    /// the thumb closes over it from the other side. A wrong wrist gives it away: with <see cref="Grip"/>, which is square to the hand, it takes the whole angle.</summary>
    /// <remarks>Fitted to the skin of a gloved hand round a pole of 36 mm.</remarks>
    public static HandPose Pole { get; } = new() { Knuckles = 0.77f, MiddleJoints = 0.86f, EndJoints = 0.5f, Index = new Vector3(0.16f, 0.91f, 0.48f), Slant = 0.785f, Thumb = new Vector3(0.59f, 0.11f, 0.56f), ThumbJoints = 0 };

    /// <summary>A closed fist round something thin and flat that comes in between ring and little finger and goes out over the index finger, such as a rein: the thumb lies on top of it, nearly straight.</summary>
    public static HandPose Rein { get; } = new() { Knuckles = 1.05f, MiddleJoints = 1.6f, EndJoints = 0.85f, Thumb = new Vector3(0.88f, 0.34f, 0.32f), ThumbJoints = 0.12f };

    /// <summary>How far fingers are bent where they begin, in radians from straight.</summary>
    public required float Knuckles { get; init; }

    /// <summary>How far they are bent in the middle.</summary>
    public required float MiddleJoints { get; init; }

    /// <summary>How far they are bent before their tips.</summary>
    public required float EndJoints { get; init; }

    /// <summary>How far each finger lies off the next one to its side, in radians: 0 for side by side, as in a fist.</summary>
    public float Spread { get; init; }

    /// <summary>The index finger's own bends at its knuckle (X), in its middle (Y) and before its tip (Z), in radians; null, the default, for as the others are. Round something slantwise it lies further up and more open.</summary>
    public Vector3? Index { get; init; }

    /// <summary>How far what the fingers close round lies slantwise in the hand, in radians: 0, the default, for square across the palm, as a hammer; above 0 its end at the index finger leans to the fingertips
    /// and the other one to the wrist, as a pole's does that stands upright beside a raised forearm. The curled fingers turn along with it, each about its knuckle, by three fifths of that.</summary>
    public float Slant { get; init; }

    /// <summary>Which way the thumb points from its root: along the hand towards the fingertips (X), across it to the index finger's side (Y), and out of the palm (Z).</summary>
    public required Vector3 Thumb { get; init; }

    /// <summary>How far each of the thumb's two joints is bent towards the fingers.</summary>
    public required float ThumbJoints { get; init; }

    /// <summary>Holds one hand so in a clip, at a time.</summary>
    /// <param name="draft">The clip. The fingers of this hand may have earlier keys in it.</param>
    /// <param name="at">When, in its seconds.</param>
    /// <param name="skeleton">The body, whose fingers at rest say how far they have to be bent.</param>
    /// <param name="names">What its bones are called.</param>
    /// <param name="isLeft">Which hand.</param>
    /// <returns>The clip, for its next part.</returns>
    /// <exception cref="ArgumentException">The body has no hand with an index and a middle finger on that side, or <see cref="Thumb"/> points nowhere.</exception>
    public ClipDraft AddTo(ClipDraft draft, double at, Skeleton skeleton, BoneNames names, bool isLeft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        var side = isLeft ? "left" : "right";
        if (Place("Hand") is not { } wrist || Place("IndexProximal") is not { } index || Place("MiddleProximal") is not { } middle)
        {
            throw new ArgumentException($"This body has no {side}Hand with an index and a middle finger: a hand pose needs both to know which way the palm faces.", nameof(names));
        }

        if (!(Thumb.LengthSquared() > 1e-6f))
        {
            throw new ArgumentException("The thumb of this hand pose points nowhere. Give it a way of any length but zero.", nameof(draft));
        }

        // The hand's own axes at rest: towards the fingertips, to the index finger's side, out of the palm; and what fingers bend about.
        var along = Vector3.Normalize(middle - wrist);
        var across = index - middle;
        across = Vector3.Normalize(across - (along * Vector3.Dot(across, along)));
        var palm = Vector3.Cross(along, across) * (isLeft ? 1 : -1);
        var hinge = Vector3.Cross(along, palm);
        var slanted = Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(across, along)), FingersAlong * Slant);
        foreach (var (finger, off) in Four)
        {
            if (Place(finger + "Proximal") is not { } first || Place(finger + "Intermediate") is not { } second || Place(finger + "Distal") is not { } third)
            {
                continue;
            }

            var (knuckle, joint, end) = finger == "Index" && Index is { } own ? (own.X, own.Y, own.Z) : (Knuckles, MiddleJoints, EndJoints);

            // Bent about the knuckles, then the little that is left to the side: so it doesn't roll about its own length.
            var (sin, cos) = MathF.SinCos(off * Spread);
            var (upper, lower) = (To(second - first, knuckle), To(third - second, knuckle + joint));
            draft.Turn(side + finger + "Proximal", at, slanted * upper).Turn(side + finger + "Intermediate", at, Quaternion.Conjugate(upper) * lower);

            // Seen from the bone it hangs on, so in that one's axes at rest.
            Turn(finger + "Distal", Vector3.Transform(hinge, Quaternion.Conjugate(lower)), end - (EndAlong * Bend(second - first, third - second, hinge)));

            Quaternion To(Vector3 rests, float bend)
            {
                var bent = Quaternion.CreateFromAxisAngle(hinge, bend - Bend(along, rests, hinge));
                var (down, on) = MathF.SinCos(bend);
                return Between(Vector3.Normalize(Vector3.Transform(rests, bent)), (((along * on) + (palm * down)) * cos) + (across * sin)) * bent;
            }
        }

        if (Place("ThumbMetacarpal") is { } root && Place("ThumbProximal") is { } near && Place("ThumbDistal") is { } far)
        {
            var way = Vector3.Normalize((along * Thumb.X) + (across * Thumb.Y) + (palm * Thumb.Z));
            var first = Between(Vector3.Normalize(near - root), way);

            // It bends over the palm to the other fingers. The bone behind goes on from there and then the shortest way, as at rest it stands to the side as well.
            var folds = Vector3.Cross(way, palm - across);
            folds = folds.LengthSquared() > 1e-6f ? Vector3.Normalize(folds) : hinge;
            var second = Between(Vector3.Normalize(Vector3.Transform(far - near, first)), Vector3.Transform(way, Quaternion.CreateFromAxisAngle(folds, ThumbJoints))) * first;
            draft.Turn(side + "ThumbMetacarpal", at, first).Turn(side + "ThumbProximal", at, Quaternion.Conjugate(first) * second);
            Turn("ThumbDistal", Vector3.Transform(folds, Quaternion.Conjugate(second)), ThumbJoints);
        }

        return draft;

        Vector3? Place(string bone) => names.IndexOf(side + bone) is >= 0 and var i ? skeleton.Bones[i].Position : null;

        void Turn(string bone, Vector3 axis, float angle) => draft.Turn(side + bone, at, Quaternion.CreateFromAxisAngle(axis, angle));
    }

    // The shortest turn from one way to another, both of length 1 and not opposite.
    private static Quaternion Between(Vector3 from, Vector3 to) => Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1 + Vector3.Dot(from, to)));

    // How far one way is turned from another about an axis, whatever either has along it: fingers spread too.
    private static float Bend(Vector3 from, Vector3 to, Vector3 axis) =>
        MathF.Atan2(Vector3.Dot(Vector3.Cross(from, to), axis), Vector3.Dot(from, to) - (Vector3.Dot(from, axis) * Vector3.Dot(to, axis)));
}
