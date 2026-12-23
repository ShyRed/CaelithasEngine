using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// One View's camera as a terrain sees it, in its body-fixed frame with the body's centre at the origin: what selection,
// frustum culling and horizon culling need. The axes are the camera's (glTF: it looks down -Back).
internal readonly struct TerrainEye
{
    private readonly double _sideNorm;
    private readonly double _verticalNorm;

    public TerrainEye(double3 position, double3 right, double3 up, double3 back, double tanHalfWidth, double tanHalfHeight, int viewportHeight)
    {
        Position = position;
        Right = right;
        Up = up;
        Back = back;
        TanHalfWidth = tanHalfWidth;
        TanHalfHeight = tanHalfHeight;
        ViewportHeight = viewportHeight;
        _sideNorm = 1 / Math.Sqrt(1 + (tanHalfWidth * tanHalfWidth));
        _verticalNorm = 1 / Math.Sqrt(1 + (tanHalfHeight * tanHalfHeight));
    }

    public double3 Position { get; }

    public double3 Right { get; }

    public double3 Up { get; }

    public double3 Back { get; }

    public double TanHalfWidth { get; }

    public double TanHalfHeight { get; }

    public int ViewportHeight { get; }

    // What Detail Level selection sees: the same projection scale as DetailView.Perspective, from the half-angle's tangent.
    public DetailView Detail(double pixelError, int maxLevel, int contactLevel = 0, double minReach = DetailView.DefaultMinReach) =>
        new(Position, ViewportHeight / (2 * TanHalfHeight), pixelError, maxLevel, contactLevel, minReach);

    // Whether any of a sphere lies inside the frustum's side planes and in front of the camera. Conservative: a sphere
    // near a frustum corner may pass.
    [HotPath]
    public bool InFrustum(double3 centre, double radius)
    {
        var d = centre - Position;
        var x = Dot(d, Right);
        var y = Dot(d, Up);
        var z = Dot(d, Back);
        if (z > radius)
        {
            return false;
        }

        var side = -z * TanHalfWidth;
        var vertical = -z * TanHalfHeight;
        return (side - x) * _sideNorm >= -radius
            && (side + x) * _sideNorm >= -radius
            && (vertical - y) * _verticalNorm >= -radius
            && (vertical + y) * _verticalNorm >= -radius;
    }

    // Whether a sphere lies wholly behind an opaque ball of radius `ground` at the origin: inside the cone the ball
    // casts from the camera and beyond the plane of its horizon circle, so every sight line meets the ball's visible
    // cap first (Cozzi and Ring's horizon culling, for a sphere instead of a point).
    [HotPath]
    public bool BelowHorizon(double3 centre, double radius, double ground)
    {
        var distance = Math.Sqrt(Dot(Position, Position));
        if (!(distance > ground))
        {
            return false;
        }

        var down = Position * (-1 / distance);
        var toCentre = centre - Position;
        var along = Dot(toCentre, down);

        // The horizon circle's plane: d_h² / |C| along the way down, where d_h² = |C|² − ground².
        var horizonPlane = ((distance * distance) - (ground * ground)) / distance;
        if (along - radius < horizonPlane)
        {
            return false;
        }

        // Inside the cone: the angle off the way down plus the sphere's angular radius within the ball's half-angle.
        var reach = Math.Sqrt(Dot(toCentre, toCentre));
        if (radius >= reach)
        {
            return false;
        }

        var off = Math.Acos(Math.Clamp(along / reach, -1, 1));
        var spread = Math.Asin(radius / reach);
        return off + spread <= Math.Asin(ground / distance);
    }

    // Whether a sheet no farther than `top` from the origin, inside a sphere, lies wholly past the horizon of an opaque ball
    // of radius `ball` at the origin. BelowHorizon keeps a wide Node's sphere far past the horizon, since the sphere stands
    // as high as the Node is wide; a sea reaches no higher than its level, so only the angle round the body counts.
    [HotPath]
    public bool PastHorizon(double3 centre, double radius, double ball, double top)
    {
        var distance = Math.Sqrt(Dot(Position, Position));
        var reach = Math.Sqrt(Dot(centre, centre));
        if (!(distance > ball) || !(radius < reach))
        {
            return false;
        }

        var angle = Math.Acos(Math.Clamp(Dot(Position, centre) / (distance * reach), -1, 1));
        return angle - Math.Asin(radius / reach) > Math.Acos(ball / distance) + Math.Acos(Math.Min(ball / top, 1));
    }

    // A sphere in the View's axes, metres from the eye, as the GPU's Hi-Z test reads it, its radius widened past the
    // rounding to floats so the test stays conservative.
    [HotPath]
    public float4 Cull(in NodeBounds bounds)
    {
        var d = bounds.Centre - Position;
        var x = Dot(d, Right);
        var y = Dot(d, Up);
        var z = Dot(d, Back);
        var reach = Math.Sqrt((x * x) + (y * y) + (z * z));
        return new float4((float)x, (float)y, (float)z, (float)(bounds.Radius + (reach * 1e-6)));
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
}
