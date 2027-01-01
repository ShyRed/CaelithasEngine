using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Creatures;

// An animal's body as capsules on its bones, which what hangs on it bumps against: as thick as fits inside its skin.
[VisualOutput]
internal static class AnimalCapsules
{
    // Over how many sections of a part a capsule goes at the most.
    private const float Piece = 1.5f;

    // Capsules in the flat sections of all that isn't loose and that isNear says something can reach. apart: how far one is over the next, as a share of how thick they are; between two the skin lies deeper than they do, by 0.29
    // of that thickness at 1.4, which long hair covers, and by 0.05 at 0.6, for a strap. How thick those are is measured on the body: where a neck runs into the chest it is wider than by itself.
    public static ImmutableArray<BodyCapsule> Of(AnimalPlan plan, AnimalLayout layout, IShapeField skin, float height, ImmutableArray<Bone>.Builder bones, ImmutableArray<string> names, Func<Vector3, Vector3, float, bool> isNear, float apart = 1.4f)
    {
        var body = ImmutableArray.CreateBuilder<BodyCapsule>();
        foreach (var limb in layout.Limbs)
        {
            var part = plan.Parts[limb.Part];
            if (part.Joints.IsEmpty || part.Loose is not null)
            {
                continue;
            }

            for (var j = 0; j < part.Joints.Length; j++)
            {
                var (from, to) = (j == 0 ? 0 : part.Joints[j].Along, j + 1 < part.Joints.Length ? part.Joints[j + 1].Along : part.Sections.Length - 1);
                var (joint, pieces) = (bones[limb.FirstBone + j].Position, Math.Max((int)MathF.Ceiling((to - from) / Piece), 1));
                for (var p = 0; p < pieces && to > from; p++)
                {
                    // As many over each other as it takes to fill the section: one in a round head, more in a neck or a thigh.
                    var (start, end) = (float.Lerp(from, to, p / (float)pieces), float.Lerp(from, to, (p + 1f) / pieces));
                    var (middle, top) = (Within(limb, part, (start + end) / 2, 0), Within(limb, part, (start + end) / 2, 1));
                    var (tall, thick) = (Vector3.Distance(middle, top), Math.Max(Wide(middle), 0.01f));
                    var highest = Math.Max(1 - (thick / tall), 0);
                    var rows = 1 + (int)MathF.Ceiling(2 * highest * tall / (apart * thick));
                    for (var row = 0; row < rows; row++)
                    {
                        var up = rows == 1 ? 0 : highest * ((2f * row / (rows - 1)) - 1);
                        var (a, b) = (Within(limb, part, start, up), Within(limb, part, end, up));
                        var (wideA, wideB) = (Wide(a), Wide(b));

                        // Where the body bends, a straight one would come out of it halfway.
                        var fits = 1f;
                        foreach (var t in (ReadOnlySpan<float>)[0.25f, 0.5f, 0.75f])
                        {
                            fits = Math.Min(fits, Wide(Vector3.Lerp(a, b, t)) / Math.Max(float.Lerp(wideA, wideB, t), 1e-4f));
                        }

                        (wideA, wideB) = (wideA * fits, wideB * fits);
                        if (wideA > 0 && wideB > 0 && isNear(a, b, Math.Max(wideA, wideB)))
                        {
                            body.Add(new BodyCapsule(names[limb.FirstBone + j], a - joint, b - joint, wideA, wideB));
                        }
                    }
                }
            }
        }

        return body.ToImmutable();

        // A place in a flat section of a part, so far up or down from its middle.
        Vector3 Within(in AnimalLayout.Limb limb, AnimalPart part, float along, float up)
        {
            var s = Math.Clamp((int)along, 0, part.Sections.Length - 2);
            var (a, b, f, side) = (part.Sections[s], part.Sections[s + 1], Math.Clamp(along - s, 0, 1), limb.Side);
            Vector3 Middle(in AnimalSection q) => new(side * q.Side, float.Lerp((q.UpperUp + q.LowerUp) / 2, q.UpperUp, up), float.Lerp((q.UpperAhead + q.LowerAhead) / 2, q.UpperAhead, up));
            return Vector3.Lerp(Middle(a), Middle(b), f) * height;
        }

        // How thick a capsule may be there: as much as fits inside, so that it never lifts what lies on the skin.
        float Wide(Vector3 at) => -(float)skin.Distance(at.X, at.Y, at.Z);
    }

    // As thick as wanted, but no farther than each bone is from the capsules at rest.
    public static ImmutableArray<float> Radii(ReadOnlySpan<Vector3> joints, float wanted, ImmutableArray<BodyCapsule> body, Func<string, Vector3> joint)
    {
        var radii = ImmutableArray.CreateBuilder<float>();
        for (var bone = 1; bone < joints.Length; bone++)
        {
            var room = wanted;
            foreach (var part in body)
            {
                var (a, b) = (joint(part.Bone) + part.From, joint(part.Bone) + part.To);
                foreach (var share in (ReadOnlySpan<float>)[0.25f, 0.5f, 0.75f, 1])
                {
                    var at = Vector3.Lerp(joints[bone - 1], joints[bone], share);
                    var way = Math.Clamp(Vector3.Dot(at - a, b - a) / Math.Max((b - a).LengthSquared(), 1e-12f), 0, 1);
                    room = Math.Min(room, Vector3.Distance(at, a + ((b - a) * way)) - float.Lerp(part.FromRadius, part.ToRadius, way));
                }
            }

            radii.Add(Math.Max(room, 0.004f));
        }

        return radii.ToImmutable();
    }
}
