using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Animation;

/// <summary>What hangs on a body, or on nothing but a beam, and how it swings: a rope, a banner, a tail, a mane.</summary>
/// <remarks>Data alone: any thread may read it, and any number of <see cref="SwingingChains"/> may be made of one.</remarks>
/// <example>
/// <code>
/// // A tail of three bones that follows its body and comes back to where the pose has it.
/// var tail = new ChainPlan
/// {
///     Chains = [new Chain(["tail1", "tail2", "tail3"], Tip: new Vector3(0, -0.08f, -0.02f))],
///     Joint = new ChainJoint { PullBack = 2.5f, Drag = 3, Weight = 0 },
/// };
/// </code>
/// </example>
public sealed record ChainPlan
{
    /// <summary>The chains. One whose bones the body doesn't have is left out.</summary>
    public required ImmutableArray<Chain> Chains { get; init; }

    /// <summary>
    /// Whether the chains hold on to each other, as the strips of one piece of cloth do: a banner, a cloak. Each is then beside the next, all have
    /// as many bones, and the air pushes them by how squarely the cloth faces it. Two joints side by side may come closer, never farther apart.
    /// </summary>
    public bool IsLinked { get; init; }

    /// <summary>How much closer than at rest two joints of linked chains side by side may come, as a share: 0.5 by default, for a cloak that falls in
    /// folds; 0.1 for a banner with a rod in its hem, which keeps its width.</summary>
    public float Slack { get; init; } = 0.5f;

    /// <summary>How much farther than at rest two joints of linked chains side by side may go, as a share: cloth with folds has more width than it shows,
    /// and they open when something pushes, such as an elbow under a cloak. 0 by default, for cloth that hangs flat, such as a banner.</summary>
    public float Fullness { get; init; }

    /// <summary>What the chains bump against: capsules on bones of the same body, such as thighs under a cloak. None by default, and then none is
    /// looked for. One on a bone the body doesn't have is left out.</summary>
    public ImmutableArray<ChainShape> Shapes { get; init; } = [];

    /// <summary>How many things beside the body the chains can bump against at once, which <see cref="SwingingChains.SetThing"/> puts somewhere: the plank one sits on, the ground under a long hem. 0 by default.</summary>
    public int Things { get; init; }

    /// <summary>How every joint swings that its <see cref="Chain"/> says nothing else for.</summary>
    public ChainJoint Joint { get; init; } = new();

    /// <summary>
    /// The share of the screen's height below which the body is too small for its chains to swing: they go back to their pose and stay there, at no cost; one that is held at both ends (<see cref="Chain.Hold"/>) stays at them without a swing, at hardly any. 0 by default: they swing however far off.
    /// The game says how large the body is (<see cref="SwingingChains.ScreenHeight"/>).
    /// </summary>
    public float SwitchScreenHeight { get; init; }

    /// <summary>What of an animal hangs loose by its plan, such as its tail and its ears: each about its place in the pose. Null if nothing does.</summary>
    /// <param name="animal">The animal.</param>
    public static ChainPlan? Of(Animal animal)
    {
        ArgumentNullException.ThrowIfNull(animal);
        return animal.Loose.IsEmpty ? null : new ChainPlan
        {
            Chains = [.. animal.Loose.Select(static part => new Chain(
                part.Bones, part.Tip, [.. part.Bones.Select(_ => new ChainJoint { PullBack = part.How.PullBack, Drag = part.How.Drag, Weight = 0, Air = 0.1f })]))],
        };
    }

