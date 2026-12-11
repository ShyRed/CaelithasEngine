using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace CaelithasEngine.Generators;

/// <summary><c>CE0002</c>: an allocation in code marked <c>[HotPath]</c>. Rule page: <c>docs/analyzers/CE0002.md</c>.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class HotPathAllocationAnalyzer : MarkedCodeAnalyzer
{
    /// <summary>The diagnostic id.</summary>
    public const string DiagnosticId = "CE0002";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Allocation in a [HotPath] method",
        "{0} allocates in [HotPath] code. Hot paths allocate nothing: reuse a buffer, use a Span, a struct or a pool.",
        "CaelithasEngine.Performance",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Code marked [HotPath] runs per frame, Tick, entity, packet or Surface Chunk and must not allocate.",
        helpLinkUri: "https://github.com/ShyRed/CaelithasEngine/blob/main/docs/analyzers/CE0002.md");

    private static readonly HashSet<string> StringBuilders = ["Format", "Concat", "Join"];

    /// <summary>Creates the analyzer.</summary>
    public HotPathAllocationAnalyzer()
        : base("CaelithasEngine.Core.Analysis.HotPathAttribute")
    {
    }

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Describe(Rule);

    /// <inheritdoc />
    protected override void AnalyzeMarkedBlock(OperationBlockAnalysisContext context)
    {
        if (context.OwningSymbol is IMethodSymbol { IsAsync: true } method)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, method.Locations[0], "An async method"));
        }

        foreach (var operation in Operations(context))
        {
            var what = Allocation(operation, context.OperationBlocks);
            if (what is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(Rule, operation.Syntax.GetLocation(), what));
            }
        }
    }

    private static string? Allocation(IOperation operation, ImmutableArray<IOperation> blocks)
    {
        switch (operation)
        {
            case IObjectCreationOperation { Type: { IsReferenceType: true } type }:
                return $"'new {type.Name}'";
            case ITypeParameterObjectCreationOperation { Type: ITypeParameterSymbol { HasValueTypeConstraint: false } typeParameter }:
                return $"'new {typeParameter.Name}()'";
            case IAnonymousObjectCreationOperation:
                return "An anonymous object";
            case IArrayCreationOperation array:
                return IsImplicitParamsArray(array) ? null : "An array";
            case ICollectionExpressionOperation { Elements.Length: > 0 } collection when !IsSpan(collection.Type):
                return $"A collection expression of type '{collection.Type?.Name}'";
            case IAnonymousFunctionOperation { Symbol.IsAsync: true }:
                return "An async lambda";
            case IDelegateCreationOperation delegateCreation:
                return Delegate(delegateCreation, blocks);
            case IConversionOperation conversion when IsBoxing(conversion):
                return $"Boxing a '{conversion.Operand.Type?.Name}'";
            case IInvocationOperation invocation:
                return Invocation(invocation);
            case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String } add:
                // a + b + c is one allocation site: report the outermost addition only.
                return add.ConstantValue.HasValue || add.Parent is IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String }
                    ? null
                    : "String concatenation";
            case ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String }:
                return "String concatenation";
            case IInterpolatedStringOperation interpolated:
                return interpolated.ConstantValue.HasValue || IsHandlerArgument(interpolated) ? null : "An interpolated string";
            case IArgumentOperation { ArgumentKind: ArgumentKind.ParamArray } argument:
                return ParamsArray(argument);
            default:
                return null;
        }
    }

    private static string? Invocation(IInvocationOperation invocation)
    {
        var method = invocation.TargetMethod;
        var container = method.ContainingType;
        if (container.ContainingNamespace is { Name: "Linq", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } })
        {
            return $"The LINQ call '{method.Name}'";
        }

        return container.SpecialType == SpecialType.System_String && StringBuilders.Contains(method.Name)
            ? $"'string.{method.Name}'"
            : null;
    }

    private static string? ParamsArray(IArgumentOperation argument)
    {
        if (argument.Parameter is null || IsSpan(argument.Parameter.Type))
        {
            return null; // params Span<T> lives on the stack.
        }

        // An empty params call passes Array.Empty<T>().
        return argument.Value is IArrayCreationOperation { Initializer.ElementValues.Length: 0 } ? null : "A params array";
    }

    // A value (or a type parameter that may be one) converted to a reference type is boxed. CommonConversion has no IsBoxing.
    private static bool IsBoxing(IConversionOperation conversion) =>
        conversion.Type is { IsReferenceType: true }
        && !conversion.Conversion.IsIdentity
        && !conversion.Conversion.IsUserDefined
        && conversion.Operand.Type is { IsValueType: true } or ITypeParameterSymbol { IsReferenceType: false };

    private static bool IsImplicitParamsArray(IArrayCreationOperation array) =>
        array.IsImplicit && array.Parent is IArgumentOperation { ArgumentKind: ArgumentKind.ParamArray };

    // An interpolated string passed to an interpolated string handler parameter builds no string.
    private static bool IsHandlerArgument(IOperation interpolated) => interpolated.Parent?.Kind == OperationKind.InterpolatedStringHandlerCreation;

    private static bool IsSpan(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "Span" or "ReadOnlySpan", ContainingNamespace.Name: "System" };

    private static string? Delegate(IDelegateCreationOperation creation, ImmutableArray<IOperation> blocks)
    {
        switch (creation.Target)
        {
            case IAnonymousFunctionOperation lambda:
                return !lambda.Symbol.IsStatic && Captures(lambda.Symbol, lambda.Body) ? "A capturing lambda" : null;
            case IMethodReferenceOperation { Method: { MethodKind: MethodKind.LocalFunction } local }:
                return !local.IsStatic && Captures(local, FindLocalFunction(local, blocks)?.Body) ? "A delegate of a capturing local function" : null;
            case IMethodReferenceOperation { Method.IsStatic: false }:
                return "A delegate of an instance method";
            default:
                return null; // A delegate of a static method is cached by the compiler.
        }
    }

    private static ILocalFunctionOperation? FindLocalFunction(IMethodSymbol local, ImmutableArray<IOperation> blocks)
    {
        foreach (var block in blocks)
        {
            foreach (var operation in block.DescendantsAndSelf())
            {
                if (operation is ILocalFunctionOperation function && SymbolEqualityComparer.Default.Equals(function.Symbol, local))
                {
                    return function;
                }
            }
        }

        return null;
    }

    private static bool Captures(IMethodSymbol function, IOperation? body)
    {
        if (body is null)
        {
            return false;
        }

        // A reference is a capture when its variable belongs to a function outside the one being created.
        var inside = new List<IMethodSymbol> { function };
        foreach (var operation in body.DescendantsAndSelf())
        {
            if (operation is IAnonymousFunctionOperation nested)
            {
                inside.Add(nested.Symbol);
            }
            else if (operation is ILocalFunctionOperation nestedFunction)
            {
                inside.Add(nestedFunction.Symbol);
            }
        }

        foreach (var operation in body.DescendantsAndSelf())
        {
            var owner = operation switch
            {
                ILocalReferenceOperation local => local.Local.ContainingSymbol,
                IParameterReferenceOperation parameter => parameter.Parameter.ContainingSymbol,
                IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } => function.ContainingType,
                _ => null,
            };

            if (owner is not null && !IsAmong(inside, owner))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAmong(List<IMethodSymbol> functions, ISymbol owner)
    {
        foreach (var function in functions)
        {
            if (SymbolEqualityComparer.Default.Equals(function, owner))
            {
                return true;
            }
        }

        return false;
    }
}
