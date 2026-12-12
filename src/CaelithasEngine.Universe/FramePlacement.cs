using Brutal.Numerics;

namespace CaelithasEngine.Universe;

/// <summary>Where a Reference Frame sits in its parent: a position, a rotation, and a Sector when the parent is a Galaxy or the root.</summary>
/// <remarks>
/// A point <c>p</c> in the frame is <c>Rotation · p + Position</c> in the parent (plus the Sector's centre in a Galaxy or
/// the root). Rails write the placement of a moving body's inertial frame once per Tick. A Galaxy cannot be rotated in
/// the root: the root's axes mean nothing, and leaving them aligned keeps Sector sums exact.
/// </remarks>
/// <param name="Sector">The Sector of the parent the frame sits in; zero unless the parent is a Galaxy or the root.</param>
/// <param name="Position">The frame's origin in the parent, in metres (from the Sector's centre in a Galaxy or the root).</param>
/// <param name="Rotation">Turns the frame's axes onto the parent's; build it with <see cref="Universe.Rotation"/>.</param>
public readonly record struct FramePlacement(long3 Sector, double3 Position, doubleQuat Rotation)
{
    /// <summary>A frame at <paramref name="position"/> with its parent's axes.</summary>
    public static FramePlacement At(double3 position) => new(default, position, doubleQuat.Identity);

    /// <summary>A frame at <paramref name="position"/>, turned by <paramref name="rotation"/>.</summary>
    public static FramePlacement At(double3 position, doubleQuat rotation) => new(default, position, rotation);

    /// <summary>A frame in a Galaxy or the root, at an offset from a Sector's centre, with its parent's axes.</summary>
    public static FramePlacement InSector(long3 sector, double3 position) => new(sector, position, doubleQuat.Identity);

    /// <summary>A frame in a Galaxy, at an offset from a Sector's centre, turned by <paramref name="rotation"/>.</summary>
    public static FramePlacement InSector(long3 sector, double3 position, doubleQuat rotation) => new(sector, position, rotation);
}
