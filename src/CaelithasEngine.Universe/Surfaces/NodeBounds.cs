using Brutal.Numerics;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>A conservative bounding sphere around a Node's ground, from <see cref="CubeSphere.Bounds"/>.</summary>
/// <param name="Centre">The sphere's centre in the body-fixed frame, in metres.</param>
/// <param name="Radius">The sphere's radius in metres.</param>
public readonly record struct NodeBounds(double3 Centre, double Radius)
{
    /// <summary>The distance from a point to the sphere, 0 inside it.</summary>
    public double DistanceTo(double3 point) => Math.Max(0, double3.Distance(point, Centre) - Radius);
}
