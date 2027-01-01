using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>
/// The animal Generator: an <see cref="AnimalPlan"/>'s bones at one animal's size, how it walks and what others run into
/// (docs/design/animals.md). It takes microseconds and may run inline. All of its output is Gameplay Output.
/// </summary>
[Deterministic]
public sealed class AnimalGenerator : Generator<AnimalRecipe, Animal>
{
    /// <inheritdoc/>
    public override string Id => "animal";

    /// <inheritdoc/>
    public override int Version => 4;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The plan is broken: a part grows from a later one, has too few sections, or a leg too few joints.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The height, the girth, the variety or gravity is out of range.</exception>
    public override Animal Generate(in AnimalRecipe recipe, in GenContext context)
    {
        var plan = recipe.Plan;
        var (height, girth) = recipe.Own();
        var gravity = recipe.Gravity;
        var layout = new AnimalLayout(plan);
        var bones = ImmutableArray.CreateBuilder<Bone>();
        var names = ImmutableArray.CreateBuilder<string>();
        var legs = ImmutableArray.CreateBuilder<Leg>();
        var phases = ImmutableArray.CreateBuilder<float>();
        var loose = ImmutableArray.CreateBuilder<LoosePart>();
        var (head, hips) = (-1, 0.0);
        foreach (var limb in layout.Limbs)
        {
            var (part, side) = (plan.Parts[limb.Part], limb.Side);
            for (var j = 0; j < part.Joints.Length; j++)
            {
                var joint = part.Joints[j];
                bones.Add(new Bone(limb.ParentOf(j), Metres(side * joint.Side, joint.Up, joint.Ahead)));
                names.Add($"{(part.IsPaired ? side > 0 ? "left " : "right " : "")}{part.Name}{(j == 0 ? "" : $" {j + 1}")}");
            }

            if (part.Loose is { } how)
            {
                var (end, last) = (part.Sections[^1], part.Joints[^1]);
                loose.Add(new LoosePart(
                    [.. names.Skip(names.Count - part.Joints.Length)],
                    Metres(side * (end.Side - last.Side), ((end.UpperUp + end.LowerUp) / 2) - last.Up, ((end.UpperAhead + end.LowerAhead) / 2) - last.Ahead), how));
            }

            // The first part of a neck's end that isn't one of a pair is what turns to look.
            head = head < 0 && !part.IsPaired && part.Onto > 0 && part.Joints.Length > 0 ? limb.FirstBone : head;
            if (part.Leg is not { } leg)
            {
                continue;
            }

            var upper = limb.FirstBone + (leg.Blade > 0 ? 1 : 0);
            var count = AnimalLayout.JointsOf(part, leg);
            var ankle = part.Joints[^(leg.Hoof is null ? 1 : 2)];
            legs.Add(new Leg(
                upper, upper + 1, upper + count - 1, Metres(side * ankle.Side, 0, leg.Sole), leg.KneeAhead ? Vector3.UnitZ : -Vector3.UnitZ,
                count == 4 ? upper + 2 : -1, (float)(leg.Toe * height), leg.Blade, (float)(leg.Heel * height), leg.Fold)
            {
                Hoof = leg.Hoof is null ? -1 : upper + count, Gives = leg.Hoof?.Gives ?? 0, Tucks = leg.Hoof?.Tucks ?? 0,
            });
            phases.Add(Lands(side, leg.Phase, leg.Right));
            hips = Math.Max(hips, part.Joints[upper - limb.FirstBone].Up);
        }

        // Dynamic similarity (docs/research/skeletal-animation.md): the same share of the height a stride, slower for a larger one.
        var gait = new Gait
        {
            Phases = phases.ToImmutable(),
            Duty = plan.Duty,
            Stride = (float)(plan.Stride * height),
            Speed = Speed(plan.Pace),
            Lift = (float)(plan.Lift * height),
            Bob = (float)(0.01 * height),
            Sway = (float)(0.01 * height),
            Roll = plan.Roll,
            Strike = plan.Strike,
            Longest = plan.Longest,
            Until = plan.Faster.IsEmpty ? float.PositiveInfinity : Speed(plan.Faster[0].From),
        };
        var faster = ImmutableArray.CreateBuilder<Gait>();
        for (var i = 0; i < plan.Faster.Length; i++)
        {
            var next = plan.Faster[i];
            var parts = plan.Parts.Count(static part => part.Leg is not null);
            if (next.Phases.IsDefault || next.Phases.Length != parts || next.Right.IsDefault || (next.Right.Length != 0 && next.Right.Length != parts))
            {
                throw new ArgumentException($"The plan's faster gait {i} needs one phase for each of its leg parts, and as many or none for the right ones.", nameof(recipe));
            }

            faster.Add(new Gait
            {
                Phases = [.. layout.Limbs.Where(limb => plan.Parts[limb.Part].Leg is not null).Select(limb => Lands(limb.Side, next.Phases[LegsBefore(limb.Part)], next.Right.IsEmpty ? null : next.Right[LegsBefore(limb.Part)]))],
                Duty = next.Duty,
                Stride = (float)(next.Stride * height),
                Speed = Speed(next.Pace),
                Least = Speed(next.Least),
                Lift = (float)(next.Lift * height),
                Bob = (float)(next.Bob * height),
                Sway = 0,
                Roll = next.Roll,
                Strike = next.Strike,
                Until = i + 1 < plan.Faster.Length ? Speed(plan.Faster[i + 1].From) : float.PositiveInfinity,
            });
        }

        return new Animal(new Skeleton(bones.ToImmutable(), legs.ToImmutable(), head), new BoneNames(names.ToImmutable()), gait, Trunk(), (float)height, loose.ToImmutable(), faster.ToImmutable());

        float Speed(float froude) => (float)Math.Sqrt(froude * gravity * hips * height);

        // When a leg's foot lands: the right one's by itself where the plan says so, else half a stride after the left one.
        static float Lands(int side, float left, float? right) => (side < 0 && right is { } own ? own : left + (side > 0 ? 0 : 0.5f)) % 1;

        int LegsBefore(int part) => plan.Parts.Take(part).Count(static before => before.Leg is not null);

        Vector3 Metres(double left, double up, double ahead) => new((float)(left * height), (float)(up * height), (float)(ahead * height));

        // A lying capsule as wide as the trunk: who comes near goes round it.
        PhysicsDescription Trunk()
        {
            var sections = plan.Parts[0].Sections;
            var (back, front, wide, low, high) = (double.MaxValue, double.MinValue, 0.0, double.MaxValue, double.MinValue);
            foreach (var section in sections)
            {
                (back, front) = (Math.Min(back, Math.Min(section.UpperAhead, section.LowerAhead)), Math.Max(front, Math.Max(section.UpperAhead, section.LowerAhead)));
                (low, high, wide) = (Math.Min(low, section.LowerUp), Math.Max(high, section.UpperUp), Math.Max(wide, section.Wide * girth));
            }

            var middle = (low + high) / 2;
            return new PhysicsDescription(
                (float)(plan.Mass * height * height * height * girth), Metres(0, middle, (back + front) / 2),
                capsules: [new CapsuleCollider(Metres(0, middle, back + wide), Metres(0, middle, Math.Max(front - wide, back + wide + 0.01)), (float)(wide * height))]);
        }
    }
}

