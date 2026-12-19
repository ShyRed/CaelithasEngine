using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Time;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Testing;

/// <summary>Runs an app headless with fake time, and runs its Ticks and Frames on the test's thread as <see cref="Advance"/> and <see cref="RunFrame"/> move time.</summary>
/// <remarks>
/// The app always hosts an Authority. It gets a <see cref="FakeTimeProvider"/>, no console logging, and one
/// <see cref="GameContext.Simulation"/> worker and four <see cref="GameContext.Generation"/> threads at normal priority,
/// which the configure callback can change. Ticks run
/// exactly when they are due, as in a game, but never catch up: <see cref="Advance"/> moves time one Tick at a time.
/// </remarks>
/// <example>
/// <code>
/// using var host = TestHost.Start(builder => builder.Use(new MoveFeature()));
/// var mover = host.Authority.World.Create(new Position(0), new Velocity(3));
/// host.Advance(TimeSpan.FromSeconds(1));
/// Assert.Equal(new Position(3), host.Authority.World.Get&lt;Position&gt;(mover));
/// </code>
/// </example>
public sealed class TestHost : IDisposable
{
    private readonly TickClock _clock;

    private TestHost(EngineApp app, FakeTimeProvider time)
    {
        App = app;
        Time = time;
        Authority = app.Context.Authority;
        _clock = new TickClock(time, Authority.TicksPerSecond, Authority.MaxCatchUpTicks);
    }

    /// <summary>The app under test.</summary>
    public EngineApp App { get; }

    /// <summary>The app's context.</summary>
    public GameContext Game => App.Context;

    /// <summary>The app's Authority: its World, Tick Systems and Tick count.</summary>
    public Authority Authority { get; }

    /// <summary>The app's time. <see cref="Advance"/> moves it and runs the Ticks that fall due.</summary>
    public FakeTimeProvider Time { get; }

    /// <summary>Builds and starts an app from <paramref name="args"/>, after <paramref name="configure"/> adds its Features.</summary>
    /// <param name="configure">Adds Features and options. The Authority is already added, first, so every Feature can use it in <c>Start</c>.</param>
    /// <param name="args">The command line, such as <c>["--ticks", "3"]</c>.</param>
    public static TestHost Start(Action<EngineAppBuilder>? configure = null, string[]? args = null)
    {
        var time = new FakeTimeProvider();
        var builder = EngineApp.CreateBuilder(args ?? []);
        builder.Time = time;
        builder.Workers = new WorkerOptions { ProcessorCount = 2, Priority = ThreadPriority.Normal, GenerationThreads = 4 };
        builder.ConfigureLogging(static logging => logging.ClearProviders());
        builder.UseAuthority();
        configure?.Invoke(builder);
        return new TestHost(builder.Build(), time);
    }

    /// <summary>Moves time forward by <paramref name="time"/>, running each Tick on this thread when it falls due.</summary>
    /// <remarks>After a stop request time still moves, but no Tick runs. A Tick System's exception is thrown here.</remarks>
    public void Advance(TimeSpan time)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(time, TimeSpan.Zero);
        var remaining = time;
        while (true)
        {
            Authority.RunTicks(_clock.TakeDueTicks());
            if (remaining <= TimeSpan.Zero)
            {
                return;
            }

            var step = TimeSpan.FromTicks(Math.Min(_clock.UntilNextTick().Ticks, remaining.Ticks));
            Time.Advance(step);
            remaining -= step;
        }
    }

    /// <summary>The app's client, when the test used <c>UseClient(...)</c>: its Frame Systems, Frame count and the Local Player's Actions.</summary>
    /// <exception cref="InvalidOperationException">The app runs no client.</exception>
    public Client Client => Game.Client;

    /// <summary>Moves time forward by <paramref name="delta"/>, running the Ticks that fall due, then runs one Frame on this thread.</summary>
    /// <remarks>
    /// Frames and Ticks interleave as in a game, but deterministically: every Tick due before the Frame runs first. The
    /// Frame polls the input sources, such as a <see cref="Core.Actions.ScriptedInput"/>, updates Actions, applies Asset loads
    /// and runs the Frame Systems. A Frame or Tick System's exception is thrown here.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The app runs no client: call <c>builder.UseClient(...)</c> in the configure callback.</exception>
    public void RunFrame(TimeSpan delta)
    {
        var client = Client;
        Advance(delta);
        client.RunFrame();
    }

    /// <summary>Disposes the app.</summary>
    public void Dispose() => App.Dispose();
}
