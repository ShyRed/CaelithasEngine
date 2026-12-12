using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;

namespace CaelithasEngine.Generators.CodeFixes;

/// <summary>
/// The <c>CE0003</c> fix: rewrites <c>Math.Sin(x)</c> and its relatives to <c>DetMath.Sin(x)</c>, which gives the same
/// bits on every machine, and adds <c>using CaelithasEngine.Core.Maths;</c> when it is missing.
/// </summary>
/// <remarks>
/// It fixes calls and method groups on <c>Math</c> and <c>double</c>, written <c>Math.Sin</c> or, under
/// <c>using static System.Math;</c>, <c>Sin</c>, and calls on <c>MathF</c> and <c>float</c>, whose result it converts back
/// with <c>(float)</c>. Functions DetMath lacks, such as <c>Tan</c> or <c>Log(x, base)</c>, and calls with named arguments,
/// whose names differ in DetMath, keep their diagnostic. Fix All rewrites nested calls in one pass, innermost first.
/// Rule page: <c>docs/analyzers/CE0003.md</c>.
/// </remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(DeterminismCodeFix))]
[Shared]
public sealed class DeterminismCodeFix : CodeFixProvider
{
    private const string DetMathMetadataName = "CaelithasEngine.Core.Maths.DetMath";
    private const string DetMathNamespace = "CaelithasEngine.Core.Maths";
    private const string EquivalenceKey = "CE0003.UseDetMath";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(DeterminismAnalyzer.DiagnosticId);