// Which parts a plan's animal has, both of a pair, and which bones are whose: the same for its bones and for its skin.
[Deterministic]
internal sealed class AnimalLayout
{
    public AnimalLayout(AnimalPlan plan)
    {
        if (plan.Parts.IsDefaultOrEmpty || plan.Parts[0] is not { Onto: -1, IsPaired: false, Joints.Length: > 0 })
        {
            throw new ArgumentException("An animal's first part is its trunk: it grows from nothing, there is one of it, and it has a joint.", nameof(plan));
        }

        var limbs = ImmutableArray.CreateBuilder<Limb>();
        var (first, bones) = (new (int Left, int Right)[plan.Parts.Length], 0);
        for (var p = 0; p < plan.Parts.Length; p++)
        {
            var part = plan.Parts[p];
            if (part.Sections.IsDefault || part.Joints.IsDefault || part.Sections.Length < 2 || (p > 0 && (part.Onto < 0 || part.Onto >= p)))
            {
                throw new ArgumentException($"The part \"{part.Name}\" needs two sections at least, and grows from one before it.", nameof(plan));
            }

            if (part.Hollows.IsDefault || part.Hollows.Any(static hollow => hollow.Sections.IsDefault || hollow.Sections.Length < 2 || !(hollow.Blend >= 0)))
            {
                throw new ArgumentException($"A hollow of \"{part.Name}\" needs two sections at least and a blend of 0 or more.", nameof(plan));
            }

            foreach (var joint in part.Joints)
            {
                if (!(joint.Bend > 0) || !float.IsFinite(joint.Bend) || !float.IsFinite(joint.Later))
                {
                    throw new ArgumentException($"A joint of \"{part.Name}\" bends over {joint.Bend} sections and {joint.Later} later behind: the first is above 0, and both have an end.", nameof(plan));
                }
            }

            if (part.Leg is { } leg && JointsOf(part, leg) is not (3 or 4))
            {
                throw new ArgumentException($"The leg \"{part.Name}\" has {part.Joints.Length} joints: it needs hip, knee and ankle, a hock before the ankle if it has one, a shoulder blade first if that swings, and a hoof last if that turns.", nameof(plan));
            }

            if (part.Crest is not null && (p == 0 || part.Joints.Length > 0))
            {
                throw new ArgumentException($"\"{part.Name}\" can't lie along another part: {(p == 0 ? "it is what everything else hangs on" : "it has joints of its own")}.", nameof(plan));
            }

            if (part.Loose is not null && (p == 0 || part.Leg is not null || part.Joints.Length == 0))
            {
                throw new ArgumentException($"\"{part.Name}\" can't hang loose: it is {(p == 0 ? "what everything else hangs on" : part.Leg is not null ? "a leg" : "a part without a joint")}.", nameof(plan));
            }

            foreach (var side in part.IsPaired ? (ReadOnlySpan<int>)[1, -1] : [1])
            {
                var onto = p == 0 ? -1 : side < 0 ? first[part.Onto].Right : first[part.Onto].Left;
                var limb = new Limb(p, side, part.IsPaired, onto, bones, onto < 0 ? -1 : HolderOf(plan, limbs[onto], part));
                if (side > 0)
                {
                    first[p] = (limbs.Count, limbs.Count);
                }
                else
                {
                    first[p].Right = limbs.Count;
                }

                limbs.Add(limb);
                bones += part.Joints.Length;
            }
        }

        Limbs = limbs.ToImmutable();
    }

