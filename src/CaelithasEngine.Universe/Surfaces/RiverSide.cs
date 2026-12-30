namespace CaelithasEngine.Universe.Surfaces;

/// <summary>How a place lies to one river.</summary>
/// <param name="Across">As <see cref="LiquidSample.Across"/>.</param>
/// <param name="Width">As <see cref="LiquidSample.RiverWidth"/>.</param>
public readonly record struct RiverSide(float Across, float Width);
