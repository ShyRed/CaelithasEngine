using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>A camera's side of one View's transforms for one Frame: its rotation-only view matrix and its projection.</summary>
/// <remarks>
/// <para>
/// Built once per View per Frame. Draws go through <see cref="Relative"/>, which works in double on the CPU: the draw's
/// origin minus the camera's, in the axes of the camera's Reference Frame, narrowed to a hi/lo float pair. The GPU then
/// runs <c>Clip(ToView((hi + M · local) + lo))</c> in float. The view rotation comes last and applies to the whole
/// camera-relative sum, so its float rounding turns the picture rigidly and never moves a vertex against its neighbours.
/// Rotating the offset into view axes on the CPU instead would rotate it and the mesh by two differently rounded
/// matrices, about 6e-8 × the vertex's distance from its origin apart.
/// </para>
/// <para>
/// The projection is reversed-Z with an infinite far plane, in Vulkan's clip space: <c>clip = (f/a · x, −f · y, n, −z)</c>
/// for view-space <c>(x, y, z)</c>, so depth is <c>n / distance</c>: 1 at the near plane, 0 at infinity. Points nearer
/// than <c>n</c> fall outside the clip volume. The y flip lives in the matrix, not the viewport.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var view = new CameraView(camera, aspect: 16.0 / 9.0);
/// var toCamera = frames.Between(zone, view.Frame);               // once per Frame per frame pair
/// var draw = view.Relative(toCamera, rockOffset, rockTurn, 1);  // per draw, in double
/// </code>
/// </example>
public readonly struct CameraView
{
    private readonly double3 _axisX;
    private readonly double3 _axisY;
    private readonly double3 _axisZ;

    /// <summary>The camera's transforms for a target <paramref name="aspect"/> wide per unit of height.</summary>
    /// <exception cref="ArgumentException">The camera's position has a Sector: keep cameras in frames below a Galaxy.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="aspect"/> is not positive and finite.</exception>
    [HotPath]
    public CameraView(Camera camera, double aspect)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (!(aspect > 0 && double.IsFinite(aspect)))
        {
            throw new ArgumentOutOfRangeException(nameof(aspect), aspect, "The aspect is the target's width over its height, positive and finite.");
        }

        var position = camera.Position;
        if (position.Sector.X != 0 || position.Sector.Y != 0 || position.Sector.Z != 0)
        {
            throw new ArgumentException(
                $"The camera is in a Galaxy-scale frame, Sector {position.Sector}. Put it in a frame below a Galaxy, such as a Zone or a body-fixed frame.",
                nameof(camera));
        }

        Frame = position.Frame;
        Origin = position.Offset;

        // The camera's axes in its frame's axes are the rows of the view matrix, which takes frame axes to camera axes.
        var turn = Rotation.Normalize(camera.Orientation);
        _axisX = Rotate(turn, double3.UnitX);
        _axisY = Rotate(turn, double3.UnitY);
        _axisZ = Rotate(turn, double3.UnitZ);
        ViewRow0 = Narrow(_axisX);
        ViewRow1 = Narrow(_axisY);
        ViewRow2 = Narrow(_axisZ);

        var focal = 1 / Math.Tan(camera.VerticalFieldOfView * 0.5);
        Projection = new float4((float)(focal / aspect), (float)focal, (float)camera.Near, 0);
    }

    // A camera with given axes and projection terms, such as a shadow cascade's: orthographic, looking down its −Z.
    internal CameraView(FrameId frame, double3 origin, double3 axisX, double3 axisY, double3 axisZ, float4 projection)
    {
        Frame = frame;
        Origin = origin;
        _axisX = axisX;
        _axisY = axisY;
        _axisZ = axisZ;
        ViewRow0 = Narrow(axisX);
        ViewRow1 = Narrow(axisY);
        ViewRow2 = Narrow(axisZ);
        Projection = projection;
    }

    /// <summary>The camera's Reference Frame: draws in other frames need the transform from theirs into this one.</summary>
    public FrameId Frame { get; }

    /// <summary>The camera's offset in <see cref="Frame"/>, in metres.</summary>
    public double3 Origin { get; }

    /// <summary>The projection's terms: x = f / aspect, y = f (the clip y is −f · y), z = the near plane, w = 0.</summary>
    /// <remarks><c>f</c> is <c>1 / tan(fov / 2)</c> for the camera's vertical field of view.</remarks>
    public float4 Projection { get; }

    /// <summary>Row 0 of the rotation-only view matrix: the camera's +X in its frame's axes, narrowed to float.</summary>
    public float3 ViewRow0 { get; }

    /// <summary>Row 1: the camera's +Y.</summary>
    public float3 ViewRow1 { get; }

    /// <summary>Row 2: the camera's +Z, pointing backwards out of the screen.</summary>
    public float3 ViewRow2 { get; }

    // The camera's axes in its frame's axes, in double, for culling and level of detail.
    internal double3 AxisX => _axisX;

    internal double3 AxisY => _axisY;

    internal double3 AxisZ => _axisZ;

    /// <summary>A draw's model transform relative to the camera, worked in double and narrowed for the GPU.</summary>
    /// <param name="toCamera">From the draw's Reference Frame into <see cref="Frame"/>; <see cref="FrameTransform.Identity"/> when they are the same.</param>
    /// <param name="position">The draw's origin in its frame, in metres.</param>
    /// <param name="rotation">The draw's turn in its frame.</param>
    /// <param name="scale">Its uniform scale.</param>
    [HotPath]
    public CameraRelative Relative(in FrameTransform toCamera, double3 position, doubleQuat rotation, double scale)
    {
        var offset = toCamera.Apply(position) - Origin;
        var high = Narrow(offset);
        var low = Narrow(offset - new double3(high.X, high.Y, high.Z));
        var turn = Rotation.Normalize(rotation);
        var x = toCamera.ApplyDirection(Rotate(turn, double3.UnitX)) * scale;
        var y = toCamera.ApplyDirection(Rotate(turn, double3.UnitY)) * scale;
        var z = toCamera.ApplyDirection(Rotate(turn, double3.UnitZ)) * scale;
        return new CameraRelative(
            new float3((float)x.X, (float)y.X, (float)z.X),
            new float3((float)x.Y, (float)y.Y, (float)z.Y),
            new float3((float)x.Z, (float)y.Z, (float)z.Z),
            high,
            low);
    }

    /// <summary>A unit direction in view axes, for a direction in a frame that <paramref name="toCamera"/> takes into <see cref="Frame"/>.</summary>
    [HotPath]
    public float3 Direction(in FrameTransform toCamera, double3 direction)
    {
        var d = toCamera.ApplyDirection(direction);
        var view = new double3(Dot(_axisX, d), Dot(_axisY, d), Dot(_axisZ, d));
        var length = Math.Sqrt(Dot(view, view));
        return length > 0 ? Narrow(view * (1 / length)) : default;
    }

    /// <summary>Turns a camera-relative point, in the axes of <see cref="Frame"/>, into view axes, in float as the GPU does.</summary>
    [HotPath]
    public float3 ToView(float3 relative) => new(Dot(ViewRow0, relative), Dot(ViewRow1, relative), Dot(ViewRow2, relative));

    /// <summary>The clip-space position of a view-space point, in float as the GPU does: reversed-Z, infinite far.</summary>
    [HotPath]
    public float4 Clip(float3 view) => new(view.X * Projection.X, -view.Y * Projection.Y, Projection.Z, -view.Z);

    // A Hamilton quaternion of unit length turning v: v + 2w(u × v) + 2u × (u × v).
    private static double3 Rotate(doubleQuat q, double3 v)
    {
        var u = new double3(q.X, q.Y, q.Z);
        var t = Cross(u, v) * 2;
        return v + (t * q.W) + Cross(u, t);
    }

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static float Dot(float3 a, float3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static float3 Narrow(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
}

/// <summary>A draw's model transform relative to the camera, as the GPU gets it.</summary>
/// <remarks>
/// The rows turn and scale mesh-local points into the axes of the camera's Reference Frame; the offset from the camera
/// to the draw's origin is the hi/lo float pair <c>high + low</c>, summed as <c>(high + M · local) + low</c> so a vertex
/// near the camera keeps 2.5e-3 px at 4K up to 4 km from its origin (slice 1a).
/// </remarks>
/// <param name="Row0">Row 0 of the turn-and-scale matrix.</param>
/// <param name="Row1">Row 1.</param>
/// <param name="Row2">Row 2.</param>
/// <param name="OffsetHigh">The camera-to-origin offset rounded to float.</param>
/// <param name="OffsetLow">What that rounding left, rounded to float.</param>
public readonly record struct CameraRelative(float3 Row0, float3 Row1, float3 Row2, float3 OffsetHigh, float3 OffsetLow)
{
    /// <summary>A mesh-local point relative to the camera, in float, in the order the shader sums it.</summary>
    [HotPath]
    public float3 Apply(float3 local)
    {
        var turned = new float3(Dot(Row0, local), Dot(Row1, local), Dot(Row2, local));
        return (OffsetHigh + turned) + OffsetLow;
    }

    private static float Dot(float3 a, float3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
}
