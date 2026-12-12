using Brutal.Numerics;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>The ground below one direction.</summary>
/// <param name="Height">Metres above the Surface's radius.</param>
/// <param name="Normal">The unit ground normal in the body-fixed frame; slope is its angle to the direction.</param>
public readonly record struct SurfaceSample(double Height, double3 Normal);
