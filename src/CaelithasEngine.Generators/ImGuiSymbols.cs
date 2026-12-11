using Microsoft.CodeAnalysis;

namespace CaelithasEngine.Generators;

/// <summary>
/// BRUTAL's ImGui classes in one compilation, found once by metadata name. Matching symbols, not names, finds calls made
/// through <c>using static</c>, an alias or a derived class, and ignores any other type that happens to be called ImGui.
/// </summary>
internal sealed class ImGuiSymbols
{
    private readonly INamedTypeSymbol _imGui;

    private ImGuiSymbols(INamedTypeSymbol imGui) => _imGui = imGui;

    /// <summary>The symbols, or null when the compilation does not reference BRUTAL's ImGui.</summary>
    public static ImGuiSymbols? Find(Compilation compilation) =>
        compilation.GetTypeByMetadataName("Brutal.ImGuiApi.ImGui") is { } imGui ? new ImGuiSymbols(imGui) : null;

    /// <summary>Whether the member is declared on <c>ImGui</c> or on a type nested in it, such as <c>ImGui.Internal</c>.</summary>
    public bool Declares(ISymbol member)
    {
        for (var type = member.ContainingType; type is not null; type = type.ContainingType)
        {
            if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, _imGui))
            {
                return true;
            }
        }

        return false;
    }
}