    /// <summary>An animal's hair: its own chains, each about the way it lies, kept off neck, trunk and legs, and with them what hangs loose by the animal's plan, such as its tail.</summary>
    /// <param name="animal">The animal.</param>
    /// <param name="hair">Its hair, on whose skeleton the chains are.</param>
    /// <returns>The plan, for the hair's skeleton; null if nothing swings.</returns>
    public static ChainPlan? Of(Animal animal, HairBundle hair)
    {
        ArgumentNullException.ThrowIfNull(hair);
        var loose = Of(animal);
        if (loose is null && hair.Chains.IsEmpty)
        {
            return null;
        }

        return new ChainPlan
        {
            Chains =
            [
                // A tail with long hair is thick, keeps off the thighs by that much and flies in the wind.
                .. loose?.Chains.Select(chain => Hairy(chain, hair)) ?? [],
                .. hair.Chains.Select(static chain => new Chain(chain.Bones, chain.Tip, [.. chain.Bones.Select((_, at) => new ChainJoint
                {
                    // Held at its root and free at its end.
                    PullBack = chain.How.PullBack * (1 + (1.5f * (1 - (at / (float)chain.Bones.Length)))), Drag = chain.How.Drag, Weight = 0, Air = chain.How.Air, Flutter = 0.2f, Radius = chain.Radii[at],

                    // Its root goes with the skin, all below hangs.
                    Hangs = at == 0 ? 0.6f : 1,
                })])),
            ],
            Shapes = Capsules(hair.Body),
        };
    }

    private static Chain Hairy(Chain chain, HairBundle hair)
    {
        foreach (var loose in hair.Loose)
        {
            if (loose.Bone == chain.Bones[0])
            {
                return chain with { Joints = [.. chain.Joints.Select((joint, at) => joint with { Air = 0.7f, Flutter = 0.2f, Radius = loose.Radii[at] })] };
            }
        }

        return chain;
    }

    private static ImmutableArray<ChainShape> Capsules(ImmutableArray<BodyCapsule> body) => [.. body.Select(static part => new ChainShape(part.Bone, part.From, part.To, part.FromRadius, part.ToRadius))];

    /// <summary>What hangs of some tack: reins that are laid down before the saddle, stirrup leathers with their irons, a lead rope. In the order of <see cref="TackBundle.Lines"/>, and kept off the body beneath.</summary>
    /// <param name="tack">The tack, on whose skeleton the chains are.</param>
    /// <returns>The plan, for the tack's skeleton; null if nothing hangs.</returns>
    public static ChainPlan? Of(TackBundle tack)
    {
        ArgumentNullException.ThrowIfNull(tack);
        return tack.Lines.IsEmpty ? null : new ChainPlan
        {
            Chains = [.. tack.Lines.Select(static line => new Chain(line.Bones, line.Tip, [.. line.Radii.Select((radius, at) => new ChainJoint
            {
                // Leather rubs in itself, so it soon hangs still. Iron weighs some thirty times as much for its length, and the air hardly moves it.
                Drag = 1.5f, Radius = radius, Mass = line.IsStirrup && at == line.Radii.Length - 1 ? 30 : 1, Air = line.IsStirrup ? 0.02f : 0.15f,
            })]) { Hold = line.HeldOn is { } bone ? new ChainHold(bone, line.HeldAt) : null })],
            Shapes = Capsules(tack.Body),
        };
    }

    /// <summary>A cloak of wool: its strips linked, held to their place at the shoulders and free below, off the body and the clothes beneath.</summary>
    /// <param name="cloak">The cloak.</param>
    public static ChainPlan Of(CloakBundle cloak)
    {
        ArgumentNullException.ThrowIfNull(cloak);
        var wool = new ChainJoint { Air = 1.2f, Drag = 0.8f, Flutter = 0.15f, Radius = 0.035f };

        // A braid along both front edges, and a little of a pull back: thrown behind an arm, an edge would stay there.
        var braid = wool with { Mass = 1.6f, Air = wool.Air / 1.6f, PullBack = 0.6f };
        return new ChainPlan
        {
            Chains = [.. cloak.Strips.Select((strip, at) => new Chain(strip.Bones, strip.Tip, Hangs(at == 0 || at == cloak.Strips.Length - 1 ? braid : wool, strip.Bones.Length)))],
            IsLinked = true, Slack = 0.2f, Fullness = 0.15f, Joint = wool,
            Shapes = Capsules(cloak.Body),
        };

        static ImmutableArray<ChainJoint> Hangs(ChainJoint cloth, int bones) => [cloth with { PullBack = 3, Drag = 3 }, .. Enumerable.Repeat(cloth, bones - 1)];
    }
}

