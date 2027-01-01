using System.Numerics;
using Brutal.Numerics;

namespace CaelithasEngine.Physics;

/// <summary>Vectors between the scene's doubles and Jolt's floats, and turning Jolt's up, +Y, to another.</summary>
internal static class Axes
{
    public static float3 ToFloat(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    public static double3 ToDouble(float3 v) => new(v.X, v.Y, v.Z);

    public static doubleQuat ToDouble(floatQuat q) => new(q.X, q.Y, q.Z, q.W);

    /// <summary>A turn of a game's, made a unit long: one blended between two is a little shorter.</summary>
    public static floatQuat ToFloat(doubleQuat q)
    {
        var turn = Quaternion.Normalize(new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W));
        return new floatQuat(turn.X, turn.Y, turn.Z, turn.W);
    }

    /// <summary>A turn between two, the short way round.</summary>
    public static floatQuat Between(floatQuat from, floatQuat to, float part)
    {
        var turn = Quaternion.Slerp(new Quaternion(from.X, from.Y, from.Z, from.W), new Quaternion(to.X, to.Y, to.Z, to.W), part);
        return new floatQuat(turn.X, turn.Y, turn.Z, turn.W);
    }

    /// <summary>The part of a vector at right angles to a unit direction.</summary>
    public static float3 Across(float3 v, float3 unit) => v - (unit * float3.Dot(v, unit));

    /// <summary>A vector moved towards another by at most a length.</summary>
    public static float3 Toward(float3 from, float3 to, float most)
    {
        var way = to - from;
        var length = way.Length();
        return length <= most ? to : from + (way * (most / length));
    }

    /// <summary>The unit quaternion that turns +Y to a unit direction, the short way.</summary>
    public static floatQuat TurnTo(float3 up)
    {
        // From +Y directly, or, on the other half, after half a turn about X: near −Y the first has nothing to go by.
        var turn = Quaternion.Normalize(up.Y >= 0
            ? new Quaternion(up.Z, 0, -up.X, 1 + up.Y)
            : new Quaternion(1 - up.Y, up.X, 0, up.Z));
        return new floatQuat(turn.X, turn.Y, turn.Z, turn.W);
    }
}
