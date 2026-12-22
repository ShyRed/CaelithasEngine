using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Views;

// Where the Interaction Field's texels lie on a body: a square of Side texels of Texel metres around the first View's
// camera, seen along the body's radius, in the body-fixed axes the grass Nodes' origins are in.
//
// The field is state, which nothing can draw again, so its lattice rolls over the body instead of being anchored as the
// Ground Cover map's is: the centre moves by whole texels, then the axes are carried to the radius there (parallel
// transport: turned as little as can be) and the centre along that radius to the ground's height. Neither moves a point
// near that height across the axes, so a texel keeps its ground for as long as it is on the map; one h above or below it
// drifts by h over the body's radius for each metre walked. The texels are held toroidally: one lies in the buffers at its place on the map plus Phase, modulo Side. All in double.
internal struct InteractionLattice
{
    public const int Side = 512;
    public const double Texel = 0.125;

    public double3 Centre;
    public double3 East;
    public double3 North;
    public int2 Phase;
    public bool Placed;

    // Follows the camera at point, from the body's centre and at the ground's height: the whole texels the centre moved, east and north, or null when
    // the lattice was placed afresh and no texel keeps its ground.
    [HotPath]
    public int2? Follow(double3 point)
    {
        var radius = Math.Sqrt(Dot(point, point));
        var up = point * (1 / radius);
        var offset = point - Centre;
        var x = Math.Round(Dot(offset, East) / Texel);
        var y = Math.Round(Dot(offset, North) / Texel);
        if (!Placed || !(Math.Abs(x) < Side / 2) || !(Math.Abs(y) < Side / 2) || Dot(Cross(East, North), up) < 0.5)
        {
            var side = Math.Abs(up.Y) < 0.9 ? double3.UnitY : double3.UnitX;
            (Centre, East, Phase, Placed) = (point, Normalize(Cross(side, up)), default, true);
            North = Cross(up, East);
            return null;
        }

        if (x == 0 && y == 0)
        {
            return default(int2);
        }

        Centre += (East * (x * Texel)) + (North * (y * Texel));
        East = Normalize(East - (up * Dot(East, up)));
        North = Cross(up, East);
        Centre += up * Dot(point - Centre, up);
        var move = new int2((int)x, (int)y);
        Phase = new int2((Phase.X + move.X) & (Side - 1), (Phase.Y + move.Y) & (Side - 1));
        return move;
    }

    // A point's place on the map in texels from its corner; texel i covers [i, i + 1).
    public readonly double2 PlaceOf(double3 point)
    {
        var offset = point - Centre;
        return new double2((Dot(offset, East) / Texel) + (Side / 2), (Dot(offset, North) / Texel) + (Side / 2));
    }

    // A texel on the map to its index in the buffers.
    public readonly int IndexOf(int2 at) => (((at.Y + Phase.Y) & (Side - 1)) * Side) + ((at.X + Phase.X) & (Side - 1));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Normalize(double3 a) => a * (1 / Math.Sqrt(Dot(a, a)));

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));
}
