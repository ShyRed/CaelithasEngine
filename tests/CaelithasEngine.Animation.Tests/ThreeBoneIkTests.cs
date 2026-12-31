using System.Numerics;
using CsCheck;

namespace CaelithasEngine.Animation.Tests;

public sealed class ThreeBoneIkTests
{
    // Every bone keeps its length wherever the target is, and the end is on it where the limb reaches it. The joints bend against
    // each other, the first to the pole's side, and from rest by the same angle or the second by a share of the first's: folding as long as that makes the limb shorter, opening as long as it makes it longer
    // or until one is straight. From there to straight each keeps the same part of its bend. So a limb asked for its length at rest is at rest, and none ever jumps.
    // A share by which it would get longer as it begins to fold from rest is held just short of that.
    [Fact]
    public void Any_limb_keeps_its_lengths_reaches_what_is_in_reach_and_folds_at_both_joints_together() =>
        Gen.Select(TwoBoneIkTests.Limbs, Gen.Float[0.1f, 1.5f].Array[3], Gen.Float[0, 2.4f], Gen.Float[0, 2.4f], Gen.OneOf(Gen.Const(1f), Gen.Float[0.5f, 2.5f])).Sample((limb, lengths, first, second, share) =>
            Holds(limb.Root, limb.Target, limb.Pole, new Vector3(lengths[0], lengths[1], lengths[2]), first, second, share));

    // Limbs that get longer again as both joints fold on, or shorter as both open.
    [Theory]
    [InlineData(1.3684211f, 0.20980993f, 1.4472705f, 1.9416665f, 3.7129998E-06f, 2.5f, 2.028593f)]
    [InlineData(1f, 0.15637329f, 1.3547852f, 2.2260883f, 4.4020003E-30f, 1.3902439f, 1.2557503f)]
    [InlineData(0.40442935f, 0.67971724f, 0.7391304f, 3.187E-16f, 0f, 2.301449f, 1.0106512f)]
    [InlineData(1.29f, 0.3f, 1.4f, 1.88f, 1.46f, 2.35f, 2.535f)]
    public void A_limb_that_turns_round_on_its_way_does_not_jump(float upper, float middle, float lower, float first, float second, float share, float distance) =>
        Holds(Vector3.Zero, new Vector3(distance, 0, 0), Vector3.UnitY, new Vector3(upper, middle, lower), first, second, share);

    private static void Holds(Vector3 root, Vector3 target, Vector3 pole, Vector3 lengths, float first, float second, float share)
    {
        var (upper, middle, lower) = (lengths.X, lengths.Y, lengths.Z);
        var asked = share;
        var (alike, uneven) = (Shortens(1), Shortens(2) - Shortens(1));
        share = Shortens(share) < 0.02 * alike ? (float)(1 - (0.98 * alike / uneven)) : share;
        var (knee, hock, end) = ThreeBoneIk.Solve(root, target, pole, upper, middle, lower, first, second, asked);

        Assert.Equal(upper, Vector3.Distance(root, knee), 2e-3f);
        Assert.Equal(middle, Vector3.Distance(knee, hock), 2e-3f);
        Assert.Equal(lower, Vector3.Distance(hock, end), 2e-3f);
        var distance = Vector3.Distance(root, target);
        var (folded, opened) = (Turns(MathF.Min(2.7f - first, (2.7f - second) / share)), Turns(-MathF.Min(first, second / share)));
        Assert.Equal(Math.Clamp(distance, Reach(folded), (double)upper + middle + lower), Vector3.Distance(root, end), 5e-3);

        // From a target at the root itself no way leads anywhere.
        Assert.True(distance < 1e-3f || Vector3.Distance(root + ((target - root) * (Vector3.Distance(root, end) / distance)), end) < 5e-3f, "not on the way to the target");

        var bends = (First: Bend(knee - root, hock - knee), Second: Bend(hock - knee, end - hock));
        if (bends.First > 0.1f && bends.Second > 0.1f)
        {
            var isOff = distance > Reach(opened)
                ? MathF.Abs((bends.First * (second + (share * opened))) - (bends.Second * (first + opened)))
                : MathF.Abs((share * (bends.First - first)) - (bends.Second - second));
            Assert.True(isOff < 0.05f * MathF.Max(1, share), $"share {share}: folds by {bends.First - first} and {bends.Second - second}");
            Assert.True(Vector3.Dot(Vector3.Cross(knee - root, hock - knee), Vector3.Cross(hock - knee, end - hock)) < 0, "both joints bend the same way");
            var across = Vector3.Cross(pole, target - root);
            Assert.True(TwoBoneIkTests.IsAlong(pole, target - root) || across.Length() < 0.01f || Vector3.Dot(Vector3.Cross(knee - root, hock - knee), across) > 0, "bends away from the pole");
        }

        // Of all it does between folded and straight, always the half in which its joints turn more: down to a micrometre there is next to nothing left, unless it jumps.
        var (near, far) = (0f, upper + middle + lower);
        for (var step = 0; step < 22; step++)
        {
            var half = (near + far) / 2;
            (near, far) = Vector2.Distance(At(near), At(half)) > Vector2.Distance(At(half), At(far)) ? (near, half) : (half, far);
        }

        Assert.True(Vector2.Distance(At(near), At(far)) < 0.2f, $"It jumps from {At(near)} to {At(far)} at {near} m.");

        Vector2 At(float away)
        {
            var (one, two, tip) = ThreeBoneIk.Solve(Vector3.Zero, new Vector3(away, 0, 0), Vector3.UnitY, upper, middle, lower, first, second, asked);
            return new Vector2(Bend(one, two - one), Bend(two - one, tip - two));
        }

        // How far from rest both joints go on together, on the way to so much more or less: until the limb gets longer as it folds, or shorter as it opens.
        float Turns(float most)
        {
            const int Steps = 500;
            var step = 1;
            while (step <= Steps && (Reach(most * step / Steps) - Reach(most * (step - 1) / Steps)) * most <= 0)
            {
                step++;
            }

            return most * (step - 1) / Steps;
        }

        // How fast half the square of the distance gets less as the limb begins to fold from rest with a share.
        double Shortens(double by) => (upper * middle * Math.Sin(first)) + (by * middle * lower * Math.Sin(second)) + ((1 - by) * upper * lower * Math.Sin((double)first - second));

        // How far apart root and end are with both joints bent by so much more than at rest.
        double Reach(float more)
        {
            var (one, two) = (first + (double)more, second + (share * (double)more));
            var (x, y) = (upper + (middle * Math.Cos(one)) + (lower * Math.Cos(one - two)), (middle * Math.Sin(one)) + (lower * Math.Sin(one - two)));
            return Math.Sqrt((x * x) + (y * y));
        }
    }

    private static float Bend(Vector3 one, Vector3 other) => MathF.Atan2(Vector3.Cross(one, other).Length(), Vector3.Dot(one, other));
}
