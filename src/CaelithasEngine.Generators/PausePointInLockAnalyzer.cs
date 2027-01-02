using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace CaelithasEngine.Generators;

/// <summary>
/// <c>CE0009</c>: a pause point of <c>CaelithasEngine.Core.Generation.GenContext</c> inside a <c>lock</c>.
/// Rule page: <c>docs/analyzers/CE0009.md</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PausePointInLockAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The diagnostic id.</summary>
    public const string DiagnosticId = "CE0009";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Pause point inside a lock",
        "'{0}' may give the thread to other work while this lock is held: call it outside",
        "CaelithasEngine.Generation",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "At a pause point a Generator's run may sleep until more urgent work has ended. If that work wants the lock, both wait for ever.",
        helpLinkUri: "https://github.com/ShyRed/CaelithasEngine/blob/main/docs/analyzers/CE0009.md");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.GetTypeByMetadataName("CaelithasEngine.Core.Generation.GenContext") is { } type)
            {
                start.RegisterOperationAction(operation => Analyze(operation, type), OperationKind.Invocation);
            }
        });
    }

    private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol type)
    {
        var method = ((IInvocationOperation)context.Operation).TargetMethod;
        if (method.Name is "PausePoint" or "ThrowIfCancelled" or "For"
            && SymbolEqualityComparer.Default.Equals(method.ContainingType, type)
            && IsInLock(context.Operation))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, context.Operation.Syntax.GetLocation(), type.Name + "." + method.Name));
        }
    }

    // A lambda or local function made inside a lock runs who knows where.
    private static bool IsInLock(IOperation operation)
    {
        for (var (inner, outer) = (operation, operation.Parent); outer is not null; (inner, outer) = (outer, outer.Parent))
        {
            switch (outer)
            {
                case IAnonymousFunctionOperation or ILocalFunctionOperation:
                    return false;
                case ILockOperation held when held.Body == inner:
                case IUsingOperation scope when scope.Body == inner && IsLockScope(scope.Resources):
                    return true;
            }
        }

        return false;
    }

    // using (gate.EnterScope()) { }
    private static bool IsLockScope(IOperation resource) =>
        resource is IInvocationOperation { TargetMethod: { Name: "EnterScope", ContainingType: { Name: "Lock", ContainingNamespace.Name: "Threading" } } };
}
