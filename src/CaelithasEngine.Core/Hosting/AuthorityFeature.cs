using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Hosting;

/// <summary>Makes the app an Authority: it creates the <see cref="Hosting.Authority"/>, which owns the World and runs the Tick.</summary>
/// <remarks>
/// Added by <see cref="CoreFeatures.UseAuthority"/>. The host creates the <see cref="GameContext.Simulation"/> scheduler
/// for it. The Tick rate comes from <see cref="AuthoritySettings"/>. A command line with <c>--ticks N</c> stops the
/// Authority after N Ticks, so a Scripted Run or a smoke test ends by itself.
/// </remarks>
public sealed partial class AuthorityFeature : Feature
{
    /// <inheritdoc/>
    public override string UseCall => "UseAuthority()";

    /// <inheritdoc/>
    public override ProcessRoles Roles => ProcessRoles.Authority;

    /// <inheritdoc/>
    protected internal override void Start(GameContext game)
    {
        var logger = game.Logging.CreateLogger("CaelithasEngine.Authority");
        var settings = game.Settings.Section(CoreSettingsJson.Default.AuthoritySettings).Value;
        var defaults = new AuthoritySettings();
        if (settings.TicksPerSecond <= 0)
        {
            LogBadSetting(logger, nameof(settings.TicksPerSecond), settings.TicksPerSecond, defaults.TicksPerSecond);
            settings = settings with { TicksPerSecond = defaults.TicksPerSecond };
        }

        if (settings.MaxCatchUpTicks <= 0)
        {
            LogBadSetting(logger, nameof(settings.MaxCatchUpTicks), settings.MaxCatchUpTicks, defaults.MaxCatchUpTicks);
            settings = settings with { MaxCatchUpTicks = defaults.MaxCatchUpTicks };
        }

        game.Services.Add(new Authority(game, settings, CommandLine.Limit(game.Args, "--ticks", "Ticks"), logger));
    }

    [LoggerMessage(1, LogLevel.Warning, "AuthoritySettings.{Setting} is {Value}, but must be above zero; using {Default}")]
    private static partial void LogBadSetting(ILogger logger, string setting, int value, int @default);
}
