using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// A tree's foot: the root flare that widens the trunk near the ground, and surface roots or buttresses that radiate
/// out of it and sink below the ground (docs/research/tree-roots.md).
/// </summary>
/// <remarks>
/// <para>
/// A Generator cannot see the terrain, so the foot reaches below the ground instead: the trunk goes on down to
/// <see cref="TreeRecipe.RootDepth"/>, still widening, and every root's tip ends deeper still, in proportion to its
/// reach, so it falls as steeply as the foot. On a slope the ground meets bark, never the trunk's cut end, and a
/// downhill root is under the ground before it thins.
/// </para>
/// <para>
/// The flare is a radius profile the mesher lays on extra trunk rings, not part of the skeleton: the extra radius at
/// distance <c>d</c> up the trunk is <c>F (1 − d/H)²</c> of the trunk's, which meets the plain trunk smoothly at the
/// flare's top <c>H</c> and goes on as a straight cone below the ground. Roots are order-0 limbs on the trunk, so they
/// carry the trunk's still Wind Word. Each starts inside the trunk, under the flare, runs out in a vertical plane and
/// eases down, its top falling all the way, so no root rises above the flare's top and every tip ends below the ground.
/// Its first ring is hidden on the trunk's axis, small enough to stay inside the trunk however tall the root is.
/// Its rings are spent where it shows on level ground: one inside the trunk, five from the trunk's surface to where its
/// top meets the ground, and one at the buried tip.
/// A root's rings are half as tall again as wide near the trunk, round at the tip; a buttress's are three times as
/// tall, its top edge at the flare's top.
/// </para>
/// </remarks>
[Deterministic]
internal static class TreeRoots
{
    /// <summary>Nodes per root: enough for Level 0's rings.</summary>
    public const int NodesPerRoot = 7;

    // A root's rings near the trunk, height over width: a plain root's lobe, and a buttress's plate.
    private const float RootTall = 1.5f;
    private const float ButtressTall = 3;

    // Where a plain root starts, as a share of the flare's height; its top stays below the flare's top.
    private const float RootStart = 0.45f;

    // A root's tip radius, as a share of its start.
    private const float TipRadius = 0.2f;

    // Where a root's path starts, inside the trunk, as a share of its radius out from the axis.
    private const float Inside = 0.7f;

    // How far a root's hidden first ring may reach from the trunk's axis, as a share of the plain trunk's radius at the
    // flare's top: inside the 6-sided trunk of Level 1, whose sides are 0.87 of its radius from the axis.
    private const float FirstRingReach = 0.8f;

    // Steps of the search for where a root's top meets level ground.
    private const int BuriedSteps = 64;

    // The flare's arc length is summed over this many steps, the same on every level.
    private const int ArcSteps = 16;

    /// <summary>The nodes and limbs the Recipe's roots add to its skeleton.</summary>
    public static (int Nodes, int Limbs) Capacity(in TreeRecipe recipe) => (recipe.Roots * NodesPerRoot, recipe.Roots);

