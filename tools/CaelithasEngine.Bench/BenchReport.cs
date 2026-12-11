using System.Text.Json;
using System.Text.Json.Serialization;

namespace CaelithasEngine.Bench;

/// <summary>The JSON a run writes. <see cref="Schema"/> changes when a field's meaning changes.</summary>
internal sealed record BenchReport(
    int Schema, string Label, string Runtime, string Os, int Cores, int Seed, BenchmarkResult[] Benchmarks)
{
    public const int CurrentSchema = 1;
}

/// <summary>One benchmark's samples. Times are nanoseconds per operation, allocations bytes per operation.</summary>
/// <param name="Name">The benchmark's <see cref="Benchmark.Name"/>.</param>
/// <param name="InvokesPerSample">How many invokes each sample timed, from calibration.</param>
/// <param name="MedianNs">The median of <paramref name="SamplesNs"/>.</param>
/// <param name="Noise">The relative noise of the samples; see <see cref="Statistics.RelativeNoise"/>.</param>
/// <param name="AllocBytes">Bytes the measuring thread allocated per operation, median over samples.</param>
/// <param name="SamplesNs">Every sample, in the order taken.</param>
internal sealed record BenchmarkResult(
    string Name, int InvokesPerSample, double MedianNs, double Noise, double AllocBytes, double[] SamplesNs);

/// <summary>The result of <c>--compare</c>, as JSON.</summary>
internal sealed record CompareReport(int Schema, string Baseline, string Candidate, int Rounds, ComparisonRow[] Rows);

// Source-generated, like everything the engine ships: the tool needs no reflection, and nothing here relies on being a tool.
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    Converters = [typeof(JsonStringEnumConverter<Verdict>)])]
[JsonSerializable(typeof(BenchReport))]
[JsonSerializable(typeof(CompareReport))]
internal sealed partial class BenchJson : JsonSerializerContext;

/// <summary>Reads and writes the JSON files.</summary>
internal static class ReportFiles
{
    public static BenchReport Read(string path)
    {
        using var stream = File.OpenRead(path);
        var report = JsonSerializer.Deserialize(stream, BenchJson.Default.BenchReport)
            ?? throw new InvalidDataException($"{path} is empty.");
        return report.Schema == BenchReport.CurrentSchema
            ? report
            : throw new InvalidDataException($"{path} has schema {report.Schema}; this tool reads schema {BenchReport.CurrentSchema}.");
    }

    public static string ToJson(BenchReport report) => JsonSerializer.Serialize(report, BenchJson.Default.BenchReport);

    public static string ToJson(CompareReport report) => JsonSerializer.Serialize(report, BenchJson.Default.CompareReport);
}
