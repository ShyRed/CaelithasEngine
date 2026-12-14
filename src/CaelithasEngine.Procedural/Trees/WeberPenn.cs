using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// Grows a conifer's Tree Skeleton after Weber and Penn (1995), written from the paper: a leader tapering to its tip,
/// tiers of limbs whose length follows the conical shape ratio <c>0.2 + 0.8 r</c>, turned by the golden angle and
/// drooping, and twigs on alternate sides of each limb. Child radii follow the paper's <c>(length ratio)^RatioPower</c>.
/// </summary>
[Deterministic]
internal static class WeberPenn
{
    private const int LimbSegments = 6;
    private const int TwigSegments = 3;
    private const float RatioPower = 1.2f;
    private const float GoldenAngle = 2.39996323f;
    private const float MinRadius = 0.004f;

    /// <summary>The most nodes and limbs <see cref="Grow"/> makes for <paramref name="recipe"/>.</summary>
    public static (int Nodes, int Limbs) Capacity(in TreeRecipe recipe)
    {
        var limbs = 1 + recipe.Limbs + (recipe.Limbs * recipe.Twigs);
        return (TrunkSegments(recipe.Height) + 1 + (recipe.Limbs * (LimbSegments + 1)) + (recipe.Limbs * recipe.Twigs * (TwigSegments + 1)), limbs);
    }

