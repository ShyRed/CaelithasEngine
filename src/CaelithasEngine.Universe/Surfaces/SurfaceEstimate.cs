namespace CaelithasEngine.Universe.Surfaces;

/// <summary>What a far Detail Level shows of a Node without generating it.</summary>
/// <param name="MeanHeight">The mean height in metres above the Surface's radius.</param>
/// <param name="Albedo">The mean albedo, 0 to 1.</param>
/// <param name="WaterFraction">The share of the Node under liquid, 0 to 1.</param>
public readonly record struct SurfaceEstimate(double MeanHeight, float Albedo, float WaterFraction);
