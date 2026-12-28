using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Lights;

// local-light.slang's and light-grid.slang's maths on the CPU, which the tests drive: which cell a point of a View lies in,
// and whether a light reaches a cell. A change here changes it there.
internal static class LightGrid
{
    public const int Across = 16;
    public const int Down = 9;
    public const int Slices = 24;
    public const int Cells = Across * Down * Slices;
    public const float Near = 0.5f;
    public const float Far = 200;

    // A View's lights: a bit each in a cell's two words. M7 adds words.
    public const int MaxLights = 64;

    // The cell a point in view axes lies in, by the View's projection scales.
    public static int CellOf(float3 p, float2 scales)
    {
        var depth = MathF.Max(-p.Z, 1e-3f);
        var x = Math.Clamp((int)(((p.X * scales.X / depth * 0.5f) + 0.5f) * Across), 0, Across - 1);
        var y = Math.Clamp((int)(((-p.Y * scales.Y / depth * 0.5f) + 0.5f) * Down), 0, Down - 1);
        var slice = Math.Min((int)(MathF.Log(MathF.Max(depth, Near) / Near) * (Slices / MathF.Log(Far / Near))), Slices - 1);
        return x + (Across * (y + (Down * slice)));
    }

    // Whether a light at `place` in view axes that ends at `reach` metres is in the cell's mask.
    public static bool Reaches(int cell, float3 place, float reach, float2 scales)
    {
        var (x, y, z) = (cell % Across, cell / Across % Down, cell / (Across * Down));
        var near = z == 0 ? 0 : Depth(z);
        var far = z + 1 == Slices ? 10 * Far : Depth(z + 1);
        var (left, right) = (((x * 2f / Across) - 1) / scales.X, (((x + 1) * 2f / Across) - 1) / scales.X);
        var (low, high) = (-(((y + 1) * 2f / Down) - 1) / scales.Y, -((y * 2f / Down) - 1) / scales.Y);
        var dx = place.X - Math.Clamp(place.X, MathF.Min(left * near, left * far), MathF.Max(right * near, right * far));
        var dy = place.Y - Math.Clamp(place.Y, MathF.Min(low * near, low * far), MathF.Max(high * near, high * far));
        var dz = place.Z - Math.Clamp(place.Z, -far, -near);
        return ((dx * dx) + (dy * dy) + (dz * dz)) / (reach * reach) < 1;
    }

    private static float Depth(int slice) => Near * MathF.Exp(slice * (MathF.Log(Far / Near) / Slices));
}
