using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Terrain;

// How terrain.slang gets a ground point relative to the camera, and its CPU mirror (docs/design/terrain-rendering.md,
// "Positions"; ADR 0025). Every point is encoded on its own, from its exact body-fixed position alone: whole units as
// floats and the rest as a 16-bit fraction of a unit. The eye is encoded the same way once per View. The shader then
// subtracts high from high and low from low, which is exact near the camera, and adds the two. No input depends on the
// Node drawing the point, so a point two Nodes share comes out with the same bits from both.
internal static class TerrainPosition
{
    private const double Fraction = 65536;

    // The unit for a body of this radius: the smallest power of two from 1 m whose 2^24 multiples reach past twice the
    // radius, so every ground point's whole units are exact floats. 1 m up to 8,388 km.
    public static double Unit(double radius)
    {
        var unit = 1.0;
        while (2 * radius >= (1 << 24) * unit)
        {
            unit *= 2;
        }

        return unit;
    }

    // One Tile Pool sample: a ground point in the body-fixed frame and its packed normal.
    [HotPath]
    public static TileSample Sample(double3 point, uint normal, double unit)
    {
        var high = new double3(Math.Floor(point.X / unit), Math.Floor(point.Y / unit), Math.Floor(point.Z / unit)) * unit;
        return new TileSample(
            new float3((float)high.X, (float)high.Y, (float)high.Z),
            normal,
            Low(point.X - high.X, unit) | (Low(point.Y - high.Y, unit) << 16),
            Low(point.Z - high.Z, unit));
    }

    // From a packed normal to the coarser level's, in 16 bits: the octahedral pair's two differences, each the square of eight bits with its
    // sign. So next to nothing stays exact, and the largest is some 45 degrees. 0 for none.
    // In the southern half the pair is folded over, and on the planes through the other axes two neighbours lie at two ends of the map. So
    // there both are folded back first, which moves that fold to the northern half.
    [HotPath]
    public static uint Turn(uint normal, uint coarser)
    {
        (normal, coarser) = IsSouthern(normal) ? (Folded(normal), Folded(coarser)) : (normal, coarser);
        return Root((short)(coarser & 0xFFFF) - (short)(normal & 0xFFFF)) | (Root((short)(coarser >> 16) - (short)(normal >> 16)) << 8);

        static uint Root(int by) => (byte)(sbyte)(Math.Sign(by) * Math.Min(127, (int)Math.Round(Math.Sqrt(Math.Abs(by)))));
    }

    // The packed normal a turn leads to, as terrain-nodes.slang's turnedNormal works it.
    [HotPath]
    public static uint Turned(uint normal, uint turn)
    {
        if (turn == 0)
        {
            return normal;
        }

        var own = IsSouthern(normal) ? Folded(normal) : normal;
        var to = Half((short)(own & 0xFFFF), (sbyte)(turn & 0xFF)) | (Half((short)(own >> 16), (sbyte)((turn >> 8) & 0xFF)) << 16);
        return IsSouthern(normal) ? Folded(to) : to;

        static uint Half(int by, int root) => (ushort)(short)Math.Clamp(by + (root * Math.Abs(root)), -32767, 32767);
    }

    private static bool IsSouthern(uint normal) => Math.Abs((int)(short)(normal & 0xFFFF)) + Math.Abs((int)(short)(normal >> 16)) > 32767;

    // Over the octahedron's edge and back: the pair of the normal with its z turned over.
    private static uint Folded(uint normal)
    {
        var (x, y) = ((int)(short)(normal & 0xFFFF), (int)(short)(normal >> 16));
        return Half((32767 - Math.Abs(y)) * (x < 0 ? -1 : 1)) | (Half((32767 - Math.Abs(x)) * (y < 0 ? -1 : 1)) << 16);

        static uint Half(int value) => (ushort)(short)value;
    }

    // The eye in the body-fixed frame, encoded as the samples are, with what the encoding leaves out.
    [HotPath]
    public static TerrainEyeOffset Eye(double3 eye, double unit)
    {
        var x = Eye(eye.X, unit, out var lowX, out var restX);
        var y = Eye(eye.Y, unit, out var lowY, out var restY);
        var z = Eye(eye.Z, unit, out var lowZ, out var restZ);
        return new TerrainEyeOffset(new float3(x, y, z), new float3(lowX, lowY, lowZ), new float3(restX, restY, restZ), (float)(unit / Fraction));
    }

    // A sample's point relative to the eye, in the body-fixed axes, in float as terrain.slang's relativeOf works it.
    [HotPath]
    public static float3 Relative(in TileSample sample, in TerrainEyeOffset eye)
    {
        var low = new float3(sample.LowXY & 0xFFFF, sample.LowXY >> 16, sample.LowZ & 0xFFFF);
        return ((sample.High - eye.High) + ((low - eye.Low) * eye.LowScale)) - eye.Rest;
    }

    // The fraction in 2^-16 units. A point a hair below a whole unit leaves a rest that rounds up to the full unit; the
    // clamp keeps it within its own 16 bits, one step short.
    private static uint Low(double rest, double unit) => (uint)Math.Min(rest * (Fraction / unit), Fraction - 1);

    private static float Eye(double value, double unit, out float low, out float rest)
    {
        // Far from the body the whole units round, and the rest takes up the difference: precision there is the
        // distance's anyway.
        var high = (float)(Math.Floor(value / unit) * unit);
        var left = value - high;
        low = (float)Math.Clamp(Math.Floor(left * (Fraction / unit)), 0, Fraction - 1);
        rest = (float)(left - (low * (unit / Fraction)));
        return high;
    }
}

// One encoded sample, as terrain.slang's TileSample holds it after its two loads from the Tile Pool: the point's whole
// units as floats, the packed normal, then the 16-bit fractions of x and y in one word and of z in the low half of the
// last.
internal readonly struct TileSample(float3 high, uint normal, uint lowXY, uint lowZ)
{
    public readonly float3 High = high;
    public readonly uint Normal = normal;
    public readonly uint LowXY = lowXY;
    public readonly uint LowZ = lowZ;
}

// The eye as terrain.slang's push constants carry it: its whole units, its fraction as a whole number of 2^-16 units
// held in a float, what the two leave out, and the size of one fraction step.
internal readonly record struct TerrainEyeOffset(float3 High, float3 Low, float3 Rest, float LowScale);
