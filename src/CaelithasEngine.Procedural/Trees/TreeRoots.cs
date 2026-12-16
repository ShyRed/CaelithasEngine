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
/// carry the trunk's still Wind Word. Each starts on the trunk's axis inside the flare, runs out in a vertical plane and
/// eases down, its top falling all the way, so no root rises above the flare's top and every tip ends below the ground.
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
        var top = Math.Min(recipe.FlareHeight * r, 0.5f * trunkNodes[^1].Position.Y);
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
            var radius = Math.Min(recipe.RootRadius * r * (1 + (0.15f * TreeMaths.Signed(s, 2))), top / tall);
            var start = buttress ? top - (radius * tall) : Math.Min(RootStart * top, top - (radius * tall));
            var tipRadius = TipRadius * radius;

            // The tip sinks as steeply as the foot does under the flare's widest ring, so on a slope the foot covers,
            // the downhill roots dive under the ground before they thin.
            var sink = (depth * reach / foot) + tipRadius;
            var axis = AxisAt(trunkNodes, start);

            skeleton.StartLimb(0, trunk.First + NearestNode(trunkNodes, start));
            ref var limb = ref skeleton.Limbs[^1];
            (limb.Order, limb.Tall) = (0, tall);
            for (var k = 0; k < NodesPerRoot; k++)
            {
                // Out at an even pace, down fast off the trunk to a hump along the ground, then under it; thinning fast
                // near the trunk, as real roots do in their zone of rapid taper.
                var t = (float)k / (NodesPerRoot - 1);
                var x = t * reach;
                var u = 1 - t;
                var y = (start * u * u * u * u) - (sink * t * t);
                skeleton.AddNode(new Vector3(axis.X + (x * cos), y, axis.Z + (x * sin)), radius * (TipRadius + ((1 - TipRadius) * u)));
            }
        }
    }

    /// <summary>A root's height over its width at node <paramref name="k"/> of <paramref name="count"/>: its base's, easing to 1 at the tip.</summary>
    public static float TallAt(float tall, int k, int count)
    {
        var u = 1 - ((float)k / (count - 1));
        return 1 + ((tall - 1) * u * u);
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
