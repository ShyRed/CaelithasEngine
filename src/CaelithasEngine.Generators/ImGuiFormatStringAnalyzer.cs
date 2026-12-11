using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace CaelithasEngine.Generators;

/// <summary>
/// <c>CE0005</c>: text that is not a safe literal passed to one of BRUTAL's ImGui calls that hand their text to the
/// native printf as its format. A <c>%</c> in a name or a chat line then reads arguments that were never passed.
/// Rule page: <c>docs/analyzers/CE0005.md</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ImGuiFormatStringAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The diagnostic id.</summary>
    public const string DiagnosticId = "CE0005";

    private const string NotLiteral = "pass a literal, or show other text with ImGui.Text or the UI kit";
    private const string Conversion = "a '%' conversion with no arguments reads memory it was never given; write '%%' for a percent sign";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Text passed as an ImGui format string",
        "'{0}' takes its text as a printf format: {1}",
        "CaelithasEngine.UI",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "These ImGui calls pass their text to the native printf as the format. Only a literal is safe there.",
        helpLinkUri: "https://github.com/ShyRed/CaelithasEngine/blob/main/docs/analyzers/CE0005.md");

    // Method name -> the parameter that becomes the native format, for the methods of ImGui and ImGui.Internal that
    // pass it on as the format (BRUTAL.ImGui 2026.10). ImGui.Text calls TextUnformatted and is safe. The one-argument
    // TreeNode(label) and TreeNodeEx(label, flags) overloads name their parameter "label" and are not formatted.
    private static readonly Dictionary<string, string> FormatParameters = new(StringComparer.Ordinal)
    {
        ["BulletText"] = "text",
        ["DebugLog"] = "text",
        ["LabelText"] = "text",
        ["LogText"] = "text",
        ["SetItemTooltip"] = "text",
        ["SetTooltip"] = "text",
        ["TextAligned"] = "text",
        ["TextColored"] = "text",
        ["TextDisabled"] = "text",
        ["TextWrapped"] = "text",
        ["TreeNode"] = "text",
        ["TreeNodeEx"] = "text",
        ["TextFormatted"] = "fmt",
    };

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (ImGuiSymbols.Find(start.Compilation) is not { } imGui)
            {
                return; // The compilation does not reference BRUTAL's ImGui.
            }

            start.RegisterOperationAction(operation => Analyze(operation, imGui), OperationKind.Invocation);
        });
    }

    private static void Analyze(OperationAnalysisContext context, ImGuiSymbols imGui)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        if (!imGui.Declares(method) || !FormatParameters.TryGetValue(method.Name, out var formatName))
        {
            return;
        }

        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter?.Name != formatName)
            {
                continue;
            }

            // TextFormatted is printf on purpose: its arguments, when there are any, fill the literal's conversions.
            var problem = Problem(argument.Value, checkConversions: !PassesFormatArguments(invocation));
            if (problem is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(Rule, argument.Syntax.GetLocation(), method.ContainingType.Name + "." + method.Name, problem));
            }
        }
    }

    private static string? Problem(IOperation value, bool checkConversions)
    {
        // ImString converts implicitly from string, UTF-8 spans and BRUTAL's strings: look through to what was written.
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }

        var text = value switch
        {
            IUtf8StringOperation utf8 => utf8.Value,
            _ when value.ConstantValue is { HasValue: true, Value: string constant } => constant,
            _ => null,
        };

        if (text is null)
        {
            return NotLiteral;
        }

        return checkConversions && HasConversion(text) ? Conversion : null;
    }

    private static bool PassesFormatArguments(IInvocationOperation invocation)
    {
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter is not { IsParams: true })
            {
                continue;
            }

            // The compiler builds the params collection from the call's own arguments; an explicit span may hold any.
            return argument.Value switch
            {
                ICollectionExpressionOperation collection => collection.Elements.Length > 0,
                IArrayCreationOperation array => array.Initializer is { ElementValues.Length: > 0 },
                _ => true,
            };
        }

        return false;
    }

    private static bool HasConversion(string format)
    {
        for (var i = 0; i < format.Length; i++)
        {
            if (format[i] != '%')
            {
                continue;
            }

            if (i + 1 < format.Length && format[i + 1] == '%')
            {
                i++; // "%%" prints a percent sign.
                continue;
            }

            return true;
        }

        return false;
    }
}
