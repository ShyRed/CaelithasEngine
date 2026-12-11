namespace CaelithasEngine.Core.Hosting;

/// <summary>A package's switch on the <see cref="EngineAppBuilder"/>: it checks what it needs and starts its services.</summary>
/// <remarks>
/// A package adds a Feature through a <c>Use…</c> extension method on <see cref="EngineAppBuilder"/>. <see cref="EngineAppBuilder.Build"/>
/// first calls <see cref="Validate"/> on every Feature, then <see cref="Start"/> on each, after the Features it requires.
/// Features wire their services by hand: there is no container (ADR 0017).
/// </remarks>
/// <example>
/// <code>
/// public static EngineAppBuilder UseScoreboard(this EngineAppBuilder builder) => builder.Use(new ScoreboardFeature());
///
/// public sealed class ScoreboardFeature : Feature
/// {
///     public override string UseCall => "UseScoreboard()";
///
///     protected override void Validate(FeatureCheck check) => check.Require&lt;AuthorityFeature&gt;("UseAuthority()");
///
///     protected override void Start(GameContext game) => game.Services.Add(new Scoreboard(game.Logging));
/// }
/// </code>
/// </example>
public abstract class Feature
{
    /// <summary>The builder call that adds this Feature, such as <c>"UseAuthority()"</c>; error messages name it.</summary>
    public abstract string UseCall { get; }

    /// <summary>The process roles this Feature gives the app; the host creates the schedulers they need.</summary>
    public virtual ProcessRoles Roles => ProcessRoles.None;

    /// <summary>Checks that the Features this one needs are used. Called before any Feature starts.</summary>
    protected internal virtual void Validate(FeatureCheck check)
    {
    }

    /// <summary>Creates this Feature's services and adds them to <see cref="GameContext.Services"/>.</summary>
    /// <remarks>Called once, on the thread that calls <see cref="EngineAppBuilder.Build"/>, after every Feature this one requires.</remarks>
    protected internal abstract void Start(GameContext game);
}
