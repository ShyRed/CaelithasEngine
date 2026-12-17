using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace CaelithasEngine.Generators;

/// <summary>
/// <c>CE0003</c>: an API whose result can differ between runs, threads, machines or runtimes in code marked
/// <c>[Deterministic]</c> (ADR 0006), except where a nearer <c>[VisualOutput]</c> opts out (ADR 0029). Rule page:
/// <c>docs/analyzers/CE0003.md</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DeterminismAnalyzer : MarkedCodeAnalyzer
{
    /// <summary>The diagnostic id.</summary>
    public const string DiagnosticId = "CE0003";

    private const string Transcendental = "transcendental functions and fused multiply-add differ across CPUs and runtimes";
    private const string Clock = "it reads a clock";
    private const string RandomSource = "it is a random source that no Seed controls";
    private const string Hash = "hash codes are randomised per process";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Non-deterministic API in [Deterministic] code",
        "{0} is not deterministic: {1}",
        "CaelithasEngine.Determinism",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Code marked [Deterministic] returns the same result for the same inputs on every machine, thread and run.",
        helpLinkUri: "https://github.com/ShyRed/CaelithasEngine/blob/main/docs/analyzers/CE0003.md");

    // Every function whose result may differ in the last bit between CPUs, operating systems or runtimes.
    // sqrt, floor, ceil, abs, min, max, clamp and round are exact and stay allowed.
    private static readonly string[] FloatingPointFunctions =
    [
        "Sin", "Cos", "Tan", "Asin", "Acos", "Atan", "Atan2", "Sinh", "Cosh", "Tanh", "Asinh", "Acosh", "Atanh",
        "SinPi", "CosPi", "TanPi", "AsinPi", "AcosPi", "AtanPi", "Atan2Pi", "SinCos", "SinCosPi",
        "Exp", "Exp2", "Exp10", "ExpM1", "Exp2M1", "Exp10M1", "Log", "Log2", "Log10", "LogP1", "Log2P1", "Log10P1",
        "Pow", "Cbrt", "Hypot", "RootN", "FusedMultiplyAdd", "ScaleB", "ReciprocalEstimate", "ReciprocalSqrtEstimate",
    ];

    // Full metadata name -> (banned member names, or null for every member, reason).
    private static readonly Dictionary<string, (string[]? Members, string Reason)> Banned = Build();

    // Types whose enumeration order is not part of their contract.
    private static readonly HashSet<string> UnorderedClasses =
    [
        "System.Collections.Generic.Dictionary`2",
        "System.Collections.Generic.Dictionary`2+KeyCollection",
        "System.Collections.Generic.Dictionary`2+ValueCollection",
        "System.Collections.Generic.HashSet`1",
        "System.Collections.Concurrent.ConcurrentDictionary`2",
        "System.Collections.Concurrent.ConcurrentBag`1",
        "System.Collections.Concurrent.ConcurrentQueue`1",
        "System.Collections.Concurrent.ConcurrentStack`1",
        "System.Collections.Immutable.ImmutableHashSet`1",
        "System.Collections.Immutable.ImmutableDictionary`2",
    ];

    // Interfaces that promise no order. Only the static type counts: a SortedDictionary is ordered even as an IDictionary.
    private static readonly HashSet<string> UnorderedInterfaces =
    [
        "System.Collections.Generic.IDictionary`2",
        "System.Collections.Generic.IReadOnlyDictionary`2",
        "System.Collections.Generic.ISet`1",
        "System.Collections.Generic.IReadOnlySet`1",
    ];

    /// <summary>Creates the analyzer.</summary>
    public DeterminismAnalyzer()
        : base("CaelithasEngine.Core.Analysis.DeterministicAttribute", "CaelithasEngine.Core.Analysis.VisualOutputAttribute")
    {
    }

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Describe(Rule);

    /// <inheritdoc />
    protected override void AnalyzeMarkedBlock(OperationBlockAnalysisContext context)
    {
        foreach (var operation in Operations(context))
        {
            ISymbol? member = operation switch
            {
                IInvocationOperation invocation => invocation.TargetMethod,
                IPropertyReferenceOperation property => property.Property,
                IFieldReferenceOperation field => field.Field,
                IMethodReferenceOperation method => method.Method,
                IObjectCreationOperation creation => creation.Constructor,
                _ => null,
            };

            if (member is not null && Reason(member) is { } reason)
            {
                context.ReportDiagnostic(Diagnostic.Create(Rule, operation.Syntax.GetLocation(), $"'{member.ContainingType.Name}.{MemberName(member)}'", reason));
            }
            else if (operation is IForEachLoopOperation { Collection.Type: { } collectionType } loop && IsUnordered(collectionType))
            {
                context.ReportDiagnostic(Diagnostic.Create(Rule, loop.Collection.Syntax.GetLocation(), $"Enumerating a '{collectionType.Name}'", "its order is not part of its contract; sort the keys first or use an ordered collection"));
            }
        }
    }

    private static string MemberName(ISymbol member) => member is IMethodSymbol { MethodKind: MethodKind.Constructor } ? "new" : member.Name;

    private static string? Reason(ISymbol member)
    {
        if (member.ContainingType is not { } type
            || !Banned.TryGetValue(FullMetadataName(type), out var entry))
        {
            return null;
        }

        return entry.Members is null || Array.IndexOf(entry.Members, member.Name) >= 0 ? entry.Reason : null;
    }

    private static bool IsUnordered(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol named)
        {
            return false;
        }

        if (named.TypeKind == TypeKind.Interface)
        {
            return UnorderedInterfaces.Contains(FullMetadataName(named.OriginalDefinition));
        }

        for (INamedTypeSymbol? current = named; current is not null; current = current.BaseType)
        {
            if (UnorderedClasses.Contains(FullMetadataName(current.OriginalDefinition)))
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, (string[]? Members, string Reason)> Build()
    {
        var banned = new Dictionary<string, (string[]?, string)>();
        foreach (var type in new[] { "System.Math", "System.MathF", "System.Single", "System.Double", "System.Half" })
        {
            banned[type] = (FloatingPointFunctions, Transcendental);
        }

        banned["System.Random"] = (null, RandomSource);
        banned["System.Security.Cryptography.RandomNumberGenerator"] = (null, RandomSource);
        banned["System.Guid"] = (["NewGuid", "CreateVersion7"], "it creates a new value on every call");
        banned["System.DateTime"] = (["Now", "UtcNow", "Today"], Clock);
        banned["System.DateTimeOffset"] = (["Now", "UtcNow"], Clock);
        banned["System.Environment"] = (["TickCount", "TickCount64"], Clock);
        banned["System.Diagnostics.Stopwatch"] = (null, Clock);
        banned["System.TimeProvider"] = (["System", "GetUtcNow", "GetLocalNow", "GetTimestamp", "CreateTimer"], Clock);
        banned["System.HashCode"] = (null, Hash);
        banned["System.String"] = (["GetHashCode"], Hash);
        banned["System.Object"] = (["GetHashCode"], Hash);
        banned["System.Runtime.CompilerServices.RuntimeHelpers"] = (["GetHashCode"], Hash);
        return banned;
    }
}
