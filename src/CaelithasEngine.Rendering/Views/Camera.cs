using Brutal.Numerics;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>Where a View looks from: a Universe Position, an orientation, a vertical field of view and a near plane.</summary>
/// <remarks>
/// <para>
/// Camera axes follow glTF: the camera looks down its −Z, +Y is up and +X right. <see cref="Orientation"/> turns them
/// into the axes of <see cref="Position"/>'s Reference Frame. Depth is reversed-Z with no far plane, so only the near
/// plane bounds it (docs/design/views-and-depth.md).
/// </para>
/// <para>
/// Owned by the main thread. Several Views may share one camera, as a spectator window does. Keep it in a frame whose
/// origin is within 1e9 m, such as a Zone or a body-fixed frame: farther out the double offset rounds to over 0.4 px at
/// 4K (slice 1a).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var camera = new Camera { Position = new UniversePosition(zone, new double3(0, 1.7, 0)) };
/// camera.Orientation = Rotation.About(double3.UnitY, Math.PI / 2);   // look down the frame's −X
/// </code>
/// </example>
public sealed class Camera
{
    private double _verticalFieldOfView = Math.PI / 3;
    private double _near = 0.1;

    /// <summary>The camera's origin.</summary>
    public UniversePosition Position { get; set; }

    /// <summary>The turn from camera axes into the axes of <see cref="Position"/>'s frame; the identity looks down −Z.</summary>
    public doubleQuat Orientation { get; set; } = doubleQuat.Identity;

    /// <summary>The vertical field of view in radians, between 0 and π; 60° by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not strictly between 0 and π.</exception>
    public double VerticalFieldOfView
    {
        get => _verticalFieldOfView;
        set
        {
            if (!(value > 0 && value < Math.PI))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The vertical field of view is in radians, strictly between 0 and π, such as Math.PI / 3.");
            }

            _verticalFieldOfView = value;
        }
    }

    /// <summary>The near plane's distance in metres; 0.1 m by default. Nothing nearer is drawn.</summary>
    /// <remarks>Reversed-Z float depth keeps the same relative precision at every distance, so a smaller value costs little.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a positive, finite distance.</exception>
    public double Near
    {
        get => _near;
        set
        {
            if (!(value > 0 && double.IsFinite(value)))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The near plane needs a positive, finite distance in metres, such as 0.1.");
            }

            _near = value;
        }
    }
}
