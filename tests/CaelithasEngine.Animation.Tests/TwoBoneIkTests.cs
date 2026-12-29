using System.Numerics;
using CsCheck;

namespace CaelithasEngine.Animation.Tests;

public sealed class TwoBoneIkTests
{
    private static readonly Gen<Vector3> Points = Gen.Select(Gen.Float[-2, 2], Gen.Float[-2, 2], Gen.Float[-2, 2], (x, y, z) => new Vector3(x, y, z));

    // Both bones keep their lengths wherever the target is, the end is on it where the limb reaches it, and the joint
    // bends to the pole's side.
    [Fact]
    public void Any_limb_keeps_its_lengths_and_reaches_what_is_in_reach() =>
        Gen.Select(Points, Points, Points, Gen.Float[0.1f, 1.5f], Gen.Float[0.1f, 1.5f]).Sample((root, target, pole, upper, lower) =>
        {
            var (middle, end) = TwoBoneIk.Solve(root, target, pole, upper, lower);

            Assert.Equal(upper, Vector3.Distance(root, middle), 1e-3f);
            Assert.Equal(lower, Vector3.Distance(middle, end), 1e-3f);
            var distance = Vector3.Distance(root, target);
            if (distance > MathF.Abs(upper - lower) && distance < upper + lower)
            {
                Assert.True(Vector3.Distance(target, end) < 1e-3f, $"{Vector3.Distance(target, end)} m short");
                Assert.True(Vector3.Dot(middle - root, pole) - (Vector3.Dot(target - root, pole) * Vector3.Dot(middle - root, target - root) / (distance * distance)) > -1e-3f, "bends away from the pole");
            }
        });
}
