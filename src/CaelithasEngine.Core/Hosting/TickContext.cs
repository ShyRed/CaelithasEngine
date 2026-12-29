using Arch.Core;

namespace CaelithasEngine.Core.Hosting;

/// <summary>What a Tick System may use during one Tick: the app's <see cref="GameContext"/>, the World, the Tick's number and its length.</summary>
/// <remarks>The Authority passes one to every Tick System each Tick, by <c>in</c>. It is a value, so passing it allocates nothing.</remarks>
/// <param name="Game">The app's context, for services, logging, stopping and the <see cref="GameContext.Simulation"/> scheduler.</param>
/// <param name="World">The authoritative World. Only the Authority thread touches it while the app runs.</param>
/// <param name="Tick">The Tick's number, counted from zero when the Authority starts.</param>
/// <param name="Duration">The fixed length of one Tick: one second divided by the Tick rate, rounded down to a <see cref="TimeSpan"/> tick.</param>
/// <param name="Timestamp">When the Tick fell due on the game's clock (<see cref="GameContext.Time"/>), however late it runs: the time its state is of (<see cref="Snapshots{T}"/>).</param>
public readonly record struct TickContext(GameContext Game, World World, long Tick, TimeSpan Duration, long Timestamp);