    /// <summary>Sets the flare's top and adds the Recipe's roots to a grown skeleton, after every other limb.</summary>
    public static void Grow(ref SkeletonDraft skeleton, in TreeRecipe recipe)
    {
        var trunk = skeleton.Limbs[0];
        var trunkNodes = skeleton.Nodes.Slice(trunk.First, trunk.Count);
        var r = recipe.TrunkRadius;

        // The flare's top is a distance along the trunk, as the mesher lays its rings; roots stay under its height.
        var length = 0f;
        for (var k = 1; k < trunkNodes.Length; k++)
        {
            length += TreeMaths.Distance(trunkNodes[k].Position, trunkNodes[k - 1].Position);
        }

        var top = Math.Min(recipe.FlareHeight * r, 0.5f * length);
        var topHeight = AlongTrunk(trunkNodes, top).Y;
        var narrowest = RadiusAt(trunkNodes, topHeight);
        skeleton.FlareTop = top;
        skeleton.FirstRoot = skeleton.LimbCount;
        if (recipe.Roots == 0)
        {
            return;
        }

        var seeds = recipe.Seed.Derive("roots");
        var turn = TreeMaths.Unit(seeds.Derive("turn"));
        var foot = r * (1 + recipe.FlareStrength);
        var depth = recipe.RootDepth * r;
        Span<float> at = stackalloc float[NodesPerRoot];
        for (var i = 0; i < recipe.Roots; i++)
        {
            var s = seeds.At((ulong)i);

            // Evenly around the trunk, each jittered by up to a quarter of the gap.
            var angle = 2 * Math.PI * (turn + ((i + 0.5 + (0.25 * TreeMaths.Signed(s, 0))) / recipe.Roots));
            var (cos, sin) = ((float)DetMath.Cos(angle), (float)DetMath.Sin(angle));
            var buttress = TreeMaths.Unit(s.Derive("buttress")) < recipe.ButtressChance;
            var tall = buttress ? ButtressTall : RootTall;
            var reach = foot + (recipe.RootLength * r * (1 + (0.25f * TreeMaths.Signed(s, 1))));

            // The start keeps the root's top at or under the flare's top: a buttress's top edge is there.
            var radius = Math.Min(recipe.RootRadius * r * (1 + (0.15f * TreeMaths.Signed(s, 2))), topHeight / tall);
            var root = new Path(
                buttress ? topHeight - (radius * tall) : Math.Min(RootStart * topHeight, topHeight - (radius * tall)),
                Inside * r,
                reach,
                radius,
                tall,

                // The tip sinks as steeply as the foot does under the flare's widest ring, so on a slope the foot
                // covers, the downhill roots dive under the ground before they thin.
                (depth * reach / foot) + (TipRadius * radius));

            // Rings where they show: one inside the trunk, five from the trunk's surface to where the root's top meets
            // level ground, and the buried tip.
            var surface = (r - root.Inside) / (reach - root.Inside);
            var buried = 1f;
            for (var step = 1; step <= BuriedSteps; step++)
            {
                var t = surface + ((1 - surface) * step / BuriedSteps);
                if (root.TopAt(t) <= 0)
                {
                    buried = t;
                    break;
                }
            }

            buried = Math.Clamp(buried, surface + (0.1f * (1 - surface)), 1 - (0.1f * (1 - surface)));
            at[0] = 0;
            for (var k = 1; k < NodesPerRoot - 1; k++)
            {
                at[k] = surface + ((buried - surface) * (k - 1) / (NodesPerRoot - 3));
            }

            at[^1] = 1;
            var axis = AxisAt(trunkNodes, root.Start);
            skeleton.StartLimb(0, trunk.First + NearestNode(trunkNodes, root.Start));
            ref var limb = ref skeleton.Limbs[^1];
            (limb.Order, limb.Tall) = (0, tall);

            // The hidden first ring sits on the trunk's axis, small enough that all of it, tall as it is and however it
            // tilts, stays inside the trunk: its open end never shows where the root leaves the bark.
            skeleton.AddNode(new Vector3(axis.X, root.Height(0), axis.Z), Math.Min(root.Radius(0), FirstRingReach * narrowest / tall));
            foreach (var t in at[1..])
            {
                var x = root.Out(t);
                skeleton.AddNode(new Vector3(axis.X + (x * cos), root.Height(t), axis.Z + (x * sin)), root.Radius(t));
            }
        }
    }

    /// <summary>A root's height over its width a share <paramref name="along"/> of its length out: its base's, easing to 1 at the tip.</summary>
    public static float TallAt(float tall, float along)
    {
        var u = 1 - along;
        return 1 + ((tall - 1) * u * u);
    }

    // The point on the trunk's axis `distance` metres along it from its foot.
    private static Vector3 AlongTrunk(ReadOnlySpan<SkeletonDraft.Node> trunk, float distance)
    {
        var walked = 0f;
        for (var k = 1; k < trunk.Length; k++)
        {
            var (a, b) = (trunk[k - 1].Position, trunk[k].Position);
            var span = TreeMaths.Distance(a, b);
            if (walked + span >= distance || k == trunk.Length - 1)
            {
                return TreeMaths.Lerp(a, b, span > 0 ? Math.Clamp((distance - walked) / span, 0, 1) : 0);
            }

            walked += span;
        }

        return trunk[0].Position;
    }