    // The batch fixer merges text edits and drops overlapping ones, so it would skip a call nested in another.
    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => FixAllProvider.Create(FixAllAsync);

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null || model.Compilation.GetTypeByMetadataName(DetMathMetadataName) is not { } detMath)
        {
            return; // No DetMath to call: the project does not reference CaelithasEngine.Core.
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            if (Target(node, model, detMath, context.CancellationToken) is { } target)
            {
                context.RegisterCodeFix(
                    CodeAction.Create(
                        $"Use DetMath.{NameOf(target).Identifier.ValueText}",
                        cancellation => Rewrite(context.Document, [target], detMath, cancellation),
                        EquivalenceKey),
                    diagnostic);
            }
        }
    }

    private static async Task<Document?> FixAllAsync(FixAllContext context, Document document, ImmutableArray<Diagnostic> diagnostics)
    {
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null || model.Compilation.GetTypeByMetadataName(DetMathMetadataName) is not { } detMath)
        {
            return null;
        }

        var targets = new List<ExpressionSyntax>();
        foreach (var diagnostic in diagnostics)
        {
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            if (Target(node, model, detMath, context.CancellationToken) is { } target)
            {
                targets.Add(target);
            }
        }

        return targets.Count == 0 ? null : await Rewrite(document, targets, detMath, context.CancellationToken).ConfigureAwait(false);
    }

    // The node to replace: the callee (Math.Sin, or Sin under using static) when the original returns double, or the
    // whole call when it returns float, so the result can be converted back.
    private static ExpressionSyntax? Target(SyntaxNode node, SemanticModel model, INamedTypeSymbol detMath, CancellationToken cancellation)
    {
        var invocation = node as InvocationExpressionSyntax;
        var callee = invocation?.Expression ?? node;
        if (callee is IdentifierNameSyntax { Parent: MemberAccessExpressionSyntax parent } name && parent.Name == name)
        {
            callee = parent;
            invocation = parent.Parent as InvocationExpressionSyntax;
        }

        if (callee is not (MemberAccessExpressionSyntax or IdentifierNameSyntax))
        {
            return null;
        }

        var info = model.GetSymbolInfo(callee, cancellation);
        if ((info.Symbol ?? (info.CandidateSymbols.Length == 1 ? info.CandidateSymbols[0] : null)) is not IMethodSymbol method
            || method.ContainingType.ContainingNamespace?.ToDisplayString() != "System"
            || method.ContainingType.Name is not ("Math" or "MathF" or "Double" or "Single")
            || !HasDetMathTwin(detMath, method)
            || (invocation is not null && invocation.ArgumentList.Arguments.Any(argument => argument.NameColon is not null)))
        {
            return null;
        }

        if (method.ReturnType.SpecialType != SpecialType.System_Single)
        {
            return (ExpressionSyntax)callee;
        }

        return invocation; // A float method group (no invocation) cannot become a double one.
    }

    // DetMath has a static method of the same name whose parameters are all double, as many as the original's.
    private static bool HasDetMathTwin(INamedTypeSymbol detMath, IMethodSymbol method)
    {
        foreach (var member in detMath.GetMembers(method.Name))
        {
            if (member is IMethodSymbol { IsStatic: true, DeclaredAccessibility: Accessibility.Public } twin
                && twin.Parameters.Length == method.Parameters.Length
                && twin.Parameters.All(p => p.Type.SpecialType == SpecialType.System_Double)
                && method.Parameters.All(p => p.Type.SpecialType is SpecialType.System_Double or SpecialType.System_Single))
            {
                return true;
            }
        }

        return false;
    }

    private static SimpleNameSyntax NameOf(ExpressionSyntax target) => target switch
    {
        InvocationExpressionSyntax call => NameOf(call.Expression),
        MemberAccessExpressionSyntax access => access.Name,
        _ => (SimpleNameSyntax)target,
    };

    // DetMath.Name, keeping the callee's trivia.
    private static MemberAccessExpressionSyntax DetMathAccess(ExpressionSyntax callee) =>
        SyntaxFactory.MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                SyntaxFactory.IdentifierName("DetMath"),
                NameOf(callee).WithoutTrivia())
            .WithTriviaFrom(callee);

    // ReplaceNodes hands each target over with its nested targets already rewritten, so inner calls go first.
    private static async Task<Document> Rewrite(
        Document document, List<ExpressionSyntax> targets, INamedTypeSymbol detMath, CancellationToken cancellation)
    {
        var root = (CompilationUnitSyntax)(await document.GetSyntaxRootAsync(cancellation).ConfigureAwait(false))!;
        var model = (await document.GetSemanticModelAsync(cancellation).ConfigureAwait(false))!;
        var inScope = model.LookupNamespacesAndTypes(targets[0].SpanStart, name: "DetMath")
            .Any(symbol => SymbolEqualityComparer.Default.Equals(symbol, detMath));

        var unit = root.ReplaceNodes(targets, static (_, rewritten) => rewritten is InvocationExpressionSyntax call
            ? SyntaxFactory.ParenthesizedExpression( // (float)DetMath.Sin(f).ToString() would convert the string
                    SyntaxFactory.CastExpression(
                        SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.FloatKeyword)),
                        call.WithExpression(DetMathAccess(call.Expression)).WithoutTrivia()))
                .WithTriviaFrom(call)
                .WithAdditionalAnnotations(Simplifier.Annotation)
            : DetMathAccess(rewritten));

        if (!inScope)
        {
            unit = AddUsing(unit);
        }

        return document.WithSyntaxRoot(unit);
    }

    // Adds the DetMath namespace among the file's usings, System ones first and the rest in ordinal order.
    private static CompilationUnitSyntax AddUsing(CompilationUnitSyntax unit)
    {
        var directive = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(DetMathNamespace))
            .WithAdditionalAnnotations(Formatter.Annotation);
        var usings = unit.Usings;
        var index = 0;
        while (index < usings.Count && string.CompareOrdinal(SortKey(usings[index]), SortKey(directive)) < 0)
        {
            index++;
        }

        if (usings.Count == 0)
        {
            directive = directive.WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed, SyntaxFactory.ElasticCarriageReturnLineFeed);
        }

        return unit.WithUsings(usings.Insert(index, directive));
    }

    private static string SortKey(UsingDirectiveSyntax directive)
    {
        var name = directive.Name?.ToString() ?? string.Empty;
        return directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) || directive.Alias is not null
            ? "2" + name
            : (name == "System" || name.StartsWith("System.", StringComparison.Ordinal) ? "0" : "1") + name;
    }
}
