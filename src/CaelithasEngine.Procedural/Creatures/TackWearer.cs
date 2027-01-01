using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Creatures;

// What tack is laid on: a skin, the bones it hangs on, and places on it as one sees them from the side. The same on both sides of x = 0. An animal is the only one so far; a person or a barrel would be another.
[VisualOutput]
internal abstract class TackWearer
{
    public abstract Skeleton Skeleton { get; }

    public abstract ImmutableArray<string> Names { get; }

    // How large it is, in metres: how far one has to look for its skin.
    public abstract float Size { get; }

    // How far a place is outside its skin, or inside below 0.
    public abstract float Distance(Vector3 at);

    // Which bones the skin near a place hangs on, and how much on each.
    public abstract void Weigh(Vector3 at, Span<double> weights);

    // A place in the middle plane, in metres.
    public abstract Vector3 At(TackPlace place);

    // The same bone of the other side.
    public abstract int Other(int bone);

    public abstract ImmutableArray<BodyCapsule> Capsules(ImmutableArray<Bone>.Builder bones, Func<Vector3, Vector3, float, bool> isNear);
}

// An animal without what hangs loose, as a strap goes round an ear and not over it, and without a crest that carries hair, as it lies under a mane. Over bare spikes it goes.
[VisualOutput]
internal sealed class AnimalWearer : TackWearer
{
    private readonly AnimalPlan _plan;
    private readonly AnimalLayout _layout;
    private readonly ShapeDraft _body = new();
    private readonly ShapeDraft _whole;
    private readonly List<(int Bone, int On)> _loose = [];
    private readonly Animal _animal;
    private readonly int[] _others;

    public AnimalWearer(in AnimalRecipe recipe, Animal animal, HairPlan? hair)
    {
        (_plan, _animal, _layout) = (recipe.Plan, animal, new AnimalLayout(recipe.Plan));
        _whole = AnimalMeshGenerator.ShapeOf(recipe, _layout, hair);
        var placed = new int[_layout.Limbs.Length];
        _others = [.. Enumerable.Range(0, animal.Skeleton.Bones.Length)];
        for (var l = 0; l < placed.Length; l++)
        {
            var limb = _layout.Limbs[l];
            var part = _plan.Parts[limb.Part];
            for (var j = 0; limb.IsPaired && j < part.Joints.Length; j++)
            {
                // The right one of a pair comes right after the left one.
                _others[limb.FirstBone + j] = limb.FirstBone + j + (limb.Side * part.Joints.Length);
            }

            var isMane = part.Crest is not null && hair is { } grown && grown.Tufts.Any(tuft => tuft.Part == part.Name);
            if (part.Loose is not null || isMane || (limb.Onto >= 0 && placed[limb.Onto] < 0))
            {
                placed[l] = -1;
                _loose.AddRange(Enumerable.Range(limb.FirstBone, part.Joints.Length).Reverse().Select(bone => (bone, bone > limb.FirstBone ? bone - 1 : limb.Parent)));
                continue;
            }

            placed[l] = _body.Add(
                AnimalMeshGenerator.LoftOf(recipe, limb, hair?.CoreOf(part.Name) ?? 1), limb.Onto < 0 ? -1 : placed[limb.Onto], (float)(part.Blend * animal.Height), (float)(part.Reach * animal.Height));
        }
    }

    public override Skeleton Skeleton => _animal.Skeleton;

    public override ImmutableArray<string> Names => _animal.Names.All;

    public override float Size => _animal.Height;

    public override float Distance(Vector3 at) => (float)_body.Distance(at.X, at.Y, at.Z);

    public override int Other(int bone) => _others[bone];

    public override void Weigh(Vector3 at, Span<double> weights)
    {
        weights.Clear();
        Span<PartShare> shares = stackalloc PartShare[ShapeDraft.MaxParts];
        shares = shares[.._whole.At(at, shares)];
        AnimalMeshGenerator.Split(_layout, shares, at.X / (2 * AnimalMeshGenerator.Middle * Size));
        AnimalMeshGenerator.Weigh(_plan, _layout, shares, weights);

        // At the root of an ear the skin goes with the ear too. A strap there goes with the head alone.
        foreach (var (bone, on) in _loose)
        {
            weights[on] += weights[bone];
            weights[bone] = 0;
        }
    }

    public override Vector3 At(TackPlace place)
    {
        var sections = _plan.Parts.First(part => part.Name == place.Part).Sections;
        var whole = 0f;
        for (var s = 1; s < sections.Length; s++)
        {
            whole += Vector2.Distance(Centre(sections[s]), Centre(sections[s - 1]));
        }

        var (left, at, part) = (place.Along * whole, sections.Length - 2, 1f);
        for (var s = 1; s < sections.Length; s++)
        {
            var far = Vector2.Distance(Centre(sections[s]), Centre(sections[s - 1]));
            if (left <= far)
            {
                (at, part) = (s - 1, left / Math.Max(far, 1e-6f));
                break;
            }

            left -= far;
        }

        var (a, b) = (sections[at], sections[at + 1]);
        var upper = new Vector3(0, float.Lerp(a.UpperUp, b.UpperUp, part), float.Lerp(a.UpperAhead, b.UpperAhead, part));
        var lower = new Vector3(0, float.Lerp(a.LowerUp, b.LowerUp, part), float.Lerp(a.LowerAhead, b.LowerAhead, part));
        return Vector3.Lerp(upper, lower, place.Down) * Size;

        static Vector2 Centre(in AnimalSection section) => new((section.UpperAhead + section.LowerAhead) / 2, (section.UpperUp + section.LowerUp) / 2);
    }

    public override ImmutableArray<BodyCapsule> Capsules(ImmutableArray<Bone>.Builder bones, Func<Vector3, Vector3, float, bool> isNear) => AnimalCapsules.Of(_plan, _layout, _body, Size, bones, Names, isNear, apart: 0.6f);
}
