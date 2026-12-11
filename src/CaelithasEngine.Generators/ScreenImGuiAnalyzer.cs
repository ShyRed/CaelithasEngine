using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace CaelithasEngine.Generators;

/// <summary>
/// <c>CE0008</c>: a raw <c>ImGui.*</c> call in a screen, a type that implements <c>CaelithasEngine.UI.IScreen</c>.
/// Rule page: <c>docs/analyzers/CE0008.md</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ScreenImGuiAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The diagnostic id.</summary>
    public const string DiagnosticId = "CE0008";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Raw ImGui call in a screen",
        "'{0}' is a raw ImGui call in screen '{1}': draw with the UI kit",
        "CaelithasEngine.UI",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Screens draw through the UI kit only, so they get pad focus, Glyphs, the Skin and safe text for free.",
        helpLinkUri: "https://github.com/ShyRed/CaelithasEngine/blob/main/docs/analyzers/CE0008.md");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var screen = start.Compilation.GetTypeByMetadataName("CaelithasEngine.UI.IScreen");
            if (screen is null || ImGuiSymbols.Find(start.Compilation) is not { } imGui)
            {
                return; // Nothing can be a screen, or nothing can call ImGui.
            }

            // Decided once per type: a type is a screen, or nested in one, for all its members, lambdas and local functions.
            // An operation action registered here sees only this type's own members; a nested type gets its own start.
            start.RegisterSymbolStartAction(
                type =>
                {
                    if (ScreenOf((INamedTypeSymbol)type.Symbol, screen) is { } owner)
                    {
                        type.RegisterOperationAction(operation => Analyze(operation, imGui, owner), OperationKind.Invocation, OperationKind.MethodReference);
                    }
                },
                SymbolKind.NamedType);
        });
    }

    private static void Analyze(OperationAnalysisContext context, ImGuiSymbols imGui, INamedTypeSymbol screen)
    {
        var member = context.Operation switch
        {
            IInvocationOperation invocation => invocation.TargetMethod,
            IMethodReferenceOperation reference => reference.Method,
            _ => null,
        };

        if (member is null || !imGui.Declares(member))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Rule, context.Operation.Syntax.GetLocation(), member.ContainingType.Name + "." + member.Name, screen.Name));
    }

    // The screen the type is or is nested in: the first of it and its containing types that implements IScreen,
    // directly or through a base type.
    private static INamedTypeSymbol? ScreenOf(INamedTypeSymbol type, INamedTypeSymbol screen)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            foreach (var implemented in current.AllInterfaces)
            {
                if (SymbolEqualityComparer.Default.Equals(implemented, screen))
                {
                    return current;
                }
            }
        }

        return null;
    }
}
