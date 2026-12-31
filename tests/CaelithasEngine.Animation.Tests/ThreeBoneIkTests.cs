using System.Numerics;
using CsCheck;

namespace CaelithasEngine.Animation.Tests;

public sealed class ThreeBoneIkTests
{
    // Every bone keeps its length wherever the target is, and the end is on it where the limb reaches it. The joints bend against
    // each other, the first to the pole's side, and from rest by the same angle or the second by a share of the first's, until one is straight. So a limb asked for its
    // length at rest is at rest.
    [Fact]
    public void Any_limb_keeps_its_lengths_reaches_what_is_in_reach_and_folds_at_both_joints_together() =>
        Gen.Select(TwoBoneIkTests.Limbs, Gen.Float[0.1f, 1.5f].Array[3], Gen.Float[0, 2.4f], Gen.Float[0, 2.4f], Gen.OneOf(Gen.Const(1f), Gen.Float[0.5f, 2.5f])).Sample((limb, lengths, first, second, share) =>
        {
            var (root, target, pole) = limb;
            var (upper, middle, lower) = (lengths[0], lengths[1], lengths[2]);
            var (knee, hock, end) = ThreeBoneIk.Solve(root, target, pole, upper, middle, lower, first, second, share);

            Assert.Equal(upper, Vector3.Distance(root, knee), 2e-3f);
            Assert.Equal(middle, Vector3.Distance(knee, hock), 2e-3f);
            Assert.Equal(lower, Vector3.Distance(hock, end), 2e-3f);
            var distance = Vector3.Distance(root, target);
            var (nearest, farthest) = (Reach(MathF.Min(2.7f - first, (2.7f - second) / share)), upper + middle + lower);
            Assert.Equal(Math.Clamp(distance, nearest, farthest), Vector3.Distance(root, end), 5e-3f);

            // From a target at the root itself no way leads anywhere.
            Assert.True(distance < 1e-3f || Vector3.Distance(root + ((target - root) * (Vector3.Distance(root, end) / distance)), end) < 5e-3f, "not on the way to the target");

            var bends = (First: Bend(knee - root, hock - knee), Second: Bend(hock - knee, end - hock));
            if (bends.First > 0.1f && bends.Second > 0.1f)
            {
                Assert.True(MathF.Abs((share * (bends.First - first)) - (bends.Second - second)) < 0.05f * MathF.Max(1, share), $"share {share}: folds by {bends.First - first} and {bends.Second - second}");
                Assert.True(Vector3.Dot(Vector3.Cross(knee - root, hock - knee), Vector3.Cross(hock - knee, end - hock)) < 0, "both joints bend the same way");
                var across = Vector3.Cross(pole, target - root);
                Assert.True(TwoBoneIkTests.IsAlong(pole, target - root) || across.Length() < 0.01f || Vector3.Dot(Vector3.Cross(knee - root, hock - knee), across) > 0, "bends away from the pole");
            }

            // How far apart root and end are with both joints bent by so much more than at rest.
            float Reach(float more)
            {
                var (one, two) = (first + more, second + (share * more));
                return new Vector2(
                    upper + (middle * MathF.Cos(one)) + (lower * MathF.Cos(one - two)), (middle * MathF.Sin(one)) + (lower * MathF.Sin(one - two))).Length();
            }
        });

    private static float Bend(Vector3 one, Vector3 other) => MathF.Atan2(Vector3.Cross(one, other).Length(), Vector3.Dot(one, other));
}
