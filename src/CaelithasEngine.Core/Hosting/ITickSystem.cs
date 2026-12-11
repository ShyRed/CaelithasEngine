namespace CaelithasEngine.Core.Hosting;

/// <summary>Code that runs over the World once per Tick, on the Authority thread, in the order Features added it.</summary>
/// <remarks>
/// A Feature creates its Tick Systems in <c>Start</c> and adds them with <see cref="Authority.Add"/>. Build queries
/// there, once, and keep them: a Tick never builds a query. A Tick is a Hot Path, so mark <see cref="Tick"/> with
/// <c>[HotPath]</c>. A Tick System that is <see cref="IDisposable"/> is disposed when the app is, in reverse order of adding.
/// </remarks>
/// <example>
/// <code>
/// public sealed class MoveSystem(World world) : ITickSystem
/// {
///     private readonly Query _moving = world.Query(new QueryDescription().WithAll&lt;Position, Velocity&gt;());
///
///     [HotPath]
///     public void Tick(in TickContext tick)
///     {
///         var seconds = (float)tick.Duration.TotalSeconds;
///         foreach (ref var chunk in _moving)
///         {
///             var positions = chunk.GetSpan&lt;Position&gt;();
///             var velocities = chunk.GetSpan&lt;Velocity&gt;();
///             for (var i = 0; i &lt; chunk.Count; i++)
///             {
///                 positions[i].Value += velocities[i].Value * seconds;
///             }
///         }
///     }
/// }
///
/// // In a Feature's Start:
/// game.Authority.Add(new MoveSystem(game.Authority.World));
/// </code>
/// </example>
public interface ITickSystem
{
    /// <summary>Runs this system's work for one Tick.</summary>
    void Tick(in TickContext tick);
}
