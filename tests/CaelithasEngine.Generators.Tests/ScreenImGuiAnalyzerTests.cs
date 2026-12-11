using System.Globalization;

namespace CaelithasEngine.Generators.Tests;

public sealed class ScreenImGuiAnalyzerTests
{
    // Every row is a set of type declarations and how many CE0008 reports they get.
    public static TheoryData<string, int> Types() => new()
    {
        { "class S : IScreen { void Draw() { ImGui.Separator(); } }", 1 },
        { "abstract class Base : IScreen { } sealed class S : Base { void Draw() { ImGui.Separator(); ImGui.NewLine(); } }", 2 },
        { "struct S : IScreen { void Draw() { Separator(); Gui.NewLine(); } }", 2 },
        { "class S : IScreen { void Draw() { System.Action a = () => ImGui.Separator(); void L() => ImGui.NewLine(); L(); } }", 2 },
        { "class S : IScreen { int Frame => ImGui.GetFrameCount(); readonly int _start = ImGui.GetFrameCount(); }", 2 },
        { "class S : IScreen { void Draw() { System.Action a = ImGui.Separator; } }", 1 },
        { "class S : IScreen { class Part { void Draw() { ImGui.Internal.TextAligned(0, 1, \"Hi\"); } } }", 1 },

        { "class Kit { public static void Draw() { ImGui.Separator(); } } class S : IScreen { void Draw() { Kit.Draw(); } }", 0 },
        { "class S : IScreen { void Draw() { Other.ImGui.Separator(); } }", 0 },
    };

    [Theory]
    [MemberData(nameof(Types))]
    public async Task Screen_Reports_EveryRawImGuiCallAndOnlyThose(string types, int expected)
    {
        var source = $$"""
            using Brutal.ImGuiApi;
            using CaelithasEngine.UI;
            using static Brutal.ImGuiApi.ImGui;
            using Gui = Brutal.ImGuiApi.ImGui;

            // A stand-in for the UI package's IScreen, so these tests stay headless: the rule matches it by full name.
            namespace CaelithasEngine.UI
            {
                public interface IScreen { }
            }

            namespace Other
            {
                public static class ImGui
                {
                    public static void Separator() { }
                }
            }

            {{types}}
            """;

        var diagnostics = await AnalyzerHarness.RunAsync(new ScreenImGuiAnalyzer(), source);

        Assert.True(diagnostics.Length == expected, string.Join(Environment.NewLine, diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture))));
    }
}