/// <summary>Bones that hang one on another, from the first, which hangs on the body or on whatever carries it.</summary>
/// <param name="Bones">Their names, each one's parent before it.</param>
/// <param name="Tip">From the last one's joint to where it ends, at rest, in metres. Left out, it is as long as the bone before it.</param>
/// <param name="Joints">How each of them swings; left out, all as <see cref="ChainPlan.Joint"/> says.</param>
public sealed record Chain(ImmutableArray<string> Bones, Vector3 Tip = default, ImmutableArray<ChainJoint> Joints = default)
{
    /// <summary>Where its other end is held from the beginning: a rein on the front of a saddle, a rope on a boat's cleat. Null, the default, for one that hangs free. A game may hold it elsewhere at any time
    /// (<see cref="SwingingChains.HoldAt"/>). Not for linked chains, nor for one of a single bone.</summary>
    public ChainHold? Hold { get; init; }
}

/// <summary>A place on a bone at which a <see cref="Chain"/>'s other end is held.</summary>
/// <param name="Bone">The bone's name: one of the same body that swings in no chain.</param>
/// <param name="At">Where, from the bone's joint, in the body's axes at rest.</param>
public readonly record struct ChainHold(string Bone, Vector3 At);

/// <summary>How a bone of a <see cref="Chain"/> swings. By default as a rope does: it falls, and hardly anything holds it up.</summary>
public readonly record struct ChainJoint()
{
    /// <summary>The most <see cref="PullBack"/>.</summary>
    public const float MaxPullBack = 15;

    /// <summary>How strongly its end goes back to where the pose has it, as the swings a second it would make about that: 0, the default, for not at all,
    /// 2 to 4 for a tail, up to <see cref="MaxPullBack"/>.</summary>
    public float PullBack { get; init; }

    /// <summary>How fast a swing dies out by itself, a second: after 1 ÷ this much time a third of its speed is left. The air slows it too.</summary>
    public float Drag { get; init; } = 0.1f;

    /// <summary>Its share of the pull downwards. 0 for a bone whose pose is modelled as it hangs: it then swings about that.</summary>
    public float Weight { get; init; } = 1;

    /// <summary>How much its place in the pose goes on hanging downwards when what its chain hangs on tilts, from 0, the default, for one that goes along as if it were stiff, to 1: a mane on a neck that goes down to the grass.</summary>
    public float Hangs { get; init; }

    /// <summary>How heavy it is for its length, against the others of its chain: a lantern at a rope's end has 50.</summary>
    public float Mass { get; init; } = 1;

    /// <summary>How strongly the air takes it along, a metre: about 0.6 × drag coefficient ÷ its mass in kg/m². 0.05 for a rope, 1 for canvas, 3 for
    /// light cloth.</summary>
    public float Air { get; init; } = 0.05f;

    /// <summary>How thick it is, from its middle, in metres: so far it keeps from a <see cref="ChainShape"/>. 1 cm by default; a lantern has its own radius.</summary>
    public float Radius { get; init; } = 0.01f;

    /// <summary>How restless the air about it is, as a share of the wind: what makes cloth flutter. 0.2 to 0.3 for a banner.</summary>
    public float Flutter { get; init; }
}

/// <summary>A capsule on a bone, which <see cref="Chain"/>s are pushed out of. It may be wider at one end, as a thigh in a skirt is.</summary>
/// <remarks>
/// It goes with its bone. Few and large ones do best: a joint between two that overlap has nowhere to go. A chain that hangs nearer to one than its
/// <see cref="ChainJoint.Radius"/> keeps only that far from it with its first bone,
/// and none can be kept out of a shape that moves over the place it hangs from.
/// </remarks>
/// <param name="Bone">The bone's name.</param>
/// <param name="From">One end of its middle line, from the bone's joint, in the body's axes at rest.</param>
/// <param name="To">The other end; the same for a ball.</param>
/// <param name="FromRadius">How thick it is at the one end, in metres.</param>
/// <param name="ToRadius">How thick it is at the other.</param>
public readonly record struct ChainShape(string Bone, Vector3 From, Vector3 To, float FromRadius, float ToRadius);