    public ImmutableArray<Limb> Limbs { get; }

    // A leg's joints from hip to ankle, without its shoulder blade and its hoof.
    public static int JointsOf(AnimalPart part, AnimalLeg leg) => part.Joints.Length - (leg.Blade > 0 ? 1 : 0) - (leg.Hoof is null ? 0 : 1);

    // The bone a part hangs on: its holder's last one that begins before the place it grows from.
    private static int HolderOf(AnimalPlan plan, in Limb holder, AnimalPart part)
    {
        var sections = plan.Parts[holder.Part].Sections;
        var (root, nearest, along) = (part.Sections[0], double.MaxValue, 0);
        for (var s = 0; s < sections.Length; s++)
        {
            var ahead = (sections[s].UpperAhead + sections[s].LowerAhead - root.UpperAhead - root.LowerAhead) / 2.0;
            var up = (sections[s].UpperUp + sections[s].LowerUp - root.UpperUp - root.LowerUp) / 2.0;
            if ((ahead * ahead) + (up * up) is var far && far < nearest)
            {
                (nearest, along) = (far, s);
            }
        }

        var joints = plan.Parts[holder.Part].Joints;
        if (joints.IsEmpty)
        {
            return holder.Parent;
        }

        var bone = 0;
        while (bone + 1 < joints.Length && joints[bone + 1].Along <= along)
        {
            bone++;
        }

        return holder.FirstBone + bone;
    }

    // One part of the animal, or one of a pair: which part of the plan it is, on which side (1 the left or the middle, -1 the right),
    // whether there is another on the other side, which limb it grows from, and the bones it has and hangs on.
    public readonly record struct Limb(int Part, int Side, bool IsPaired, int Onto, int FirstBone, int Parent)
    {
        public int ParentOf(int joint) => joint == 0 ? Parent : FirstBone + joint - 1;
    }
}