    public static void Grow(ref SkeletonDraft skeleton, in TreeRecipe recipe)
    {
        var height = recipe.Height;
        var seed = recipe.Seed.Derive("weber-penn");

        // The leader: straight up with a slight lean and a gentle wander, tapering to a tenth of its base radius.
        var segments = TrunkSegments(height);
        var lean = seed.Derive("lean");
        var (leanX, leanZ) = (0.02f * TreeMaths.Signed(lean, 0), 0.02f * TreeMaths.Signed(lean, 1));
        var wander = seed.Derive("wander");
        var (wx, wz) = (0f, 0f);
        skeleton.StartLimb(-1, -1);
        for (var k = 0; k <= segments; k++)
        {
            var t = (float)k / segments;
            var y = t * height;
            if (k > 0)
            {
                wx += 0.002f * height * TreeMaths.Signed(wander.At((ulong)k), 0);
                wz += 0.002f * height * TreeMaths.Signed(wander.At((ulong)k), 1);
            }

            var flare = Math.Max(0, 1 - (t * 15));
            var radius = recipe.TrunkRadius * ((1 - (0.9f * t)) + (0.3f * flare * flare));
            skeleton.AddNode(new Vector3((leanX * y) + wx, y, (leanZ * y) + wz), radius);
        }

        // Tiers of limbs from the crown base up, longest at the bottom.
        var limbSeeds = seed.Derive("limbs");
        var phi = TreeMaths.Unit(seed.Derive("turn")) * 2 * MathF.PI;
        var crownBase = recipe.CrownBase;
        var maxLength = 0f;
        var firstLimb = skeleton.LimbCount;
        for (var i = 0; i < recipe.Limbs; i++)
        {
            var s = limbSeeds.At((ulong)i);
            var t = crownBase + ((1 - crownBase) * ((i + 0.5f + (0.4f * TreeMaths.Signed(s, 0))) / recipe.Limbs));
            t = Math.Clamp(t, crownBase, 0.97f);
            var ratio = (1 - t) / (1 - crownBase);
            var length = height * recipe.CrownRadius * (0.2f + (0.8f * ratio)) * (1 + (0.15f * TreeMaths.Signed(s, 1)));
            phi += GoldenAngle + (0.3f * TreeMaths.Signed(s, 2));
            var theta = recipe.LimbAngle + (0.12f * TreeMaths.Signed(s.Derive("angle"), 0));
            var (sinT, cosT) = ((float)DetMath.Sin(theta), (float)DetMath.Cos(theta));
            var direction = new Vector3(sinT * (float)DetMath.Cos(phi), cosT, sinT * (float)DetMath.Sin(phi));
            var node = Math.Clamp((int)((t * segments) + 0.5f), 1, segments - 1);
            var parent = skeleton.Nodes[node];
            var radius = Math.Max(MinRadius, Math.Min(0.6f * parent.Radius, parent.Radius * (float)DetMath.Pow(length / height, RatioPower)));
            Branch(ref skeleton, 0, node, direction, length, radius, recipe.Droop, LimbSegments, s.Derive("bend"));
            maxLength = Math.Max(maxLength, length);
        }

        // Twigs on alternate sides of each limb, more on longer limbs, shorter towards its tip.
        var lastLimb = skeleton.LimbCount;
        var twigSeeds = seed.Derive("twigs");
        for (var l = firstLimb; l < lastLimb; l++)
        {
            var limb = skeleton.Limbs[l];
            var limbLength = TreeMaths.Distance(skeleton.Nodes[limb.First + limb.Count - 1].Position, skeleton.Nodes[limb.First].Position);
            var count = recipe.Twigs == 0 ? 0 : Math.Max(1, (int)((recipe.Twigs * limbLength / maxLength) + 0.5f));
            for (var m = 0; m < count; m++)
            {
                var s = twigSeeds.At(((ulong)l << 16) | (uint)m);
                var along = 0.15f + (0.85f * (m + 0.5f) / count);
                var j = Math.Clamp((int)((along * (limb.Count - 1)) + 0.5f), 1, limb.Count - 1);
                var at = skeleton.Nodes[limb.First + j];
                var before = skeleton.Nodes[limb.First + j - 1].Position;
                var axis = TreeMaths.Normalize(TreeMaths.Sub(at.Position, before), Vector3.UnitX);
                var side = TreeMaths.Scale(TreeMaths.Normalize(TreeMaths.Cross(axis, Vector3.UnitY), TreeMaths.Perpendicular(axis)), (m & 1) == 0 ? 1 : -1);
                var jitter = new Vector3(TreeMaths.Signed(s, 0), TreeMaths.Signed(s, 1), TreeMaths.Signed(s, 2));
                var direction = TreeMaths.Normalize(
                    TreeMaths.Add(TreeMaths.Add(side, TreeMaths.Scale(axis, 0.7f)), TreeMaths.AddScaled(new Vector3(0, 0.15f, 0), jitter, 0.2f)), axis);
                var length = limbLength * 0.35f * (1 - (0.5f * along)) * (1 + (0.2f * TreeMaths.Signed(s.Derive("length"), 0)));
                var radius = Math.Max(MinRadius * 0.75f, 0.6f * at.Radius);
                Branch(ref skeleton, l, limb.First + j, direction, length, radius, recipe.Droop * 0.5f, TwigSegments, s.Derive("bend"));
            }
        }
    }

    private static int TrunkSegments(float height) => Math.Clamp((int)MathF.Ceiling(height / 0.6f), 8, 64);

    // A limb out of node `node` of limb `parent`: straight steps bending down by `droop` radians in all, tapering to
    // 15% of its base radius.
    private static void Branch(ref SkeletonDraft skeleton, int parent, int node, Vector3 direction, float length, float radius, float droop, int segments, Core.Generation.Seed seed)
    {
        var position = skeleton.Nodes[node].Position;
        skeleton.StartLimb(parent, node);
        skeleton.AddNode(position, radius);
        var step = length / segments;
        var fall = droop / segments;
        for (var j = 1; j <= segments; j++)
        {
            var s = seed.At((ulong)j);
            var jitter = new Vector3(TreeMaths.Signed(s, 0), TreeMaths.Signed(s, 1), TreeMaths.Signed(s, 2));
            direction = TreeMaths.Normalize(TreeMaths.AddScaled(TreeMaths.Add(direction, new Vector3(0, -fall, 0)), jitter, 0.05f), direction);
            position = TreeMaths.AddScaled(position, direction, step);
            skeleton.AddNode(position, radius * (1 - (0.85f * j / segments)));
        }
    }
}
