using CaelithasEngine.Core.Actions;

namespace CaelithasEngine.Core.Hosting;

/// <summary>What a Frame System may use during one Frame: the app, the Local Player's Actions, the Frame's number and its times.</summary>
/// <remarks>The <see cref="Client"/> passes one to every Frame System each Frame, by <c>in</c>. It is a value, so passing it allocates nothing.</remarks>
/// <param name="Game">The app's context, for services, logging, stopping and the <see cref="GameContext.Frame"/> scheduler.</param>
/// <param name="Input">The Local Player's Actions, already updated with this Frame's device input.</param>
/// <param name="Frame">The Frame's number, counted from zero when the client starts.</param>
/// <param name="Time">How long the client has run, on the app's <see cref="TimeProvider"/>, as this Frame started.</param>
/// <param name="Delta">The time since the previous Frame started; zero for the first Frame.</param>
/// <param name="Timestamp">When this Frame started on the game's clock (<see cref="GameContext.Time"/>), to compare with a Tick's (<see cref="TickContext.Timestamp"/>).</param>
public readonly record struct FrameContext(GameContext Game, PlayerInput Input, long Frame, TimeSpan Time, TimeSpan Delta, long Timestamp);

/// <summary>Code that runs once per Frame on the main thread, in the order Features added it: client systems, UI, rendering.</summary>
/// <remarks>
/// A Feature creates its Frame Systems in <c>Start</c> and adds them with <see cref="Client.Add"/>. A Frame is a Hot Path,
/// so mark <see cref="Frame"/> with <c>[HotPath]</c>. A Frame System that is <see cref="IDisposable"/> is disposed when the
/// app is, in reverse order of adding.
/// </remarks>
/// <example>
/// <code>
/// public sealed class PauseSystem : IFrameSystem
/// {
///     [HotPath]
///     public void Frame(in FrameContext frame)
///     {
///         if (frame.Input.Pressed(OnFoot.Pause))
///         {
///             frame.Input.Push(Menu.Map);
///         }
///     }
/// }
///
/// // In a Feature's Start:
/// game.Client.Add(new PauseSystem());
/// </code>
/// </example>
public interface IFrameSystem
{
    /// <summary>Runs this system's work for one Frame.</summary>
    void Frame(in FrameContext frame);
}
