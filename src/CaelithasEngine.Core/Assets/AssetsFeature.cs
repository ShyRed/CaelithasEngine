using CaelithasEngine.Core.Hosting;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Assets;

/// <summary>Where a game's Assets and its Asset Cache live. Pass it to <c>UseAssets</c>; the defaults suit most games.</summary>
public sealed record AssetOptions
{
    /// <summary>The game's folder name in the cache path. Defaults to the executable's name.</summary>
    public string GameName { get; init; } = Path.GetFileNameWithoutExtension(Environment.ProcessPath) is { Length: > 0 } name ? name : "game";

    /// <summary>The loose Asset folder, searched before the Assets packages embed. Defaults to <c>assets</c> beside the executable.</summary>
    public string AssetsDirectory { get; init; } = Path.Combine(AppContext.BaseDirectory, "assets");

    /// <summary>The folder of shipped Packs: every <c>*.cpack</c> in it is searched after the loose folder, in ordinal name order. Defaults to <c>packs</c> beside the executable.</summary>
    /// <remarks>A missing folder means no Packs. A damaged Pack fails the start, naming the file (<see cref="PackSource"/>).</remarks>
    public string PacksDirectory { get; init; } = Path.Combine(AppContext.BaseDirectory, "packs");

    /// <summary>The Asset Cache folder. Defaults to <see cref="AssetCache.DefaultDirectory"/> for <see cref="GameName"/>.</summary>
    public string? CacheDirectory { get; init; }
}

/// <summary>The Asset Cache's player setting. Read from the settings file's <c>AssetCacheSettings</c> section when the app builds.</summary>
/// <remarks>A value that is not above zero falls back to its default, with one warning.</remarks>
public sealed record AssetCacheSettings
{
    /// <summary>The size the cache is trimmed to, at start and every 10 minutes. Defaults to 2 GiB.</summary>
    public long BudgetBytes { get; init; } = 2L << 30;

    /// <summary>The most of it that generated Orbital Bodies may take. Defaults to 512 MiB.</summary>
    public long BodyBytes { get; init; } = 512L << 20;
}

/// <summary>Gives the app an <see cref="AssetLibrary"/>, <c>game.Assets</c>, over the loose folder, the shipped Packs and an <see cref="AssetCache"/>.</summary>
/// <remarks>
/// Added by <c>UseAssets()</c>. The command line picks the cache mode: <c>--no-cache</c> or <c>--rebuild-cache</c>
/// (<see cref="AssetCache.ModeFromArgs"/>). The cache is swept on a Streaming worker at start and every 10 minutes.
/// Packages that ship Assets add an <see cref="EmbeddedAssetSource"/> in their own <c>Start</c>.
/// </remarks>
/// <param name="options">Where the Assets and the cache live.</param>
public sealed partial class AssetsFeature(AssetOptions options) : Feature
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(10);

    /// <inheritdoc/>
    public override string UseCall => "UseAssets()";

    /// <inheritdoc/>
    protected internal override void Start(GameContext game)
    {
        var logger = game.Logging.CreateLogger("CaelithasEngine.Assets");
        var settings = game.Settings.Section(CoreSettingsJson.Default.AssetCacheSettings).Value;
        if (settings.BudgetBytes <= 0)
        {
            var budget = new AssetCacheSettings().BudgetBytes;
            LogBadBudget(logger, settings.BudgetBytes, budget);
            settings = settings with { BudgetBytes = budget };
        }

        if (settings.BodyBytes <= 0)
        {
            var share = new AssetCacheSettings().BodyBytes;
            LogBadShare(logger, settings.BodyBytes, share);
            settings = settings with { BodyBytes = share };
        }

        var cache = new AssetCache(
            new AssetCacheOptions
            {
                Directory = options.CacheDirectory ?? AssetCache.DefaultDirectory(options.GameName),
                Mode = AssetCache.ModeFromArgs(game.Args),
                BudgetBytes = settings.BudgetBytes,
                BodyBytes = settings.BodyBytes,
            },
            game.Logging.CreateLogger("CaelithasEngine.AssetCache"),
            game.Time);
        var library = new AssetLibrary([new LooseFileSource(options.AssetsDirectory)], cache, logger);
        try
        {
            library.AddLoader(new ClipLoader());
            AddPacks(library, options.PacksDirectory, logger);
        }
        catch
        {
            library.Dispose();
            throw;
        }

        library.SweepCacheEvery(game.Time, SweepInterval);
        game.Services.Add(library);
    }

    // Every Pack in the folder, in ordinal name order, owned by the library so they close with it.
    private static void AddPacks(AssetLibrary library, string folder, ILogger logger)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        var paths = Directory.GetFiles(folder, "*.cpack");
        Array.Sort(paths, StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var pack = new PackSource(path);
            library.Own(pack);
            library.AddSource(pack);
            LogPack(logger, path, pack.Count);
        }
    }

    [LoggerMessage(3, LogLevel.Warning, "AssetCacheSettings.BodyBytes is {Value}, but must be above zero; using {Default}")]
    private static partial void LogBadShare(ILogger logger, long value, long @default);

    [LoggerMessage(2, LogLevel.Information, "Reading Assets from the Pack {Path} ({Count} Assets)")]
    private static partial void LogPack(ILogger logger, string path, int count);

    [LoggerMessage(1, LogLevel.Warning, "AssetCacheSettings.BudgetBytes is {Value}, but must be above zero; using {Default}")]
    private static partial void LogBadBudget(ILogger logger, long value, long @default);
}

/// <summary>The <c>Use…</c> call for the Assets Feature.</summary>
public static class AssetFeatures
{
    /// <summary>Gives the app <c>game.Assets</c>: loading by name from the loose folder and the Packs, and the Asset Cache. It loads cooked movements (<see cref="ClipFile"/>) by itself; other packages add what they own.</summary>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args).UseAssets().Build();
    /// var logo = app.Context.Assets.Load&lt;Texture&gt;("ui/logo.png");
    /// </code>
    /// </example>
    public static EngineAppBuilder UseAssets(this EngineAppBuilder builder, AssetOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new AssetsFeature(options ?? new AssetOptions()));
    }
}

/// <summary>The Assets services on the <see cref="GameContext"/>.</summary>
public static class AssetServices
{
    extension(GameContext game)
    {
        /// <summary>Loads Assets by name. Get it in a Feature's <c>Start</c> and keep it.</summary>
        /// <exception cref="InvalidOperationException">The app doesn't use the Assets Feature.</exception>
        public AssetLibrary Assets => game.Services.TryGet<AssetLibrary>(out var assets)
            ? assets
            : throw new InvalidOperationException(
                "The app has no Assets. Call builder.UseAssets(), and require AssetsFeature in Validate if a Feature loads Assets while starting.");
    }
}
