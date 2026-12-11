using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace CaelithasEngine.Generators;

/// <summary>
/// Base of the rules that apply to code marked with an attribute: it finds the marked method bodies and hands their
/// operations to the rule. A mark on a member or on any containing type counts.
/// </summary>
public abstract class MarkedCodeAnalyzer : DiagnosticAnalyzer
{
    private readonly string _attributeMetadataName;

    /// <summary>Creates the analyzer for code marked with the attribute of this metadata name.</summary>
    protected MarkedCodeAnalyzer(string attributeMetadataName) => _attributeMetadataName = attributeMetadataName;

    /// <inheritdoc />
    public sealed override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var attribute = start.Compilation.GetTypeByMetadataName(_attributeMetadataName);
            if (attribute is null)
            {
                return; // The compilation does not reference CaelithasEngine.Core: nothing can be marked.
            }

            start.RegisterOperationBlockAction(block =>
            {
                if (IsMarked(block.OwningSymbol, attribute))
                {
                    AnalyzeMarkedBlock(block);
                }
            });
        });
    }

    /// <summary>Checks the operations of one marked method body (including its lambdas and local functions).</summary>
    protected abstract void AnalyzeMarkedBlock(OperationBlockAnalysisContext context);

    /// <summary>Enumerates every operation of the block and its nested operations.</summary>
    protected static IEnumerable<IOperation> Operations(OperationBlockAnalysisContext context)
    {
        foreach (var block in context.OperationBlocks)
        {
            if (block.Kind == OperationKind.Attribute)
            {
                continue; // [HotPath] itself is an object creation, but it is compiled into metadata.
            }

            foreach (var operation in block.DescendantsAndSelf())
            {
                // A throw path is cold: whatever it builds or allocates to report the error is allowed.
                if (!IsInThrow(operation))
                {
                    yield return operation;
                }
            }
        }
    }

    /// <summary>Whether an operation is part of a <c>throw</c> statement or expression.</summary>
    protected static bool IsInThrow(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IThrowOperation)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsMarked(ISymbol symbol, INamedTypeSymbol attribute)
    {
        for (ISymbol? current = symbol; current is not null; current = current.ContainingSymbol)
        {
            if (HasAttribute(current, attribute)
                || (current is IMethodSymbol { AssociatedSymbol: { } associated } && HasAttribute(associated, attribute)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAttribute(ISymbol symbol, INamedTypeSymbol attribute)
    {
        foreach (var data in symbol.GetAttributes())
        {
            if (SymbolEqualityComparer.Default.Equals(data.AttributeClass, attribute))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The metadata name of a type including namespace and containing types, such as <c>System.Collections.Generic.Dictionary`2</c>.</summary>
    protected static string FullMetadataName(INamedTypeSymbol type)
    {
        var name = type.MetadataName;
        for (var outer = type.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            name = outer.MetadataName + "+" + name;
        }

        var ns = type.ContainingNamespace;
        return ns is null || ns.IsGlobalNamespace ? name : ns.ToDisplayString() + "." + name;
    }

    /// <summary>The descriptors this analyzer can report.</summary>
    protected static ImmutableArray<DiagnosticDescriptor> Describe(DiagnosticDescriptor descriptor) => ImmutableArray.Create(descriptor);
}
