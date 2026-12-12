using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CaelithasEngine.Generators.Tests;

/// <summary>
/// Compiles a source string against the engine's Core and BRUTAL's ImGui, and returns what one analyzer or generator
/// reports, or the source after a code fix.
/// </summary>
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

    // Applies the fix's first action to the first diagnostic it can fix, again until none is left, checks that the result
    // compiles, and returns it with what the analyzer still reports.
    public static async Task<(string Fixed, ImmutableArray<Diagnostic> Remaining)> FixAsync(DiagnosticAnalyzer analyzer, CodeFixProvider fix, string source)
    {
        using var workspace = new AdhocWorkspace();
        var project = workspace.CurrentSolution
            .AddProject("FixTest", "FixTest", LanguageNames.CSharp)
            .WithCompilationOptions(CompilationOptions)
            .WithParseOptions(ParseOptions)
            .WithMetadataReferences(References.Value);
        var document = project.AddDocument("Test.cs", source);

        for (var round = 0; round < 20; round++)
        {
            var diagnostics = await DiagnosticsOf(document, analyzer);
            CodeAction? action = null;
            foreach (var diagnostic in diagnostics)
            {
                var actions = new List<CodeAction>();
                await fix.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (a, _) => actions.Add(a), CancellationToken.None));
                if (actions.Count > 0)
                {
                    action = actions[0];
                    break;
                }
            }

            if (action is null)
            {
                var compilation = (await document.Project.GetCompilationAsync())!;
                AssertCompiles(compilation, "The fixed source");
                return ((await document.GetTextAsync()).ToString(), diagnostics);
            }

            var operations = await action.GetOperationsAsync(CancellationToken.None);
            document = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id)!;
        }

        throw new InvalidOperationException("The code fix did not converge in 20 rounds.");
    }

    private static async Task<ImmutableArray<Diagnostic>> DiagnosticsOf(Document document, DiagnosticAnalyzer analyzer)
    {
        var compilation = (await document.Project.GetCompilationAsync())!;
        var diagnostics = await compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync();
        return diagnostics.Where(d => d.Id == analyzer.SupportedDiagnostics[0].Id).OrderBy(d => d.Location.SourceSpan.Start).ToImmutableArray();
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
        CompilationOptions);

    private static readonly CSharpCompilationOptions CompilationOptions =
        new(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable);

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
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();
    }
}
