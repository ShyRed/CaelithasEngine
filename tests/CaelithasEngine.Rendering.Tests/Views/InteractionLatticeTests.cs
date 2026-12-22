using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

// The Interaction Field's lattice (InteractionLattice), which must keep every texel on its ground as the camera walks:
// the grass a contact pressed would otherwise slide, or stand up where the trail was.
public sealed class InteractionLatticeTests
{
    // A walk of up to 200 steps of any length and turn over hills, on a small moon and on an Earth: a trodden spot stays in
    // the texel of the buffers it was pressed into until it leaves the map, to under 2 cm on the moon and about 1 mm on
    // the Earth, and each move is the whole texels the spot's place shifted by.
    [Theory]
    [InlineData(200_000, 0.15)]
    [InlineData(6_371_000, 0.01)]
    public void A_spot_keeps_its_texel_while_the_camera_walks(double radius, double tolerance)
    {
        var steps = Gen.Select(Gen.Double[0, 2 * Math.PI], Gen.Double[0, 3], Gen.Double[-0.5, 0.5]).Array[1, 200];
        Gen.Select(Gen.Double[-1, 1], Gen.Double[-Math.PI, Math.PI], Gen.Double[-20, 20], Gen.Double[-20, 20], steps).Sample((z, angle, right, ahead, walk) =>
        {
            var lattice = default(InteractionLattice);
            var flat = Math.Sqrt(1 - (z * z));
            var up = new double3(flat * Math.Cos(angle), flat * Math.Sin(angle), z);
            var height = 0.0;
            Assert.Null(lattice.Follow(up * (radius + 1.7)));

            // On the ground up to 20 m to each side, up to 5 m above or below the camera's own.
            var spot = up * radius + (lattice.East * right) + (lattice.North * ahead) + (up * (5 * Math.Sin(right)));
            var place = lattice.PlaceOf(spot);
            var pressed = new double2(place.X + lattice.Phase.X, place.Y + lattice.Phase.Y);
            foreach (var (turn, length, climb) in walk)
            {
                var way = (lattice.East * Math.Cos(turn)) + (lattice.North * Math.Sin(turn));
                up += way * (length / radius);
                up *= 1 / up.Length();
                height += climb;
                var move = lattice.Follow(up * (radius + height + 1.7));
                Assert.NotNull(move);
                var now = lattice.PlaceOf(spot);
                if (now.X < 0 || now.Y < 0 || now.X >= InteractionLattice.Side || now.Y >= InteractionLattice.Side)
                {
                    return;
                }

                Assert.InRange(Apart(now.X + lattice.Phase.X, pressed.X), 0, tolerance);
                Assert.InRange(Apart(now.Y + lattice.Phase.Y, pressed.Y), 0, tolerance);
                Assert.InRange(place.X - now.X - move.Value.X, -tolerance, tolerance);
                Assert.InRange(place.Y - now.Y - move.Value.Y, -tolerance, tolerance);
                place = now;
            }
        });
    }

    // Pressed grass rises alike however the Frames split the time, never sinks, and stands after RiseSeconds.
    [Fact]
    public void Grass_rises_alike_however_the_time_is_split()
    {
        Gen.Select(Gen.Double[0, 1], Gen.Double[0.01, 1].Array[1, 40], Gen.Double[0, 1]).Sample((press, parts, until) =>
        {
            var seconds = until * InteractionField.RiseSeconds;
            var left = press;
            foreach (var part in parts)
            {
                var next = InteractionField.Risen(left, seconds * part / parts.Sum());
                Assert.InRange(next, 0, left + 1e-12);
                left = next;
            }

            Assert.Equal(InteractionField.Risen(press, seconds), left, 1e-9);
            Assert.Equal(0, InteractionField.Risen(press, InteractionField.RiseSeconds + 1e-6));
        });
    }

    // How far two places in the toroidal buffers are apart along an axis, texels.
    private static double Apart(double a, double b)
    {
        var d = Math.Abs(a - b) % InteractionLattice.Side;
        return Math.Min(d, InteractionLattice.Side - d);
    }
}
