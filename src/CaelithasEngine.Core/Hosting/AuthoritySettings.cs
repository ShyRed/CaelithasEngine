using System.Text.Json.Serialization;

namespace CaelithasEngine.Core.Hosting;

/// <summary>How fast the Authority ticks. Read from the settings file's <c>AuthoritySettings</c> section when the app builds.</summary>
/// <remarks>A value that is not above zero falls back to its default, with one warning.</remarks>
public sealed record AuthoritySettings
{
    /// <summary>The Tick rate. Defaults to 30.</summary>
    public int TicksPerSecond { get; init; } = 30;

    /// <summary>The most Ticks the Authority runs at once to catch up after a hitch; the rest are dropped. Defaults to 5.</summary>
    public int MaxCatchUpTicks { get; init; } = 5;
}

// Core's own settings, read through source-generated JSON like a game's.
[JsonSerializable(typeof(AuthoritySettings))]
[JsonSerializable(typeof(Assets.AssetCacheSettings))]
internal sealed partial class CoreSettingsJson : JsonSerializerContext;
