namespace CaelithasEngine.Universe.Surfaces;

/// <summary>Conservative bounds on a Node's heights, in metres above the Surface's radius.</summary>
/// <param name="Min">No ground in the Node is lower.</param>
/// <param name="Max">No ground in the Node is higher.</param>
public readonly record struct HeightRange(double Min, double Max);