    // The point on the trunk's axis at height y.
    private static Vector3 AxisAt(ReadOnlySpan<SkeletonDraft.Node> trunk, float y)
    {
        for (var k = 1; k < trunk.Length; k++)
        {
            var (a, b) = (trunk[k - 1].Position, trunk[k].Position);
            if (b.Y >= y || k == trunk.Length - 1)
            {
                var span = b.Y - a.Y;
                return TreeMaths.Lerp(a, b, span > 0 ? Math.Clamp((y - a.Y) / span, 0, 1) : 0);
            }
        }

        return trunk[0].Position;
    }

    // The plain trunk's radius at height y.
    private static float RadiusAt(ReadOnlySpan<SkeletonDraft.Node> trunk, float y)
    {
        for (var k = 1; k < trunk.Length; k++)
        {
            var (a, b) = (trunk[k - 1], trunk[k]);
            if (b.Position.Y >= y || k == trunk.Length - 1)
            {
                var span = b.Position.Y - a.Position.Y;
                var t = span > 0 ? Math.Clamp((y - a.Position.Y) / span, 0, 1) : 0;
                return a.Radius + ((b.Radius - a.Radius) * t);
            }
        }

        return trunk[0].Radius;
    }

    private static int NearestNode(ReadOnlySpan<SkeletonDraft.Node> trunk, float y)
    {
        var (best, nearest) = (float.MaxValue, 0);
        for (var k = 0; k < trunk.Length; k++)
        {
            var d = Math.Abs(trunk[k].Position.Y - y);
            if (d < best)
            {
                (best, nearest) = (d, k);
            }
        }

        return nearest;
    }

    // A root's shape at t from 0 (inside the trunk) to 1 (its tip): out at an even pace, down fast off the trunk to a
    // hump along the ground, then under it; thinning fast near the trunk, as real roots do in their zone of rapid
    // taper. Its top only falls, so it never rises above where it starts.
    private readonly record struct Path(float Start, float Inside, float Reach, float BaseRadius, float Tall, float Sink)
    {
        public float Out(float t) => Inside + (t * (Reach - Inside));

        public float Height(float t)
        {
            var u = 1 - t;
            return (Start * u * u * u * u) - (Sink * t * t);
        }

        public float Radius(float t) => BaseRadius * (TipRadius + ((1 - TipRadius) * (1 - t)));

        public float TopAt(float t) => Height(t) + (Radius(t) * TallAt(Tall, t));
    }

    /// <summary>The flare's radius profile along the trunk: a factor on the plain trunk's radius, its slope and the bark's arc length.</summary>
    /// <param name="Strength">The extra radius at the ground, as a share of the trunk's.</param>
    /// <param name="Top">Where it ends, in metres up the trunk.</param>
    /// <param name="Foot">The plain trunk's radius at the ground, in metres.</param>
    public readonly record struct Flare(float Strength, float Top, float Foot)
    {
        /// <summary>Whether the trunk widens at all.</summary>
        public bool On => Strength > 0 && Top > 0;

        /// <summary>The factor on the trunk's radius at distance <paramref name="d"/> up the trunk, negative below the ground.</summary>
        public float Scale(float d)
        {
            if (!On || d >= Top)
            {
                return 1;
            }

            var t = d / Top;
            if (t < 0)
            {
                return 1 + (Strength * (1 - (2 * t)));
            }

            var u = 1 - t;
            return 1 + (Strength * u * u);
        }

        /// <summary>How fast <see cref="Scale"/> grows with <paramref name="d"/>, per metre: negative, as the trunk narrows upwards.</summary>
        public float ScaleSlope(float d)
        {
            if (!On || d >= Top)
            {
                return 0;
            }

            var u = d < 0 ? 1 : 1 - (d / Top);
            return -2 * Strength * u / Top;
        }

        /// <summary>
        /// The bark's length along the surface from the ground to <paramref name="d"/>, so the texture does not stretch
        /// down the flare; the same at a given distance on every level.
        /// </summary>
        public float Arc(float d)
        {
            if (!On)
            {
                return d;
            }

            if (d <= 0)
            {
                var slope = Foot * ScaleSlope(-1);
                return d * MathF.Sqrt(1 + (slope * slope));
            }

            var reach = Math.Min(d, Top);
            var step = reach / ArcSteps;
            var arc = 0f;
            for (var i = 0; i < ArcSteps; i++)
            {
                var slope = Foot * ScaleSlope((i + 0.5f) * step);
                arc += step * MathF.Sqrt(1 + (slope * slope));
            }

            return arc + (d - reach);
        }
    }
}
