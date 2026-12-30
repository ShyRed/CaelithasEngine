using System.Text.Json;
using System.Text.Json.Serialization;
using CaelithasEngine.Procedural.Banners;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Wood;

namespace CaelithasEngine.Preview;

/// <summary>The report <c>--stats</c> prints. <see cref="Schema"/> changes when a field's meaning changes.</summary>
/// <remarks>
/// <c>Recipe</c> is the Recipe file as given and <c>RecipeKey</c> the Generator key at the first Seed. <c>Metrics</c>
/// holds exact counts and sizes over the Seeds that ran; <c>Outliers</c> are Seeds whose metric is more than 5 MAD
/// above the median, and more than 5% above it; <c>Failures</c> are Seeds the Generator failed on, code <c>budget</c> for a Detail Level over its
/// budget. <c>Outputs</c> holds each Seed's content hash in Seed order, <c>Sheet</c> the Seeds in a contact sheet's
/// cells row by row, and <c>Timings</c> generation time a Seed in milliseconds: informational, never compared, never
/// failing a run.
/// </remarks>
internal sealed record PreviewReport(
    int Schema,
    string Tool,
    string Generator,
    int GeneratorVersion,
    string Recipe,
    string RecipeKey,
    SeedSpan Seeds,
    IReadOnlyDictionary<string, MetricSummary> Metrics,
    IReadOnlyList<Outlier> Outliers,
    IReadOnlyList<Failure> Failures,
    IReadOnlyList<SeedOutput> Outputs,
    IReadOnlyList<ulong>? Sheet,
    MetricSummary? Timings)
{
    public const int CurrentSchema = 1;
}

internal sealed record SeedSpan(ulong From, ulong To);

/// <summary>A metric over Seeds. <paramref name="Mad"/> is the median absolute deviation, unscaled.</summary>
internal sealed record MetricSummary(double Min, double Median, double P95, double Max, double Mad);

internal sealed record Outlier(ulong Seed, string Metric, double Value, double Limit);

internal sealed record Failure(ulong Seed, string Code, string Message);

internal sealed record SeedOutput(ulong Seed, string Hash);

/// <summary>
/// <c>preview.lock.json</c>: what made each checked-in preview and its content hash. Paths are relative to the lock
/// file, with <c>/</c>.
/// </summary>
internal sealed record PreviewLock(int Schema, IReadOnlyList<LockEntry> Previews)
{
    public const int CurrentSchema = 1;
}

/// <summary>
/// One checked-in preview: a single Seed's output, or a contact sheet over <see cref="Seeds"/>. <see cref="RecipeKey"/>
/// is the Generator key at <see cref="Seed"/> or at the sheet's first Seed; <see cref="Hash"/> is the content hash,
/// pixels for a PNG and bytes for a GLB. <see cref="LookRevision"/> is the Generator's, absent when 0.
/// </summary>
internal sealed record LockEntry(
    string Out,
    string Generator,
    int GeneratorVersion,
    string Recipe,
    string RecipeKey,
    string Hash,
    ulong? Seed = null,
    string? Seeds = null,
    string? Sheet = null,
    int? LookRevision = null);

// Source-generated, like everything the engine ships: no reflection, so the tool publishes as NativeAOT.
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    RespectRequiredConstructorParameters = true,
    Converters = [typeof(JsonStringEnumConverter<MaterialTemplate>), typeof(JsonStringEnumConverter<WoodEnd>), typeof(JsonStringEnumConverter<BannerEdge>)])]
[JsonSerializable(typeof(PreviewReport))]
[JsonSerializable(typeof(PreviewLock))]
internal sealed partial class PreviewJson : JsonSerializerContext
{
    /// <summary>
    /// A fresh copy of these options for an adapter's own context, such as <c>MaterialFileJson</c>, so every Recipe
    /// file reads the same way: camelCase, unknown fields rejected, comments and trailing commas allowed.
    /// </summary>
    public static JsonSerializerOptions RecipeOptions() => new(Default.Options);
}
