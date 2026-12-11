using CaelithasEngine.Core.Hosting;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms;

/// <summary>The <c>Use…</c> call for the Kingdoms rules.</summary>
public static class KingdomsFeatures
{
    /// <summary>Adds the Kingdoms rules: a few Realms in the World and the <see cref="TaxSystem"/> that fills their Treasuries.</summary>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args).UseServerDefaults().UseKingdoms().Build();
    /// </code>
    /// </example>
    public static EngineAppBuilder UseKingdoms(this EngineAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new KingdomsFeature());
    }
}

// The one small Feature the Dedicated Server adds: it founds the Realms and adds the Tick System.
internal sealed partial class KingdomsFeature : Feature
{
    public override string UseCall => "UseKingdoms()";

    protected override void Validate(FeatureCheck check) => check.Require<AuthorityFeature>("UseAuthority()");

    protected override void Start(GameContext game)
    {
        var settings = game.Settings.Section(KingdomsJson.Default.KingdomsSettings).Value;
        var authority = game.Authority;
        for (var i = 0; i < settings.RealmCount; i++)
        {
            authority.World.Create(new Subjects(settings.SubjectsPerRealm), new Treasury(0));
        }

        authority.Add(new TaxSystem(authority.World, settings.GoldPerSubject));
        Log.RealmsFounded(game.Logging.CreateLogger("CaelithasKingdoms"), settings.RealmCount, settings.SubjectsPerRealm, settings.GoldPerSubject);
    }

    private static partial class Log
    {
        [LoggerMessage(1, LogLevel.Information, "Founded {Realms} Realms of {Subjects} subjects each; each subject pays {Gold} gold per Tick")]
        public static partial void RealmsFounded(ILogger logger, int realms, int subjects, int gold);
    }
}
