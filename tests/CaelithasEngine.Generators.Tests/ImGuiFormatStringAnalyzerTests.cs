using System.Globalization;

namespace CaelithasEngine.Generators.Tests;

public sealed class ImGuiFormatStringAnalyzerTests
{
    // Every row is a method body; the expected text must appear in a CE0005 message, or null for no report.
    public static TheoryData<string, string?> Bodies() => new()
    {
        { "ImGui.BulletText(name);", "'ImGui.BulletText'" },
        { "ImGui.TextWrapped($\"HP {hp}\");", "'ImGui.TextWrapped'" },
        { "ImGui.TextColored(color, name);", "'ImGui.TextColored'" },
        { "ImGui.TextDisabled(utf8);", "'ImGui.TextDisabled'" },
        { "ImGui.LabelText(\"Name\", name);", "'ImGui.LabelText'" },
        { "ImGui.SetTooltip(name);", "'ImGui.SetTooltip'" },
        { "ImGui.SetItemTooltip(name);", "'ImGui.SetItemTooltip'" },
        { "ImGui.TreeNode(\"id\", name);", "'ImGui.TreeNode'" },
        { "ImGui.TreeNodeEx(\"id\", ImGuiTreeNodeFlags.None, name);", "'ImGui.TreeNodeEx'" },
        { "ImGui.LogText(name);", "'ImGui.LogText'" },
        { "ImGui.Internal.TextAligned(0, 100, name);", "'Internal.TextAligned'" },
        { "ImGui.Internal.TextFormatted(name);", "'Internal.TextFormatted'" },
        { "BulletText(name);", "'ImGui.BulletText'" },
        { "Gui.BulletText(name);", "'ImGui.BulletText'" },
        { "ImGui.BulletText(\"Volume 100%\");", "a '%' conversion" },
        { "ImGui.BulletText(\"%s\"u8);", "a '%' conversion" },
        { "ImGui.Internal.TextFormatted(\"Volume 100%\");", "a '%' conversion" },

        { "ImGui.BulletText(\"Paused\"); ImGui.BulletText(\"Paused\"u8); ImGui.BulletText(Label);", null },
        { "ImGui.BulletText(\"Volume 100%%\"); ImGui.LabelText(name, \"Ready\");", null },
        { "ImGui.TreeNode(name); ImGui.TreeNodeEx(name); ImGui.Text(name); ImGui.Text($\"HP {hp}\");", null },
        { "ImGui.Internal.TextFormatted(\"%d HP\", hp);", null },
        { "Other.ImGui.BulletText(name);", null },
    };

    [Theory]
    [MemberData(nameof(Bodies))]
    public async Task PrintfStyleImGuiCall_Reports_FormatsThatAreNotSafeLiterals(string body, string? expected)
    {
        var source = $$"""
            using Brutal.ImGuiApi;
            using Brutal.Numerics;
            using static Brutal.ImGuiApi.ImGui;
            using Gui = Brutal.ImGuiApi.ImGui;

            namespace Other
            {
                public static class ImGui
                {
                    public static void BulletText(string text) { }
                }
            }

            public class C
            {
                private const string Label = "Paused";

                public void M(string name, int hp, float4 color, System.ReadOnlySpan<byte> utf8)
                {
                    {{body}}
                }
            }
            """;

        var diagnostics = await AnalyzerHarness.RunAsync(new ImGuiFormatStringAnalyzer(), source);

        var messages = string.Join(Environment.NewLine, diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)));
        if (expected is null)
        {
            Assert.True(diagnostics.IsEmpty, messages);
        }
        else
        {
            Assert.Contains(expected, messages);
        }
    }
}
