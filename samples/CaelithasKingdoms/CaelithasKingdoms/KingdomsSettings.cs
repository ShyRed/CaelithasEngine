using System.Text.Json.Serialization;

namespace CaelithasKingdoms;

/// <summary>The rules' settings, read from the <c>KingdomsSettings</c> section of the settings file.</summary>
public sealed record KingdomsSettings
{
    /// <summary>How many Realms a new world starts with.</summary>
    public int RealmCount { get; init; } = 3;

    /// <summary>How many people each Realm starts with.</summary>
    public int SubjectsPerRealm { get; init; } = 1_000;

    /// <summary>The gold each subject pays every Tick.</summary>
    public int GoldPerSubject { get; init; } = 1;
}

// Source-generated JSON, so the settings stay trim and AOT safe.
[JsonSerializable(typeof(KingdomsSettings))]
internal sealed partial class KingdomsJson : JsonSerializerContext;
