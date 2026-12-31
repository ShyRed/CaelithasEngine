using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Rendering.Views;

/// <summary>The air of the body that the Views look at, for <see cref="Renderer.Air"/>: whose gusts, in which frame, and when.</summary>
/// <example>
/// <code>
/// renderer.Air = new AirField(body.Frame, weather, clock.WindNow);   // each Frame
/// </code>
/// </example>
/// <param name="Frame">The body-fixed frame, whose origin is the body's centre.</param>
/// <param name="Source">The weather, or a <see cref="SteadyWind"/>.</param>
/// <param name="Time">The Frame's instant.</param>
public readonly record struct AirField(FrameId Frame, IGustSource Source, WindTime Time);
