using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Physics;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// Fits a tree's colliders and mass to its Tree Skeleton, never to a mesh, so they do not change with a level's sides
/// (docs/research/flora-generators.md, section 6).
/// </summary>
/// <remarks>
/// The trunk gets four to six capsules, one more per 6 m of height, up to where it thins to a third of its foot. With
/// <see cref="TreeColliders.Limbs"/>, the eight order-1 limbs with the largest <c>length · radius²</c>, each thicker
/// than 0.2% of the height, get one capsule over their inner 60%. Mass is the wood's volume, frustum by frustum, at
/// 750 kg/m³. Neither the root flare nor the roots count: they are about the ground, where a capsule wide enough for
/// the flare would hold a walker off the trunk a metre up; a foot may cross a root, as on a real forest floor, and the
/// roots' wood stays in the ground when the tree falls.
/// </remarks>
[Deterministic]
internal static class TreePhysics
{
    public const int MaxLimbCapsules = 8;
    private const float WoodDensity = 750;

    public static PhysicsDescription Fit(scoped in SkeletonDraft skeleton, TreeColliders mode, float height)
    {
        var nodes = skeleton.Nodes;
        var limbs = skeleton.Limbs;

        // Mass and centre of mass, frustum by frustum in node order. Roots stay in the ground when the tree falls.
        var (volume, moment) = (0.0, Vector3.Zero);
        for (var l = 0; l < limbs.Length && !skeleton.IsRoot(l); l++)
        {
            var limb = limbs[l];
            for (var k = 1; k < limb.Count; k++)
            {
                var (a, b) = (nodes[limb.First + k - 1], nodes[limb.First + k]);
                var length = b.Distance - a.Distance;
                var v = MathF.PI * length * ((a.Radius * a.Radius) + (a.Radius * b.Radius) + (b.Radius * b.Radius)) / 3;
                volume += v;
                moment = TreeMaths.AddScaled(moment, TreeMaths.Add(a.Position, b.Position), 0.5f * v);
            }
        }

        var centre = volume > 0 ? TreeMaths.Scale(moment, (float)(1 / volume)) : Vector3.Zero;
        var mass = (float)(volume * WoodDensity);
        if (mode == TreeColliders.None)
        {
            return new PhysicsDescription(mass, centre);
        }

        Span<CapsuleCollider> capsules = stackalloc CapsuleCollider[6 + MaxLimbCapsules];
        var count = 0;
        var trunk = limbs[0];
        var foot = nodes[trunk.First].Radius;
        var reach = trunk.Length;
        for (var k = 1; k < trunk.Count; k++)
        {
            if (nodes[trunk.First + k].Radius < foot / 3)
            {
                reach = nodes[trunk.First + k].Distance;
                break;
            }
        }

        var pieces = Math.Clamp(3 + (int)(height / 6), 4, 6);
        for (var i = 0; i < pieces; i++)
        {
            var (a, _) = At(nodes, trunk, reach * i / pieces);
            var (b, _) = At(nodes, trunk, reach * (i + 1) / pieces);
            var (_, r) = At(nodes, trunk, reach * (i + 0.5f) / pieces);
            capsules[count++] = new CapsuleCollider(a, b, r);
        }

        if (mode == TreeColliders.Limbs)
        {
            // The largest limbs by length · radius², largest first and in index order on a tie.
            var (lastScore, lastIndex) = (float.MaxValue, -1);
            for (var c = 0; c < MaxLimbCapsules; c++)
            {
                var (score, pick) = (-1f, -1);
                for (var l = 1; l < limbs.Length; l++)
                {
                    var limb = limbs[l];
                    var radius = nodes[limb.First].Radius;
                    if (limb.Order != 1 || radius < 0.002f * height)
                    {
                        continue;
                    }

                    var s = limb.Length * radius * radius;
                    var after = s < lastScore || (s == lastScore && l > lastIndex);
                    if (after && s > score)
                    {
                        (score, pick) = (s, l);
                    }
                }

                if (pick < 0)
                {
                    break;
                }

                var chosen = limbs[pick];
                var (a, _) = At(nodes, chosen, 0);
                var (b, _) = At(nodes, chosen, 0.6f * chosen.Length);
                var (_, r) = At(nodes, chosen, 0.3f * chosen.Length);
                capsules[count++] = new CapsuleCollider(a, b, r);
                (lastScore, lastIndex) = (score, pick);
            }
        }

        return new PhysicsDescription(mass, centre, capsules: capsules[..count]);
    }

    // The point on a limb's axis and its radius, `distance` metres from its base.
    private static (Vector3 Position, float Radius) At(ReadOnlySpan<SkeletonDraft.Node> nodes, in SkeletonDraft.Limb limb, float distance)
    {
        for (var k = 1; k < limb.Count; k++)
        {
            var (a, b) = (nodes[limb.First + k - 1], nodes[limb.First + k]);
            if (b.Distance >= distance || k == limb.Count - 1)
            {
                var length = b.Distance - a.Distance;
                var t = length > 0 ? Math.Clamp((distance - a.Distance) / length, 0, 1) : 0;
                return (TreeMaths.Lerp(a.Position, b.Position, t), a.Radius + ((b.Radius - a.Radius) * t));
            }
        }

        return (nodes[limb.First].Position, nodes[limb.First].Radius);
    }
}
