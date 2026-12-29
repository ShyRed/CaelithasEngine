using System.Numerics;
using CsCheck;

namespace CaelithasEngine.Animation.Tests;

public sealed class TwoBoneIkTests
{
    private static readonly Gen<Vector3> Points = Gen.Select(Gen.Float[-2, 2], Gen.Float[-2, 2], Gen.Float[-2, 2], (x, y, z) => new Vector3(x, y, z));

    // A root, a target and a pole. One pole in four lies nearly along the limb, where rounding once made a bone 6 mm too long, and
    // one in four is as short as a float can say, where it made one 7% too long.
    internal static readonly Gen<(Vector3 Root, Vector3 Target, Vector3 Pole)> Limbs =
        Gen.Select(Points, Points, Points, Gen.Int[0, 3], Gen.Float[0, 6], (root, target, pole, kind, near) =>
            (root, target, kind switch { 0 => target - root + (pole * MathF.Pow(10, -near)), 1 => pole * MathF.Pow(10, -7 * near), _ => pole }));

    // Whether a pole lies along the limb, to within two milliradians: then neither side is the pole's, and any will do.
    internal static bool IsAlong(Vector3 pole, Vector3 limb)
    {
        var (px, py, pz, lx, ly, lz) = ((double)pole.X, (double)pole.Y, (double)pole.Z, (double)limb.X, (double)limb.Y, (double)limb.Z);
        var across = Math.Sqrt(Math.Pow((py * lz) - (pz * ly), 2) + Math.Pow((pz * lx) - (px * lz), 2) + Math.Pow((px * ly) - (py * lx), 2));
        return across <= 2e-3 * Math.Sqrt(((px * px) + (py * py) + (pz * pz)) * ((lx * lx) + (ly * ly) + (lz * lz)));
    }

    // Both bones keep their lengths wherever the target is, the end is on it where the limb reaches it, and the joint
    // bends to the pole's side.
    [Fact]
    public void Any_limb_keeps_its_lengths_and_reaches_what_is_in_reach() =>
        Gen.Select(Limbs, Gen.Float[0.1f, 1.5f], Gen.Float[0.1f, 1.5f]).Sample((limb, upper, lower) =>
        {
            var (root, target, pole) = limb;
            var (middle, end) = TwoBoneIk.Solve(root, target, pole, upper, lower);

            Assert.Equal(upper, Vector3.Distance(root, middle), 1e-3f);
            Assert.Equal(lower, Vector3.Distance(middle, end), 1e-3f);
            var distance = Vector3.Distance(root, target);
            if (distance > MathF.Abs(upper - lower) && distance < upper + lower)
            {
                Assert.True(Vector3.Distance(target, end) < 1e-3f, $"{Vector3.Distance(target, end)} m short");

                // With the target at the root itself no line is there to bend away from.
                Assert.True(distance < 1e-3f || IsAlong(pole, target - root) || Vector3.Dot(middle - root, pole) - (Vector3.Dot(target - root, pole) * Vector3.Dot(middle - root, target - root) / (distance * distance)) > -1e-3f, "bends away from the pole");
            }
        });
}
