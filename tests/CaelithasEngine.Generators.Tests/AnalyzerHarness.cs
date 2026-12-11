using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.UI;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CaelithasEngine.Generators.Tests;

/// <summary>Compiles a source string against the engine's Core and UI and BRUTAL's ImGui, and returns what one analyzer or generator reports.</summary>
internal static class AnalyzerHarness
{
    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(LoadReferences);

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    public static async Task<ImmutableArray<Diagnostic>> RunAsync(DiagnosticAnalyzer analyzer, string source)
    {
        var compilation = Compile(source);
        AssertCompiles(compilation, "The test source");

        var diagnostics = await compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync();
        return diagnostics.Where(d => d.Id == analyzer.SupportedDiagnostics[0].Id).ToImmutableArray();
    }

    // Runs the generator, checks that the source plus its output compiles, and returns what it reported and generated.
    public static (ImmutableArray<Diagnostic> Reported, string Generated) Generate(IIncrementalGenerator generator, string source)
    {
        CSharpGeneratorDriver.Create([generator.AsSourceGenerator()], parseOptions: ParseOptions)
            .RunGeneratorsAndUpdateCompilation(Compile(source), out var output, out var reported);
        AssertCompiles(output, "The test source with the generated code");
        return (reported, string.Join(Environment.NewLine, output.SyntaxTrees.Skip(1).Select(tree => tree.ToString())));
    }

    private static CSharpCompilation Compile(string source) => CSharpCompilation.Create(
        "AnalyzerTest",
        [CSharpSyntaxTree.ParseText(source, ParseOptions)],
        References.Value,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));

    // A test that does not compile would pass for the wrong reason.
    private static void AssertCompiles(Compilation compilation, string what)
    {
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.True(errors.Length == 0, what + " does not compile: " + string.Join("; ", errors.Select(e => e.ToString())));
    }

    private static ImmutableArray<MetadataReference> LoadReferences()
    {
        var platform = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        return platform.Split(Path.PathSeparator)
            .Where(path =>
            {
                var name = Path.GetFileName(path);
                return name.StartsWith("System.", StringComparison.Ordinal)
                    || name.StartsWith("Brutal.", StringComparison.Ordinal)
                    || name is "netstandard.dll" or "mscorlib.dll";
            })
            .Append(typeof(HotPathAttribute).Assembly.Location)
            .Append(typeof(IScreen).Assembly.Location)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();
    }
}
