using System.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// Vector maths for the tree code in scalar adds, multiplies and square roots only, so it rounds alike on every CPU
/// (ADR 0006): <see cref="Vector3.Dot"/> and its kin may sum in another order where SIMD is used.
/// </summary>
internal static class TreeMaths
{
    public static float Dot(Vector3 a, Vector3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    public static Vector3 Cross(Vector3 a, Vector3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    public static float Length(Vector3 a) => MathF.Sqrt(Dot(a, a));

    public static float Distance(Vector3 a, Vector3 b) => Length(Sub(a, b));

    public static Vector3 Add(Vector3 a, Vector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Vector3 Sub(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static Vector3 Scale(Vector3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);

    /// <summary>a + b · s.</summary>
    public static Vector3 AddScaled(Vector3 a, Vector3 b, float s) => new(a.X + (b.X * s), a.Y + (b.Y * s), a.Z + (b.Z * s));

    public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t), a.Z + ((b.Z - a.Z) * t));

    /// <summary>The unit vector along <paramref name="a"/>, or <paramref name="fallback"/> when it is too short to have a direction.</summary>
    public static Vector3 Normalize(Vector3 a, Vector3 fallback)
    {
        var length = Length(a);
        return length > 1e-12f ? new Vector3(a.X / length, a.Y / length, a.Z / length) : fallback;
    }

    /// <summary>A unit vector at right angles to the unit vector <paramref name="t"/>.</summary>
    public static Vector3 Perpendicular(Vector3 t)
    {
        var axis = Math.Abs(t.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        return Normalize(Cross(t, axis), Vector3.UnitZ);
    }

    /// <summary>A value from −1 to 1 out of 21 bits of a Seed, for three independent values per Seed.</summary>
    public static float Signed(Seed seed, int part) => ((((seed.Value >> (21 * part)) & 0x1F_FFFF) + 0.5f) * (2f / 0x20_0000)) - 1;

    /// <summary>A value from 0 to 1 out of a Seed.</summary>
    public static float Unit(Seed seed) => seed.ToUnitSingle();

    /// <summary>A point in the unit ball from a Seed's three parts, or none when they fall outside it.</summary>
    public static bool InBall(Seed seed, out Vector3 point)
    {
        point = new Vector3(Signed(seed, 0), Signed(seed, 1), Signed(seed, 2));
        return Dot(point, point) <= 1;
    }
}
