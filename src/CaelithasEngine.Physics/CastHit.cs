using Brutal.Numerics;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Physics;

/// <summary>What a ball met on its way (<see cref="PhysicsScene.CastSphere"/>).</summary>
/// <param name="Distance">How far its middle came, in metres; 0 when it was inside something from the start.</param>
/// <param name="Position">Where it touches what it met.</param>
/// <param name="Normal">The unit way from there to the ball, or against the ball's way when it began inside.</param>
/// <param name="Layers">The layers of what it met, such as <see cref="Physics.Layers.Ground"/>.</param>
public readonly record struct CastHit(double Distance, UniversePosition Position, double3 Normal, LayerMask Layers);
