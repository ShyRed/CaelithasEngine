using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Views;

/// <summary>From a camera's axes to its <see cref="Camera.Orientation"/>.</summary>
internal static class CameraAxes
{
    // The unit quaternion turning the unit axes onto x, y and z (Shepperd's method, from the largest diagonal term).
    public static doubleQuat ToOrientation(double3 x, double3 y, double3 z)
    {
        var trace = x.X + y.Y + z.Z;
        if (trace > 0)
        {
            var s = Math.Sqrt(trace + 1) * 2;
            return new doubleQuat((y.Z - z.Y) / s, (z.X - x.Z) / s, (x.Y - y.X) / s, s / 4);
        }

        if (x.X > y.Y && x.X > z.Z)
        {
            var s = Math.Sqrt(1 + x.X - y.Y - z.Z) * 2;
            return new doubleQuat(s / 4, (y.X + x.Y) / s, (z.X + x.Z) / s, (y.Z - z.Y) / s);
        }

        if (y.Y > z.Z)
        {
            var s = Math.Sqrt(1 + y.Y - x.X - z.Z) * 2;
            return new doubleQuat((y.X + x.Y) / s, s / 4, (z.Y + y.Z) / s, (z.X - x.Z) / s);
        }

        var t = Math.Sqrt(1 + z.Z - x.X - y.Y) * 2;
        return new doubleQuat((z.X + x.Z) / t, (z.Y + y.Z) / t, t / 4, (x.Y - y.X) / t);
    }
}
