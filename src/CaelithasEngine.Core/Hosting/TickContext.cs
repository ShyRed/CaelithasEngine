namespace CaelithasEngine.Core.Hosting;

/// <summary>What a system may use during one Tick: the app's <see cref="GameContext"/>, the Tick's number and its length.</summary>
/// <remarks>The Authority passes one to every system each Tick, by <c>in</c>. It is a value, so passing it allocates nothing.</remarks>
/// <param name="Game">The app's context, for services, logging and the <see cref="GameContext.Simulation"/> scheduler.</param>
/// <param name="Tick">The Tick's number, counted from zero when the Authority starts.</param>
/// <param name="Duration">The fixed length of one Tick: one second divided by the Tick rate.</param>
public readonly record struct TickContext(GameContext Game, long Tick, TimeSpan Duration);
